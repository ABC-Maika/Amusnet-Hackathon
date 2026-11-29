using Amusnet.Mess;
using Amusnet.World;
using Butterfly.Death;
using Butterfly.NPC;
using Amusnet.Audio;
using UnityEngine;
using UnityEngine.AI;

namespace Amusnet.NPC
{
    [RequireComponent(typeof(NavMeshAgent))]
    public sealed class VillagerAI : MonoBehaviour
    {
        public enum Activity { Walking, Working, Idle, Investigating, Chasing, Complaining, Fleeing }

        [SerializeField] private MessManager mess;
        [SerializeField] private Animator animator;
        [SerializeField] private TextMesh bubble;
        [SerializeField] private Vector3 workplace;
        [SerializeField] private Vector3 restSpot;
        [SerializeField] private float hearingRadius = 12f;
        [SerializeField] private float chaseRadius = 9f;
        [SerializeField, Tooltip("Rest breaks wander to a random spot this far around the rest spot, so the village feels alive.")]
        private float wanderRadius = 7f;
        [SerializeField, Tooltip("Rest breaks often head for a random spot anywhere in the village instead of staying near home.")]
        private bool roamVillage = true;
        [SerializeField, Range(0f, 1f)] private float roamChance = .75f;

        public Activity CurrentActivity { get; private set; }
        private NavMeshAgent agent;
        private GoatFleeNavigation goatFlee;
        private ShelterState shelter;
        private WingGust gust;
        private Camera view;
        private Vector3 target;
        private Vector3 modelPosition;
        private Quaternion modelRotation;
        [SerializeField] private bool expressiveRig;
        private float startledUntil, takeNoticeAfter;
        private int motion;
        private float remaining;
        private float repathIn;
        private bool nextWork = true;
        private NavMeshPath roamPath;
        private VillagerDailyRoutine dailyRoutine;

        [Header("Anger tools")]
        [SerializeField, Tooltip("Seconds between 'Got you!' and the swing.")] private float swingWindUp = .45f;
        [SerializeField, Tooltip("How far the swatter or net reaches when it lands.")] private float swingReach = 2.2f;
        [SerializeField] private float trapCooldown = 15f;
        [SerializeField] private float trapLifetime = 20f;
        [SerializeField] private int maxTraps = 2;
        private SwatterDeath swatter;
        private NetDeath net;
        private float swingAt, nextTrapAt;
        private int liveTraps;

        // Animator states, looked up once (a rig missing one falls back to "Watch").
        private static readonly int WalkState = Animator.StringToHash("Base Layer.Walk");
        private static readonly int WatchState = Animator.StringToHash("Base Layer.Watch");
        private int startleState, sortState, protestState;

        /// <summary>Villagers only react to the butterfly during live play (not on menus, while paused, in the win cinematic or after the run).</summary>
        private static bool Live => !GameFlow.Instance || GameFlow.Instance.IsRunning;

        private void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            goatFlee = new GoatFleeNavigation();
            roamPath = new NavMeshPath();
            if (!mess) mess = FindAnyObjectByType<MessManager>(); // spawned villagers live in a different scene from the scorekeeper
            if (mess)
            {
                shelter = mess.GetComponent<ShelterState>();
                gust = mess.GetComponent<WingGust>();
            }
            view = Camera.main;
            modelPosition = animator.transform.localPosition;
            modelRotation = animator.transform.localRotation;
            startleState = StateOr("Base Layer.Startle");
            sortState = StateOr("Base Layer.Sort goods");
            protestState = StateOr("Base Layer.Protest");

            if (TryGetComponent(out dailyRoutine) && dailyRoutine.enabled)
                dailyRoutine.Bind(animator);
            else
                dailyRoutine = null;
        }

        private int StateOr(string path)
        {
            int hash = Animator.StringToHash(path);
            return !expressiveRig || animator.HasState(0, hash) ? hash : WatchState;
        }

        float offMeshRetryAt;

        private void OnEnable()
        {
            if (mess) mess.MessCreated += Notice;
            AngerLevels.TierChanged += OnTierChanged;
            // Switched back on (after the boat lull, say): the agent lost its path, so pick the routine up again.
            if (agent && agent.isOnNavMesh && CurrentActivity is Activity.Walking or Activity.Investigating or Activity.Chasing)
                SetActivity(Activity.Idle, .5f);
        }

