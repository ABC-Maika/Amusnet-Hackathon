using System.Collections.Generic;
using Butterfly.Death;
using Butterfly.UI;
using UnityEngine;

namespace Amusnet.World
{
    /// <summary>
    /// Scenario for the "Village Orchard Chase" scene (a copy of Village).
    /// An apple picker works on a ladder in the orchard. A pursuing bird can clip the ladder
    /// as the butterfly passes below, tipping the ladder and spilling the apples. The villager then
    /// chases the bird around the orchard while other villagers scramble to gather the apples.
    /// Uses the authored orchard setup when assigned, with a runtime fallback.
    /// </summary>
    public sealed class OrchardChaseScenario : MonoBehaviour
    {
        public const string SceneName = "Village Orchard Chase";
        const string StartleTask = "orchard.startle";
        const string GatherTask = "orchard.gather";
        const float CraterDropDuration = 0.85f;

        enum Phase { Picking, LadderTips, Fallen, Chasing, Done }

        [Header("Prefabs (optional)")]
        [SerializeField] GameObject villagerPrefab;
        [SerializeField] GameObject[] helperPrefabs;
        [SerializeField] GameObject birdPrefab;

        [Header("Scene objects (placed by the builder; if empty they are generated at runtime)")]
        [SerializeField] Transform ladderObject;
        [SerializeField] Transform villagerObject;
        [SerializeField] Transform birdObject;
        [SerializeField] Transform[] helperObjects;
        [SerializeField] GameObject appleTemplate;
        [SerializeField] Transform hayCart;
        [SerializeField] Transform hayLanding;

        [Header("Tuning")]
        [SerializeField] float ladderClipRadius = 0.85f;
        [SerializeField] float underpassRadius = 1.9f;
        [SerializeField, Min(0f)] float pickerReactionRadius = 4f;
        [SerializeField, Min(0.1f)] float secondsToDistractPicker = 3f;
        [SerializeField] int appleCount = 12;
        [SerializeField] float villagerRunSpeed = 4.2f;
        [SerializeField] float helperSpeed = 3f;
        [SerializeField] float birdFlySpeed = 6.5f;
        [SerializeField] float orchardRadius = 22f;
        [SerializeField] float birdHeight = 4.5f;

        Phase phase;
        float phaseTime;
        Transform butterfly, orchardRoot, tree;
        Transform ladder, villager, bird, basket, pickedApple;
        Animator villagerAnim, birdAnim;
        TextMesh bubble;
        float bubbleUntil;
        Vector3 ladderBase, fallSpot;
        Quaternion ladderRest, pickerFacing;
        Vector3 fallStart, fallVelocity;
        Quaternion fallRotation;
        PickerPose pickerPose;
        float craterDropTime;
        Vector3 craterEntry;
        Quaternion craterDropRotation;
        bool pickerFallingIntoCrater, pickerDead;
        bool released;
        bool butterflyWasNearPicker;
        float shooTime, nextShooAt;
        float underpassUntil = -1f;
        PredatorBird predator;
        public bool CanClipLadder => phase == Phase.Picking && isActiveAndEnabled;
        Vector3 ladderDir;       // horizontal direction the ladder leans towards
        readonly List<Apple> apples = new();
        readonly List<Helper> helpers = new();
        string fallbackLine = "";
        Camera cam;
        int gathered;

        sealed class Apple { public Transform t; public Vector3 vel; public bool landed, taken; public int bounces; }
        sealed class Helper { public Transform t; public Animator anim; public Apple target; public Vector3 home; }

