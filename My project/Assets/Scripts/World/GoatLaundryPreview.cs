using Butterfly.UI;
using Amusnet.Audio;
using UnityEngine;

namespace Amusnet.World
{
    public sealed class GoatLaundryPreview : MonoBehaviour
    {
        [System.Serializable]
        private sealed class Garment
        {
            public BoxCollider pollenTarget;
            public GameObject pollenMark;
            public Transform cloth;
            [System.NonSerialized] public int pollen;
            [System.NonSerialized] public bool pulled;
        }

        private enum Phase { Waiting, Approaching, ApproachingVillager, Tugging, Dropping, Returning, BackingUp, Dragging, RunningThroughGate, Finished, PatrolBump, MutantPatrol, EatingLaundry }

        [SerializeField] private ParticleSystem pollen;
        [SerializeField] private WindSystem wind;
        [SerializeField] private Garment shirt;
        [SerializeField] private Garment sheet;
        [SerializeField] private Transform line;
        [SerializeField] private Transform goat;
        [SerializeField] private Transform head;
        [SerializeField] private Transform[] legs;
        [SerializeField] private LaundryGatePreview gate;
        [SerializeField] private RollingTimberPreview timber;
        [SerializeField] private Transform goatRear;
        [SerializeField, Min(1)] private int pollenNeeded = 4;
        [SerializeField] private bool showPreviewHints = true;

        internal bool ShowPreviewHints => showPreviewHints;

        private ParticleSystem.Particle[] particles;
        private Phase phase;
        private Garment target;
        private Vector3 home;
        private Terrain walkingTerrain;
        // The village's rendered road sits up to .07 m above the terrain.
        private const float RoadClearance = .085f;
        private Vector3 approach;
        private Vector3 dropStart;
        private Quaternion homeRotation;
        private Quaternion dropRotation;
        private float elapsed;
        private const string LaundryTask = "goat.eat-laundry";
        private const string LaundryTaskText = "Make the goat eat the laundry";
        private const float EatingDuration = .9f;
        private TaskPanel taskPanel;
        private bool finishEscapeAfterEating;
        private GoatMotion motion;
        private Renderer[] headRenderers;
        private float travel;
        private Vector3 sheetStartPosition;
        private Quaternion sheetStartRotation;
        private Vector3 sheetStartScale;
        private Vector3 sheetEndPosition;
        private Quaternion sheetEndRotation;
        private Vector3 sheetEndScale;
        private float sheetBlend = 1f;
        [SerializeField] private Transform[] patrolPoints;
        [SerializeField] private LayerMask villagerLayers;
        [SerializeField] private float detectionRadius = 4f;
        [SerializeField] private float bumpRadius = 0.8f;
        [SerializeField] private UnityEngine.Events.UnityEvent<Transform> onPatrolBump = new();

        private MutantGoatQuest mutation;

        private int patrolIndex;
        private Transform bumpTarget;
        private float nextBumpTime;

        public bool LaundryChainCompleted { get; private set; }
        public bool IsMutated => phase == Phase.MutantPatrol;

        internal Vector3? GoatPointerPosition
        {
            get
            {
                if (!head || !head.gameObject.activeInHierarchy)
                    return null;

                Vector3 point = head.position;
                float top = point.y;
                foreach (Renderer renderer in headRenderers)
                    if (renderer && renderer.enabled && renderer.gameObject.activeInHierarchy)
                        top = Mathf.Max(top, renderer.bounds.max.y);
                point.y = top + Mathf.Max(.24f, head.lossyScale.y * .14f);
                return point;
            }
        }

        internal bool BeginMutantPatrol(MutantGoatQuest quest, bool preview)
        {
            // Mutating no longer waits for the laundry to be finished; only a goat busy mid-chase has to settle first.
            if (mutation || (!preview && IsInSheetChase))
                return false;

            if (!LaundryEaten) TaskPanel.Remove(LaundryTask);
            mutation = quest;
            SetPhase(Phase.MutantPatrol);
            return true;
        }

        public bool ShirtPulled => shirt.pulled;
        public bool LineDown { get; private set; }
        public bool HasGrabbedSheet { get; private set; }
        public bool LaundryEaten { get; private set; }
        public bool GoatEscaped { get; private set; }
        public Vector3 GoatPosition => goat.position;
        public bool IsInSheetChase => target == sheet && phase is Phase.Approaching or Phase.Tugging
            or Phase.Dropping or Phase.BackingUp or Phase.Dragging or Phase.EatingLaundry or Phase.RunningThroughGate;