        private void OnDisable()
        {
            if (mess) mess.MessCreated -= Notice;
            AngerLevels.TierChanged -= OnTierChanged;
        }

        // A villager mid-chase picks up the new tool as soon as the village gets angrier.
        private void OnTierChanged(AngerTier tier, AngerTier previous) => UpdateToolVisibility();

        private void Start()
        {
            if (!agent.isOnNavMesh && NavMesh.SamplePosition(transform.position, out var closest, 2f, agent.areaMask))
                agent.Warp(closest.position);
            SetActivity(Activity.Idle, dailyRoutine ? dailyRoutine.FirstDeparture : 1.1f);
        }

        private void Notice(Interactable source, int amount)
        {
            // A chase (and its swing) is not dropped for every new noise.
            if (!Live || CurrentActivity is Activity.Fleeing or Activity.Chasing || !agent.isOnNavMesh || !source
                || (source.transform.position - transform.position).sqrMagnitude > HearingRadius * HearingRadius) return;
            if (expressiveRig && Time.time >= takeNoticeAfter)
            {
                startledUntil = Time.time + .86f;
                takeNoticeAfter = Time.time + 4f;
            }
            SetActivity(Activity.Investigating, 6f);
            if (!WalkTo(source.transform.position))
                SetActivity(Activity.Complaining, 2.4f);
        }

        Vector3 stuckCheckPos;
        float stuckCheckAt, stuckFor;

        // Walking but not getting anywhere (wedged on a house, tree or fence): re-snap to the mesh and give up the stop.
        void WatchForStuck()
        {
            if (Time.time < stuckCheckAt) return;
            stuckCheckAt = Time.time + .5f;
            bool trying = !agent.isStopped && agent.hasPath && agent.remainingDistance > agent.stoppingDistance + .5f &&
                          CurrentActivity is Activity.Walking or Activity.Investigating or Activity.Chasing;
            Vector3 flat = Vector3.ProjectOnPlane(transform.position - stuckCheckPos, Vector3.up);
            stuckCheckPos = transform.position;
            if (!trying || flat.magnitude > .12f) { stuckFor = 0f; return; }
            stuckFor += .5f;
            if (stuckFor < 2.5f) return;
            stuckFor = 0f;
            if (NavMesh.SamplePosition(transform.position, out var free, 3f, agent.areaMask)) agent.Warp(free.position);
            agent.ResetPath();
            if (CurrentActivity == Activity.Walking && dailyRoutine) dailyRoutine.SkipStop();
            SetActivity(Activity.Idle, 1f);
        }

