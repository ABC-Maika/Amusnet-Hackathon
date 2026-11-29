using System.Collections.Generic;
using Amusnet.Mess;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEngine.InputSystem;
#endif

namespace Amusnet.World
{
    [RequireComponent(typeof(GoatLaundryPreview))]
    public sealed class MutantGoatQuest : MonoBehaviour
    {
        private const float GrowthDuration = 2.5f;
        private const float CinematicDuration = 9f;
        private const float CameraReturnDuration = 1.25f;
        private const float GrowthMultiplier = 9f;
        private const float WalkingClearance = 0.7f;
        private const float HouseHitTime = 0.42f;
        private const float HouseRecoveryTime = 0.90f;
        private const float CraterWidth = 4.8f;
        private const float CraterLength = 6.6f;
        private const float CraterDepth = 3.6f;
        private const float TerrainHeadroom = 5f;
        private const int WanderGridSize = 6;

        [SerializeField] private Transform flowerBloom;
        [SerializeField] private Transform goat;
        [SerializeField] private Transform[] hooves;
        [SerializeField] private Transform[] patrolPoints;
        [SerializeField] private Collider ground;
        [SerializeField, Tooltip("Solid scenery the walking mutant goat must not pass through (e.g. the fountain stone).")] private Collider[] solidObstacles;
        [SerializeField] private ParticleSystem applicationBurst;
        [SerializeField, Min(0.1f)] private float pickupRadius = 1.35f;
        [SerializeField, Min(0.1f)] private float applicationRadius = 1.6f;

        private enum QuestStage { Locked, Available, WaitForRelease, Carrying, Growing, Mutated }

        private static readonly Dictionary<Scene, MutantGoatQuest> activeQuests = new();
        private readonly List<Vector3> footprints = new();
        private Transform craterObstacles;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetActiveQuests() => activeQuests.Clear();

        internal static MutantGoatQuest GetActive(Scene scene)
        {
            if (activeQuests.TryGetValue(scene, out var quest) && quest && quest.isActiveAndEnabled)
                return quest;
            var map = SceneManager.GetActiveScene();
            if (map.IsValid() && activeQuests.TryGetValue(map, out quest) && quest && quest.isActiveAndEnabled)
                return quest;
            return null;
        }

        internal Vector3 GoatPosition => goat.position;
        internal bool IsShowingCinematic => cinematicCamera;

        internal bool IsGoatNear(Vector3 point, bool alreadyFleeing)
        {
            float distance = alreadyFleeing ? 30f : 23f;
            Vector3 offset = point - goat.position;
            return offset.x * offset.x + offset.z * offset.z < distance * distance;
        }

        internal bool IsCraterAt(Vector3 point)
        {
            if (!craterTerrain)
                return false;
            Vector3 local = point - originalTerrainPosition;
            Vector3 size = originalTerrain.size;
            if (local.x < 0f || local.z < 0f || local.x > size.x || local.z > size.z)
                return false;

            float x = local.x / size.x;
            float z = local.z / size.z;
            float original = originalTerrain.GetInterpolatedHeight(x, z);
            if (point.y > originalTerrainPosition.y + original + 2.5f)
                return false;
            float carved = craterTerrain.GetInterpolatedHeight(x, z) - TerrainHeadroom;
            return original - carved > 0.30f;
        }
        private readonly Bounds[] stompContact = new Bounds[1];
        private readonly List<(GameObject Object, Bounds Bounds)> crushableProps = new();
        private Terrain terrain;
        private TerrainCollider terrainCollider;
        private TerrainData originalTerrain;
        private TerrainData craterTerrain;
        private Vector3 originalTerrainPosition;
        private float[,] originalHeights;
        private Renderer[] goatParts;
        private MutantGoatImpact impactCollider;
        private Bounds[] goatContact;
        private float nextCrushCheck;
        private Camera cinematicCamera;
        private CinemachineBrain cameraBrain;
        private ButterflyController butterfly;
        private Pose returnCameraPose;
        private Vector3 orbitDirection;
        private Vector3 shotPosition;
        private bool shotStarted;
        private GUIStyle promptStyle;
        private float cinematicElapsed;
        private float impactShake;
        private GoatLaundryPreview laundry;
        private Vector3 originalScale;
        private float growthElapsed;
        private int patrolIndex;
        private bool hasWanderDestination;
        private Vector3 wanderDestination;
        private readonly int[] wanderVisits = new int[WanderGridSize * WanderGridSize];
        private Destructible impactHouse;
        private float houseImpactTime;
        private QuestStage stage;

