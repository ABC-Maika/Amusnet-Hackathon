using System;
using System.Collections.Generic;
using Amusnet.Mess;
using Amusnet.World;
using UnityEngine;
using UnityEngine.UI;

namespace Butterfly.UI
{
    /// <summary>
    /// Fortnite-style indicators: a ring of small chevrons around the middle of the screen, each pointing at a nearby task
    /// (the TNT cart, a boat to cut loose, a bridge to blast, the fountain rescue). Closer tasks are brighter and bigger;
    /// only the nearest few show. Other scripts can add their own with TaskPointers.Add.
    /// </summary>
    public sealed class TaskPointers : MonoBehaviour
    {
        sealed class Entry
        {
            public Func<Vector3?> where;   // null when the task is not available
            public Color color;
            public float dist;
            public Vector3 at;
            public bool overhead;
            public bool always;   // shown at any distance
        }

        [SerializeField, Min(1f)] float range = 40f;
        [SerializeField, Min(1)] int maxShown = 8;
        [SerializeField, Range(0.05f, 0.4f), Tooltip("Ring radius as a fraction of the screen height.")] float ringRadius = 0.2f;
        [Serializable]
        sealed class PointerView
        {
            public Image badge, rim, chevron;
        }

        [SerializeField] RectTransform root;
        [SerializeField] PointerView[] pointers;

        static readonly List<Entry> Extra = new();
        readonly List<Entry> entries = new();
        readonly List<Entry> visible = new();
        ButterflyController player;
        Camera cam;
        float rescanAt;

        /// <summary>Points at a task while where() returns a position; return null when the task is done or unavailable.</summary>
        public static void Add(Func<Vector3?> where, Color color, bool always = false) => Extra.Add(new Entry { where = where, color = color, always = always });

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Extra.Clear();

        void Start()
        {
            player = FindAnyObjectByType<ButterflyController>();
            Rescan();
        }

        // Finds the tasks in the loaded scenes. Cheap, and repeated so late-spawned ones are picked up.
        void Rescan()
        {
            rescanAt = Time.unscaledTime + 5f;
            entries.Clear();

            foreach (var cart in FindObjectsByType<TntCart>(FindObjectsSortMode.None))
            {
                var t = cart;
                Track(() => t && t.IsRoaming ? t.transform.position : null, new Color(1f, .6f, .15f));
            }
            foreach (var boat in FindObjectsByType<BoatDrift>(FindObjectsSortMode.None))
            {
                var b = boat;
                Track(() => b && b.Hull && b.Hull.gameObject.activeInHierarchy && b.CanBeCut ? b.Hull.position : null, new Color(.35f, .75f, 1f));
            }
            foreach (var d in FindObjectsByType<Destructible>(FindObjectsSortMode.None))
            {
                if (d.Type != Destructible.Kind.Bridge) continue;
                var br = d;
                Track(() => br && !br.IsDestroyed ? br.transform.position : null, new Color(.95f, .85f, .5f));
            }
            foreach (var f in FindObjectsByType<FountainRescue>(FindObjectsSortMode.None))
            {
                var fr = f;
                Track(() => fr && fr.CanInteract ? fr.GirlPointerPosition : null, new Color(.5f, 1f, .85f), overhead: true);
            }
            foreach (var laundry in FindObjectsByType<GoatLaundryPreview>())
            {
                var goat = laundry;
                Track(() => goat ? goat.GoatPointerPosition : null, new Color(.84f, .53f, 1f), overhead: true);
            }
            foreach (var e in Extra) Track(e.where, e.color, always: e.always);
        }

        void Track(Func<Vector3?> where, Color color, bool overhead = false, bool always = false)
        {
            entries.Add(new Entry { where = where, color = color, overhead = overhead, always = always });
        }

        void LateUpdate()
        {
            if (!root) return;
            if (Time.unscaledTime >= rescanAt) Rescan();
            if (!cam || !cam.isActiveAndEnabled) cam = Camera.main;
            if (!player || !player.gameObject.activeInHierarchy) player = FindAnyObjectByType<ButterflyController>();
            bool live = GameSettings.TaskArrows && player && cam && !player.InGoatCinematic && (!GameFlow.Instance || GameFlow.Instance.IsRunning);

            visible.Clear();
            foreach (var pointer in pointers) pointer.badge.gameObject.SetActive(false);
            foreach (var e in entries)
            {
                if (!live) continue;
                var p = e.where();
                if (p == null) continue;
                e.at = p.Value;
                e.dist = (e.at - player.transform.position).magnitude;
                if (e.always || e.dist <= range) visible.Add(e);
            }
            if (visible.Count == 0)
                return;
            visible.Sort((a, b) => a.dist.CompareTo(b.dist));

            float radius = ringRadius * Screen.height / root.lossyScale.y;
            var fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            var right = Vector3.ProjectOnPlane(cam.transform.right, Vector3.up).normalized;
            int directionalCount = 0, used = 0;
            foreach (var e in visible)
            {
                float near = 1f - Mathf.Clamp01(e.dist / range);
                if (used == pointers.Length) break;
                var pointer = pointers[used];
                var rt = pointer.badge.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(.5f, .5f);
                if (e.overhead && TryGetOverheadPosition(e.at, out Vector2 position))
                {
                    rt.anchoredPosition = position;
                    rt.localRotation = Quaternion.Euler(0f, 0f, 180f);
                }
                else
                {
                    if (directionalCount >= maxShown) continue;
                    var off = e.at - player.transform.position;
                    float x = Vector3.Dot(off, right), z = Vector3.Dot(off, fwd);
                    if (x * x + z * z < 0.0001f) continue;
                    float ang = Mathf.Atan2(x, z);
                    rt.anchoredPosition = new Vector2(Mathf.Sin(ang), Mathf.Cos(ang)) * radius;
                    rt.localRotation = Quaternion.Euler(0f, 0f, -ang * Mathf.Rad2Deg);
                    directionalCount++;
                }
                rt.localScale = Vector3.one * Mathf.Lerp(.7f, 1.25f, near);
                var col = e.color; col.a = Mathf.Lerp(.5f, 1f, near);
                pointer.chevron.color = col;
                pointer.rim.color = col;
                pointer.badge.color = new Color(.05f, .07f, .1f, Mathf.Lerp(.55f, .85f, near));
                pointer.badge.gameObject.SetActive(true);
                used++;
            }
        }

        bool TryGetOverheadPosition(Vector3 world, out Vector2 position)
        {
            position = default;
            Vector3 screen = cam.WorldToScreenPoint(world);
            if (screen.z <= 0f || screen.x < 16f || screen.x > Screen.width - 16f ||
                screen.y < 16f || screen.y > Screen.height - 16f)
                return false;

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, null, out position))
                return false;
            position -= root.rect.center;
            return true;
        }
    }
}
