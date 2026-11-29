using System.Collections.Generic;
using Amusnet.Audio;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Amusnet.ChickenEscape
{
    public sealed class MarketEscapeRun : MonoBehaviour
    {
        public enum Phase { MeetDog, Trust, Farm, Won, Lost }
        public enum Finish { Left, Lockdown, FlockAccountedFor, TooManyCaught, DogSecured }

        public const int FlockLimit = 4;
        public const int RescueTarget = 12;
        const int FlockSize = 18;
        const float GustCooldown = 8.5f;
        const float CallRange = 6.25f;
        const float UntieRange = 2.65f;
        const float UntieHeight = 3.4f;
        const float LaneLeadIn = 1.35f;
        static readonly Vector2[] ExtraHenSpawns =
        {
            new(-2.63f, 2.98f), new(-1.34f, 2.98f), new(0f, 2.98f), new(1.36f, 2.98f), new(2.67f, 2.98f),
            new(-2.72f, 4.00f), new(-1.47f, 3.88f), new(-.14f, 3.88f), new(2.70f, 4.13f),
            new(-2.70f, 5.55f), new(2.68f, 5.42f), new(.03f, 6.06f)
        };

        [SerializeField] EscapeDog dog;
        [SerializeField] EscapeButterfly butterfly;
        [SerializeField] EscapeHen[] flock;
        [SerializeField] EscapeGate gate;
        [SerializeField] EscapeKeeper keeper;
        [SerializeField] BoxCollider orchardExit, laneExit;
        [SerializeField] Transform laundry;
        [SerializeField] NavMeshObstacle laundryObstacle;
        [SerializeField] ParticleSystem barkWave, rescueBurst;
        [SerializeField, Min(20f)] float chaseDuration = 168f;

        readonly List<EscapeHen> laneGroup = new(FlockLimit);
        static bool skipBondOnRetry;
        VillageChickenEscape village;
        bool skipHostedBond, untieOnStart;
        int hostedStartFrame = -1;
        bool dragging, laundryMoved, hensInPen = true, loading, dogWasCaught;
        float trustedAt, gustAt, dogGrabbedAt, capturedAt = float.NegativeInfinity;

        public Phase Current { get; private set; }
        public Finish FinishedBy { get; private set; }
        public bool IsButterfly { get; private set; }
        public bool IsPaused { get; private set; }
        public bool AlarmActive { get; private set; }
        public int Saved { get; private set; }
        public int Caught { get; private set; }
        public int LastCatch { get; private set; }
        public int Following { get; private set; }
        public int Total => flock.Length;
        public float Elapsed { get; private set; }
        public float Remaining => Mathf.Max(0f, chaseDuration - Elapsed);
        public float DogSpeed => dog.Velocity.magnitude;
        public float Stamina => dog.Stamina;
        public float BarkCharge => dog.BarkCharge;
        public float GustRemaining => Mathf.Max(0f, gustAt - Time.time);
        public bool IsHosted => village != null;
        public float YardHeight => transform.position.y;
        public Vector3 ActorPosition => IsButterfly ? butterfly.transform.position : dog.transform.position;
        public bool InsideLatchSide => ToYard(ActorPosition).z > 2.24f;
        bool FramingGrab => DogCaptured && Time.time < dogGrabbedAt + .62f;
        public Vector3 CameraTarget => FramingGrab ? (dog.transform.position + keeper.transform.position) * .5f : ActorPosition;
        public Vector3 LookAhead => FramingGrab ? Vector3.zero : IsButterfly ? YardVector(Vector3.forward * .38f) : dog.Velocity * .19f;
        public bool CanUseLatch => Current == Phase.Farm && IsButterfly && gate.CanUnlatch(ActorPosition);
        public bool CanUntieDog => Current == Phase.MeetDog && WithinDogReach(ActorPosition);
        public bool CanGrabLaundry => dragging || (laundry.position - dog.transform.position).sqrMagnitude < 1.85f * 1.85f;
        public bool Dragging => dragging;
        public bool GateOpen => gate.IsOpen;
        public bool GateNeedsOpening => !gate.IsOpen && hensInPen;
        public bool DogCaptured => dog.IsCaptured;
        public bool CanFreeDog => IsButterfly && DogCaptured &&
            (butterfly.transform.position - dog.Collar).sqrMagnitude < 2.35f * 2.35f &&
            !Physics.Linecast(butterfly.transform.position, dog.Collar,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        public bool JustCaught => Time.time - capturedAt < 1.7f;
        public bool CanLeave => !IsButterfly && Saved > 0 && TryExit(dog.transform.position, out _);
        public EscapeKeeper Keeper => keeper;
        public bool DecoyActive => keeper.IsDistracted;
        public Vector3 DecoyMarker => keeper.DecoyPosition + Vector3.up * .7f;
        public Vector3 OrchardMarker => orchardExit.bounds.center + Vector3.up * 1.25f;
        public Vector3 LaneMarker => laneExit.bounds.center + Vector3.up * 1.25f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetRetry() => skipBondOnRetry = false;

        internal bool WithinDogReach(Vector3 point)
        {
            Vector3 offset = point - dog.Collar;
            return Mathf.Abs(offset.y) <= UntieHeight &&
                offset.x * offset.x + offset.z * offset.z <= UntieRange * UntieRange;
        }

        internal void AttachToVillage(VillageChickenEscape owner, bool skipBond, Vector3? spawnPoint, bool untieDog)
        {
            village = owner;
            skipHostedBond = skipBond;
            hostedStartFrame = Time.frameCount;
            if (spawnPoint is not Vector3 visitor) return;

            if (untieDog) visitor.y = Mathf.Clamp(visitor.y, dog.Collar.y + .18f, YardHeight + 3.65f);
            butterfly.transform.position = visitor;
            untieOnStart = untieDog;
        }

        void Awake()
        {
            PrepareFlock();
            IsButterfly = true;
            if (IsHosted ? skipHostedBond : skipBondOnRetry) Current = Phase.Farm;
            if (!IsHosted) skipBondOnRetry = false;
        }

        internal void PrepareFlock()
        {
            int authored = flock.Length;
            if (authored == 0 || authored >= FlockSize) return;

            EscapeHen template = flock[authored - 1];
            System.Array.Resize(ref flock, FlockSize);
            for (int i = authored; i < FlockSize; i++)
            {
                Vector2 slot = ExtraHenSpawns[(i - authored) % ExtraHenSpawns.Length];
                var hen = Instantiate(template, FromYard(new Vector3(slot.x, .02f, slot.y)), template.transform.rotation,
                    template.transform.parent);
                hen.name = $"Hen {i + 1}";
                flock[i] = hen;
            }
        }

        void Start()
        {
            gate.SetOpen(false);
            keeper.BindYard(this);
            foreach (var hen in flock) hen.BindNavigation(keeper.AgentType);
            if (Current == Phase.MeetDog) dog.Tether(YardVector(new Vector3(1.27f, 0f, -.64f)));
            butterfly.Board();
            if (untieOnStart && CanUntieDog) UntieDog();
        }

        internal void ShowCompletedYard(int saved)
        {
            for (int i = 0; i < Mathf.Min(saved, flock.Length); i++)
                flock[i].gameObject.SetActive(false);
            gate.SetOpen(true);
            keeper.ShowDefeat(gate.Approach, YardVector(new Vector3(-.42f, 0f, -1f)));
        }

        internal EscapeHen RescuedHen(int index) => flock[index];

        void Update()
        {
            if (Time.frameCount == hostedStartFrame) return;
            var keys = Keyboard.current;
            if (keys?.escapeKey.wasPressedThisFrame == true)
            {
                if (Current is Phase.Won or Phase.Lost)
                {
                    QuitToWorkspace();
                    return;
                }
                Pause(!IsPaused);
            }
            if (IsPaused || loading || Current is Phase.Won or Phase.Lost) return;

            if (Current == Phase.Trust && Time.time >= trustedAt + 1.4f)
            {
                Current = Phase.Farm;
                butterfly.Board();
            }

            var movement = ReadMovement(keys);
            if (Current == Phase.Farm)
            {
                if (!DogCaptured && keys?.fKey.wasPressedThisFrame == true) Switch();
                if (keys?.eKey.wasPressedThisFrame == true)
                {
                    if (IsButterfly) UseGust();
                    else if (CanLeave)
                    {
                        End(Finish.Left);
                        return;
                    }
                }
                if (!IsButterfly)
                {
                    if (keys?.qKey.wasPressedThisFrame == true && CanGrabLaundry) SetDragging(!dragging);
                    if (keys?.spaceKey.wasPressedThisFrame == true && dog.Bark()) Bark();
                }
            }
            else if (keys?.eKey.wasPressedThisFrame == true && CanUntieDog) UntieDog();

            dog.Step(IsButterfly ? Vector2.zero : movement, keys?.leftShiftKey.isPressed == true, !IsButterfly, dragging);
            if (Current == Phase.Trust) butterfly.PerchAt(dog.Nose);
            else
            {
                float lift = IsButterfly && keys != null ? (keys.spaceKey.isPressed ? 1f : 0f) - (keys.leftCtrlKey.isPressed ? 1f : 0f) : 0f;
                butterfly.Step(IsButterfly ? movement : Vector2.zero, lift, IsButterfly, YardHeight, keys?.leftShiftKey.isPressed == true);
            }
            if (dragging) DragLaundry();

            MoveFlock();
            if (Current != Phase.Farm) return;

            if (keeper.DogSecured)
            {
                End(Finish.DogSecured);
                return;
            }
            if (AlarmActive)
            {
                Elapsed = Mathf.Min(chaseDuration, Elapsed + Time.deltaTime);
                if (Elapsed >= chaseDuration)
                {
                    End(DogCaptured ? Finish.DogSecured : Finish.Lockdown);
                    return;
                }
            }
            if (!DogCaptured && !keeper.IsHandlingHen)
            {
                if (Saved + Caught == Total) End(Finish.FlockAccountedFor);
                else if (Total - Caught < RescueTarget) End(Finish.TooManyCaught);
            }
        }

        Vector2 ReadMovement(Keyboard keys)
        {
            if (keys == null) return Vector2.zero;
            var input = new Vector2(
                (keys.dKey.isPressed || keys.rightArrowKey.isPressed ? 1 : 0) - (keys.aKey.isPressed || keys.leftArrowKey.isPressed ? 1 : 0),
                (keys.wKey.isPressed || keys.upArrowKey.isPressed ? 1 : 0) - (keys.sKey.isPressed || keys.downArrowKey.isPressed ? 1 : 0));
            input = Vector2.ClampMagnitude(input, 1f);
            if (IsButterfly) return input; // butterfly steers: A/D turn, W/S throttle
            Vector3 worldInput = YardVector(new Vector3(input.x, 0f, input.y));
            return new Vector2(worldInput.x, worldInput.z);
        }

        void MoveFlock()
        {
            Vector3 lead = dog.transform.position;
            bool leadingOut = TryExit(lead, out bool dogInOrchard);
            Vector3 followGoal = leadingOut ? (dogInOrchard ? orchardExit.bounds.center : laneExit.bounds.center) : lead;
            followGoal.y = lead.y;
            if (leadingOut && !dogInOrchard)
            {
                if (laneGroup.Count == 0) ArrangeLaneGroup();
            }
            else laneGroup.Clear();

            hensInPen = false;
            Following = 0;
            bool passageBlocked = gate.InPassage(lead, .28f);
            foreach (var hen in flock)
            {
                if (hen.Saved || hen.InHands) continue;
                bool pathOpen = gate.IsOpen || InPen(hen.transform.position) == InPen(lead);
                bool crossLane = false;
                Vector3 target = laneGroup.Count > 0 ? LaneGoal(hen, followGoal, out crossLane) : followGoal;
                hen.Step(target, flock, pathOpen, leadingOut, crossLane);
                Vector3 position = hen.transform.position;
                passageBlocked |= gate.InPassage(position, .13f);
                if (hen.Caught) continue;
                if (TryExit(position, out bool orchard)) Rescue(hen, orchard);
                else
                {
                    hensInPen |= InPen(position);
                    if (hen.Following) Following++;
                }
            }

            int taken = keeper.Step(dog, gate, flock, Current == Phase.Farm, hensInPen, passageBlocked, !PastExit(lead));
            if (keeper.HasSpottedSomeone) RaiseAlarm();
            if (DogCaptured && !dogWasCaught)
            {
                dogGrabbedAt = Time.time;
                if (!IsButterfly) Switch();
                foreach (var hen in flock) hen.ScatterFrom(dog.transform.position);
                Following = 0;
                AudioManager.Play(SoundCue.Bark, dog.transform.position, .49f, .88f);
            }
            dogWasCaught = DogCaptured;
            if (taken == 0) return;

            Following = Mathf.Max(0, Following - taken);
            Caught += taken;
            LastCatch = taken;
            capturedAt = Time.time;
            AudioManager.Play(SoundCue.Chicken, keeper.transform.position, .48f);
        }

        void ArrangeLaneGroup()
        {
            foreach (var hen in flock)
                if (hen.Following && !hen.Saved && !hen.Caught)
                    laneGroup.Add(hen);
            laneGroup.Sort((a, b) => ToYard(a.transform.position).x.CompareTo(ToYard(b.transform.position).x));
        }

        Vector3 LaneGoal(EscapeHen hen, Vector3 center, out bool crossLane)
        {
            crossLane = false;
            int index = laneGroup.IndexOf(hen);
            if (index < 0) return center;

            float availableWidth = Mathf.Max(0f, laneExit.size.x - 1f);
            float spacing = Mathf.Min(1.15f, availableWidth / Mathf.Max(1, laneGroup.Count - 1));
            float offset = (index - (laneGroup.Count - 1) * .5f) * spacing;
            Vector3 local = laneExit.transform.InverseTransformPoint(hen.transform.position) - laneExit.center;
            float approach = laneExit.size.z * .5f + LaneLeadIn;
            // Path to the approach, then let the collider guide the last steps across the apron.
            crossLane = Mathf.Abs(local.x) < laneExit.size.x * .5f && local.z <= approach;
            float depth = crossLane ? 0f : approach - .46f;
            return center + laneExit.transform.TransformVector(new Vector3(offset, 0f, depth));
        }

        void UntieDog()
        {
            butterfly.GustAt(dog.TetherKnot);
            dog.Befriend(butterfly.transform.position);
            AudioManager.Play(SoundCue.Cloth, dog.TetherKnot, .30f, .92f, 17f);
            trustedAt = Time.time;
            Current = Phase.Trust;
        }

        void Switch()
        {
            IsButterfly = !IsButterfly;
            AudioManager.Play(SoundCue.Wings, ActorPosition, .22f, 1.24f, 19f);
            if (!IsButterfly) return;
            if (dragging) SetDragging(false);
            butterfly.Board();
        }

        void UseGust()
        {
            if (CanFreeDog)
            {
                butterfly.GustAt(dog.Collar);
                keeper.ReleaseDog();
                AudioManager.Play(SoundCue.Cloth, dog.Collar, .39f);
            }
            else if (CanUseLatch)
            {
                butterfly.GustAt(gate.Latch);
                gate.SetOpen(true);
                AudioManager.Play(SoundCue.Metal, gate.Latch, .46f);
                RaiseAlarm();
            }
            else if (GustRemaining <= 0f)
            {
                Vector3 point = butterfly.transform.position;
                point.y = YardHeight + .04f;
                if (!keeper.TryDistract(point)) return;
                butterfly.GustAt(point);
                gustAt = Time.time + GustCooldown;
                AudioManager.Play(SoundCue.Wings, point, .42f);
            }
        }

        void Bark()
        {
            Vector3 origin = dog.transform.position;
            bool dogInPen = InPen(origin);
            if (keeper.HearBark(origin)) RaiseAlarm();
            for (int i = Following; i < FlockLimit; i++)
            {
                EscapeHen closest = null;
                float best = CallRange * CallRange;
                foreach (var hen in flock)
                {
                    if (hen.Saved || hen.Caught || hen.Following) continue;
                    if (!gate.IsOpen && InPen(hen.transform.position) != dogInPen) continue;
                    float distance = (hen.transform.position - origin).sqrMagnitude;
                    if (distance >= best) continue;
                    best = distance;
                    closest = hen;
                }
                if (!closest) break;
                if (closest.HearBark()) laneGroup.Clear();
            }
            barkWave.transform.SetPositionAndRotation(origin + Vector3.up * .28f,
                Quaternion.LookRotation(dog.transform.forward + Vector3.up * .19f));
            barkWave.Emit(22);
            AudioManager.Play(SoundCue.Bark, origin, .65f, 1f, 31f);
        }

        void RaiseAlarm()
        {
            if (AlarmActive) return;
            AlarmActive = true;
            AudioManager.Play(SoundCue.Bell, gate.transform.position, .38f, .88f, 30f);
        }

        public Vector3 ToYard(Vector3 point) => transform.InverseTransformPoint(point);
        public Vector3 FromYard(Vector3 point) => transform.TransformPoint(point);
        public Vector3 YardVector(Vector3 vector) => transform.TransformDirection(vector);

        public bool InPen(Vector3 position)
        {
            Vector3 local = ToYard(position);
            return Mathf.Abs(local.x) < 3.51f && local.z > 2.15f && local.z < 7.5f;
        }

        bool TryExit(Vector3 position, out bool orchard)
        {
            Vector3 point = position + Vector3.up * .12f;
            orchard = WithinExit(orchardExit, point);
            return orchard || WithinExit(laneExit, point);
        }

        bool PastExit(Vector3 position)
        {
            Vector3 point = ToYard(position);
            Vector3 orchard = point - ToYard(orchardExit.bounds.center);
            Vector3 lane = point - ToYard(laneExit.bounds.center);
            return (orchard.x <= orchardExit.size.x * .5f && Mathf.Abs(orchard.z) <= orchardExit.size.z * .5f) ||
                   (lane.z <= laneExit.size.z * .5f && Mathf.Abs(lane.x) <= laneExit.size.x * .5f);
        }

        static bool WithinExit(BoxCollider exit, Vector3 point)
        {
            Vector3 local = exit.transform.InverseTransformPoint(point) - exit.center;
            Vector3 half = exit.size * .5f + new Vector3(.55f, 0f, .55f); // hens repel each other; don't make them squeeze in one by one
            return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z;
        }

        void SetDragging(bool state)
        {
            dragging = state;
            if (state) laundryMoved = true;
            laundryObstacle.enabled = laundryMoved && !state;
        }

        void DragLaundry()
        {
            var to = dog.transform.position - dog.transform.forward * .96f;
            to.y = YardHeight + .045f;
            laundry.position = Vector3.MoveTowards(laundry.position, to, 9f * Time.deltaTime);
            laundry.rotation = Quaternion.RotateTowards(laundry.rotation, dog.transform.rotation, 630f * Time.deltaTime);
        }

        void Rescue(EscapeHen hen, bool orchard)
        {
            Vector3 point = hen.transform.position;
            hen.Rescue(YardVector(orchard ? Vector3.left : Vector3.back));
            Saved++;
            rescueBurst.transform.position = point + Vector3.up * .2f;
            rescueBurst.Emit(27);
            AudioManager.Play(SoundCue.Chicken, point, .24f, 1.25f, 18f);
        }

        public void Pause(bool state)
        {
            IsPaused = state;
            Time.timeScale = state ? 0f : 1f;
        }

        void End(Finish reason)
        {
            FinishedBy = reason;
            Current = reason != Finish.DogSecured && Saved >= RescueTarget ? Phase.Won : Phase.Lost;
            Time.timeScale = 0f;
        }

        void OnDestroy()
        {
            if (hostedStartFrame < 0) Time.timeScale = 1f;
        }

        public void Restart()
        {
            bool skipBond = Current is Phase.Farm or Phase.Won or Phase.Lost;
            if (IsHosted)
            {
                village.Retry(this, skipBond);
                return;
            }
            skipBondOnRetry = skipBond;
            Load(gameObject.scene.name);
        }

        public void QuitToWorkspace()
        {
            if (IsHosted)
            {
                village.Leave(this);
                return;
            }
            skipBondOnRetry = false;
            Load("MainMenuWorkspace");
        }

        void Load(string scene)
        {
            if (loading) return;
            loading = true;
            Time.timeScale = 1f;
            SceneManager.LoadScene(scene);
        }

        public Vector3 PrimaryMarker()
        {
            if (Current == Phase.MeetDog) return dog.TetherKnot + Vector3.up * .45f;
            if (DogCaptured) return dog.Collar + Vector3.up * .52f;
            if (Current != Phase.Farm || !GateNeedsOpening || !IsButterfly) return Vector3.zero;
            return (InsideLatchSide ? gate.Latch : gate.Access) + Vector3.up * .28f;
        }
    }
}