        private const string FlowerTask = "goat.flower", MutateTask = "goat.mutate";
        private Butterfly.UI.TaskPanel postedTo;
        private Butterfly.UI.TaskPanel panelSeen;

        private void Awake()
        {
            // The goat ending was finished before (saved): the goat and the flower stay as they are.
            if (EndingProgress.IsDone(EndingProgress.Goat)) { enabled = false; return; }
            laundry = GetComponent<GoatLaundryPreview>();
            stage = QuestStage.Available; // open from the start, independent of the laundry
            originalScale = goat.localScale;
            goatParts = goat.GetComponentsInChildren<Renderer>();
            goatContact = new Bounds[goatParts.Length];
        }

        private void Start()
        {
            if (!enabled) return;
            var flowerColor = new Color(1f, .45f, .95f);
            // Always shown, whatever the distance, so the flower is easy to find.
            Butterfly.UI.TaskPointers.Add(() => this && isActiveAndEnabled && stage == QuestStage.Available
                ? flowerBloom.position + Vector3.up * .6f : (Vector3?)null, flowerColor, always: true);
            Butterfly.UI.TaskPointers.Add(() => this && isActiveAndEnabled && stage is QuestStage.WaitForRelease or QuestStage.Carrying
                ? goat.TransformPoint(0f, 0.8f, 0f) : (Vector3?)null, new Color(.84f, .53f, 1f), always: true);
        }

        private void PostTasks()
        {
            var panel = Butterfly.UI.TaskPanel.Instance;
            if (!panel || panel == postedTo || stage >= QuestStage.Growing) return;
            // Wait a frame so the laundry task (posted in the goat's LateUpdate) is step 1 and these follow it.
            if (panelSeen != panel) { panelSeen = panel; return; }
            postedTo = panel;
            Butterfly.UI.TaskPanel.Set(FlowerTask, "Find the glowing mutant flower and hold Space on it");
            Butterfly.UI.TaskPanel.Set(MutateTask, "Hold Space next to the goat to mutate it");
            if (stage is QuestStage.WaitForRelease or QuestStage.Carrying) Butterfly.UI.TaskPanel.Complete(FlowerTask);
        }

        private void Update()
        {
            PostTasks();
            if (cinematicCamera)
            {
                var activeFlow = GameFlow.Instance;
                var activeDeath = Butterfly.Death.DeathManager.Instance;
                if ((activeDeath && activeDeath.IsDying) || (activeFlow && !activeFlow.IsRunning &&
                    activeFlow.gameObject.scene == gameObject.scene && !Butterfly.UI.PauseMenu.IsPaused))
                    EndCinematic();
                else
                    cinematicElapsed += Time.deltaTime;
            }

            if (stage == QuestStage.Growing)
            {
                growthElapsed += Time.deltaTime;
                float progress = Mathf.Clamp01(growthElapsed / GrowthDuration);
                goat.localScale = originalScale * Mathf.SmoothStep(1f, GrowthMultiplier, progress);
                if (progress >= 1f)
                {
                    impactCollider = goat.gameObject.AddComponent<MutantGoatImpact>();
                    impactCollider.FitToGoat(goatParts);
                    stage = QuestStage.Mutated;
                    EndingProgress.MarkDone(EndingProgress.Goat);
                }
                return;
            }

            if (stage == QuestStage.Mutated)
                return;

            // The flower is open from the start: it no longer depends on how the laundry went.
            if (stage == QuestStage.Locked)
                stage = QuestStage.Available;

            var flow = GameFlow.Instance;
            var death = Butterfly.Death.DeathManager.Instance;
            if ((death && death.IsDying) || (flow && flow.gameObject.scene == gameObject.scene && !flow.IsRunning))
                return;

            var pollen = ButterflyPollen.Active;
            if (!pollen)
                return;

#if UNITY_EDITOR
            if (Time.timeScale > 0f && Keyboard.current?.pKey.wasPressedThisFrame == true)
            {
                StartMutation(pollen, preview: true);
                return;
            }
#endif

            Vector3 emitter = pollen.transform.position;
            Vector3 goatBody = goat.TransformPoint(0f, 0.8f, 0f);
            switch (stage)
            {
                case QuestStage.Available when pollen.IsEmitting && Within(emitter, flowerBloom.position, pickupRadius):
                    stage = QuestStage.WaitForRelease;
                    Butterfly.UI.TaskPanel.Complete(FlowerTask);
                    break;
                case QuestStage.WaitForRelease when !pollen.IsEmitting:
                    stage = QuestStage.Carrying;
                    break;
                case QuestStage.Carrying when pollen.IsEmitting && Within(emitter, goatBody, applicationRadius):
                    StartMutation(pollen, preview: false);
                    break;
            }
        }