        private void Update()
        {
            bool fleeing = CurrentActivity == Activity.Fleeing;
            if (goatFlee.Update(agent, Live, fleeing))
            {
                if (!fleeing)
                {
                    startledUntil = 0f;
                    SetActivity(Activity.Fleeing, 0f);
                }
                Animate();
                return;
            }

            if (!agent.isOnNavMesh)
            {
                // Knocked off the mesh (a goat crater, a far spawn): look for it again now and then instead of freezing.
                if (Time.time >= offMeshRetryAt)
                {
                    offMeshRetryAt = Time.time + .5f;
                    if (NavMesh.SamplePosition(transform.position, out var back, 4f, agent.areaMask)) agent.Warp(back.position);
                }
                return;
            }
            WatchForStuck();
            if (fleeing)
                SetActivity(Activity.Idle, 2f);
            // Outside live play nobody keeps hunting the butterfly: back to the everyday routine.
            if (!Live && CurrentActivity is Activity.Investigating or Activity.Chasing) SetActivity(Activity.Idle, 2f);
            remaining -= Time.deltaTime;
            switch (CurrentActivity)
            {
                case Activity.Idle:
                case Activity.Working:
                case Activity.Complaining:
                    if (CurrentActivity == Activity.Complaining && mess)
                        TurnTowards(mess.transform.position);
                    if (dailyRoutine && dailyRoutine.AtStop)
                        TurnTowards(dailyRoutine.LookAt);
                    if (remaining <= 0f) BeginRoutine();
                    break;
                case Activity.Walking:
                    if (dailyRoutine)
                    {
                        if (dailyRoutine.HasArrived(agent))
                        {
                            SetActivity(dailyRoutine.IsRestStop ? Activity.Idle : Activity.Working, dailyRoutine.StopDuration);
                            dailyRoutine.Arrive();
                        }
                        else if (remaining <= 0f)
                        {
                            dailyRoutine.SkipStop();
                            SetActivity(Activity.Idle, 1f);
                        }
                        break;
                    }
                    if (Arrived() || remaining <= 0f)
                    {
                        SetActivity(nextWork ? Activity.Working : Activity.Idle, nextWork ? 3.5f : 2.4f);
                        nextWork = !nextWork;
                    }
                    break;
                case Activity.Investigating:
                    if (Arrived() || remaining <= 0f)
                    {
                        if (CanSeeButterfly())
                        {
                            SetActivity(Activity.Chasing, 3.4f);
                            repathIn = 0f;
                        }
                        else SetActivity(Activity.Complaining, 2.4f);
                    }
                    break;
                case Activity.Chasing:
                    if (swingAt > 0f)
                    {
                        TurnTowards(mess.transform.position);
                        if (Time.time >= swingAt) Swing();
                        break;
                    }
                    bool sees = CanSeeButterfly(); // one line-of-sight check per frame
                    if (sees)
                    {
                        Vector3 offset = mess.transform.position - transform.position;
                        TryPlaceTrap();
                        if (offset.y < 1.95f && Vector3.ProjectOnPlane(offset, Vector3.up).sqrMagnitude < 1.3f)
                        {
                            if (HeldTool() != null)
                            {
                                // Short wind-up so the player can still dodge.
                                swingAt = Time.time + swingWindUp;
                                agent.isStopped = true;
                                bubble.text = "Got you!";
                                break;
                            }
                            if (gust)
                            {
                                gust.Shoo();
                                SetActivity(Activity.Complaining, 2.4f);
                                break;
                            }
                        }
                    }
                    if (remaining <= 0f || !sees)
                    {
                        SetActivity(Activity.Complaining, 2.4f);
                        break;
                    }
                    repathIn -= Time.deltaTime;
                    if (repathIn <= 0f)
                    {
                        WalkTo(mess.transform.position);
                        repathIn = .24f;
                    }
                    break;
            }
            Animate();
        }

        private void SetActivity(Activity activity, float seconds)
        {
            if (Live && CurrentActivity != activity && activity is Activity.Chasing or Activity.Complaining)
                AudioManager.Play(SoundCue.Voice, transform.position + Vector3.up * 1.4f, .26f, .96f, 19f);
            CurrentActivity = activity;
            remaining = seconds;
            swingAt = 0f;
            if (activity is Activity.Investigating or Activity.Chasing or Activity.Complaining or Activity.Fleeing)
                dailyRoutine?.Interrupt();
            bool travelling = activity is Activity.Walking or Activity.Investigating or Activity.Chasing or Activity.Fleeing;
            if (agent.isOnNavMesh)
            {
                if (!travelling) agent.ResetPath();
                agent.isStopped = !travelling;
                float baseSpeed = activity == Activity.Chasing ? 3.8f : activity == Activity.Investigating ? 2.6f : 1.65f;
                // Angry villagers only hurry when they are after the butterfly.
                agent.speed = activity == Activity.Fleeing ? 5.2f :
                    travelling && activity != Activity.Walking ? baseSpeed * AngerSpeed : baseSpeed;
            }
            var tier = Anger ? Anger.Tier : AngerTier.Calm;
            bubble.text = activity switch
            {
                Activity.Investigating => tier >= AngerTier.Angry ? "Where are you?!" : "What was that?",
                Activity.Chasing => tier switch
                {
                    AngerTier.Furious => "I'll trap you!",
                    AngerTier.Angry => "Get the net!",
                    AngerTier.Annoyed => "Swat it!",
                    _ => "Hey!"
                },
                Activity.Fleeing => "Run!",
                Activity.Complaining => tier >= AngerTier.Angry ? "That butterfly again!" : "What a mess!",
                _ => ""
            };
            UpdateToolVisibility();
        }

        // ---------- Anger tools (swatter / net / trap) ----------

