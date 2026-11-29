using System;
using System.Collections.Generic;
using Amusnet.Mess;
using Butterfly.UI;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Amusnet.World
{
    /// <summary>
    /// The campfire ending: once the cottage is burning, flaming planks fly out of it and land on other houses,
    /// which catch fire and throw planks of their own, until the whole village burns.
    /// All visuals (house fires, flying planks) are objects placed in the scene; this script only drives them.
    /// </summary>
    public sealed class VillageFireSpread : MonoBehaviour
    {
        [Serializable]
        public sealed class House
        {
            public Transform building;
            [Tooltip("Inactive object holding this house's flames; switched on when the house catches fire.")]
            public GameObject fire;
            [NonSerialized] public bool burning, claimed;
            [NonSerialized] public float age, nextLaunch;
            [NonSerialized] public Vector3 top;
            [NonSerialized] public Renderer[] renderers;
            [NonSerialized] public Vector3 fireScale;
        }

        sealed class Flight
        {
            public Transform plank;
            public Vector3 from, to;
            public float t, duration, height;
            public House target;
        }

        public const string VillageTask = "campfire_village";

        [SerializeField] List<House> houses = new();
        [Tooltip("Pre-placed inactive flaming planks that get thrown from house to house.")]
        [SerializeField] List<Transform> planks = new();
        [SerializeField] float launchEveryMin = 1.6f, launchEveryMax = 3.2f;
        [SerializeField] float plankSpeed = 16f;
        [SerializeField] float flameRampSeconds = 2.5f;
        [SerializeField] float charSeconds = 14f;
        [SerializeField] float finishDelay = 5f;
        [SerializeField] int messPoints = 120;

        readonly List<Flight> flights = new();
        readonly List<Transform> freePlanks = new();
        MaterialPropertyBlock block;
        readonly Dictionary<Renderer, Color> baseColors = new();
        Vector3 origin;
        float originUntil, originNext;
        int total, burningCount;
        bool begun, finished, doused;
        float allBurningAt = -1f;

        public bool Begun => begun;

        void Awake()
        {
            block = new MaterialPropertyBlock();
            foreach (var h in houses)
            {
                if (h.fire) h.fire.SetActive(false);
                if (!h.building) continue;
                h.renderers = h.building.GetComponentsInChildren<Renderer>();
                var b = new Bounds(h.building.position, Vector3.zero);
                foreach (var r in h.renderers) b.Encapsulate(r.bounds);
                h.top = new Vector3(b.center.x, b.max.y, b.center.z);
                if (h.fire) h.fireScale = h.fire.transform.localScale;
            }
            foreach (var p in planks)
                if (p) { p.gameObject.SetActive(false); freePlanks.Add(p); }
        }

        /// <summary>The cottage is on fire: start throwing planks from <paramref name="from"/> for a while.</summary>
        public void Begin(Vector3 from)
        {
            if (begun) return;
            begun = true;
            origin = from;
            originUntil = Time.time + 25f;
            originNext = Time.time + 0.5f;
            total = houses.FindAll(h => h.building && h.building.gameObject.activeInHierarchy && h.fire).Count;
            TaskPanel.Set(VillageTask, "The whole village is burning", 0, Mathf.Max(1, total));
        }

        void Update()
        {
            if (!begun) return;
            // The tsunami puts out every fire its water reaches (also after the fire ending, when the village burns on);
            // once nothing is left burning, the fire is over.
            foreach (var h in houses)
                if (h.burning && BeaverFinale.Flooded(h.top)) Douse(h);
            if (finished) return;
            float dt = Time.deltaTime;

            if (BeaverFinale.Flooded(origin)) originUntil = 0f;
            if (doused && burningCount == 0 && flights.Count == 0 && Time.time >= originUntil)
            {
                finished = true;
                TaskPanel.Remove(VillageTask);
                return;
            }

            if (Time.time < originUntil && Time.time >= originNext)
            {
                originNext = Time.time + Random.Range(launchEveryMin, launchEveryMax) * 0.7f;
                Launch(origin, null);
            }

            foreach (var h in houses)
            {
                if (!h.burning) continue;
                h.age += dt;
                Ramp(h);
                if (h.age >= h.nextLaunch)
                {
                    h.nextLaunch = h.age + Random.Range(launchEveryMin, launchEveryMax);
                    Launch(h.top, h);
                }
            }

            for (int i = flights.Count - 1; i >= 0; i--)
            {
                var f = flights[i];
                f.t += dt / f.duration;
                float k = Mathf.Clamp01(f.t);
                f.plank.position = Vector3.Lerp(f.from, f.to, k) + Vector3.up * (f.height * 4f * k * (1f - k));
                f.plank.Rotate(Vector3.right, 540f * dt, Space.Self);
                if (f.t < 1f) continue;
                f.plank.gameObject.SetActive(false);
                freePlanks.Add(f.plank);
                flights.RemoveAt(i);
                Ignite(f.target);
            }

            if (total > 0 && burningCount >= total)
            {
                if (allBurningAt < 0f) allBurningAt = Time.time;
                else if (Time.time - allBurningAt >= finishDelay) Finish();
            }
        }

        void Launch(Vector3 from, House source)
        {
            if (freePlanks.Count == 0) return;
            House best = null; float bestScore = float.MaxValue;
            foreach (var h in houses)
            {
                if (h.burning || h.claimed || !h.fire || !h.building || !h.building.gameObject.activeInHierarchy || BeaverFinale.Flooded(h.top)) continue;
                // Prefer near houses, with a little randomness so the fire does not creep in a straight line.
                float score = (h.top - from).magnitude * Random.Range(0.8f, 1.5f);
                if (score < bestScore) { bestScore = score; best = h; }
            }
            if (best == null) return;
            best.claimed = true;
            var plank = freePlanks[freePlanks.Count - 1];
            freePlanks.RemoveAt(freePlanks.Count - 1);
            float dist = Vector3.Distance(from, best.top);
            plank.position = from;
            plank.gameObject.SetActive(true);
            flights.Add(new Flight
            {
                plank = plank, from = from, to = best.top + Vector3.down * 1.2f, target = best,
                duration = Mathf.Max(0.8f, dist / plankSpeed), height = Mathf.Clamp(3f + dist * 0.18f, 3f, 14f)
            });
        }

        void Ignite(House h)
        {
            if (h == null || h.burning) return;
            if (BeaverFinale.Flooded(h.top)) return; // the plank lands in the water
            h.burning = true;
            h.age = 0f;
            h.nextLaunch = Random.Range(0.5f, launchEveryMax);
            h.fire.transform.localScale = h.fireScale * 0.2f;
            h.fire.SetActive(true);
            burningCount++;
            TaskPanel.Progress(VillageTask, burningCount);
        }

        // The flood reaches a burning house: its flames go out with a hiss of spray, and it is never set alight again.
        void Douse(House h)
        {
            h.burning = false;
            h.claimed = true;
            h.fire.SetActive(false);
            BlastFx.Splash(h.top, 6f);
            burningCount--;
            total--;
            doused = true;
        }

        // Flames swell in, the walls char.
        void Ramp(House h)
        {
            float grow = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(h.age / flameRampSeconds));
            if (grow < 1f) h.fire.transform.localScale = h.fireScale * Mathf.Lerp(0.2f, 1f, grow);
            if (h.age > charSeconds + 1f) return; // fully charred
            float amount = Mathf.SmoothStep(0f, 0.92f, Mathf.Clamp01(h.age / charSeconds));
            foreach (var r in h.renderers)
            {
                if (!r || !r.sharedMaterial) continue;
                var m = r.sharedMaterial;
                string prop = m.HasProperty("_BaseColor") ? "_BaseColor" : "_Color";
                if (!m.HasProperty(prop)) continue;
                if (!baseColors.TryGetValue(r, out var c)) baseColors[r] = c = m.GetColor(prop);
                r.GetPropertyBlock(block);
                block.SetColor(prop, Color.Lerp(c, new Color(0.1f, 0.075f, 0.055f), amount));
                r.SetPropertyBlock(block);
            }
        }

        void Finish()
        {
            finished = true;
            EndingProgress.MarkDone(EndingProgress.Fire);
            TaskPanel.Complete(VillageTask);
            var mess = FindAnyObjectByType<MessManager>();
            if (mess) mess.AddMess(messPoints);
        }
    }
}