        private void StartMutation(ButterflyPollen pollen, bool preview)
        {
            if (!laundry.BeginMutantPatrol(this, preview))
                return;

            stage = QuestStage.Growing;
            Butterfly.UI.TaskPanel.Complete(FlowerTask);
            Butterfly.UI.TaskPanel.Complete(MutateTask);
            activeQuests[gameObject.scene] = this;
            PrepareCraterTerrain();
            FindLaunchableProps();
            FollowGround();
            FindGrowthClearance();
            applicationBurst.transform.position = goat.TransformPoint(0f, 0.8f, 0f);
            applicationBurst.Play();
            BeginCinematic(pollen.GetComponentInParent<ButterflyController>());
        }

        private void BeginCinematic(ButterflyController player)
        {
            Camera camera = Camera.main;
            if (!player || !camera || !camera.TryGetComponent(out CinemachineBrain brain) || !brain.enabled)
                return;

            butterfly = player;
            butterfly.InGoatCinematic = true;
            cinematicCamera = camera;
            cameraBrain = brain;
            returnCameraPose = new Pose(camera.transform.position, camera.transform.rotation);
            orbitDirection = Vector3.ProjectOnPlane(camera.transform.position - goat.position, Vector3.up).normalized;
            if (orbitDirection == Vector3.zero)
                orbitDirection = -goat.forward;
            cameraBrain.enabled = false;
        }

        private void LateUpdate()
        {
            if (stage is QuestStage.Growing or QuestStage.Mutated && Time.time >= nextCrushCheck)
            {
                nextCrushCheck = Time.time + 0.1f;
                CrushTouchedScenery();
            }

            if (!cinematicCamera)
                return;

            if (cinematicElapsed >= CinematicDuration)
            {
                EndCinematic();
                return;
            }

            float reveal = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(cinematicElapsed / GrowthDuration));
            Vector3 direction = Quaternion.Euler(0f, cinematicElapsed * 8f, 0f) * orbitDirection;
            Bounds subject = GetGoatBounds();
            Vector3 focus = subject.center - Vector3.up * (subject.extents.y * 0.20f);
            float verticalHalfFov = cinematicCamera.fieldOfView * 0.5f * Mathf.Deg2Rad;
            float horizontalHalfFov = Mathf.Atan(Mathf.Tan(verticalHalfFov) * cinematicCamera.aspect);
            float limitingHalfFov = Mathf.Min(verticalHalfFov, horizontalHalfFov);
            float distance = Mathf.Max(7f, subject.extents.magnitude * 1.12f / Mathf.Sin(limitingHalfFov));
            Vector3 view = (direction + Vector3.up * Mathf.Lerp(0.34f, 0.78f, reveal)).normalized;
            Vector3 position = ClearShot(focus, focus + view * distance);

            if (!shotStarted)
            {
                shotPosition = position;
                shotStarted = true;
            }
            shotPosition = Vector3.Lerp(shotPosition, position, 1f - Mathf.Exp(-7f * Time.deltaTime));
            impactShake = Mathf.MoveTowards(impactShake, 0f, 1.2f * Time.deltaTime);
            position = shotPosition + Vector3.up * (Mathf.Sin(cinematicElapsed * 72f) * impactShake * 0.65f);
            Quaternion rotation = Quaternion.LookRotation(focus - position);
            float blend = Mathf.SmoothStep(0f, 1f, Mathf.Min(Mathf.Clamp01(cinematicElapsed / 0.7f),
                Mathf.Clamp01((CinematicDuration - cinematicElapsed) / CameraReturnDuration)));
            cinematicCamera.transform.SetPositionAndRotation(
                Vector3.Lerp(returnCameraPose.position, position, blend),
                Quaternion.Slerp(returnCameraPose.rotation, rotation, blend));
        }

        private Bounds GetGoatBounds()
        {
            var bounds = new Bounds(goat.position, Vector3.zero);
            foreach (Renderer part in goatParts)
                if (part && part.enabled && part.gameObject.activeInHierarchy)
                    bounds.Encapsulate(part.bounds);
            return bounds;
        }