        public bool TryCollectSheet(Transform basket)
        {
            if (sheet.pulled)
                return false;

            sheet.pulled = true;
            TaskPanel.Remove(LaundryTask);
            MoveSheetTo(basket, Vector3.zero, Quaternion.Euler(88f, 0f, 0f), Vector3.one * 0.28f);
            if (target == sheet && (phase == Phase.Approaching || phase == Phase.Tugging))
            {
                SetPhase(Phase.Returning);
            }
            return true;
        }

        private void Awake()
        {
            motion = new GoatMotion(goat ? goat.Find("Body") : null, head, legs);
            if (head) headRenderers = head.GetComponentsInChildren<Renderer>();
            if (goat && TryFindWalkingTerrain())
                goat.position = PlaceOnGround(goat.position);
            if (Amusnet.World.EndingProgress.IsDone(Amusnet.World.EndingProgress.Goat)) enabled = false; // finished before (saved)
            if (!pollen) return; // resolved later from the player (UsePlayerPollen)
            home = goat.position;
            homeRotation = goat.rotation;
            if (!pollen) return; // resolved later from the player (UsePlayerPollen)
            particles = new ParticleSystem.Particle[pollen.main.maxParticles];
            var drift = pollen.velocityOverLifetime;
            drift.enabled = true;
            drift.space = ParticleSystemSimulationSpace.World;
        }

        private bool TryFindWalkingTerrain()
        {
            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                if (terrain.gameObject.scene != goat.gameObject.scene) continue;
                Vector3 local = goat.position - terrain.transform.position;
                Vector3 size = terrain.terrainData.size;
                if (local.x < 0f || local.x > size.x || local.z < 0f || local.z > size.z) continue;
                walkingTerrain = terrain;
                return true;
            }
            return false;
        }

        private Vector3 PlaceOnGround(Vector3 position)
        {
            if (!walkingTerrain) return position;
            Vector3 local = position - walkingTerrain.transform.position;
            Vector3 size = walkingTerrain.terrainData.size;
            if (local.x < 0f || local.x > size.x || local.z < 0f || local.z > size.z) return position;
            position.y = walkingTerrain.SampleHeight(position) + walkingTerrain.transform.position.y + RoadClearance;
            return position;
        }

        // In the game the map's preview butterfly (and its pollen) is switched off: use the player's pollen.
        private bool UsePlayerPollen()
        {
            if (pollen && pollen.gameObject.activeInHierarchy) return true;
            if (!ButterflyPollen.Active) return false;
            pollen = ButterflyPollen.Active.GetComponent<ParticleSystem>();
            particles = new ParticleSystem.Particle[pollen.main.maxParticles];
            var drift = pollen.velocityOverLifetime;
            drift.enabled = true;
            drift.space = ParticleSystemSimulationSpace.World;
            return true;
        }

