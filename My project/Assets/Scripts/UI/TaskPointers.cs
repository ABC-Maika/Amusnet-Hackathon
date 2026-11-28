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
            public Image icon;      // dark badge; the whole pointer is moved, rotated and scaled through it
            public Image chevron;
            public Image ring;
            public float dist;
            public Vector3 at;
            public bool overhead;
        }

        [SerializeField, Min(1f)] float range = 40f;
        [SerializeField, Min(1)] int maxShown = 8;
        [SerializeField, Range(0.05f, 0.4f), Tooltip("Ring radius as a fraction of the screen height.")] float ringRadius = 0.2f;
        [SerializeField] float iconSize = 26f;

        static readonly List<Entry> Extra = new();
        readonly List<Entry> entries = new();
        readonly List<Entry> visible = new();
        ButterflyController player;
        Camera cam;
        RectTransform root;
        Sprite chevron, disc, ringSprite;
        float rescanAt;

        /// <summary>Points at a task while where() returns a position; return null when the task is done or unavailable.</summary>
        public static void Add(Func<Vector3?> where, Color color) => Extra.Add(new Entry { where = where, color = color });

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Extra.Clear();

        void Start()
        {
            player = FindAnyObjectByType<ButterflyController>();
            chevron = MakeChevron();
            disc = MakeDisc(false);
            ringSprite = MakeDisc(true);

            var canvasGo = new GameObject("Task Pointer Canvas");
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            root = canvasGo.GetComponent<RectTransform>();
            Rescan();
        }

        // Finds the tasks in the loaded scenes. Cheap, and repeated so late-spawned ones are picked up.
        void Rescan()
        {
            rescanAt = Time.unscaledTime + 5f;
            foreach (var e in entries) if (e.icon) Destroy(e.icon.gameObject);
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
            foreach (var e in Extra) Track(e.where, e.color);
        }

        void Track(Func<Vector3?> where, Color color, bool overhead = false)
        {
            // Fortnite-style badge: dark disc, thin tinted rim, chevron on top.
            var go = new GameObject("Pointer", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(root, false);
            var bg = go.GetComponent<Image>();
            bg.sprite = disc;
            bg.color = new Color(.05f, .07f, .1f, .75f);
            bg.raycastTarget = false;
            go.SetActive(false);
            ((RectTransform)go.transform).sizeDelta = Vector2.one * iconSize * 1.7f;
            var rim = Layer(go.transform, "Rim", ringSprite, iconSize * 1.7f);
            var arrow = Layer(go.transform, "Chevron", chevron, iconSize);
            entries.Add(new Entry { where = where, color = color, overhead = overhead, icon = bg, ring = rim, chevron = arrow });
        }

        static Image Layer(Transform parent, string name, Sprite sprite, float size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;
            ((RectTransform)go.transform).sizeDelta = Vector2.one * size;
            return img;
        }

        void LateUpdate()
        {
            if (!root) return;
            if (Time.unscaledTime >= rescanAt) Rescan();
            if (!cam || !cam.isActiveAndEnabled) cam = Camera.main;
            if (!player || !player.gameObject.activeInHierarchy) player = FindAnyObjectByType<ButterflyController>();
            bool live = GameSettings.TaskArrows && player && cam && !player.InGoatCinematic && (!GameFlow.Instance || GameFlow.Instance.IsRunning);

            visible.Clear();
            foreach (var e in entries)
            {
                e.icon.gameObject.SetActive(false);
                if (!live) continue;
                var p = e.where();
                if (p == null) continue;
                e.at = p.Value;
                e.dist = (e.at - player.transform.position).magnitude;
                if (e.dist <= range) visible.Add(e);
            }
            if (visible.Count == 0)
                return;
            visible.Sort((a, b) => a.dist.CompareTo(b.dist));

            float radius = ringRadius * Screen.height / root.lossyScale.y;
            var fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            var right = Vector3.ProjectOnPlane(cam.transform.right, Vector3.up).normalized;
            int directionalCount = 0;
            foreach (var e in visible)
            {
                float near = 1f - Mathf.Clamp01(e.dist / range);
                var rt = (RectTransform)e.icon.transform;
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
                e.chevron.color = col;
                e.ring.color = col;
                e.icon.color = new Color(.05f, .07f, .1f, Mathf.Lerp(.55f, .85f, near));
                e.icon.gameObject.SetActive(true);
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

        // A small upward-pointing chevron with soft edges, drawn once.
        static Sprite MakeChevron()
        {
            const int n = 64;
            var poly = new[] { new Vector2(0f, .9f), new Vector2(.8f, -.8f), new Vector2(0f, -.3f), new Vector2(-.8f, -.8f) };
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int hit = 0;
                    for (int sy = 0; sy < 3; sy++)
                        for (int sx = 0; sx < 3; sx++)
                        {
                            var p = new Vector2((x + (sx + .5f) / 3f) / n * 2f - 1f, (y + (sy + .5f) / 3f) / n * 2f - 1f);
                            if (Inside(poly, p)) hit++;
                        }
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, hit / 9f));
                }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(.5f, .5f), 100f);
        }

        // A soft-edged disc, or just its thin rim.
        static Sprite MakeDisc(bool rimOnly)
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = new Vector2(x + .5f - n / 2f, y + .5f - n / 2f).magnitude / (n / 2f);
                    float a = Mathf.Clamp01((1f - d) * n / 2f);                                   // outer edge
                    if (rimOnly) a = Mathf.Min(a, Mathf.Clamp01((d - .86f) * n / 2f));            // keep only the outer ring
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(.5f, .5f), 100f);
        }

        static bool Inside(Vector2[] poly, Vector2 p)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if ((poly[i].y > p.y) != (poly[j].y > p.y) &&
                    p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                    inside = !inside;
            return inside;
        }
    }
}