        private static Vector3 ClearShot(Vector3 focus, Vector3 position)
        {
            for (int lift = 0; lift < 4; lift++)
            {
                if (!Physics.Linecast(focus, position, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                    !Physics.CheckSphere(position, 0.35f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    break;
                position += Vector3.up * 3f;
            }
            return position;
        }

        private void EndCinematic()
        {
            if (cinematicCamera)
                cinematicCamera.transform.SetPositionAndRotation(returnCameraPose.position, returnCameraPose.rotation);
            if (cameraBrain)
                cameraBrain.enabled = true;
            if (butterfly)
                butterfly.InGoatCinematic = false;
            cinematicCamera = null;
            shotStarted = false;
            cameraBrain = null;
            butterfly = null;
        }

        private void OnDisable() => EndCinematic();

        private void OnDestroy()
        {
            if (activeQuests.TryGetValue(gameObject.scene, out var quest) && quest == this)
                activeQuests.Remove(gameObject.scene);
            if (!craterTerrain)
                return;
            if (terrain && terrainCollider)
            {
                terrain.transform.position = originalTerrainPosition;
                terrain.terrainData = originalTerrain;
                terrainCollider.terrainData = originalTerrain;
            }
            Destroy(craterTerrain);
        }

        internal bool TryGetPatrolDestination(out Vector3 destination)
        {
            destination = default;
            if (stage != QuestStage.Mutated)
                return false;

            // Start through the village so the reveal catches the first few steps.
            if (patrolIndex < Mathf.Min(2, patrolPoints.Length))
            {
                destination = patrolPoints[patrolIndex].position;
                return true;
            }

            if (!originalTerrain)
            {
                if (patrolPoints.Length == 0)
                    return false;
                destination = patrolPoints[patrolIndex % patrolPoints.Length].position;
                return true;
            }

            if (!hasWanderDestination)
            {
                wanderDestination = PickWanderDestination();
                hasWanderDestination = true;
            }
            destination = wanderDestination;
            return true;
        }

        internal void AdvanceWaypoint()
        {
            patrolIndex++;
            hasWanderDestination = false;
        }

        private Vector3 PickWanderDestination()
        {
            const float margin = 12f;
            Vector3 size = originalTerrain.size;
            float cellWidth = (size.x - margin * 2f) / WanderGridSize;
            float cellLength = (size.z - margin * 2f) / WanderGridSize;
            int offset = Random.Range(0, wanderVisits.Length);
            int bestCell = offset;
            Vector3 bestPoint = originalTerrainPosition;
            float bestScore = float.NegativeInfinity;

            for (int i = 0; i < wanderVisits.Length; i++)
            {
                int cell = (offset + i) % wanderVisits.Length;
                Vector3 point = originalTerrainPosition + new Vector3(
                    margin + (cell % WanderGridSize + Random.Range(0.2f, 0.8f)) * cellWidth,
                    0f,
                    margin + (cell / WanderGridSize + Random.Range(0.2f, 0.8f)) * cellLength);
                float distance = Vector2.Distance(new Vector2(goat.position.x, goat.position.z),
                    new Vector2(point.x, point.z));
                float score = -wanderVisits[cell] * 12f - Mathf.Abs(distance - 65f) * 0.18f;
                if (score > bestScore)
                {
                    bestCell = cell;
                    bestPoint = point;
                    bestScore = score;
                }
            }

            wanderVisits[bestCell]++;
            return bestPoint;
        }

        internal bool TryMoveToHouseContact(Vector3 position, Quaternion rotation)
        {
            var previousPose = new Pose(goat.position, goat.rotation);
            // Solid scenery (the fountain) is not a house: slide along it instead of walking through it.
            if (HitsSolidObstacle(position, rotation))
            {
                Vector3 from = previousPose.position;
                Vector3 alongX = new(position.x, position.y, from.z), alongZ = new(from.x, position.y, position.z);
                if (!HitsSolidObstacle(alongX, rotation)) position = alongX;
                else if (!HitsSolidObstacle(alongZ, rotation)) position = alongZ;
                else return false;
            }
            goat.SetPositionAndRotation(position, rotation);
            FollowGround();
            int count = GetGoatContactBounds(WalkingClearance);
            Destructible house = Destructible.FindBlockingHouse(gameObject.scene, goatContact, count, goat.position);
            if (!house)
                return true;

            goat.SetPositionAndRotation(previousPose.position, previousPose.rotation);
            if (!impactHouse && !house.IsDestroyed)
            {
                impactHouse = house;
                houseImpactTime = 0f;
            }
            return false;
        }

        private void FindGrowthClearance()
        {
            Vector3 start = goat.position;
            int count = GetGoatContactBounds(WalkingClearance);
            for (int radius = 0; radius <= 36; radius += 2)
            {
                int samples = radius == 0 ? 1 : 16;
                for (int sample = 0; sample < samples; sample++)
                {
                    float angle = sample * (2f * Mathf.PI / samples);
                    Vector3 point = start + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                    if (!TryGetOriginalGroundHeight(point, out point.y))
                        continue;

                    // Include the normal-size pose because some limbs rise above a roof at full size.
                    int partIndex = 0;
                    foreach (Renderer part in goatParts)
                    {
                        if (!part || !part.enabled || !part.gameObject.activeInHierarchy)
                            continue;
                        Bounds small = part.bounds;
                        Bounds giant = new(point + (small.center - start) * GrowthMultiplier,
                            small.size * GrowthMultiplier);
                        small.center += point - start;
                        giant.Encapsulate(small);
                        giant.Expand(WalkingClearance * 2f);
                        goatContact[partIndex++] = giant;
                    }

                    if (Destructible.FindBlockingHouse(gameObject.scene, goatContact, count, point))
                        continue;
                    goat.position = point;
                    return;
                }
            }
        }

        internal bool TryAnimateHouseImpact(GoatMotion motion, float deltaTime)
        {
            if (stage != QuestStage.Mutated || !impactHouse)
                return false;

            if (houseImpactTime < HouseHitTime && (impactHouse.IsDestroyed || !impactHouse.gameObject.activeInHierarchy))
            {
                impactHouse = null;
                return false;
            }

            var safePose = new Pose(goat.position, goat.rotation);
            motion.SavePose();
            float previous = houseImpactTime;
            houseImpactTime += deltaTime;
            Vector3 direction = Vector3.ProjectOnPlane(impactHouse.GoatImpactTarget - goat.position, Vector3.up);
            if (direction.sqrMagnitude > 0.01f)
                goat.rotation = Quaternion.RotateTowards(goat.rotation, Quaternion.LookRotation(direction),
                    320f * deltaTime);

            motion.Tick(deltaTime, 0f, GoatMotion.Pose.HouseImpact, houseImpactTime, mutant: true);
            if (!TryClearStrikePose())
            {
                goat.SetPositionAndRotation(safePose.position, safePose.rotation);
                motion.RestorePose();
            }
            if (previous < HouseHitTime && houseImpactTime >= HouseHitTime)
            {
                impactHouse.CollapseFromGoat(goat.position);
                impactShake = 0.48f;
            }
            if (houseImpactTime >= HouseRecoveryTime && !impactHouse.BlocksGoat)
                impactHouse = null;
            return true;
        }

        internal int AnimateMutantWalk(GoatMotion motion, float deltaTime, float travel)
        {
            motion.SavePose();
            int planted = motion.Tick(deltaTime, travel, GoatMotion.Pose.Relaxed, 0f, mutant: true);
            if (!FindHouseAtGoat(0f))
                return planted;
            motion.RestorePose();
            return 0;
        }

        private bool TryClearStrikePose()
        {
            Vector3 start = goat.position;
            Destructible blocker = FindHouseAtGoat(0.04f);
            if (!blocker)
                return true;

            Vector3 away = Vector3.ProjectOnPlane(start - blocker.GoatImpactTarget, Vector3.up).normalized;
            if (away == Vector3.zero)
                away = -goat.forward;

            for (int step = 1; step <= 20; step++)
            {
                for (int side = -1; side <= 1; side++)
                {
                    Vector3 retreat = Quaternion.AngleAxis(side * 50f, Vector3.up) * away;
                    goat.position = start + retreat * (step * 0.2f);
                    FollowGround();
                    if (!FindHouseAtGoat(0.04f))
                        return true;
                }
            }
            return false;
        }

        private Destructible FindHouseAtGoat(float clearance)
        {
            int count = GetGoatContactBounds(clearance);
            return Destructible.FindBlockingHouse(gameObject.scene, goatContact, count, goat.position);
        }

        internal void FollowGround()
        {
            Vector3 position = goat.position;
            if (!TryGetOriginalGroundHeight(position, out float height))
                return;

            // The mutant is huge: on a slope the hooves ahead of the root would sink into the hill, so stand on the
            // highest ground under any hoof (the root is at foot level).
            if (hooves != null)
                foreach (Transform hoof in hooves)
                    if (hoof && TryGetOriginalGroundHeight(hoof.position, out float underHoof))
                        height = Mathf.Max(height, underHoof);
            // Low props the terrain doesn't know about (log stacks, planks) are walked over, not sunk into.
            float stepTop = height + 3f;
            var hits = Physics.RaycastAll(new Vector3(position.x, stepTop + 1f, position.z), Vector3.down,
                1f + 3f + 0.5f, ~0, QueryTriggerInteraction.Ignore);
            foreach (RaycastHit hit in hits)
            {
                if (hit.transform.IsChildOf(goat) || hit.collider is TerrainCollider || hit.collider.GetComponentInParent<Destructible>())
                    continue;
                if (hit.point.y > height && hit.point.y <= stepTop)
                    height = hit.point.y;
            }
            // Flat pads/slabs without colliders: walk on top of any low renderer whose footprint covers the goat.
            foreach (Bounds pad in LowPads())
            {
                if (position.x < pad.min.x || position.x > pad.max.x || position.z < pad.min.z || position.z > pad.max.z)
                    continue;
                float top = pad.max.y;
                if (top > height && top <= stepTop)
                    height = top;
            }
            // Ease the height so stepping onto a ledge or crater lip doesn't snap the goat.
            float y = Mathf.Abs(height - position.y) > 3f ? height : Mathf.MoveTowards(position.y, height, 8f * Time.deltaTime);
            goat.position = new Vector3(position.x, Mathf.Max(y, height - 0.05f), position.z);
        }

        private List<Bounds> lowPads;

        private List<Bounds> LowPads()
        {
            if (lowPads != null)
                return lowPads;
            lowPads = new List<Bounds>();
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer || r is SkinnedMeshRenderer
                    || r is TrailRenderer || r is LineRenderer || r.transform.IsChildOf(goat) || r.GetComponentInParent<Destructible>()
                    || r.gameObject.scene != gameObject.scene)
                    continue;
                Bounds b = r.bounds;
                if (b.size.y <= 3f && b.size.x >= 2f && b.size.z >= 2f && b.size.y < Mathf.Min(b.size.x, b.size.z))
                    lowPads.Add(b);
            }
            return lowPads;
        }

        internal void StampSteps(int planted)
        {
            for (int i = 0; i < hooves.Length; i++)
            {
                if ((planted & (1 << i)) == 0)
                    continue;

                Vector3 center = hooves[i].position;
                if (!TryGetOriginalGroundHeight(center, out center.y))
                    continue;

                stompContact[0] = new Bounds(center + Vector3.up * 0.5f,
                    new Vector3(CraterWidth, 3f, CraterWidth));
                CrushScenery(stompContact, 1);
                if (!craterTerrain || HasNearbyFootprint(center))
                    continue;

                CarveFootprint(center, goat.forward);
                AddCraterObstacle(center);
                footprints.Add(center);
                impactShake = 0.28f;
            }
        }

        private void AddCraterObstacle(Vector3 center)
        {
            if (!craterObstacles)
            {
                craterObstacles = new GameObject("Goat crater navigation").transform;
                craterObstacles.SetParent(transform, false);
            }

            var obstacle = new GameObject("Crater").AddComponent<NavMeshObstacle>();
            obstacle.transform.SetParent(craterObstacles);
            obstacle.transform.SetPositionAndRotation(center, Quaternion.LookRotation(goat.forward, Vector3.up));
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.size = new Vector3(CraterWidth, CraterDepth + 1f, CraterLength);
            obstacle.center = Vector3.down * (CraterDepth * 0.25f);
            obstacle.carveOnlyStationary = true;
            obstacle.carvingTimeToStationary = 0f;
            obstacle.carving = true;
        }

        internal bool TryGetSafeGround(Vector3 point, out Vector3 grounded)
        {
            grounded = point;
            return TryGetOriginalGroundHeight(point, out grounded.y) && !IsCraterAt(grounded);
        }

        private bool HasNearbyFootprint(Vector3 center)
        {
            foreach (Vector3 footprint in footprints)
            {
                float x = footprint.x - center.x;
                float z = footprint.z - center.z;
                if (x * x + z * z < 2.25f)
                    return true;
            }
            return false;
        }

        private void CrushTouchedScenery() => CrushScenery(goatContact, GetGoatContactBounds(0f));

        // True when the goat, placed at `position`, would overlap one of the solid obstacles on the ground plane.
        private bool HitsSolidObstacle(Vector3 position, Quaternion rotation)
        {
            if (solidObstacles == null || solidObstacles.Length == 0)
                return false;

            var previousPose = new Pose(goat.position, goat.rotation);
            goat.SetPositionAndRotation(position, rotation);
            int count = GetGoatContactBounds(WalkingClearance);
            goat.SetPositionAndRotation(previousPose.position, previousPose.rotation);
            foreach (Collider obstacle in solidObstacles)
            {
                if (!obstacle || !obstacle.enabled)
                    continue;
                Bounds solid = obstacle.bounds;
                for (int i = 0; i < count; i++)
                {
                    Bounds part = goatContact[i];
                    if (part.max.x > solid.min.x && part.min.x < solid.max.x &&
                        part.max.z > solid.min.z && part.min.z < solid.max.z &&
                        part.max.y > solid.min.y && part.min.y < solid.max.y)
                        return true;
                }
            }
            return false;
        }

        private int GetGoatContactBounds(float clearance)
        {
            int count = 0;
            foreach (Renderer part in goatParts)
            {
                if (!part || !part.enabled || !part.gameObject.activeInHierarchy)
                    continue;
                Bounds contact = part.bounds;
                contact.Expand(new Vector3(clearance * 2f, 0f, clearance * 2f));
                goatContact[count++] = contact;
            }
            return count;
        }

        private void FindLaunchableProps()
        {
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                foreach (Transform prop in root.GetComponentsInChildren<Transform>())
                {
                    if (!prop.gameObject.isStatic || !(prop.name is "Bench" or "Fence" or "Lantern" or "Crate" ||
                        prop.name.StartsWith("Bank rock ", System.StringComparison.Ordinal)) ||
                        prop.GetComponentInParent<Destructible>())
                        continue;

                    Renderer[] renderers = prop.GetComponentsInChildren<Renderer>();
                    if (renderers.Length == 0)
                        continue;
                    Bounds bounds = renderers[0].bounds;
                    for (int i = 1; i < renderers.Length; i++)
                        bounds.Encapsulate(renderers[i].bounds);
                    crushableProps.Add((prop.gameObject, bounds));
                }
            }
        }