        private void LateUpdate()
        {
            if (TaskPanel.Instance && taskPanel != TaskPanel.Instance && phase != Phase.MutantPatrol &&
                !LaundryEaten && (!sheet.pulled || HasGrabbedSheet))
            {
                taskPanel = TaskPanel.Instance;
                TaskPanel.Set(LaundryTask, LaundryTaskText);
            }

            travel = 0f;
            if (phase == Phase.MutantPatrol)
            {
                if (mutation.TryAnimateHouseImpact(motion, Time.deltaTime))
                    return;

                if (mutation.TryGetPatrolDestination(out Vector3 destination))
                {
                    bool reached = WalkTo(new Vector3(destination.x, goat.position.y, destination.z));
                    mutation.FollowGround();
                    int planted = mutation.AnimateMutantWalk(motion, Time.deltaTime, travel);
                    mutation.StampSteps(planted);
                    if (reached)
                        mutation.AdvanceWaypoint();
                }
                else
                {
                    motion.Tick(Time.deltaTime, 0f, GoatMotion.Pose.Braced, 0f);
                }
                return;
            }

            if (!UsePlayerPollen())
            {
                motion.Tick(Time.deltaTime, 0f, GoatMotion.Pose.Relaxed, 0f);
                return;
            }
            Vector3 air = wind ? wind.Sample(pollen.transform.position, Time.time) : Vector3.zero;
            var drift = pollen.velocityOverLifetime;
            drift.x = air.x;
            drift.y = air.y;
            drift.z = air.z;

            if (phase != Phase.Finished && phase != Phase.Dropping)
                CatchPollen();

            elapsed += Time.deltaTime;
            switch (phase)
            {
                case Phase.Waiting:
                    if (gate && gate.CanGoatApproach)
                    {
                        SetPhase(Phase.ApproachingVillager);
                        break;
                    }
                    if (!sheet.pulled && sheet.pollen >= pollenNeeded)
                        Approach(sheet);
                    else if (!shirt.pulled && shirt.pollen >= pollenNeeded)
                        Approach(shirt);
                    else if (gameObject.scene.name != "Village")
                        Patrol();
                    break;
                case Phase.Approaching:
                    if (WalkTo(approach))
                        SetPhase(Phase.Tugging);
                    break;
                case Phase.Tugging:
                    Tug();
                    break;
                case Phase.Dropping:
                    Drop();
                    break;
                case Phase.Returning:
                    if (WalkTo(home))
                        SetPhase(Phase.Waiting);
                    break;
                case Phase.BackingUp:
                    BackIntoTimber();
                    break;
                case Phase.ApproachingVillager:
                    if (!gate || !gate.CanGoatApproach)
                    {
                        SetPhase(Phase.Returning);
                        break;
                    }
                    WalkTo(gate.VillagerPosition);
                    break;
                case Phase.PatrolBump:
                    if (!bumpTarget || !bumpTarget.gameObject.activeInHierarchy ||
                        (bumpTarget.position - goat.position).sqrMagnitude >
                            detectionRadius * detectionRadius)
                    {
                        SetPhase(Phase.Waiting);
                        break;
                    }

                    if ((bumpTarget.position - goat.position).sqrMagnitude <= bumpRadius * bumpRadius)
                    {
                        nextBumpTime = Time.time + 3f;
                        SetPhase(Phase.Waiting);
                        onPatrolBump.Invoke(bumpTarget);
                        break;
                    }

                    WalkTo(bumpTarget.position);
                    break;
                case Phase.Finished:
                    if (gate && gate.CanGoatApproach)
                        SetPhase(Phase.ApproachingVillager);
                    break;
                case Phase.EatingLaundry:
                    EatLaundry();
                    break;
                case Phase.Dragging:
                case Phase.RunningThroughGate:
                    RunToExit();
                    break;
            }

            GoatMotion.Pose pose = phase switch
            {
                Phase.Tugging => GoatMotion.Pose.Tugging,
                Phase.Dropping when target == sheet => GoatMotion.Pose.Carrying,
                Phase.BackingUp or Phase.Dragging => GoatMotion.Pose.Carrying,
                Phase.EatingLaundry => GoatMotion.Pose.Chewing,
                Phase.ApproachingVillager or Phase.PatrolBump => GoatMotion.Pose.Braced,
                Phase.RunningThroughGate => GoatMotion.Pose.Escaping,
                _ => GoatMotion.Pose.Relaxed
            };
            motion.Tick(Time.deltaTime, travel, pose, elapsed);
            if (phase != Phase.EatingLaundry)
                BlendSheetPose();
        }
        private void Patrol()
        {
            if (Time.time >= nextBumpTime)
            {
                Transform nearest = null;
                float nearestDistance = detectionRadius * detectionRadius;

                foreach (Collider hit in Physics.OverlapSphere(
     goat.position, detectionRadius, villagerLayers, QueryTriggerInteraction.Ignore))
                {
                    Transform person = hit.transform;

                    if (!person || !person.gameObject.activeInHierarchy)
                        continue;

                    float distance = (person.position - goat.position).sqrMagnitude;
                    if (distance <= nearestDistance)
                    {
                        nearest = person;
                        nearestDistance = distance;
                    }
                }

                if (nearest)
                {
                    bumpTarget = nearest;
                    SetPhase(Phase.PatrolBump);
                    return;
                }
            }

            if (patrolPoints != null && patrolPoints.Length > 0 && patrolPoints[patrolIndex]
                && WalkTo(patrolPoints[patrolIndex].position))
                patrolIndex = (patrolIndex + 1) % patrolPoints.Length;
        }
        private void CatchPollen()
        {
            int count = pollen.GetParticles(particles);
            bool changed = false;
            for (int i = 0; i < count; i++)
            {
                Vector3 position = particles[i].position;
                if (Deposit(sheet, position) || Deposit(shirt, position))
                {
                    particles[i].remainingLifetime = -1f;
                    changed = true;
                }
            }
            if (changed)
                pollen.SetParticles(particles, count);
        }

