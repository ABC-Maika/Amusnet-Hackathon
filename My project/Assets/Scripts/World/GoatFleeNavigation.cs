using UnityEngine;
using UnityEngine.AI;

namespace Amusnet.World
{
    internal sealed class GoatFleeNavigation
    {
        private static readonly float[] EscapeAngles = { 0f, -35f, 35f, -70f, 70f, -105f, 105f, 180f };
        private readonly NavMeshPath candidate = new();
        private readonly Vector3[] corners = new Vector3[64];
        private float nextRepath;

        internal bool Update(NavMeshAgent agent, bool canFlee, bool alreadyFleeing)
        {
            var quest = MutantGoatQuest.GetActive(agent.gameObject.scene);
            if (!quest || !agent.isActiveAndEnabled)
                return false;

            Vector3 from = agent.transform.position;
            bool insideCrater = quest.IsCraterAt(from);
            if (insideCrater)
                TryLeaveFreshCrater(agent, quest, from);

            if (!agent.isOnNavMesh)
                return false;

            from = agent.nextPosition;
            bool avoidingCrater = agent.hasPath && !agent.pathPending && CraterAlong(quest, from,
                Vector3.MoveTowards(from, agent.steeringTarget, 2.25f));
            bool fleeing = canFlee && quest.IsGoatNear(from, alreadyFleeing);
            if (!fleeing && !insideCrater && !avoidingCrater)
                return false;

            // Stuck in a crater: re-plan on the usual throttle, not every frame (each plan is dozens of NavMesh queries).
            if (!alreadyFleeing || avoidingCrater)
            {
                agent.ResetPath();
                nextRepath = 0f;
            }
            else if (insideCrater && Time.time >= nextRepath) agent.ResetPath();

            if (Time.time >= nextRepath)
            {
                agent.isStopped = false;
                if (!RouteAway(agent, quest, from) && !agent.hasPath)
                    agent.isStopped = true;
                nextRepath = Time.time + 0.45f;
            }

            return true;
        }

        private bool RouteAway(NavMeshAgent agent, MutantGoatQuest quest, Vector3 from)
        {
            Vector3 away = AwayFromGoat(quest, from);
            var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
            for (int range = 18; range >= 6; range -= 6)
            {
                foreach (float angle in EscapeAngles)
                {
                    Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * away;
                    if (!NavMesh.SamplePosition(from + direction * range, out var hit, 2.25f, filter) ||
                        Vector3.Dot(hit.position - from, away) < -0.5f ||
                        !agent.CalculatePath(hit.position, candidate) || candidate.status != NavMeshPathStatus.PathComplete)
                        continue;

                    int count = candidate.GetCornersNonAlloc(corners);
                    if (count == 0 || count == corners.Length)
                        continue;

                    bool safe = true;
                    Vector3 previous = from;
                    for (int i = 0; i < count && safe; i++)
                    {
                        safe = !CraterAlong(quest, previous, corners[i]);
                        previous = corners[i];
                    }
                    if (safe && agent.SetPath(candidate))
                        return true;
                }
            }

            return false;
        }

        private static void TryLeaveFreshCrater(NavMeshAgent agent, MutantGoatQuest quest, Vector3 from)
        {
            var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
            Vector3 away = AwayFromGoat(quest, from);
            for (int range = 1; range <= 7; range++)
            {
                foreach (float angle in EscapeAngles)
                {
                    Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * away;
                    if (NavMesh.SamplePosition(from + direction * range, out var hit, 0.8f, filter) &&
                        !quest.IsCraterAt(hit.position) && agent.Warp(hit.position))
                        return;
                }
            }
        }

        internal static bool TryRunOnFoot(Transform actor, MutantGoatQuest quest, ref Vector3 destination,
            ref bool hasDestination, float speed)
        {
            Vector3 from = actor.position;
            Vector3 next = Vector3.MoveTowards(from, destination, speed * Time.deltaTime);
            bool needsRoute = !hasDestination || (destination - from).sqrMagnitude < 0.25f ||
                CraterAlong(quest, from, next);
            if (needsRoute)
            {
                hasDestination = false;
                Vector3 away = AwayFromGoat(quest, from);
                bool inCrater = quest.IsCraterAt(from);
                for (int range = inCrater ? 1 : 8; inCrater ? range <= 7 : range >= 2; range += inCrater ? 1 : -3)
                {
                    foreach (float angle in EscapeAngles)
                    {
                        Vector3 end = from + Quaternion.AngleAxis(angle, Vector3.up) * away * range;
                        if (!quest.TryGetSafeGround(end, out var safe) ||
                            Physics.Linecast(from + Vector3.up * 0.8f, safe + Vector3.up * 0.8f,
                                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                            (!inCrater && CraterAlong(quest, from, safe)))
                            continue;

                        if (inCrater)
                        {
                            actor.position = safe;
                            return false;
                        }
                        destination = safe;
                        hasDestination = true;
                        break;
                    }
                    if (hasDestination) break;
                }
                if (!hasDestination)
                    return false;
            }

            Vector3 move = Vector3.MoveTowards(actor.position, destination, speed * Time.deltaTime);
            if (!quest.TryGetSafeGround(move, out var grounded))
                return false;
            Vector3 heading = Vector3.ProjectOnPlane(destination - actor.position, Vector3.up);
            actor.rotation = Quaternion.RotateTowards(actor.rotation, Quaternion.LookRotation(heading), 580f * Time.deltaTime);
            actor.position = grounded;
            return true;
        }

        private static bool CraterAlong(MutantGoatQuest quest, Vector3 from, Vector3 to)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(from, to) / 0.65f));
            for (int i = 1; i <= steps; i++)
                if (quest.IsCraterAt(Vector3.Lerp(from, to, i / (float)steps)))
                    return true;
            return false;
        }

        private static Vector3 AwayFromGoat(MutantGoatQuest quest, Vector3 point)
        {
            Vector3 away = Vector3.ProjectOnPlane(point - quest.GoatPosition, Vector3.up);
            return away.sqrMagnitude > 0.01f ? away.normalized : Vector3.forward;
        }
    }
}