        private void CrushScenery(Bounds[] contactAreas, int count)
        {
            Destructible.Crush(gameObject.scene, contactAreas, count);
            if (!impactCollider)
                return;

            for (int i = crushableProps.Count - 1; i >= 0; i--)
            {
                var prop = crushableProps[i];
                if (!prop.Object || !prop.Object.activeInHierarchy)
                {
                    crushableProps.RemoveAt(i);
                    continue;
                }

                for (int area = 0; area < count; area++)
                {
                    if (!prop.Bounds.Intersects(contactAreas[area]))
                        continue;
                    impactCollider.LaunchProp(prop.Object, prop.Bounds);
                    crushableProps.RemoveAt(i);
                    break;
                }
            }
        }

        private void PrepareCraterTerrain()
        {
            terrainCollider = ground as TerrainCollider;
            if (!terrainCollider || !terrainCollider.TryGetComponent(out terrain))
                return;

            originalTerrain = terrain.terrainData;
            originalTerrainPosition = terrain.transform.position;
            craterTerrain = Instantiate(originalTerrain);
            craterTerrain.name = "Village Terrain with Goat Footprints";
            Vector3 size = originalTerrain.size;
            int resolution = originalTerrain.heightmapResolution;
            originalHeights = originalTerrain.GetHeights(0, 0, resolution, resolution);
            float[,] heights = (float[,])originalHeights.Clone();

            // Unity heightmaps cannot go below the terrain origin. Lower the origin and
            // offset the copied samples so the untouched surface stays in the same place.
            float raisedHeight = size.y + TerrainHeadroom;
            for (int z = 0; z < resolution; z++)
                for (int x = 0; x < resolution; x++)
                    heights[z, x] = (heights[z, x] * size.y + TerrainHeadroom) / raisedHeight;

            craterTerrain.size = new Vector3(size.x, raisedHeight, size.z);
            craterTerrain.SetHeights(0, 0, heights);
            craterTerrain.SetTreeInstances(craterTerrain.treeInstances, true);
            terrain.transform.position = originalTerrainPosition - Vector3.up * TerrainHeadroom;
            terrain.terrainData = craterTerrain;
            terrainCollider.terrainData = craterTerrain;
        }