        void Start()
        {
            // Finished before (saved): the old man stays on his ladder.
            if (EndingProgress.IsDone(EndingProgress.Earthquake)) { enabled = false; return; }
            orchardRoot = GameObject.Find("7 Orchard")?.transform;
            Vector3 centre = orchardRoot ? OrchardCentre() : transform.position;
            tree = orchardRoot ? NearestChild(orchardRoot, centre) : null;
            // The picker stands on a ladder against this tree: the mutant goat (or TNT) must not flatten it.
            if (tree)
            {
                foreach (var d in tree.GetComponentsInChildren<Amusnet.Mess.Destructible>(true)) d.Indestructible = true;
                var parent = tree.GetComponentInParent<Amusnet.Mess.Destructible>();
                if (parent && parent.transform != orchardRoot) parent.Indestructible = true;
            }
            Vector3 treePos = tree ? tree.position : centre;

            cam = Camera.main;

            if (ladderObject && villagerObject && birdObject)
            {
                ladder = ladderObject; villager = villagerObject; bird = birdObject;
                ladderBase = ladder.position;
                ladderDir = Vector3.ProjectOnPlane(ladder.up, Vector3.up).normalized;
                villagerAnim = villager.GetComponentInChildren<Animator>();
                birdAnim = bird.GetComponentInChildren<Animator>();
                AnimPlay(villagerAnim, false);
                bubble = MakeBubble(villager);
                if (helperObjects != null)
                    foreach (var ht in helperObjects)
                    {
                        if (!ht) continue;
                        var h = new Helper { t = ht, anim = ht.GetComponentInChildren<Animator>(), home = ht.position };
                        helpers.Add(h);
                        AnimPlay(h.anim, false);
                    }
            }
            else
            {
                ladderDir = new Vector3(1f, 0f, 0.35f).normalized;
                ladderBase = Snap(treePos - ladderDir * 2.2f);
                BuildLadder();
                BuildVillager();
                BuildHelpers(centre);
            }

            basket = ladder.Find("Apple Basket");
            villager.localScale = Vector3.Scale(villager.localScale, new Vector3(1.12f, 1f, 1.10f));
            if (!villager.TryGetComponent<CapsuleCollider>(out _))
            {
                var body = villager.gameObject.AddComponent<CapsuleCollider>();
                body.center = Vector3.up * 0.96f;
                body.height = 1.9f;
                body.radius = 0.37f;
            }
            ladderRest = ladder.rotation;
            pickerFacing = Quaternion.LookRotation(ladderDir);
            if (villagerAnim)
            {
                pickerPose = new PickerPose(villager, villagerAnim);
                if (appleTemplate && pickerPose.PickingHand)
                {
                    pickedApple = Instantiate(appleTemplate, pickerPose.PickingHand).transform;
                    pickedApple.name = "Apple in hand";
                    pickedApple.localPosition = Vector3.zero;
                }
            }
            if (birdObject) birdObject.gameObject.SetActive(false);
            predator = PredatorBird.Instance;
            if (predator)
            {
                predator.SetOrchard(this);
                bird = predator.transform;
                birdAnim = predator.animator ? predator.animator : predator.GetComponentInChildren<Animator>();
            }
            Post(StartleTask, "Buzz near the apple picker or blow up the TNT cart", 0, 100);
        }

        // ---------- scene construction ----------

        Vector3 OrchardCentre()
        {
            var sum = Vector3.zero; int n = 0;
            foreach (Transform c in orchardRoot) { sum += c.position; n++; }
            return n > 0 ? sum / n : orchardRoot.position;
        }

        static Transform NearestChild(Transform root, Vector3 point)
        {
            Transform best = null; float bestD = float.MaxValue;
            foreach (Transform c in root)
            {
                if (!c.name.StartsWith("Tree")) continue;
                float d = (c.position - point).sqrMagnitude;
                if (d < bestD) { bestD = d; best = c; }
            }
            return best;
        }

        void BuildLadder()
        {
            ladder = new GameObject("Orchard Ladder").transform;
            ladder.position = ladderBase;
            // Pivot at the foot. Leans against the tree: tilted 14 degrees from vertical towards the tree.
            ladder.rotation = LeanRotation(14f);

            var wood = new Color(0.55f, 0.36f, 0.18f);
            for (int side = -1; side <= 1; side += 2)
                Part(ladder, PrimitiveType.Cube, new Vector3(side * 0.32f, 2.4f, 0f), new Vector3(0.09f, 4.8f, 0.09f), wood);
            for (int i = 0; i < 9; i++)
                Part(ladder, PrimitiveType.Cube, new Vector3(0f, 0.5f + i * 0.5f, 0f), new Vector3(0.64f, 0.07f, 0.07f), wood);

            basket = Part(ladder, PrimitiveType.Cylinder, new Vector3(0.75f, 4.3f, 0f), new Vector3(0.7f, 0.2f, 0.7f),
                new Color(0.72f, 0.5f, 0.22f)).transform;
        }

        Quaternion LeanRotation(float degrees)
        {
            // Rotate about the horizontal axis perpendicular to ladderDir so the top moves along ladderDir.
            Vector3 axis = Vector3.Cross(Vector3.up, ladderDir).normalized;
            return Quaternion.AngleAxis(degrees, axis); // positive = top leans towards ladderDir (the tree)
        }

        void BuildVillager()
        {
            villager = Spawn(villagerPrefab, "Apple Picker", new Color(0.8f, 0.25f, 0.2f)).transform;
            villager.SetParent(ladder, false);
            villager.localPosition = new Vector3(0f, 3.6f, 0.25f);
            villager.localRotation = Quaternion.identity;
            villagerAnim = villager.GetComponentInChildren<Animator>();
            AnimPlay(villagerAnim, false);
            bubble = MakeBubble(villager);
        }

