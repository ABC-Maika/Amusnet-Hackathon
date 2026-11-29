using System.Collections.Generic;
using Amusnet.Audio;
using Amusnet.Mess;
using Butterfly.Death;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Amusnet.ChickenEscape
{
    public sealed class VillageFlock : MonoBehaviour
    {
        enum Route { Waiting, Following, ToTrough, Eating, Roaming }

        sealed class HenRun
        {
            public EscapeHen Hen;
            public Vector3 FeedSpot, Position, Destination;
            public Vector3[] Corners;
            public Route Route;
            public int Corner, Meals;
            public float Speed;
            public float FeedUntil, NextDrop, RepathAt;
        }

        const float RallyDistance = 5f;
        const float TroughDistance = 3.2f;
        const float DropInterval = .075f;
        const float StainSpacing = .55f;
        const int StainLimit = 4096;
        // Unity sends both transform matrices for each instance with this material.
        const int StainBatchSize = 511;
        const int MessCellLimit = 48;

        static readonly NavMeshQueryFilter VillageNavigation = new() { agentTypeID = 0, areaMask = NavMesh.AllAreas };
        static readonly Vector2[] VillageRoutes =
        {
            new(-7f, -70f), new(-4f, -86f), new(-34f, -73f), new(-38f, -45f), new(-22f, -47f),
            new(-7f, 25f), new(22f, -50f), new(30f, -64f), new(24f, 14f), new(-32f, -4f)
        };

        [SerializeField] Transform rallyPoint, trough;
        [SerializeField] Material stainMaterial;

        readonly List<HenRun> hens = new();
        readonly List<Vector3> routes = new();
        readonly HashSet<Vector2Int> stainSites = new();
        readonly HashSet<Vector2Int> soiledCells = new();
        readonly Matrix4x4[] stainTransforms = new Matrix4x4[StainLimit];
        readonly Vector2Int[] stainCells = new Vector2Int[StainLimit];
        ButterflyController player;
        MessManager mess;
        NavMeshPath path;
        Mesh stainMesh;
        ParticleSystem splashes;
        Vector3 feedCenter, start;
        bool guiding, sentToFeed, running;
        int fedCount, stainCount, nextStain;
        float nextLead, nextTask, nextFlockSound;
        bool wetNext;
        string task;

        internal void Begin(ButterflyController butterfly, MarketEscapeRun yard, int saved)
        {
            if (player || !butterfly || !rallyPoint || !trough) return;
            path = new NavMeshPath();
            if (!TryWalkable(rallyPoint.position, 2.5f, out start) ||
                !TryWalkable(trough.position, 2.5f, out feedCenter) ||
                !Connected(start, feedCenter, path))
            {
                Debug.LogWarning("Chicken Escape needs a walkable rally point and wheat trough.", this);
                return;
            }

            player = butterfly;
            mess = player.GetComponent<MessManager>();
            FindRoutes();
            for (int i = 0; i < saved; i++)
            {
                EscapeHen hen = yard.RescuedHen(i);
                Vector3 offset = new((i % 6 - 2.5f) * .48f, 0f, (i / 6 - 1f) * .62f);
                Vector3 position = start;
                if (TryWalkable(start + rallyPoint.TransformDirection(offset), 1.1f, out Vector3 slot) &&
                    Connected(slot, feedCenter, path))
                    position = slot;
                hen.JoinVillageFlock(transform, position, rallyPoint.rotation);

                float angle = i * 2.39996f;
                Vector3 approach = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (1.33f + i % 3 * .28f);
                Vector3 feed = TryWalkable(feedCenter + approach, 1.1f, out Vector3 feedingSlot) &&
                    Connected(feedCenter, feedingSlot, path) ? feedingSlot : feedCenter;
                hens.Add(new HenRun { Hen = hen, Position = position, FeedSpot = feed });
            }

            if (FlatDistance(player.transform.position, start) > RallyDistance)
                MoveButterflyToFlock();
            SetTask("Press F near the rescued hens, then lead them to the marked detox wheat trough.", true);
        }

        void FindRoutes()
        {
            foreach (Vector2 point in VillageRoutes)
            {
                if (TryWalkable(new Vector3(point.x, 0f, point.y), 4f, out Vector3 route) &&
                    FlatDistance(route, feedCenter) > 7f && Connected(feedCenter, route, path))
                    routes.Add(route);
            }

            // Keep the trough usable after local map edits that disconnect the farther districts.
            if (routes.Count == 0) routes.Add(start);
        }

        void MoveButterflyToFlock()
        {
            var motor = player.GetComponent<CharacterController>();
            motor.enabled = false;
            player.transform.position = start + Vector3.up * 1.25f;
            motor.enabled = true;
        }

        void Update()
        {
            if (!player || hens.Count == 0) return;
            var game = GameFlow.Instance;
            if (!game || !game.IsRunning || (DeathManager.Instance && DeathManager.Instance.IsDying))
            {
                if (running)
                    foreach (var hen in hens) hen.Hen.AnimateVillageRun(0f, false);
                running = false;
                return;
            }
            running = true;

            Vector3 visitor = player.transform.position;
            if (!guiding && Keyboard.current?.fKey.wasPressedThisFrame == true && FlatDistance(visitor, start) <= RallyDistance)
            {
                guiding = true;
                GameHUD.Instance?.Toast("The hens are following you.");
                nextLead = 0f;
            }

            if (guiding && !sentToFeed && FlatDistance(visitor, trough.position) <= TroughDistance &&
                Mathf.Abs(visitor.y - trough.position.y) < 5f)
            {
                sentToFeed = true;
                foreach (var hen in hens) Travel(hen, hen.FeedSpot, Route.ToTrough);
            }
            else if (guiding && !sentToFeed && Time.time >= nextLead)
            {
                LeadFlock(visitor);
                nextLead = Time.time + .24f;
            }

            for (int i = 0; i < hens.Count; i++) StepHen(hens[i], i);
            if (Time.time >= nextFlockSound)
            {
                PlayNearbyHen(visitor);
                nextFlockSound = Time.time + 3.2f;
            }
            if (Time.time >= nextTask)
            {
                UpdateTask();
                nextTask = Time.time + .35f;
            }
        }

        void PlayNearbyHen(Vector3 visitor)
        {
            HenRun nearest = null;
            float distance = 8f * 8f;
            foreach (var bird in hens)
            {
                float candidate = (bird.Hen.transform.position - visitor).sqrMagnitude;
                if (candidate >= distance) continue;
                nearest = bird;
                distance = candidate;
            }
            if (nearest == null) return;

            bool wet = wetNext && nearest.Meals > 0;
            wetNext = !wetNext;
            AudioManager.Play(wet ? SoundCue.Wet : SoundCue.Chicken, nearest.Hen.transform.position,
                wet ? .19f : .26f, 1.15f, 17f);
        }

        void LeadFlock(Vector3 visitor)
        {
            if (!TryWalkable(visitor, 4f, out Vector3 lead)) return;
            for (int i = 0; i < hens.Count; i++)
            {
                float angle = i * 2.39996f;
                float radius = .7f + Mathf.Sqrt(i) * .41f;
                Vector3 offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
                Vector3 target = TryWalkable(lead + offset, 1.1f, out Vector3 slot) ? slot : lead;
                var bird = hens[i];
                if (bird.Route != Route.Following || FlatDistance(bird.Destination, target) > .85f ||
                    (bird.Corners == null && Time.time >= bird.RepathAt))
                    Travel(bird, target, Route.Following);
            }
        }

        void StepHen(HenRun bird, int index)
        {
            float speed = Advance(bird, 5.8f + index % 5 * .32f);
            bird.Hen.AnimateVillageRun(speed, bird.Route == Route.Eating);
            switch (bird.Route)
            {
                case Route.ToTrough when Arrived(bird):
                    bird.Route = Route.Eating;
                    bird.FeedUntil = Time.time + .65f + index % 5 * .12f;
                    if (bird.Meals == 0)
                    {
                        fedCount++;
                        if (fedCount == hens.Count)
                            GameHUD.Instance?.Toast("They love it. The hens will run through the village and come back for more.", 5f);
                    }
                    bird.Meals++;
                    break;
                case Route.Eating when Time.time >= bird.FeedUntil:
                    Travel(bird, routes[(index + (bird.Meals - 1) * 3) % routes.Count], Route.Roaming);
                    break;
                case Route.Roaming when Arrived(bird):
                    Travel(bird, bird.FeedSpot, Route.ToTrough);
                    break;
            }

            if (bird.Meals > 0 && Time.time >= bird.NextDrop)
            {
                DropMess(bird.Hen.transform);
                bird.NextDrop = Time.time + DropInterval;
            }

            if (bird.Route is Route.ToTrough or Route.Roaming && bird.Corners == null && Time.time >= bird.RepathAt)
                Travel(bird, bird.Destination, bird.Route);
        }

        static bool Arrived(HenRun hen) => hen.Corners != null && hen.Corner == hen.Corners.Length;

        void Travel(HenRun bird, Vector3 destination, Route next)
        {
            bool found = Connected(bird.Position, destination, path) ||
                (NavMesh.SamplePosition(bird.Position, out var startHit, .9f, VillageNavigation) &&
                    Connected(startHit.position, destination, path));
            if (!found && next == Route.Following && bird.Route == Route.Following) return;
            bird.Route = next;
            bird.Destination = destination;
            bird.RepathAt = Time.time + 1.25f;
            bird.Corners = found ? path.corners : null;
            bird.Corner = 0;
        }

        static float Advance(HenRun bird, float runSpeed)
        {
            if (bird.Corners == null || Arrived(bird) || bird.Route is Route.Waiting or Route.Eating)
            {
                bird.Speed = 0f;
                return 0f;
            }

            float elapsed = Time.deltaTime;
            if (elapsed <= 0f) return 0f;
            bird.Speed = Mathf.MoveTowards(bird.Speed, runSpeed, 18f * elapsed);
            float distance = bird.Speed * elapsed;
            Vector3 previous = bird.Position;
            while (bird.Corner < bird.Corners.Length && distance > 0f)
            {
                Vector3 corner = bird.Corners[bird.Corner];
                float remaining = Vector3.Distance(bird.Position, corner);
                if (remaining > distance)
                {
                    bird.Position = Vector3.MoveTowards(bird.Position, corner, distance);
                    break;
                }
                bird.Position = corner;
                distance -= remaining;
                bird.Corner++;
            }

            Transform hen = bird.Hen.transform;
            Vector3 ground = bird.Position;
            if (Physics.Raycast(ground + Vector3.up * .7f, Vector3.down, out var hit, 1.7f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && hit.normal.y > .55f)
                ground.y = hit.point.y;
            hen.position = ground;

            Vector3 movement = bird.Position - previous;
            movement.y = 0f;
            if (movement.sqrMagnitude > .00001f)
                hen.rotation = Quaternion.RotateTowards(hen.rotation, Quaternion.LookRotation(movement), 760f * elapsed);
            return movement.magnitude / elapsed;
        }

        void UpdateTask()
        {
            if (!guiding) return;
            if (fedCount == hens.Count)
            {
                Amusnet.World.EndingProgress.MarkDone(Amusnet.World.EndingProgress.Chickens);
                SetTask("", false);
            }
            else if (sentToFeed)
                SetTask($"Detox wheat  ·  {fedCount}/{hens.Count} hens fed", true);
            else
                SetTask("Lead the flock along the road to the marked detox wheat trough.", true);
        }

        void SetTask(string text, bool showTrough)
        {
            if (task == text) return;
            task = text;
            if (GameHUD.Instance)
                GameHUD.Instance.SetFlockTask(text, showTrough ? trough : null);
        }

        void DropMess(Transform hen)
        {
            if (stainMaterial)
            {
                if (!splashes) CreateDroppingsVisuals();
                ScatterDroplets(hen);
            }

            Vector3 behind = hen.position - hen.forward * .39f;
            if (!Physics.Raycast(behind + Vector3.up * .63f, Vector3.down, out var ground, 2.1f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return;

            // The village roads are drawn slightly above the terrain and have no collider.
            float surfaceOffset = ground.collider is TerrainCollider ? .12f : .028f;
            if (stainMaterial)
                PaintSplat(ground.point + ground.normal * surfaceOffset, ground.normal, hen.eulerAngles.y);
            var cell = new Vector2Int(Mathf.FloorToInt(ground.point.x / 5f), Mathf.FloorToInt(ground.point.z / 5f));
            if (mess && soiledCells.Count < MessCellLimit && soiledCells.Add(cell))
                mess.AddMess(mess.Multiplied(1));
        }

        void PaintSplat(Vector3 point, Vector3 normal, float angle)
        {
            var cell = new Vector2Int(Mathf.FloorToInt(point.x / StainSpacing), Mathf.FloorToInt(point.z / StainSpacing));
            if (!stainSites.Add(cell)) return;
            if (stainCount == StainLimit) stainSites.Remove(stainCells[nextStain]);
            else stainCount++;

            var rotation = Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, angle, 0f);
            float variation = Mathf.PerlinNoise(point.x * 3.3f, point.z * 7.5f);
            stainCells[nextStain] = cell;
            stainTransforms[nextStain] = Matrix4x4.TRS(point, rotation, Vector3.one * Mathf.Lerp(.85f, 1.3f, variation));
            nextStain = (nextStain + 1) % StainLimit;
        }

        void LateUpdate()
        {
            if (stainCount == 0 || !SystemInfo.supportsInstancing) return;
            var render = new RenderParams(stainMaterial) { shadowCastingMode = ShadowCastingMode.Off };
            for (int i = 0; i < stainCount; i += StainBatchSize)
                Graphics.RenderMeshInstanced(render, stainMesh, 0, stainTransforms, Mathf.Min(StainBatchSize, stainCount - i), i);
        }

        void CreateDroppingsVisuals()
        {
            stainMesh = BuildStain();
            var source = new GameObject("Chicken splashes");
            source.transform.SetParent(transform, false);
            splashes = source.AddComponent<ParticleSystem>();
            splashes.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = splashes.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = 1.1f;
            main.maxParticles = 512;
            var emission = splashes.emission;
            emission.enabled = false;
            var renderer = source.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = stainMesh;
            renderer.sharedMaterial = stainMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            splashes.Play();
        }

        void ScatterDroplets(Transform hen)
        {
            Vector3 tail = hen.position - hen.forward * .24f + Vector3.up * .25f;
            for (int i = 0; i < 3; i++)
            {
                var droplet = new ParticleSystem.EmitParams
                {
                    position = tail,
                    velocity = -hen.forward * (1.15f + i * .54f) + hen.right * ((i - 1) * .36f) + Vector3.up * (.38f + i * .24f),
                    rotation3D = new Vector3(24f + i * 42f, hen.eulerAngles.y, 17f * (i - 1)),
                    startSize = .35f - i * .06f,
                    startLifetime = .32f + i * .04f
                };
                splashes.Emit(droplet, 1);
            }
        }

        static Mesh BuildStain()
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            void Blob(float x, float z, float width, float length)
            {
                const int sides = 10;
                int center = vertices.Count;
                vertices.Add(new Vector3(x, 0f, z));
                for (int i = 0; i < sides; i++)
                {
                    float a = i * 2f * Mathf.PI / sides;
                    float ripple = 1f + .21f * Mathf.Sin(i * 4.9f);
                    vertices.Add(new Vector3(x + Mathf.Sin(a) * width * ripple, 0f, z + Mathf.Cos(a) * length * ripple));
                    triangles.Add(center);
                    triangles.Add(center + 1 + i);
                    triangles.Add(center + 1 + (i + 1) % sides);
                }
            }

            Blob(0f, 0f, .32f, .49f);
            Blob(-.21f, -.49f, .09f, .17f);
            Blob(.18f, -.63f, .07f, .12f);
            Blob(.31f, -.14f, .065f, .11f);
            var mesh = new Mesh { name = "Flock splatter" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        static bool TryWalkable(Vector3 point, float range, out Vector3 position)
        {
            var terrain = Terrain.activeTerrain;
            if (terrain) point.y = terrain.SampleHeight(point) + terrain.transform.position.y;
            bool found = NavMesh.SamplePosition(point, out var hit, range, VillageNavigation);
            position = hit.position;
            return found;
        }

        static bool Connected(Vector3 origin, Vector3 target, NavMeshPath path) =>
            NavMesh.CalculatePath(origin, target, VillageNavigation, path) && path.status == NavMeshPathStatus.PathComplete;

        static float FlatDistance(Vector3 a, Vector3 b)
        {
            Vector3 offset = a - b;
            offset.y = 0f;
            return offset.magnitude;
        }

        void OnDestroy()
        {
            if (stainMesh) Destroy(stainMesh);
        }
    }
}