        private static AngerLevels Anger => AngerLevels.Instance;
        private static float AngerSpeed => Anger ? Mathf.Max(.1f, Anger.SpeedMultiplier) : 1f;
        private static bool CanUse(AngerTools tool) => Anger && Anger.Can(tool);
        private float HearingRadius => Anger ? Mathf.Max(hearingRadius, Anger.NoticeRadius) : hearingRadius;

        private ProximityKiller HeldTool()
        {
            if (CanUse(AngerTools.Net)) return net ? net : net = MakeTool<NetDeath>("Villager Net");
            if (CanUse(AngerTools.Swatter)) return swatter ? swatter : swatter = MakeTool<SwatterDeath>("Villager Swatter");
            return null;
        }

        private T MakeTool<T>(string toolName) where T : ProximityKiller
        {
            var go = new GameObject(toolName);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(.35f, 0f, .1f);
            var tool = go.AddComponent<T>(); // Awake applies the killer's defaults
            tool.autoHunt = false;           // the villager decides when to swing
            return tool;
        }

        // Only the tool the villager may use right now is shown. Never toggle mid-death: it would stop the kill animation.
        private void UpdateToolVisibility()
        {
            if (DeathManager.Instance && DeathManager.Instance.IsDying) return;
            bool useNet = CanUse(AngerTools.Net), useSwatter = !useNet && CanUse(AngerTools.Swatter);
            if (useNet && !net) HeldTool();
            if (useSwatter && !swatter) HeldTool();
            bool fleeing = CurrentActivity == Activity.Fleeing;
            if (net) net.gameObject.SetActive(useNet && !fleeing);
            if (swatter) swatter.gameObject.SetActive(useSwatter && !fleeing);
        }

        private void Swing()
        {
            swingAt = 0f;
            var tool = HeldTool();
            Vector3 offset = mess.transform.position - transform.position;
            bool inReach = offset.y < 2.4f && Vector3.ProjectOnPlane(offset, Vector3.up).sqrMagnitude < swingReach * swingReach;
            if (tool && inReach && CanSeeButterfly() && DeathManager.Instance && !DeathManager.Instance.IsDying)
            {
                DeathManager.Instance.Die(tool, mess.gameObject);
                SetActivity(Activity.Complaining, 3f);
                bubble.text = "Got it!";
                return;
            }
            SetActivity(Activity.Complaining, 2.4f);
            bubble.text = "Missed!";
        }

        private void TryPlaceTrap()
        {
            if (!CanUse(AngerTools.Trap) || Time.time < nextTrapAt || liveTraps >= maxTraps) return;
            Vector3 spot = mess.transform.position;
            spot.y = transform.position.y;
            if (!NavMesh.SamplePosition(spot, out var hit, 3f, NavMesh.AllAreas)) return;
            nextTrapAt = Time.time + trapCooldown;

            var go = new GameObject("Villager Zapper Trap");
            go.transform.position = hit.position;
            var trap = go.AddComponent<ZapperLampDeath>();
            trap.nightOnly = false;      // villager traps work in daylight too
            trap.lifetime = trapLifetime;
            liveTraps++;
            go.AddComponent<TrapCounter>().owner = this;
            bubble.text = "Trap set!";
        }

        private sealed class TrapCounter : MonoBehaviour
        {
            public VillagerAI owner;
            private void OnDestroy() { if (owner) owner.liveTraps--; }
        }

        /// <summary>Sets where a spawned villager works and rests.</summary>
        public void SetHome(Vector3 position) => workplace = restSpot = position;

        // A random walkable spot anywhere on the terrain; false when the NavMesh has none nearby.
        private bool RandomVillageSpot(out Vector3 spot)
        {
            spot = default;
            var terrain = Terrain.activeTerrain;
            if (!terrain) return false;
            Vector3 origin = terrain.transform.position, size = terrain.terrainData.size;
            for (int i = 0; i < 6; i++)
            {
                var p = origin + new Vector3(Random.value * size.x, 0f, Random.value * size.z);
                p.y = terrain.SampleHeight(p) + origin.y;
                // Only spots with a full walkable route from here (the NavMesh has cut-off islands).
                if (NavMesh.SamplePosition(p, out var hit, 6f, agent.areaMask) && NavMesh.CalculatePath(transform.position, hit.position, agent.areaMask, roamPath)
                    && roamPath.status == NavMeshPathStatus.PathComplete) { spot = hit.position; return true; }
            }
            return false;
        }