        void BuildHelpers(Vector3 centre)
        {
            for (int i = 0; i < 3; i++)
            {
                GameObject prefab = helperPrefabs != null && helperPrefabs.Length > 0 ? helperPrefabs[i % helperPrefabs.Length] : null;
                var go = Spawn(prefab, "Orchard Helper " + (i + 1), Color.HSVToRGB(0.1f + i * 0.2f, 0.5f, 0.9f));
                Vector3 home = Snap(ladderBase + new Vector3(-9f + i * 3f, 0f, -8f - i * 2f));
                go.transform.position = home;
                helpers.Add(new Helper { t = go.transform, anim = go.GetComponentInChildren<Animator>(), home = home });
                AnimPlay(helpers[i].anim, false);
            }
        }

        // ---------- loop ----------

        void Update()
        {
            if (GameFlow.Instance != null && !GameFlow.Instance.IsRunning) return;
            if (!butterfly) butterfly = ButterflyLocator.Find();
            float dt = Time.deltaTime;
            phaseTime += dt;
            UpdateBubble();
            TickApples(dt);
            UpdateRings();
            UpdateHorse(dt);

            switch (phase)
            {
                case Phase.Picking: UpdatePicking(); break;
                case Phase.LadderTips: UpdateLadderTips(dt); break;
                case Phase.Fallen: UpdateFallen(dt); break;
                case Phase.Chasing: UpdateChasing(dt); break;
            }
        }

        void SetPhase(Phase next) { phase = next; phaseTime = 0f; }

