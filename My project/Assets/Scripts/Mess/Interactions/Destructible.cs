using System.Collections.Generic;
using Amusnet.Audio;
using UnityEngine;

namespace Amusnet.Mess
{
    // Marks a house, tree or bridge that TNT can wreck. Blast() collapses everything whose bounds reach the blast radius.
    public sealed class Destructible : MonoBehaviour
    {
        public enum Kind { House, Tree, Bridge }

        [SerializeField] private Kind kind = Kind.House;

        private static readonly List<Destructible> all = new List<Destructible>();
        public static event System.Action<Destructible> Collapsed;

        private Bounds bounds;
        private Renderer[] renderers;
        private Collider[] colliders;
        private Vector3 startPos;
        private Quaternion startRot;
        private Vector3 fallAxis;
        private Vector3 fallDirection;
        private Vector3 goatImpactOrigin;
        private float t;
        private bool goatImpact;
        private bool houseFractured;

        public Kind Type => kind;
        public bool IsDestroyed { get; private set; }
        /// <summary>When set, goat stomps and TNT blasts leave this one standing (e.g. the orchard picker's tree).</summary>
        public bool Indestructible { get; set; }
        public Bounds Bounds => bounds;
        public static IReadOnlyList<Destructible> All => all;

        /// <summary>Marks this as destroyed (colliders off, Collapsed fired) without the built-in collapse, so a caller can animate it.</summary>
        public void Wash()
        {
            if (IsDestroyed) return;
            IsDestroyed = true;
            foreach (var c in colliders) if (c) c.enabled = false;
            Collapsed?.Invoke(this);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { all.Clear(); Collapsed = null; }

        private void Awake()
        {
            renderers = GetComponentsInChildren<Renderer>(true);
            colliders = GetComponentsInChildren<Collider>(true);
            bounds = new Bounds(transform.position, Vector3.zero);
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            startPos = transform.position;
            startRot = transform.rotation;
            all.Add(this);
            enabled = false; // only ticks while collapsing
        }

        private void OnDestroy() => all.Remove(this);

        public static void Blast(Vector3 origin, float radius, float power)
        {
            foreach (var d in all.ToArray())
            {
                if (!d || d.IsDestroyed || d.Indestructible || !d.gameObject.activeInHierarchy) continue; // hidden (burned down): nothing to blow up
                // Big things (bridges, houses) feel the blast across their whole footprint.
                if ((d.bounds.ClosestPoint(origin) - origin).sqrMagnitude <= radius * radius) d.Collapse(origin, power);
            }
        }

        internal static void Crush(UnityEngine.SceneManagement.Scene scene, Bounds[] contactAreas, int count)
        {
            for (int i = all.Count - 1; i >= 0; i--)
            {
                var target = all[i];
                if (!target || target.IsDestroyed || target.Indestructible || target.kind == Kind.House || target.kind == Kind.Bridge ||
                    !target.gameObject.activeInHierarchy || target.gameObject.scene != scene)
                    continue;

                for (int area = 0; area < count; area++)
                {
                    if (!target.bounds.Intersects(contactAreas[area]))
                        continue;
                    target.Collapse(contactAreas[area].center, 28f);
                    break;
                }
            }
        }

        internal bool BlocksGoat => gameObject.activeInHierarchy && (!IsDestroyed || (goatImpact && !houseFractured));

        internal static Destructible FindBlockingHouse(UnityEngine.SceneManagement.Scene scene,
            Bounds[] contactAreas, int count, Vector3 goatPosition)
        {
            Destructible nearestHouse = null;
            float nearestDistance = float.PositiveInfinity;
            foreach (Destructible target in all)
            {
                if (!target || target.kind != Kind.House || target.gameObject.scene != scene || !target.BlocksGoat)
                    continue;

                float distance = (target.bounds.ClosestPoint(goatPosition) - goatPosition).sqrMagnitude;
                if (distance >= nearestDistance)
                    continue;

                for (int area = 0; area < count; area++)
                {
                    if (!target.bounds.Intersects(contactAreas[area]))
                        continue;
                    nearestHouse = target;
                    nearestDistance = distance;
                    break;
                }
            }
            return nearestHouse;
        }

        internal Vector3 GoatImpactTarget => bounds.center;

        internal void CollapseFromGoat(Vector3 origin)
        {
            if (IsDestroyed || !gameObject.activeInHierarchy)
                return;
            goatImpact = true;
            goatImpactOrigin = origin;
            Collapse(origin, 34f);
        }

        private void Collapse(Vector3 origin, float power)
        {
            IsDestroyed = true;
            enabled = true;
            t = 0f;
            foreach (var c in colliders) if (c) c.enabled = false;
            var away = transform.position - origin; away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = Vector3.right;
            fallDirection = away.normalized;
            fallAxis = Vector3.Cross(Vector3.up, fallDirection);
            if (goatImpact)
            {
                Collapsed?.Invoke(this);
                return;
            }
            Material mat = null;
            foreach (var r in renderers) if (r && r.sharedMaterial) { mat = r.sharedMaterial; break; }
            int n = kind == Kind.Tree ? 4 : kind == Kind.Bridge ? 14 : 16;
            AudioManager.Play(kind == Kind.Tree ? SoundCue.Branch : SoundCue.Wood, bounds.center, .36f, .83f, 32f);
            BlastFx.Debris(bounds, mat, n, origin, power * (kind == Kind.Tree ? 0.5f : 1f), kind == Kind.Tree ? 10f : 30f);
            Collapsed?.Invoke(this);
        }

        private void Update()
        {
            t += Time.deltaTime;
            if (goatImpact)
            {
                AnimateGoatHouse(t);
                return;
            }

            float h = Mathf.Max(1f, bounds.size.y);
            switch (kind)
            {
                case Kind.Tree:
                    // Topples away from the blast.
                    transform.rotation = Quaternion.AngleAxis(Mathf.Clamp01(t / 1.1f) * Mathf.Clamp01(t / 1.1f) * 86f, fallAxis) * startRot;
                    if (t > 6f) { foreach (var r in renderers) if (r) r.enabled = false; enabled = false; }
                    break;
                case Kind.Bridge:
                    transform.rotation = Quaternion.AngleAxis(Mathf.Min(t, 2f) * 5f, transform.right) * startRot;
                    transform.position = startPos + Vector3.down * (Mathf.Clamp01((t - 0.3f) / 2.5f) * 3f) + Random.insideUnitSphere * (t < 0.6f ? 0.05f : 0f);
                    if (t > 3f) { foreach (var r in renderers) if (r) r.enabled = false; enabled = false; }
                    break;
                default:
                    // Houses shudder, then slump into the ground.
                    float sink = Mathf.Clamp01((t - 0.35f) / 1.6f);
                    transform.position = startPos + Vector3.down * (sink * sink * h * 0.95f) + (t < 0.5f ? Random.insideUnitSphere * 0.08f : Vector3.zero);
                    transform.rotation = Quaternion.AngleAxis(sink * 7f, fallAxis) * startRot;
                    if (t > 2.2f) { foreach (var r in renderers) if (r) r.enabled = false; enabled = false; }
                    break;
            }
        }

        private void AnimateGoatHouse(float elapsed)
        {
            if (houseFractured)
                return;

            const float buckleTime = 0.38f;
            float buckle = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / buckleTime));
            float recoil = Mathf.Sin(elapsed * 48f) * (1f - buckle);
            float height = Mathf.Max(1f, bounds.size.y);
            transform.SetPositionAndRotation(
                startPos + fallDirection * (height * 0.08f * buckle + 0.10f * recoil) -
                    Vector3.up * (height * 0.06f * buckle),
                Quaternion.AngleAxis(25f * buckle + 3f * recoil, fallAxis) * startRot);

            if (elapsed < buckleTime)
                return;

            houseFractured = true;
            BlastFx.HouseBreak(renderers, bounds, goatImpactOrigin, fallDirection, gameObject.scene);
            foreach (Renderer renderer in renderers)
                if (renderer) renderer.enabled = false;
            enabled = false;
        }

    }
}