        private bool Deposit(Garment garment, Vector3 position)
        {
            if (garment.pulled || !garment.pollenTarget.bounds.Contains(position))
                return false;

            garment.pollen = Mathf.Min(pollenNeeded, garment.pollen + 1);
            garment.pollenMark.SetActive(true);
            float coverage = (float)garment.pollen / pollenNeeded;
            garment.pollenMark.transform.localScale = Vector3.one * Mathf.Lerp(0.45f, 1f, coverage);
            return true;
        }

        private void Approach(Garment garment)
        {
            target = garment;
            approach = garment.pollenTarget.transform.position;
            approach.y = home.y;
            approach += line.forward * 0.8f;
            SetPhase(Phase.Approaching);
        }

        private bool WalkTo(Vector3 destination, bool backwards = false)
        {
            bool mutant = phase == Phase.MutantPatrol;
            if (!mutant && walkingTerrain) destination.y = goat.position.y;
            Vector3 offset = destination - goat.position;
            if (offset.sqrMagnitude < 0.005f)
                return true;

            Vector3 start = goat.position;
            Quaternion rotation = Quaternion.RotateTowards(goat.rotation,
                Quaternion.LookRotation(backwards ? -offset : offset), (mutant ? 110f : 420f) * Time.deltaTime);
            if (mutant)
            {
                bool facingDestination = Vector3.Dot(rotation * Vector3.forward, offset.normalized) >= 0.8f;
                Vector3 next = facingDestination ? Vector3.MoveTowards(start, destination, 3.8f * Time.deltaTime) : start;
                if (mutation.TryMoveToHouseContact(next, rotation))
                    travel = Vector2.Distance(new Vector2(start.x, start.z),
                        new Vector2(goat.position.x, goat.position.z));
                return false;
            }

            goat.rotation = rotation;
            Vector3 nextPosition = Vector3.MoveTowards(start, destination, 2f * Time.deltaTime);
            goat.position = PlaceOnGround(nextPosition);
            travel = (nextPosition - start).magnitude * (backwards ? -1f : 1f);
            return false;
        }

        private void Tug()
        {
            Vector3 towardCloth = target.pollenTarget.transform.position - goat.position;
            towardCloth.y = 0f;
            goat.rotation = Quaternion.RotateTowards(
                goat.rotation, Quaternion.LookRotation(towardCloth), 420f * Time.deltaTime);
            if (elapsed < 0.85f)
                return;

            target.pulled = true;
            bool grabbedSheet = target == sheet;
            HasGrabbedSheet |= grabbedSheet;
            if (grabbedSheet)
                MoveSheetTo(goat, new Vector3(0f, 0.56f, 1.5f), Quaternion.Euler(-49f, 0f, 0f), Vector3.one);
            Transform falling = grabbedSheet ? line : target.cloth;
            dropStart = falling.localPosition;
            dropRotation = falling.localRotation;
            SetPhase(Phase.Dropping);
        }