        void UpdatePicking()
        {
            float cycle = Mathf.Repeat(phaseTime / 2.6f, 1f);
            float reach = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.08f, 0.43f, cycle)) *
                (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.5f, 0.82f, cycle)));
            Vector3 toButterfly = butterfly
                ? butterfly.position - (ladder.TransformPoint(new Vector3(0f, 3.50f, -0.22f)) + Vector3.up * 1.4f)
                : Vector3.zero;
            bool nearby = butterfly && toButterfly.sqrMagnitude <= pickerReactionRadius * pickerReactionRadius;
            float dizzy = UpdateDistraction(Time.deltaTime, nearby);
            if (nearby && (!butterflyWasNearPicker || phaseTime >= nextShooAt))
            {
                shooTime = phaseTime;
                nextShooAt = phaseTime + 2.4f;
                Say("Shoo! Leave my apples alone!", new Color(1f, 0.55f, 0.32f), 1.7f);
                Amusnet.Mess.HudNotice.Show(lured ? "The apple picker is annoyed. Lead the horse under the ladder!"
                    : "The apple picker is annoyed. Stay close to make him lose balance!");
            }
            butterflyWasNearPicker = nearby;

            float shooProgress = nextShooAt > 0f ? Mathf.Clamp01((phaseTime - shooTime) / 0.85f) : 1f;
            float shoo = Mathf.Sin(shooProgress * Mathf.PI);
            StandPicker(reach * (1f - dizzy) * (1f - shoo), dizzy * 0.8f);
            if (shoo > 0f && butterfly)
                pickerPose?.Shoo(toButterfly, shoo, shooProgress);
            if (pickedApple) pickedApple.gameObject.SetActive(shoo < 0.2f && cycle >= 0.46f && cycle < 0.84f);
            if (dizzy >= 1f)
            {
                Say("Shoo! I'm... falling!", Color.yellow, 2f);
                BeginFall();
            }
        }

        void StandPicker(float reach, float panic)
        {
            villager.rotation = ladder.rotation * Quaternion.Inverse(ladderRest) * pickerFacing;
            villager.position = ladder.TransformPoint(new Vector3(0f, 3.50f, -0.22f));
            pickerPose?.Apply(0f, reach, panic, 0f);
        }

        public bool TryClipLadder(Transform player, Vector3 previous, Vector3 next)
        {
            if (!CanClipLadder || !player) return false;
            Vector3 offset = player.position - ladderBase;
            Vector3 flat = Vector3.ProjectOnPlane(offset, Vector3.up);
            Vector3 swoop = next - previous;
            if (swoop.sqrMagnitude < 0.00001f) return false;
            Vector3 flight = swoop.normalized;
            if (flat.sqrMagnitude <= underpassRadius * underpassRadius && offset.y > 0.15f && offset.y < 2.45f &&
                Vector3.Distance(previous, player.position) < 9f &&
                Vector3.Dot(flight, (player.position - previous).normalized) > 0.7f)
                underpassUntil = Time.time + 0.55f;

            // A grazing side-on swoop counts. A vertical dive or a fly-by parallel to the rails does not.
            if (Time.time > underpassUntil || Mathf.Abs(flight.y) > 0.88f ||
                Mathf.Abs(Vector3.Dot(flight, FallAxis)) < 0.32f) return false;

            // Sweep this frame's flight against the lower and middle ladder rails.
            for (int rung = 1; rung <= 7; rung++)
            {
                Vector3 rail = ladder.TransformPoint(new Vector3(0f, 0.5f * rung, 0f));
                float t = Mathf.Clamp01(Vector3.Dot(rail - previous, swoop) / swoop.sqrMagnitude);
                if ((previous + swoop * t - rail).sqrMagnitude > ladderClipRadius * ladderClipRadius) continue;
                BeginLadderHit(previous + swoop * t);
                return true;
            }
            return false;
        }

        void BeginLadderHit(Vector3 contact)
        {
            predator.FlyOrchardRoute(contact);
            BirdTrigger("Attack");
            BeginFall();
        }

        // Shared by every way the old man can lose his footing: bird clip, horse through the ladder, or distraction.
        void BeginFall()
        {
            if (!enabled || phase != Phase.Picking) return;
            EndingProgress.MarkDone(EndingProgress.Earthquake);
            if (pickedApple) pickedApple.gameObject.SetActive(false);
            Say("Whoa!", Color.yellow, 2f);
            TaskPanel.Complete(StartleTask);
            if (ringsRoot) Destroy(ringsRoot.gameObject, 0.5f);
            SpillApples();
            Post(GatherTask, "Help gather the spilled apples", 0, apples.Count);
            SetPhase(Phase.LadderTips);
        }

        // ---------- path 1: the TNT cart blows up and its horse chases the butterfly ----------

        bool lured;
        Transform horse, ringsRoot;
        Animator horseAnim;
        float horseExit;
        LineRenderer[] rings;
        Vector3[] ringCentres;
        Vector3 ringForward;
        int nextRing;
        float distraction;

        void OnEnable() { Amusnet.Mess.TntCart.Exploded += OnCartExploded; }
        void OnDisable() { Amusnet.Mess.TntCart.Exploded -= OnCartExploded; }

        void OnCartExploded(Amusnet.Mess.TntCart cart)
        {
            if (phase != Phase.Picking || lured || !cart.Horse || !ladder) return;
            lured = true;
            var go = Instantiate(cart.Horse.gameObject);
            go.name = "Orchard Horse";
            go.SetActive(true);
            horse = go.transform;
            horse.SetParent(null, true);
            Vector3 cartPos = cart.transform.position;
            Vector3 toLadder = Vector3.ProjectOnPlane(ladderBase - cartPos, Vector3.up);
            horse.position = Snap(cartPos + toLadder.normalized * 3f);
            horse.rotation = Quaternion.LookRotation(toLadder.sqrMagnitude > 0.01f ? toLadder : Vector3.forward);
            horseAnim = horse.GetComponentInChildren<Animator>();

            BuildRings();
            Post(StartleTask, "Lead the horse under the ladder - fly through the rings", 0, rings.Length);
            Amusnet.Mess.HudNotice.Show("The horse is after you! Lead it under the ladder");
        }

        void BuildRings()
        {
            Vector3 end = ladder.TransformPoint(new Vector3(0f, 1.5f, 0f));
            Vector3 start = butterfly ? butterfly.position : horse.position;
            Vector3 dir = Vector3.ProjectOnPlane(end - start, Vector3.up);
            if (dir.magnitude < 6f) dir = FallAxis;
            ringForward = dir.normalized;
            int n = Mathf.Clamp(Mathf.FloorToInt(dir.magnitude / 4.5f), 3, 7);
            ringCentres = new Vector3[n];
            rings = new LineRenderer[n];
            ringsRoot = new GameObject("Orchard Rings").transform;
            var mat = new Material(Shader.Find("Sprites/Default"));
            for (int i = 0; i < n; i++)
            {
                Vector3 c = end - ringForward * (4.5f * (n - 1 - i));
                c.y = Mathf.Max(Snap(c).y + 1.6f, i == n - 1 ? end.y : 0f);
                ringCentres[i] = c;
                var lr = new GameObject("Ring " + i).AddComponent<LineRenderer>();
                lr.transform.SetParent(ringsRoot, false);
                lr.useWorldSpace = true; lr.loop = true; lr.positionCount = 40;
                lr.material = mat;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                Vector3 side = Vector3.Cross(Vector3.up, ringForward);
                for (int k = 0; k < 40; k++)
                {
                    float a = k / 40f * Mathf.PI * 2f;
                    lr.SetPosition(k, c + (side * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a)) * 2.3f);
                }
                rings[i] = lr;
            }
            nextRing = 0;
        }

        void UpdateRings()
        {
            if (rings == null) return;
            if (butterfly && nextRing < rings.Length &&
                (butterfly.position - ringCentres[nextRing]).sqrMagnitude < 2.3f * 2.3f * 0.8f)
            {
                nextRing++;
                TaskPanel.Progress(StartleTask, nextRing);
            }
            for (int i = 0; i < rings.Length; i++)
            {
                if (!rings[i]) continue;
                bool done = i < nextRing, current = i == nextRing;
                Color c = done ? new Color(0.3f, 1f, 0.4f, 0.3f)
                    : current ? Color.Lerp(new Color(1f, 0.9f, 0.2f), Color.white, Mathf.PingPong(Time.time * 2f, 1f))
                    : new Color(0.6f, 0.85f, 1f, 0.8f);
                rings[i].startColor = rings[i].endColor = c;
                rings[i].widthMultiplier = current ? 0.5f : 0.28f;
            }
        }

        void UpdateHorse(float dt)
        {
            if (!horse) return;
            Vector3 target;
            bool moving = true;
            if (phase == Phase.Picking)
            {
                if (!butterfly) return;
                target = butterfly.position;
                Vector3 toB = Vector3.ProjectOnPlane(target - horse.position, Vector3.up);
                if (toB.magnitude < 1.8f) moving = false;
                if (Vector3.ProjectOnPlane(horse.position - ladderBase, Vector3.up).magnitude < 1.6f)
                {
                    horseExit = 3.5f;
                    BeginFall();
                }
            }
            else
            {
                horseExit -= dt;
                if (horseExit <= 0f) { Destroy(horse.gameObject); horse = null; return; }
                target = horse.position + horse.forward * 10f;
            }
            if (moving)
            {
                Vector3 dir = Vector3.ProjectOnPlane(target - horse.position, Vector3.up);
                if (dir.sqrMagnitude > 0.01f)
                    horse.rotation = Quaternion.Slerp(horse.rotation, Quaternion.LookRotation(dir), 6f * dt);
                horse.position = Snap(horse.position + horse.forward * (7f * dt));
            }
            if (horseAnim)
            {
                horseAnim.SetFloat("Vert", Mathf.MoveTowards(horseAnim.GetFloat("Vert"), moving ? 1f : 0f, dt * 4f));
                horseAnim.SetFloat("State", moving ? 1f : 0f);
            }
        }

        // ---------- path 2: buzz around the old man until he loses his balance ----------

        float UpdateDistraction(float dt, bool nearby)
        {
            if (lured) return 0f;
            float rate = nearby ? 1f / Mathf.Max(0.1f, secondsToDistractPicker) : -0.25f;
            distraction = Mathf.Clamp01(distraction + rate * dt);
            TaskPanel.Progress(StartleTask, Mathf.FloorToInt(distraction * 100f));
            return distraction;
        }

        Vector3 FallAxis => Vector3.Cross(Vector3.up, ladderDir);

        void UpdateLadderTips(float dt)
        {
            float t = Mathf.Clamp01(phaseTime / 1.25f);
            float angle = Mathf.Lerp(0f, -101f, t * t) + Mathf.Sin(t * 27f) * (1f - t) * 5f;
            ladder.rotation = Quaternion.AngleAxis(angle, FallAxis) * ladderRest;
            birdCircle(dt);
            if (!released)
            {
                StandPicker(0f, 1f);
                if (t >= 0.59f)
                {
                    released = true;
                    villager.SetParent(ladder.parent, true);
                    fallStart = villager.position;
                    fallRotation = villager.rotation;
                    fallVelocity = -ladderDir * 2.8f + Vector3.up * 0.9f;
                    fallSpot = hayLanding ? hayLanding.position : Snap(fallStart - ladderDir * 2.3f);
                }
                return;
            }
            float air = Mathf.Max(0f, phaseTime - 1.25f * 0.59f);
            float tumble = Mathf.Clamp01(air / 0.76f);
            var down = pickerFacing * Quaternion.Euler(-90f, 0f, 0f);
            villager.rotation = Quaternion.Slerp(fallRotation, down, tumble);
            var landing = fallSpot + Vector3.up * 0.28f;
            var airborne = fallStart + fallVelocity * air + Physics.gravity * (air * air * 0.5f);
            airborne.y = Mathf.Max(landing.y, airborne.y);
            villager.position = Vector3.Lerp(airborne, landing, tumble * tumble);
            pickerPose?.Apply(0f, 0f, 1f - tumble, 0.7f);
            if (tumble >= 1f)
            {
                Say("Oof!", Color.white, 2f);
                OrchardCatastrophe.Run(fallSpot);
                SetPhase(Phase.Fallen);
            }
        }

        void UpdateFallen(float dt)
        {
            birdCircle(dt);
            float rise = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1.15f, phaseTime));
            float climbDown = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.15f, 1.85f, phaseTime));
            villager.rotation = pickerFacing * Quaternion.Euler(Mathf.Lerp(-90f, 0f, rise), 0f, 0f);
            Vector3 ground = Snap(hayCart ? hayCart.position - ladderDir * 1.85f : fallSpot);
            villager.position = Vector3.Lerp(fallSpot, ground, climbDown) + Vector3.up * (0.28f * (1f - rise));
            pickerPose?.Apply(0f, 0f, 0f, Mathf.Sin(rise * Mathf.PI) * 0.9f + 0.7f * (1f - rise)
                + Mathf.Sin(climbDown * Mathf.PI) * 0.55f);
            if (climbDown < 1f) return;
            pickerPose?.Resume();
            Say("Come back here!", new Color(1f, 0.5f, 0.4f), 3f);
            AnimPlay(villagerAnim, true);
            SetPhase(Phase.Chasing);
        }

        sealed class PickerPose
        {
            readonly Transform actor;
            readonly Animator animator;
            readonly Transform[] bones;
            readonly Quaternion[] rest;
            public Transform PickingHand { get; }

            public PickerPose(Transform actor, Animator animator)
            {
                this.actor = actor;
                this.animator = animator;
                var rig = animator.GetComponentsInChildren<Transform>();
                PickingHand = System.Array.Find(rig, bone => bone.name == "Hand.L");
                string[] names = { "Hips", "Spine", "Head", "Thigh.L", "Thigh.R", "Shin.L", "Shin.R",
                    "Foot.L", "Foot.R", "UpperArm.L", "UpperArm.R", "Forearm.L", "Forearm.R" };
                bones = System.Array.ConvertAll(names, name => System.Array.Find(rig, bone => bone.name == name));
                rest = System.Array.ConvertAll(bones, bone => bone ? bone.localRotation : Quaternion.identity);
                animator.enabled = false;
            }

            public void Apply(float sit, float reach, float panic, float tuck)
            {
                Restore();
                Bend(1, 9f * sit - 14f * reach + 16f * tuck);
                Bend(2, -8f * sit - 11f * reach);
                Bend(3, -81f * sit - 40f * tuck);
                Bend(4, -84f * sit - 35f * tuck);
                Bend(5, 86f * sit + 48f * tuck);
                Bend(6, 88f * sit + 42f * tuck);
                Bend(7, -5f * sit);
                Bend(8, -4f * sit);
                Bend(9, -26f * sit - 89f * reach - 86f * panic - 42f * tuck);
                Bend(10, -34f * sit - 118f * panic - 38f * tuck);
                Bend(11, -24f * sit + 15f * reach);
                Bend(12, -20f * sit + 12f * panic);
            }

            public void Shoo(Vector3 towardButterfly, float strength, float progress)
            {
                Vector3 local = actor.InverseTransformDirection(towardButterfly);
                float turn = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -75f, 75f);
                if (bones[1]) bones[1].rotation = Quaternion.AngleAxis(turn * strength * 0.45f, actor.up) * bones[1].rotation;
                if (bones[2]) bones[2].rotation = Quaternion.AngleAxis(turn * strength * 0.55f, actor.up) * bones[2].rotation;
                int side = local.x > 0f ? 0 : 1;
                Bend(9 + side, -(62f + 22f * Mathf.Sin(progress * 3f * Mathf.PI)) * strength);
                Bend(11 + side, -38f * strength);
            }

            public void Resume()
            {
                Restore();
                animator.enabled = true;
            }

            void Restore()
            {
                for (int i = 0; i < bones.Length; i++)
                    if (bones[i]) bones[i].localRotation = rest[i];
            }

            void Bend(int index, float degrees)
            {
                if (bones[index]) bones[index].rotation = Quaternion.AngleAxis(degrees, actor.right) * bones[index].rotation;
            }
        }

        void UpdateChasing(float dt)
        {
            birdCircle(dt);
            UpdatePickerChase(dt);

            foreach (var h in helpers)
            {
                if (h.target == null || h.target.taken) h.target = NextApple();
                if (h.target == null) { WalkHome(h, dt); continue; }
                Vector3 to = h.target.t.position;
                to.y = h.t.position.y;
                if (Vector3.Distance(h.t.position, to) < 0.7f)
                {
                    Collect(h.target);
                    h.target = null;
                }
                else
                {
                    MoveTowards(h.t, Snap(to), helperSpeed * dt);
                    AnimPlay(h.anim, true);
                }
            }

            if (butterfly)
                foreach (var apple in apples)
                    if (apple.landed && !apple.taken && Vector3.Distance(butterfly.position, apple.t.position) < 0.8f)
                        Collect(apple);

            if (gathered >= apples.Count && !pickerFallingIntoCrater) Finish();
        }

        void UpdatePickerChase(float dt)
        {
            if (pickerDead) return;
            if (pickerFallingIntoCrater)
            {
                craterDropTime += dt;
                float t = Mathf.Clamp01(craterDropTime / CraterDropDuration);
                villager.position = craterEntry + Vector3.up * (Mathf.Sin(t * Mathf.PI) * .48f - 3.2f * t * t);
                villager.rotation = craterDropRotation * Quaternion.Euler(55f * t, 0f, 105f * t);
                pickerPose?.Apply(0f, 0f, Mathf.Sin(t * Mathf.PI), .6f * t);
                if (t < 1f) return;
                pickerDead = true;
                pickerFallingIntoCrater = false;
                villager.gameObject.SetActive(false);
                return;
            }

            Vector3 start = villager.position;
            Vector3 target = bird ? new Vector3(bird.position.x, start.y, bird.position.z) : start;
            Vector3 next = Vector3.MoveTowards(start, target, villagerRunSpeed * dt);
            if (OrchardCatastrophe.TryFindCraterDrop(start, next, out craterEntry))
            {
                pickerFallingIntoCrater = true;
                craterDropRotation = villager.rotation;
                villager.position = craterEntry;
                if (villagerAnim) villagerAnim.enabled = false;
                foreach (var body in villager.GetComponentsInChildren<Collider>())
                    body.enabled = false;
                Say("Whoa!", Color.white, CraterDropDuration);
                return;
            }
            FaceTowards(villager, target);
            villager.position = Snap(next);
        }

        void Collect(Apple apple)
        {
            apple.taken = true;
            apple.t.gameObject.SetActive(false);
            gathered++;
            TaskPanel.Progress(GatherTask, gathered);
        }

        void Finish()
        {
            TaskPanel.Complete(GatherTask);
            Say("...at least we got the apples back.", Color.white, 5f);
            AnimPlay(villagerAnim, false);
            foreach (var h in helpers) AnimPlay(h.anim, false);
            Post("orchard.done", "Orchard chaos complete!", 1, 1);
            TaskPanel.Complete("orchard.done");
            if (predator) predator.ResumeAfterOrchard();
            SetPhase(Phase.Done);
        }

        // ---------- bird ----------

        float birdAngle;
        void birdCircle(float dt)
        {
            if (!predator || !bird) return;
            Vector3 centre = ladderBase;
            birdAngle += (birdFlySpeed / orchardRadius) * dt;
            Vector3 target = centre + new Vector3(Mathf.Cos(birdAngle), 0f, Mathf.Sin(birdAngle)) * orchardRadius * 0.6f;
            target.y = Snap(target).y + birdHeight + Mathf.Sin(birdAngle * 3f) * 1f;
            predator.FlyOrchardRoute(Vector3.MoveTowards(bird.position, target, birdFlySpeed * dt));
        }

        void BirdTrigger(string trigger)
        {
            if (birdAnim && birdAnim.runtimeAnimatorController != null)
                foreach (var p in birdAnim.parameters)
                    if (p.name == trigger) birdAnim.SetTrigger(trigger);
        }

        // ---------- apples ----------

        void SpillApples()
        {
            Vector3 origin = basket ? basket.position + Vector3.up * 0.22f : ladder.TransformPoint(new Vector3(0f, 4.3f, 0f));
            for (int i = 0; i < appleCount; i++)
            {
                GameObject a;
                if (appleTemplate)
                {
                    a = Instantiate(appleTemplate);
                    a.SetActive(true);
                }
                else
                {
                    a = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    Destroy(a.GetComponent<Collider>());
                    a.transform.localScale = Vector3.one * 0.25f;
                    Tint(a, new Color(0.85f, 0.1f, 0.08f));
                }
                a.name = "Spilled Apple";
                a.transform.position = origin + Random.insideUnitSphere * 0.3f;
                float ang = Random.value * Mathf.PI * 2f;
                var vel = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * Random.Range(1.5f, 3.8f) + Vector3.up * Random.Range(0.4f, 1.7f);
                apples.Add(new Apple { t = a.transform, vel = vel });
            }
        }

        void TickApples(float dt)
        {
            foreach (var a in apples)
            {
                if (a.landed || a.taken) continue;
                a.vel += Physics.gravity * dt;
                var p = a.t.position + a.vel * dt;
                float ground = Snap(p).y + 0.12f;
                if (p.y <= ground)
                {
                    p.y = ground;
                    if (a.bounces >= 2) { a.landed = true; a.vel = Vector3.zero; }
                    else { a.vel = new Vector3(a.vel.x * 0.6f, -a.vel.y * 0.45f, a.vel.z * 0.6f); a.bounces++; }
                }
                a.t.position = p;
            }
        }

        Apple NextApple()
        {
            foreach (var a in apples)
            {
                if (a.taken || !a.landed) continue;
                bool claimed = false;
                foreach (var h in helpers) if (h.target == a) claimed = true;
                if (!claimed) return a;
            }
            return null;
        }

        void WalkHome(Helper h, float dt)
        {
            if (Vector3.Distance(h.t.position, h.home) < 0.6f) { AnimPlay(h.anim, false); return; }
            MoveTowards(h.t, h.home, helperSpeed * dt);
            AnimPlay(h.anim, true);
        }

        // ---------- helpers ----------

        GameObject Spawn(GameObject prefab, string label, Color fallback)
        {
            GameObject go;
            if (prefab) go = Instantiate(prefab);
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                Destroy(go.GetComponent<Collider>());
                Tint(go, fallback);
            }
            go.name = label;
            return go;
        }

        static GameObject Part(Transform parent, PrimitiveType type, Vector3 localPos, Vector3 scale, Color color)
        {
            var g = GameObject.CreatePrimitive(type);
            Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localScale = scale;
            Tint(g, color);
            return g;
        }

        static void Tint(GameObject g, Color c)
        {
            var r = g.GetComponent<Renderer>();
            if (!r) return;
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", c);
            block.SetColor("_Color", c);
            r.SetPropertyBlock(block);
        }

        static void AnimPlay(Animator a, bool moving)
        {
            if (a) a.speed = moving ? 1f : 0f;
        }

        static void MoveTowards(Transform t, Vector3 target, float step)
        {
            Vector3 flat = new Vector3(target.x, t.position.y, target.z);
            FaceTowards(t, flat);
            Vector3 next = Vector3.MoveTowards(t.position, flat, step);
            t.position = Snap(next);
        }

        static void FaceTowards(Transform t, Vector3 target)
        {
            Vector3 dir = target - t.position;
            if (dir.sqrMagnitude < 0.0001f) return;
            t.rotation = Quaternion.Slerp(t.rotation, Quaternion.LookRotation(dir), 1f - Mathf.Exp(-12f * Time.deltaTime)); // same turn rate at any frame rate
        }

        TextMesh MakeBubble(Transform parent)
        {
            var go = new GameObject("Speech");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 2.6f, 0f);
            var tm = go.AddComponent<TextMesh>();
            tm.anchor = TextAnchor.LowerCenter;
            tm.alignment = TextAlignment.Center;
            tm.characterSize = 0.12f;
            tm.fontSize = 48;
            tm.text = "";
            return tm;
        }

        void Say(string text, Color color, float seconds)
        {
            if (!bubble) return;
            bubble.text = text; bubble.color = color;
            bubbleUntil = Time.time + seconds;
        }

        void UpdateBubble()
        {
            if (!bubble) return;
            if (Time.time > bubbleUntil) bubble.text = "";
            if (cam) bubble.transform.rotation = cam.transform.rotation;
        }

        void Post(string id, string text, int progress, int target)
        {
            TaskPanel.Set(id, text, progress, target);
            fallbackLine = TaskPanel.Instance == null ? text : "";
        }

        void OnGUI()
        {
            if (TaskPanel.Instance != null || string.IsNullOrEmpty(fallbackLine)) return;
            GUI.Box(new Rect(16f, 16f, 420f, 30f), "Task: " + fallbackLine);
        }

        static Vector3 Snap(Vector3 p)
        {
            var t = Terrain.activeTerrain;
            if (t) p.y = t.SampleHeight(p) + t.transform.position.y;
            else if (Physics.Raycast(p + Vector3.up * 100f, Vector3.down, out var hit, 300f)) p.y = hit.point.y;
            return p;
        }
    }
}