        private bool TryGetOriginalGroundHeight(Vector3 position, out float height)
        {
            if (originalTerrain)
            {
                Vector3 local = position - originalTerrainPosition;
                Vector3 size = originalTerrain.size;
                if (local.x >= 0f && local.x <= size.x && local.z >= 0f && local.z <= size.z)
                {
                    height = originalTerrainPosition.y +
                        originalTerrain.GetInterpolatedHeight(local.x / size.x, local.z / size.z);
                    return true;
                }
            }
            if (ground.Raycast(new Ray(position + Vector3.up * 12f, Vector3.down), out RaycastHit hit, 35f))
            {
                height = hit.point.y;
                return true;
            }
            height = default;
            return false;
        }

        private void CarveFootprint(Vector3 center, Vector3 forward)
        {
            Vector3 local = center - originalTerrainPosition;
            Vector3 size = craterTerrain.size;
            int last = craterTerrain.heightmapResolution - 1;
            float stepX = size.x / last;
            float stepZ = size.z / last;
            const float reach = CraterLength * 0.55f;
            int minX = Mathf.Clamp(Mathf.FloorToInt((local.x - reach) / stepX), 0, last);
            int maxX = Mathf.Clamp(Mathf.CeilToInt((local.x + reach) / stepX), 0, last);
            int minZ = Mathf.Clamp(Mathf.FloorToInt((local.z - reach) / stepZ), 0, last);
            int maxZ = Mathf.Clamp(Mathf.CeilToInt((local.z + reach) / stepZ), 0, last);
            float[,] patch = craterTerrain.GetHeights(minX, minZ, maxX - minX + 1, maxZ - minZ + 1);
            Vector3 right = Vector3.Cross(Vector3.up, forward);

            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    Vector3 offset = new(x * stepX - local.x, 0f, z * stepZ - local.z);
                    float across = Mathf.Abs(Vector3.Dot(offset, right));
                    float along = Vector3.Dot(offset, forward);

                    // Two deep toes share a broad, shallow heel so the imprint can hold water.
                    float toe = Ellipse(across - CraterWidth * 0.24f, along - CraterLength * 0.12f,
                        CraterWidth * 0.26f, CraterLength * 0.35f);
                    float heel = Ellipse(across, along + CraterLength * 0.19f,
                        CraterWidth * 0.43f, CraterLength * 0.28f);
                    float depth = CraterDepth * Mathf.Max(toe, heel * 0.76f);
                    if (depth <= 0f)
                        continue;
                    float surface = (originalHeights[z, x] * originalTerrain.size.y + TerrainHeadroom) / size.y;
                    float existing = Mathf.Max(0f, (surface - patch[z - minZ, x - minX]) * size.y);
                    float softJoin = Mathf.Min(1.6f, depth, existing);
                    float overlap = Mathf.Max(0f, softJoin - Mathf.Abs(depth - existing));
                    float blend = softJoin > 0f ? overlap * overlap / (4f * softJoin) : 0f;
                    float merged = Mathf.Max(existing, depth) + blend;
                    patch[z - minZ, x - minX] = surface - Mathf.Min(CraterDepth, merged) / size.y;
                }
            }
            craterTerrain.SetHeights(minX, minZ, patch);
        }

        private static float Ellipse(float x, float z, float radiusX, float radiusZ)
        {
            Vector2 uv = new(x / radiusX, z / radiusZ);
            return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.28f, 1f, uv.magnitude));
        }

        private static bool Within(Vector3 a, Vector3 b, float distance) =>
            (a - b).sqrMagnitude <= distance * distance;

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || cinematicCamera ||
                (GameFlow.Instance && !GameFlow.Instance.IsRunning))
                return;
            // The task panel already lists the goat tasks: this bar is only a fallback for scenes without it.
            if (Butterfly.UI.TaskPanel.Instance != null) return;

            string message = stage switch
            {
                QuestStage.Available => "Find the mutant flower and hold Space near its bloom.",
                QuestStage.WaitForRelease => "Mutant pollen collected. Release Space.",
                QuestStage.Carrying => "Fly close to the goat and hold Space to use the mutant pollen.",
                QuestStage.Growing => "The goat is mutating!",
                QuestStage.Mutated => null,
                _ when ButterflyPollen.Active &&
                    Within(ButterflyPollen.Active.transform.position, flowerBloom.position, pickupRadius)
                    => "Mutant flower. Finish the goat and laundry quest to collect its pollen.",
                _ => null
            };

            if (message == null)
                return;

            promptStyle ??= new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                padding = new RectOffset(12, 12, 5, 5),
                fontStyle = FontStyle.Bold
            };
            promptStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 56f), 12, 18);
            float width = Mathf.Min(510f, Screen.width - 32f);
            float height = Mathf.Max(34f, promptStyle.CalcHeight(new GUIContent(message), width));
            var rect = new Rect((Screen.width - width) * 0.5f, Screen.height - height - 28f, width, height);
            GUI.Box(rect, GUIContent.none);
            GUI.Label(rect, message, promptStyle);
        }
    }
}