        private void Drop()
        {
            float amount = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / 0.65f));
            if (target == sheet)
            {
                // Fall away from the goat, pivoting the posts at ground level.
                line.localRotation = dropRotation * Quaternion.Euler(-87f * amount, 0f, 0f);
            }
            else
            {
                target.cloth.localPosition = Vector3.Lerp(dropStart,
                    new Vector3(dropStart.x, 0.12f, dropStart.z + 0.35f), amount);
                target.cloth.localRotation = dropRotation * Quaternion.Euler(85f * amount, 0f, 12f * amount);
            }

            if (elapsed < 0.65f)
                return;

            if (target != sheet)
            {
                target.cloth.SetParent(transform, true);
                SetPhase(Phase.Returning);
                return;
            }

            LineDown = true;
            SetPhase(Phase.BackingUp);
        }

        private void BackIntoTimber()
        {
            if (timber)
            {
                bool stopped = WalkTo(timber.BackUpPoint.position, true);
                if (!timber.TryRelease(goatRear.position) && !stopped)
                    return;
            }

            if (gate && gate.IsGateOpen)
            {
                MoveSheetTo(goat, new Vector3(0.12f, 0.43f, 1.5f), Quaternion.Euler(-57f, 0f, 0f), Vector3.one);
                SetPhase(Phase.Dragging);
                return;
            }

            BeginEatingLaundry(continueEscape: false);
        }

        private void BeginEatingLaundry(bool continueEscape)
        {
            finishEscapeAfterEating = continueEscape;
            Vector3 bite = new(0f, -.12f, .34f);
            MoveSheetTo(head, bite, Quaternion.Inverse(head.rotation) * sheet.cloth.rotation, Vector3.one * .03f);
            SetPhase(Phase.EatingLaundry);
        }

        private void EatLaundry()
        {
            BlendSheetPose(EatingDuration);
            if (elapsed < EatingDuration)
                return;

            sheet.cloth.gameObject.SetActive(false);
            LaundryEaten = true;
            TaskPanel.Complete(LaundryTask);
            SetPhase(finishEscapeAfterEating ? Phase.RunningThroughGate : Phase.Finished);
        }

        private void MoveSheetTo(Transform parent, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            Transform cloth = sheet.cloth;
            cloth.SetParent(parent, true);
            sheetStartPosition = cloth.localPosition;
            sheetStartRotation = cloth.localRotation;
            sheetStartScale = cloth.localScale;
            sheetEndPosition = position;
            sheetEndRotation = rotation;
            sheetEndScale = scale;
            sheetBlend = 0f;
        }

        private void BlendSheetPose(float duration = .28f)
        {
            if (sheetBlend >= 1f)
                return;

            sheetBlend = Mathf.Clamp01(sheetBlend + Time.deltaTime / duration);
            float amount = Mathf.SmoothStep(0f, 1f, sheetBlend);
            sheet.cloth.localPosition = Vector3.Lerp(sheetStartPosition, sheetEndPosition, amount);
            sheet.cloth.localRotation = Quaternion.Slerp(sheetStartRotation, sheetEndRotation, amount);
            sheet.cloth.localScale = Vector3.Lerp(sheetStartScale, sheetEndScale, amount);
        }

        private void RunToExit()
        {
            bool reachedExit = WalkTo(gate.EscapePoint.position);
            if (phase == Phase.Dragging && (reachedExit || gate.IsNearSheetDrop(goat.position)))
            {
                BeginEatingLaundry(continueEscape: true);
                return;
            }

            if (reachedExit)
            {
                GoatEscaped = true;
                SetPhase(Phase.Finished);
            }
        }

        private void SetPhase(Phase next)
        {
            if (next == Phase.Approaching)
                AudioManager.Play(SoundCue.Goat, goat.position + Vector3.up, .48f, 1f, 27f);
            else if (next is Phase.Tugging or Phase.Dropping or Phase.EatingLaundry)
                AudioManager.Play(SoundCue.Cloth, goat.position, .38f);
            phase = next;
            if (next == Phase.Finished && LineDown && timber && timber.Released)
                LaundryChainCompleted = true;
            elapsed = 0f;
        }

        private void OnGUI()
        {
            // Preview-scene hints only: the real game (which has a GameFlow) shows none.
            if (!ShowPreviewHints) return;
            var mutantGoat = MutantGoatQuest.GetActive(gameObject.scene);
            if (GameFlow.Instance != null || (mutantGoat && mutantGoat.IsShowingCinematic)) return;
            string status = phase switch
            {
                Phase.Approaching => "The goat spotted the pollen.",
                Phase.Tugging => "The goat is tugging on the laundry.",
                Phase.Dropping => "The laundry is coming down!",
                Phase.BackingUp => "The goat got the sheet and is backing up!",
                Phase.Dragging => "The goat is dragging the sheet toward the gate!",
                Phase.EatingLaundry => "The goat is eating the laundry!",
                Phase.RunningThroughGate => "The goat ate the sheet and is running for the gate!",
                Phase.MutantPatrol => "The mutant goat is loose!",
                Phase.Finished when GoatEscaped => "The goat escaped through the gate!",
                Phase.Finished => "The goat pulled down the washing line.",
                _ when gate && gate.SheetCollected => "The villager brought the sheet in.",
                _ when shirt.pulled => "Shirt pulled down. Dust the bedsheet to topple the line.",
                _ => "Hold Space near the laundry to dust it with pollen."
            };
            GUI.Box(new Rect(16, 16, Mathf.Min(460, Screen.width - 32), 42), status);
        }
    }
}