        private void BeginRoutine()
        {
            SetActivity(Activity.Walking, 12f);
            if (dailyRoutine)
            {
                if (dailyRoutine.TryDepart(agent, out float travelTime)) remaining = travelTime;
                else SetActivity(Activity.Idle, 2f);
                return;
            }

            Vector3 spot = restSpot;
            if (!nextWork)
            {
                if (roamVillage && Random.value < roamChance && RandomVillageSpot(out var far))
                {
                    spot = far;
                    // Long walks need longer than the default timeout (flat distance at stroll speed, with slack).
                    remaining = Mathf.Max(remaining, Vector3.ProjectOnPlane(far - transform.position, Vector3.up).magnitude / 1.65f * 1.5f + 4f);
                }
                else
                {
                    Vector2 r = Random.insideUnitCircle * wanderRadius;
                    spot += new Vector3(r.x, 0f, r.y);
                }
            }
            if (!WalkTo(nextWork ? workplace : spot) && !(!nextWork && WalkTo(restSpot)))
                SetActivity(Activity.Idle, 1f);
        }

        private bool WalkTo(Vector3 position)
        {
            position.y = transform.position.y;
            if (!NavMesh.SamplePosition(position, out var hit, 2f, agent.areaMask)) return false;
            target = hit.position;
            return agent.SetDestination(target);
        }

        // Flat distance: the agent's base offset must not stop a villager from ever arriving.
        private bool Arrived() => !agent.pathPending && Vector3.ProjectOnPlane(transform.position - target, Vector3.up).sqrMagnitude < .7f;

        private bool CanSeeButterfly()
        {
            if (!mess || (shelter && shelter.IsHidden)) return false;
            Vector3 offset = mess.transform.position - transform.position;
            if (offset.sqrMagnitude > chaseRadius * chaseRadius || offset.y > 4f) return false;
            if (!Physics.Linecast(transform.position + Vector3.up * 1.35f, mess.transform.position,
                    out var hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return true;
            return hit.transform.IsChildOf(mess.transform);
        }

        private void TurnTowards(Vector3 position)
        {
            Vector3 direction = Vector3.ProjectOnPlane(position - transform.position, Vector3.up);
            if (direction.sqrMagnitude > .1f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(direction), 240f * Time.deltaTime);
        }

        private float nextFootstep;

        private void Animate()
        {
            float speed = agent.velocity.magnitude;
            if (Live && speed > .4f && Time.time >= nextFootstep)
            {
                nextFootstep = Time.time + Mathf.Clamp(.9f / speed, .29f, .75f);
                AudioManager.Play(SoundCue.Footstep, transform.position, .22f, 1f, 16f);
            }
            if (expressiveRig)
            {
                bool startled = Time.time < startledUntil;
                int state = startled ? startleState : CurrentActivity switch
                {
                    Activity.Working => sortState,
                    Activity.Complaining => protestState,
                    _ => speed > .15f ? WalkState : WatchState
                };
                if (state != motion)
                {
                    animator.CrossFadeInFixedTime(state, startled ? .07f : .16f);
                    motion = state;
                }
                animator.speed = state == WalkState ? Mathf.Clamp(speed / 1.65f, .5f, 2f) : 1f;
                if (view) bubble.transform.rotation = view.transform.rotation;
                return;
            }
            float stride = Mathf.Sin(Time.time * 5.5f);
            float playback = speed > .12f ? Mathf.Clamp(speed / 1.65f, .45f, 2.1f) : 0f;
            animator.speed = Mathf.MoveTowards(animator.speed, playback, 5f * Time.deltaTime);
            float tilt = CurrentActivity == Activity.Working ? 7f + stride * 6f
                : CurrentActivity == Activity.Complaining ? -6f + stride * 5f : 0f;
            animator.transform.localRotation = Quaternion.Slerp(animator.transform.localRotation,
                modelRotation * Quaternion.Euler(tilt, 0f, 0f), 7f * Time.deltaTime);
            animator.transform.localPosition = modelPosition + Vector3.up * (.015f * Mathf.Sin(Time.time * 2.4f));
            if (view) bubble.transform.rotation = view.transform.rotation;
        }
    }
}
