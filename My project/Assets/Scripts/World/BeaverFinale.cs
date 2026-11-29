using System;
using System.Collections;
using System.Collections.Generic;
using Amusnet.Mess;
using Amusnet.NPC;
using Butterfly.UI;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Amusnet.World
{
    /// <summary>
    /// Finale. The first bridge blast makes the two border mountains slide apart and the hills behind them sink, opening a pass to a
    /// valley where beavers keep a dam holding back a raised lake. When the butterfly sees the beavers a cutscene takes over: the dam
    /// strains and bursts, a 30 m tsunami rises out of the lake, tears through the pass and sweeps the village (houses, trees, bridges,
    /// boats and carts are picked up, tumbled and broken apart), and the village is left flooded for good.
    /// Any art slot left empty falls back to a simple placeholder shape.
    /// </summary>
    public sealed class BeaverFinale : MonoBehaviour
    {
        enum Phase { Closed, Opening, Waiting, Cutscene, Flooded }

        [Header("Art (leave empty for placeholders)")]
        [SerializeField] GameObject beaverPrefab;
        [SerializeField, Tooltip("Intact dam; each direct child is one chunk that breaks off. 28 m wide along local X.")] GameObject damPrefab;
        [SerializeField] GameObject lodgePrefab;
        [SerializeField, Tooltip("Unused: the tsunami is now built in code (see StartWave). Kept so the scene reference survives.")] GameObject wavePrefab;
        [SerializeField] GameObject waterfallPrefab;
        [SerializeField] Material waterMaterial;
        [SerializeField] Material pondMaterial;
        [SerializeField] Material floodMaterial;
        [SerializeField] GameObject explosionFx, sprayFx, impactFx;
        [SerializeField] AudioClip revealClip, explosionClip, crackClip, creakClip, rumbleClip, crashClip, rushLoop, squeakClip, chatterClip;

        [Header("Valley dressing")]
        [SerializeField] GameObject[] treePrefabs;
        [SerializeField] GameObject[] reedPrefabs;
        [SerializeField] GameObject[] stumpPrefabs;
        [SerializeField] GameObject lilyPrefab;
        [SerializeField] GameObject bankPrefab;
        [SerializeField, Tooltip("Wreckage that floats away from smashed houses.")] GameObject[] debrisPrefabs;

        [Header("Valley (east of the map)")]
        [SerializeField] Vector3 damPosition = new Vector3(215f, -0.8f, -19f);
        [SerializeField, Tooltip("Dam and beaver scale. The art is 28 x 5 m and 1.2 m long beavers.")] float damScale = 1.6f;
        [SerializeField] float beaverScale = 2f;
        [SerializeField] int beaverCount = 6;
        [SerializeField] float mapMaxX = 330f;
        [SerializeField, Tooltip("How far the two border mountains slide apart.")] float mountainSlide = 38f;

        [Header("Sequence")]
        [SerializeField, Tooltip("Cutscene starts when the butterfly is this close to the beavers and looking at them.")] float revealDistance = 120f;
        [SerializeField] float tsunamiSpeed = 30f;
        [SerializeField] float tsunamiHeight = 30f;
        [SerializeField, Tooltip("Height of the permanent flood surface.")] float floodHeight = 6f;
        [SerializeField] float westEdge = -130f;

        Phase phase;
        Transform valley, dam, wave, flood, lake, waterfall;
        Renderer waveRenderer;
        Material water, grass, rock, mud, fur;
        readonly List<Beaver> beavers = new();
        readonly List<Transform> chunks = new();
        readonly List<Transform> valleyTrees = new();
        readonly List<Transform> lilies = new();
        float lakeTop, waveAge, waveSpeedNow, floodTop, shake, baseRumble;
        bool waveActive, waveDone;
        AudioSource rush;

        float DamWidth => 28f * damScale;
        float Floor => damPosition.y;
        Vector3 BeaverCentre => damPosition + new Vector3(-7f, 1.5f, 0f);
        float FrontX => waveRenderer ? waveRenderer.bounds.min.x : wave ? wave.position.x : float.MaxValue;
        float WaveHeightNow => wave ? waveH : 0f;

        // The tsunami is a mesh built here: a cross-section (long back slope, crest, overhanging lip, steep face) swept across
        // the valley, rebuilt every frame so it can grow, ripple and foam. Opaque, vertex-coloured; spray comes from emitters.
        const float WaveSpan = 240f;
        const int WaveCols = 72, BackRows = 20;
        // Crest, lip and face as (behind the front, up) in fractions of the height, plus how foamy each row is.
        static readonly Vector3[] WaveFace =
        {
            new(.20f, .995f, .35f), new(.09f, 1f, .8f), new(-.03f, .975f, 1f), new(-.12f, .92f, .95f), new(-.18f, .84f, .8f),
            new(-.205f, .76f, .6f), new(-.17f, .70f, .2f), new(-.09f, .665f, .06f), new(-.01f, .62f, .03f),
            new(.03f, .52f, .03f), new(.035f, .40f, .05f), new(.01f, .28f, .1f), new(-.04f, .16f, .3f), new(-.11f, .06f, .75f), new(-.18f, -.06f, .95f),
        };
        Mesh waveMesh;
        Vector3[] waveVerts;
        Color[] waveCols;
        float waveH;
        readonly List<(ParticleSystem ps, float rate)> waveFx = new();

        enum BeaverMode { Gnaw, Walk, Slap, Panic }

        sealed class Beaver
        {
            public Transform t;
            public Animator anim;
            public Vector3 home, away;
            public BeaverMode mode;
            public float phase;
        }

        // Something the wave picked up: tumbles along with the wave, then floats on the flood.
        sealed class Carried
        {
            public Transform t;
            public Vector3 vel, axis;
            public float spin, age, sink, breakAt = -1f;
            public bool house, broken, sunk;
            public Bounds bounds;
            public Material mat;
            public Renderer[] rends;
        }

        readonly List<Carried> carried = new();
        readonly List<(float x, Action hit)> pending = new();

        void OnEnable()
        {
            // The tsunami ending was already finished (saved): the dam stays shut.
            if (EndingProgress.IsDone(EndingProgress.Tsunami)) { enabled = false; return; }
            Destructible.Collapsed += OnCollapsed;
            MeteorStrike.Impacted += OnMeteorImpact;
        }

        void OnDisable()
        {
            Destructible.Collapsed -= OnCollapsed;
            MeteorStrike.Impacted -= OnMeteorImpact;
            if (phase == Phase.Cutscene) AbortCutscene();
        }

        // Switched off mid-cutscene (scene unloading, say): the coroutine dies, so give back what it took.
        void AbortCutscene()
        {
            Time.timeScale = 1f;
            Butterfly.Death.DeathManager.Invulnerable = false;
            if (cam && cam.TryGetComponent(out Unity.Cinemachine.CinemachineBrain brain)) brain.enabled = true;
            var player = FindAnyObjectByType<ButterflyController>(FindObjectsInactive.Include);
            if (player) player.enabled = true;
            if (rush) Destroy(rush.gameObject);
            if (GameFlow.Instance != null) GameFlow.Instance.EndActivity(this);
        }

        // ---------------------------------------------------------------- Meteor after the flood

        bool draining;

        // The meteorite lands in the flooded village: its heat boils the water off.
        void OnMeteorImpact(Vector3 at, float radius)
        {
            // Only the flood left by the tsunami: a meteor before it leaves the beavers' lake alone.
            if (!flood || draining) return;
            // The blast throws the water back around the crater before the rest boils off.
            for (int i = 0; i < 14; i++)
            {
                var dir = Quaternion.Euler(0f, i * 360f / 14f, 0f) * Vector3.forward;
                BlastFx.Splash(new Vector3(at.x, floodTop, at.z) + dir * radius * Random.Range(.4f, .9f), Random.Range(9f, 14f));
            }
            StartCoroutine(Evaporate());
        }

        // The flood and the lake sink into the ground under a cloud of steam over a few seconds; floating wreckage
        // comes to rest where it is. Runs during the meteor's aftermath shot, which lasts longer than this.
        IEnumerator Evaporate()
        {
            draining = true;
            waveActive = false;
            ParticleSystem steam = null;
            if (flood && SteamMaterial() is { } mat)
                steam = Emitter("Steam", mat, 260f, new(4f, 7f), new(10f, 22f), -.06f, new Color(.92f, .92f, .9f, .55f),
                                new(flood.localScale.x, 1f, flood.localScale.z * .8f), new(-2f, 2f), new(3f, 8f), valley, flood.position);
            float bottom = Floor - 2.5f, from = floodTop;
            float lakeBottom = lake ? lake.position.y - lake.localScale.y * .5f : 0f;
            float lakeFrom = lake ? lake.position.y + lake.localScale.y * .5f : 0f;
            const float dur = 5f;
            for (float t = 0f; t < dur; t += Time.deltaTime)
            {
                // Ease out: most of the water goes in the first moments, so the blast and the crater show.
                float u = t / dur, k = 1f - (1f - u) * (1f - u) * (1f - u);
                floodTop = Mathf.Lerp(from, bottom, k);
                if (flood) SetTop(flood, bottom, floodTop);
                if (lake) SetTop(lake, lakeBottom, Mathf.Lerp(lakeFrom, lakeBottom, k));
                if (steam) { var em = steam.emission; em.rateOverTime = 260f * (1f - k * k); }
                yield return null;
            }
            if (flood) Destroy(flood.gameObject);
            if (lake) Destroy(lake.gameObject);
            if (steam) { steam.Stop(true, ParticleSystemStopBehavior.StopEmitting); Destroy(steam.gameObject, 8f); }
            yield return new WaitForSeconds(1.5f);
            // The wreckage stays where it settled, on the ground.
            foreach (var c in carried)
                if (c.t) { var p = c.t.position; p.y = WinWalker.GroundY(p, Floor) + .2f; c.t.position = p; }
            carried.Clear();
        }

        static void SetTop(Transform box, float bottom, float top)
        {
            float h = Mathf.Max(.05f, top - bottom);
            var s = box.localScale; var p = box.position;
            box.localScale = new Vector3(s.x, h, s.z);
            box.position = new Vector3(p.x, bottom + h * .5f, p.z);
        }

        Material SteamMaterial()
        {
            if (!sprayFx) return null;
            Material any = null;
            foreach (var r in sprayFx.GetComponentsInChildren<ParticleSystemRenderer>(true))
            {
                if (!r.sharedMaterial) continue;
                if (!r.sharedMaterial.name.Contains("Foam")) return r.sharedMaterial;
                any = r.sharedMaterial;
            }
            return any;
        }

        void OnCollapsed(Destructible d)
        {
            // Only a bridge blown up during live play opens the border, not one the meteor ending flattens.
            var flow = GameFlow.Instance;
            if (flow != null && (flow.Current != GameFlow.State.Playing || flow.WinPending)) return;
            if (d.Type != Destructible.Kind.Bridge) return;
            if (phase != Phase.Closed)
            {
                Debug.Log($"BeaverFinale: bridge '{d.name}' collapsed but the finale is already in phase {phase}.");
                return;
            }
            StartCoroutine(OpenBorders());
        }

        // ---------------------------------------------------------------- Opening the border

        IEnumerator OpenBorders()
        {
            phase = Phase.Opening;
            foreach (var n in new[] { "North", "South", "Ceiling" })
            {
                var go = GameObject.Find(n);
                if (!go || !go.TryGetComponent(out BoxCollider b)) continue;
                float minX = b.transform.TransformPoint(b.center).x - b.size.x * 0.5f;
                b.size = new Vector3(mapMaxX - minX + 2f, b.size.y, b.size.z);
                b.center = new Vector3(b.transform.InverseTransformPoint(new Vector3((mapMaxX + minX) * 0.5f, 0f, 0f)).x, b.center.y, b.center.z);
            }
            var east = GameObject.Find("East");
            if (east) east.transform.position = new Vector3(mapMaxX + 1f, east.transform.position.y, east.transform.position.z);

            // A failure here must not leave the finale stuck in Opening (the tsunami would never start).
            try { BuildValley(); }
            catch (System.Exception e) { Debug.LogException(e, this); }
            HudNotice.Show("The mountains are moving! The way east is opening...", 5f);
            Sfx(rumbleClip);

            // The two border mountains slide apart along the creek and the hills behind them sink.
            var north = GameObject.Find("Border mountain 4");
            var south = GameObject.Find("Border mountain 5");
            Vector3 n0 = north ? north.transform.position : default, s0 = south ? south.transform.position : default;
            var hills = HillsSinker();
            const float dur = 5f;
            float nextDust = 0f;
            for (float t = 0f; t <= dur; t += Time.deltaTime)
            {
                float k = Mathf.SmoothStep(0f, 1f, t / dur);
                var wobble = new Vector3(Mathf.Sin(t * 37f), 0f, Mathf.Cos(t * 29f)) * 0.15f * (1f - k);
                if (north) north.transform.position = n0 + new Vector3(0f, 0f, mountainSlide * k) + wobble;
                if (south) south.transform.position = s0 + new Vector3(0f, 0f, -mountainSlide * k) - wobble;
                hills?.Invoke(k);
                if (t >= nextDust)
                {
                    nextDust = t + .35f;
                    float z = Random.value < .5f ? -19f + 12f + mountainSlide * k : -19f - 12f - mountainSlide * k;
                    BlastFx.Boom(new Vector3(Random.Range(115f, 185f), 0f, z), 6f);
                }
                yield return null;
            }
            hills?.Invoke(1f);
            phase = Phase.Waiting;
            HudNotice.Show("The east border is open! Fly through the pass and see what's behind the mountains.", 6f);
            // `this` check: the pointer list is static and outlives a Restart, which destroys this finale.
            TaskPointers.Add(() => this && phase == Phase.Waiting ? BeaverCentre : (Vector3?)null, new Color(.85f, .6f, .35f));
        }

        // Lowers the part of the Horizon Hills mesh that covers the valley. Returns a setter for 0..1 progress.
        Action<float> HillsSinker()
        {
            var go = GameObject.Find("Horizon Hills");
            var mf = go ? go.GetComponentInChildren<MeshFilter>() : null;
            if (!mf || !mf.sharedMesh || !mf.sharedMesh.isReadable) return null;
            var mesh = Instantiate(mf.sharedMesh);
            mf.sharedMesh = mesh;
            var mc = mf.GetComponent<MeshCollider>();
            var src = mesh.vertices;
            var verts = (Vector3[])src.Clone();
            var idx = new List<int>();
            var drop = new List<float>();
            var tr = mf.transform;
            float zc = damPosition.z, halfZ = 85f, minX = 100f, maxX = mapMaxX + 30f, fall = 35f, target = Floor - 2.5f;
            for (int i = 0; i < src.Length; i++)
            {
                var w = tr.TransformPoint(src[i]);
                if (w.y <= target) continue;
                float dx = Mathf.Max(minX - w.x, w.x - maxX, 0f);
                float dz = Mathf.Max(Mathf.Abs(w.z - zc) - halfZ, 0f);
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d >= fall) continue;
                float weight = 1f - Mathf.SmoothStep(0f, 1f, d / fall);
                idx.Add(i);
                drop.Add((w.y - target) * weight);
            }
            if (idx.Count == 0) return null;
            var down = tr.InverseTransformVector(Vector3.down);
            return k =>
            {
                for (int j = 0; j < idx.Count; j++) verts[idx[j]] = src[idx[j]] + down * (drop[j] * k);
                mesh.vertices = verts;
                if (k >= 1f)
                {
                    mesh.RecalculateNormals();
                    mesh.RecalculateBounds();
                    if (mc) mc.sharedMesh = mesh;
                }
            };
        }

        // ---------------------------------------------------------------- Building the valley

        void BuildValley()
        {
            water = waterMaterial ? waterMaterial : Flat(new Color(.25f, .55f, .8f, .72f), true);
            grass = Flat(new Color(.38f, .56f, .26f));
            rock = Flat(new Color(.42f, .33f, .22f));
            mud = Flat(new Color(.36f, .27f, .18f));
            fur = Flat(new Color(.5f, .33f, .2f));

            valley = new GameObject("Beaver Valley").transform;
            valley.SetParent(transform, false);

            float zc = damPosition.z, hw = DamWidth * 0.5f, dx = damPosition.x;
            float plateau = Floor + 9f;
            lakeTop = Floor + 5f * damScale - .6f;
            float lakeEnd = dx + 92f, far = mapMaxX + 25f;

            // Downstream valley floor from the pass to the far edge (top at Floor).
            Box("Valley Floor", new Vector3((100f + far) * .5f, Floor - 1f, zc), new Vector3(far - 100f, 2f, 260f), grass, true);
            // Raised plateau around the lake and the river that feeds it.
            float wing = 80f;
            Box("Plateau North", new Vector3((dx + far) * .5f + 1f, (plateau + Floor - 2f) * .5f, zc + hw + wing * .5f), new Vector3(far - dx, plateau - Floor + 2f, wing), grass, true);
            Box("Plateau South", new Vector3((dx + far) * .5f + 1f, (plateau + Floor - 2f) * .5f, zc - hw - wing * .5f), new Vector3(far - dx, plateau - Floor + 2f, wing), grass, true);
            float riverHalf = 8f, bankW = hw - riverHalf;
            Box("Plateau East N", new Vector3((lakeEnd + far) * .5f, (plateau + Floor - 2f) * .5f, zc + riverHalf + bankW * .5f), new Vector3(far - lakeEnd, plateau - Floor + 2f, bankW), grass, true);
            Box("Plateau East S", new Vector3((lakeEnd + far) * .5f, (plateau + Floor - 2f) * .5f, zc - riverHalf - bankW * .5f), new Vector3(far - lakeEnd, plateau - Floor + 2f, bankW), grass, true);
            // Rocky lips on the plateau edge facing the valley.
            Box("Cliff N", new Vector3(dx + 1f, (plateau + Floor) * .5f, zc + hw + wing * .5f), new Vector3(3f, plateau - Floor + 1.5f, wing), rock, true);
            Box("Cliff S", new Vector3(dx + 1f, (plateau + Floor) * .5f, zc - hw - wing * .5f), new Vector3(3f, plateau - Floor + 1.5f, wing), rock, true);

            // The lake behind the dam and the river feeding it from the east.
            lake = Box("Lake", new Vector3((dx + lakeEnd) * .5f + 1f, (lakeTop + Floor - 1f) * .5f, zc), new Vector3(lakeEnd - dx, lakeTop - Floor + 1f, DamWidth + .5f), pondMaterial ? pondMaterial : water, false).transform;
            Box("River", new Vector3((lakeEnd + far) * .5f, lakeTop - .8f, zc), new Vector3(far - lakeEnd, 1.6f, riverHalf * 2f + .4f), pondMaterial ? pondMaterial : water, false);
            // A trickle from the dam down the valley to the creek.
            Box("Stream", new Vector3((112f + dx) * .5f, Floor + .05f, zc), new Vector3(dx - 112f, .3f, 6f), pondMaterial ? pondMaterial : water, false);

            BuildDam();
            if (lodgePrefab) Instantiate(lodgePrefab, damPosition + new Vector3(-18f, 0f, 15f), Quaternion.Euler(0f, 200f, 0f), valley).transform.localScale = Vector3.one * 2.2f;
            else Shape(PrimitiveType.Sphere, valley, damPosition + new Vector3(-18f, .6f, 15f), new Vector3(9f, 6f, 9f), mud, false).name = "Lodge";

            Dress(plateau, lakeEnd, far);

            for (int i = 0; i < beaverCount; i++) beavers.Add(MakeBeaver(i));
        }

        void Dress(float plateau, float lakeEnd, float far)
        {
            float zc = damPosition.z, hw = DamWidth * .5f, dx = damPosition.x;
            // Trees on the plateau, along the river and down both sides of the valley.
            if (treePrefabs != null && treePrefabs.Length > 0)
            {
                for (int i = 0; i < 70; i++)
                {
                    float x = Random.Range(dx + 6f, far - 5f);
                    float side = Random.value < .5f ? 1f : -1f;
                    float z = zc + side * Random.Range(hw + 4f, hw + 70f);
                    Tree(new Vector3(x, plateau, z));
                }
                for (int i = 0; i < 18; i++)
                {
                    float side = Random.value < .5f ? 1f : -1f;
                    Tree(new Vector3(Random.Range(lakeEnd + 4f, far - 4f), plateau, zc + side * Random.Range(10f, hw)));
                }
                for (int i = 0; i < 40; i++)
                {
                    float side = Random.value < .5f ? 1f : -1f;
                    Tree(new Vector3(Random.Range(128f, dx - 12f), Floor, zc + side * Random.Range(14f, 48f)));
                }
            }
            // Reeds and cattails along the stream and the lake shore.
            if (reedPrefabs != null && reedPrefabs.Length > 0)
            {
                for (int i = 0; i < 30; i++)
                    Prop(reedPrefabs, new Vector3(Random.Range(120f, dx - 8f), Floor, zc + (Random.value < .5f ? 1f : -1f) * Random.Range(3.5f, 6f)), Random.Range(1.4f, 2.2f));
                for (int i = 0; i < 24; i++)
                    Prop(reedPrefabs, new Vector3(Random.Range(dx + 6f, lakeEnd), plateau, zc + (Random.value < .5f ? 1f : -1f) * (hw + Random.Range(.5f, 3f))), Random.Range(1.4f, 2.2f));
            }
            if (lilyPrefab)
                for (int i = 0; i < 14; i++)
                {
                    var l = Instantiate(lilyPrefab, new Vector3(Random.Range(dx + 10f, lakeEnd - 6f), lakeTop + .05f, zc + Random.Range(-hw + 3f, hw - 3f)), Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), valley).transform;
                    l.localScale = Vector3.one * Random.Range(1.5f, 2.5f);
                    lilies.Add(l);
                }
            if (stumpPrefabs != null && stumpPrefabs.Length > 0)
                for (int i = 0; i < 12; i++)
                    Prop(stumpPrefabs, damPosition + new Vector3(Random.Range(-40f, -9f), 0f, Random.Range(-22f, 22f)), Random.Range(1.6f, 2.4f));
            if (bankPrefab)
                for (float x = 130f; x < dx - 10f; x += 16f)
                    for (int s = -1; s <= 1; s += 2)
                        Instantiate(bankPrefab, new Vector3(x, Floor, zc + s * 5f), Quaternion.Euler(0f, s > 0 ? 0f : 180f, 0f), valley);
        }

        void Tree(Vector3 at)
        {
            var t = Instantiate(treePrefabs[Random.Range(0, treePrefabs.Length)], at, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), valley).transform;
            t.localScale *= Random.Range(.9f, 1.35f);
            foreach (var d in t.GetComponentsInChildren<Destructible>()) Destroy(d);
            valleyTrees.Add(t);
        }

        void Prop(GameObject[] set, Vector3 at, float scale)
        {
            var t = Instantiate(set[Random.Range(0, set.Length)], at, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), valley).transform;
            t.localScale = Vector3.one * scale;
        }

        void BuildDam()
        {
            if (damPrefab)
            {
                dam = Instantiate(damPrefab, damPosition, Quaternion.Euler(0f, -90f, 0f), valley).transform;
                dam.localScale = Vector3.one * damScale;
                foreach (Transform c in dam) chunks.Add(c);
                return;
            }
            dam = new GameObject("Dam").transform;
            dam.SetParent(valley, false);
            dam.position = damPosition;
            const int cols = 5, rows = 2;
            float w = DamWidth / cols;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    var log = Shape(PrimitiveType.Cylinder, dam, damPosition + new Vector3(0f, (1.3f + r * 2.5f) * damScale, -DamWidth * .5f + (c + .5f) * w), new Vector3(2.6f * damScale, w * .52f, 2.6f * damScale), mud, false);
                    log.transform.rotation = Quaternion.Euler(90f + Random.Range(-6f, 6f), Random.Range(-8f, 8f), 0f);
                    log.name = "Dam Chunk " + chunks.Count;
                    chunks.Add(log.transform);
                }
        }

        Beaver MakeBeaver(int i)
        {
            float hw = DamWidth * .5f;
            // Most gnaw at the foot of the dam, two waddle between the lodge and the dam, one slaps its tail on the lodge.
            var mode = i == 0 ? BeaverMode.Slap : i <= 2 ? BeaverMode.Walk : BeaverMode.Gnaw;
            Vector3 pos;
            float yaw;
            if (mode == BeaverMode.Gnaw) { pos = damPosition + new Vector3(-6.8f, 0f, -hw + 6f + (i - 3) * (DamWidth - 12f) / Mathf.Max(1, beaverCount - 4)); yaw = 90f + Random.Range(-25f, 25f); }
            else if (mode == BeaverMode.Walk) { pos = damPosition + new Vector3(-14f, 0f, 9f + i * 3f); yaw = 0f; }
            else { pos = damPosition + new Vector3(-18f, 5.6f, 15f); yaw = 120f; }

            Transform t;
            Animator anim = null;
            if (beaverPrefab)
            {
                t = Instantiate(beaverPrefab, pos, Quaternion.Euler(0f, yaw, 0f), valley).transform;
                anim = t.GetComponentInChildren<Animator>();
            }
            else
            {
                t = new GameObject("Beaver " + i).transform;
                t.SetParent(valley, false);
                t.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
                Shape(PrimitiveType.Capsule, t, pos + Vector3.up * .3f, new Vector3(.55f, .4f, .55f), fur, false).transform.rotation = t.rotation * Quaternion.Euler(90f, 0f, 0f);
                Shape(PrimitiveType.Sphere, t, pos + t.forward * .5f + Vector3.up * .4f, Vector3.one * .35f, fur, false);
            }
            t.localScale = Vector3.one * beaverScale;
            var away = mode == BeaverMode.Walk ? damPosition + new Vector3(-8f, 0f, Random.Range(-hw + 4f, hw - 4f)) : pos;
            return new Beaver { t = t, anim = anim, home = pos, away = away, mode = mode, phase = Random.value * 6f };
        }

        // ---------------------------------------------------------------- Per frame

        void Update()
        {
            if (phase == Phase.Waiting) CheckSighting();
            AnimateBeavers();
            if (waveActive) MoveWave(Time.deltaTime);
            UpdateCarried(Time.deltaTime);
            if (flood || lake) CheckDrown();
        }

        // The butterfly can't swim: dipping into the flood (or the lake) ends the run on the game-over screen.
        void CheckDrown()
        {
            if (Butterfly.Death.DeathManager.Protected) return;
            var flow = GameFlow.Instance;
            if (flow == null || !flow.IsRunning) return;
            var player = FindAnyObjectByType<ButterflyController>();
            if (!player) return;
            var p = player.transform.position;
            if (!InWater(flood, p) && !InWater(lake, p)) return;
            BlastFx.Splash(new Vector3(p.x, p.y, p.z), 6f);
            GameHUD.Instance?.SetLoseText("Drowned!", "Butterflies can't swim. The flood took you.");
            flow.Lose();
        }

        // The finale whose tsunami is (or has been) flooding the village; fires check it to go out.
        static BeaverFinale flooding;

        // Domain reload is off in this project: forget the previous Play Mode session's flood.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => flooding = null;

        /// <summary>True once the tsunami's water covers the ground at <paramref name="p"/> (x/z only: flames on a roof
        /// above the surface are swept out too). A fire there is put out.</summary>
        public static bool Flooded(Vector3 p)
        {
            var f = flooding;
            if (!f || !f.flood || !f.flood.gameObject.activeInHierarchy || !f.flood.TryGetComponent<Renderer>(out var r) || !r.enabled) return false;
            var b = r.bounds;
            return p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z;
        }

        /// <summary>A height at <paramref name="p"/> clear of the flood and the lake: p.y, or above the water if p is in it.</summary>
        public static float DryHeightAt(Vector3 p)
        {
            float y = p.y;
            foreach (var finale in FindObjectsByType<BeaverFinale>(FindObjectsSortMode.None))
                foreach (var t in new[] { finale.flood, finale.lake })
                {
                    if (!t || !t.gameObject.activeInHierarchy || !t.TryGetComponent<Renderer>(out var r) || !r.enabled) continue;
                    var b = r.bounds;
                    if (p.x < b.min.x || p.x > b.max.x || p.z < b.min.z || p.z > b.max.z) continue;
                    y = Mathf.Max(y, b.max.y + 1.5f);
                }
            return y;
        }

        static bool InWater(Transform t, Vector3 p)
        {
            if (!t || !t.gameObject.activeInHierarchy) return false;
            var r = t.GetComponent<Renderer>();
            return r && r.enabled && r.bounds.Contains(p);
        }

        void CheckSighting()
        {
            // Starts by itself once the border has opened: the player no longer has to fly over to the beavers.
            var cam = Camera.main;
            var player = FindAnyObjectByType<ButterflyController>();
            if (!cam || !player) return;
            if (Butterfly.Death.DeathManager.Instance != null && Butterfly.Death.DeathManager.Instance.IsDying) return;
            if (player.InGoatCinematic) return; // the goat cinematic would hand the camera back to Cinemachine mid-cutscene
            // The cutscene is a GameFlow activity: no pause, deaths, meteorite or other scenario while it plays.
            var flow = GameFlow.Instance;
            if (flow != null && !flow.TryBeginActivity(this)) return;
            StartCoroutine(Cutscene(cam, player));
        }

        void AnimateBeavers()
        {
            foreach (var b in beavers)
            {
                if (!b.t || b.mode == (BeaverMode)(-1)) continue;
                float k = Time.time + b.phase;
                switch (b.mode)
                {
                    case BeaverMode.Gnaw:
                        Play(b, "Gnaw");
                        break;
                    case BeaverMode.Slap:
                        Play(b, Mathf.Repeat(k, 4f) < 1.5f ? "Slap" : "Idle");
                        break;
                    case BeaverMode.Walk:
                    {
                        // Waddle back and forth between the lodge and the dam.
                        float s = Mathf.PingPong(k * .09f, 1f);
                        var to = Vector3.Lerp(b.home, b.away, s);
                        var dir = to - b.t.position; dir.y = 0f;
                        if (dir.sqrMagnitude > .0004f) b.t.rotation = Quaternion.Slerp(b.t.rotation, Quaternion.LookRotation(dir), Time.deltaTime * 6f);
                        b.t.position = to;
                        Play(b, "Walk");
                        break;
                    }
                    case BeaverMode.Panic:
                    {
                        var dir = new Vector3(-1f, 0f, Mathf.Sin(k * 1.3f) * .4f).normalized;
                        b.t.rotation = Quaternion.Slerp(b.t.rotation, Quaternion.LookRotation(dir), Time.deltaTime * 8f);
                        var p = b.t.position + dir * (5f * Time.deltaTime);
                        p.y = Floor;
                        b.t.position = p;
                        Play(b, "Panic");
                        break;
                    }
                }
                if (!b.anim) // placeholder bob
                {
                    var p = b.t.position;
                    if (b.mode != BeaverMode.Slap) p.y = Floor + Mathf.Abs(Mathf.Sin(k * (b.mode == BeaverMode.Panic ? 14f : 4f))) * .15f;
                    b.t.position = p;
                }
            }
        }

        static void Play(Beaver b, string state)
        {
            if (!b.anim) return;
            int h = Animator.StringToHash(state);
            if (b.anim.HasState(0, h) && b.anim.GetCurrentAnimatorStateInfo(0).shortNameHash != h && !b.anim.IsInTransition(0)) b.anim.CrossFade(h, .15f);
        }

        // ---------------------------------------------------------------- Cutscene

        Camera cam;
        float rollPhase;

        IEnumerator Cutscene(Camera camera, ButterflyController player)
        {
            phase = Phase.Cutscene;
            Butterfly.Death.DeathManager.Invulnerable = true;
            cam = camera;
            Sfx(revealClip);
            var brain = cam.GetComponent<Unity.Cinemachine.CinemachineBrain>();
            if (brain) brain.enabled = false;
            player.enabled = false;
            var startPos = cam.transform.position;
            var startRot = cam.transform.rotation;
            float startFov = cam.fieldOfView;
            var centre = BeaverCentre;
            var d = damPosition;
            float zc = d.z;
            baseRumble = 0f;

            // 1. Reveal: crane over the parted mountains down into the valley.
            HudNotice.Show("Behind the mountains...", 3f);
            yield return Shot(5f, 1.4f, u => (Vector3.Lerp(new Vector3(100f, 46f, zc + 6f), new Vector3(d.x - 46f, 13f, zc + 26f), Ease(u)),
                                              Vector3.Lerp(new Vector3(d.x + 30f, 4f, zc), centre, Ease(u))));

            // 2. Close orbit around the beavers at work.
            HudNotice.Show("Beavers! Their dam holds back a whole lake...", 4f);
            Sfx(squeakClip);
            yield return Shot(4.5f, .9f, u =>
            {
                float a = Mathf.Lerp(150f, 235f, u) * Mathf.Deg2Rad;
                var p = centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * Mathf.Lerp(16f, 11f, u) + Vector3.up * Mathf.Lerp(5f, 3f, u);
                return (p, centre + Vector3.up * .6f);
            });

            // 3. The dam strains: low angle, creaks, shudders, water spurts.
            HudNotice.Show("The blast from the bridge has cracked the dam!", 3f);
            Sfx(creakClip);
            float nextSpurt = 0f, nextCrack = 1.2f;
            yield return Shot(3f, .6f, u =>
            {
                baseRumble = Mathf.Lerp(.05f, .35f, u);
                foreach (var c in chunks) if (c) c.localRotation *= Quaternion.Euler(Random.insideUnitSphere * .25f * u);
                if (u * 3f >= nextSpurt)
                {
                    nextSpurt = u * 3f + .25f;
                    var at = d + new Vector3(-2.5f, Random.Range(.5f, 4f), Random.Range(-DamWidth * .4f, DamWidth * .4f));
                    BlastFx.Splash(at, 3f);
                    if (impactFx && Random.value < .35f) Destroy(Instantiate(impactFx, at, Quaternion.identity, valley), 5f);
                }
                if (u * 3f >= nextCrack) { nextCrack = 99f; Sfx(crackClip); Sfx(chatterClip); foreach (var b in beavers) if (b.mode != BeaverMode.Slap) b.mode = BeaverMode.Panic; }
                return (Vector3.Lerp(new Vector3(d.x - 30f, 1.4f, zc - 16f), new Vector3(d.x - 20f, 2f, zc - 9f), Ease(u)), d + Vector3.up * 4f);
            });

            // 4. Burst, in slow motion, camera yanked back.
            Burst();
            Kick(2.6f);
            Time.timeScale = .3f;
            yield return Shot(2.6f, .15f, u =>
            {
                if (u > .55f) Time.timeScale = Mathf.Lerp(Time.timeScale, 1f, .1f);
                cam.fieldOfView = Mathf.Lerp(startFov + 18f, startFov + 4f, u);
                return (Vector3.Lerp(new Vector3(d.x - 22f, 2.5f, zc - 10f), new Vector3(d.x - 70f, 14f, zc - 34f), Ease(u)), d + Vector3.up * 6f);
            });
            Time.timeScale = 1f;

            // 5. The lake rises into an enormous wave. Low camera retreating in front of it, looking up.
            StartWave();
            Sfx(rumbleClip);
            rush = Sfx(rushLoop, true);
            VillagerLull.Begin(100000f); // nobody comes back
            HudNotice.Show("TSUNAMI!", 3f);
            baseRumble = .5f;
            yield return Shot(4f, .5f, u =>
            {
                float f = Mathf.Min(FrontX, d.x);
                cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, startFov + 10f, .05f);
                return (new Vector3(f - 48f + u * 6f, 2.6f, zc - 5f + u * 3f), new Vector3(f + 4f, WaveHeightNow * .7f, zc));
            });

            // 6. Chase ahead of it through the pass.
            Sfx(crashClip);
            yield return ShotWhile(() => FrontX > 75f, .8f, t =>
            {
                float f = FrontX;
                return (new Vector3(f - 44f, 18f + Mathf.Sin(t * 1.3f) * 3f, zc + Mathf.Cos(t * .5f) * 10f), new Vector3(f + 5f, WaveHeightNow * .55f, zc));
            });

            // 7. Side-on over the rooftops as it smashes into the village.
            HudNotice.Show("It's heading straight for the village!", 3f);
            yield return ShotWhile(() => FrontX > -45f, .9f, t =>
            {
                float f = FrontX;
                return (new Vector3(f - 34f, 22f + Mathf.Sin(t * .9f) * 2f, 52f), new Vector3(f + 10f, 6f, -12f));
            });

            // 8. Aerial sweep over the drowning village.
            baseRumble = .2f;
            yield return ShotWhile(() => !waveDone, 1.2f, t =>
            {
                float a = (95f - t * 6f) * Mathf.Deg2Rad;
                var p = new Vector3(0f, 95f, -19f) + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 150f;
                return (p, new Vector3(Mathf.Lerp(Mathf.Max(FrontX, westEdge), 0f, .4f), 0f, -19f));
            });
            HudNotice.Show("The whole village is underwater.", 4f);
            baseRumble = 0f;
            yield return Shot(3f, .2f, u =>
            {
                float a = (95f - 40f - u * 12f) * Mathf.Deg2Rad;
                var p = new Vector3(0f, 95f - u * 10f, -19f) + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 150f;
                return (p, new Vector3(0f, floodHeight, -19f));
            });

            // Hand control back.
            var fromPos = cam.transform.position; var fromRot = cam.transform.rotation; float fromFov = cam.fieldOfView;
            for (float t = 0f; t < 1.5f; t += Time.unscaledDeltaTime)
            {
                float k = Mathf.SmoothStep(0f, 1f, t / 1.5f);
                cam.transform.SetPositionAndRotation(Vector3.Lerp(fromPos, startPos, k), Quaternion.Slerp(fromRot, startRot, k));
                cam.fieldOfView = Mathf.Lerp(fromFov, startFov, k);
                yield return null;
            }
            cam.fieldOfView = startFov;
            if (brain) brain.enabled = true;
            player.enabled = true;
            Butterfly.Death.DeathManager.Invulnerable = false;
            if (rush) Destroy(rush.gameObject, 2f);
            phase = Phase.Flooded;
            EndingProgress.MarkDone(EndingProgress.Tsunami);
            if (GameFlow.Instance != null) GameFlow.Instance.EndActivity(this);
        }

        static float Ease(float u) => Mathf.SmoothStep(0f, 1f, u);

        void Kick(float amount) => shake = Mathf.Max(shake, amount);

        // A camera move over `seconds`: `path(u)` gives position and look target for u in 0..1. Blends in from the current view.
        IEnumerator Shot(float seconds, float blend, Func<float, (Vector3 pos, Vector3 look)> path)
        {
            var p0 = cam.transform.position; var r0 = cam.transform.rotation;
            for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
            {
                Frame(path(Mathf.Clamp01(t / seconds)), p0, r0, t, blend);
                yield return null;
            }
        }

        IEnumerator ShotWhile(Func<bool> keepGoing, float blend, Func<float, (Vector3 pos, Vector3 look)> path)
        {
            var p0 = cam.transform.position; var r0 = cam.transform.rotation;
            for (float t = 0f; keepGoing() && t < 40f; t += Time.unscaledDeltaTime)
            {
                Frame(path(t), p0, r0, t, blend);
                yield return null;
            }
        }

        void Frame((Vector3 pos, Vector3 look) want, Vector3 p0, Quaternion r0, float t, float blend)
        {
            float dt = Time.unscaledDeltaTime;
            shake = Mathf.MoveTowards(shake, baseRumble, dt * 1.6f);
            rollPhase += dt;
            float b = blend <= 0f ? 1f : Mathf.SmoothStep(0f, 1f, t / blend);
            // Handheld drift plus shake.
            var hand = new Vector3(Mathf.PerlinNoise(rollPhase * .7f, 1f) - .5f, Mathf.PerlinNoise(2f, rollPhase * .7f) - .5f, Mathf.PerlinNoise(rollPhase * .7f, 3f) - .5f) * .6f;
            var jolt = Random.insideUnitSphere * shake * .35f * GameSettings.ShakeScale;
            var pos = Vector3.Lerp(p0, want.pos, b) + hand + jolt;
            var dir = want.look - pos;
            if (dir.sqrMagnitude < .01f) dir = cam.transform.forward;
            float roll = (Mathf.PerlinNoise(rollPhase * .5f, 7f) - .5f) * 6f + Random.Range(-1f, 1f) * shake * 2f;
            var rot = Quaternion.LookRotation(dir) * Quaternion.Euler(0f, 0f, roll);
            cam.transform.SetPositionAndRotation(pos, Quaternion.Slerp(r0, rot, b));
        }

        // ---------------------------------------------------------------- Dam burst, wave and flood

        void Burst()
        {
            var d = damPosition;
            Sfx(explosionClip);
            BlastFx.Boom(d + Vector3.up * 4f, 18f);
            if (explosionFx) { var fx = Instantiate(explosionFx, d + Vector3.up * 3f, Quaternion.identity, valley); fx.transform.localScale = Vector3.one * 2.5f; Destroy(fx, 10f); }
            for (int i = 0; i < 5; i++) BlastFx.Splash(d + new Vector3(-2f, Random.Range(1f, 6f), Random.Range(-DamWidth * .45f, DamWidth * .45f)), 6f);
            foreach (var c in chunks)
            {
                if (!c) continue;
                c.SetParent(valley, true);
                if (!c.GetComponentInChildren<Collider>()) c.gameObject.AddComponent<BoxCollider>();
                var rb = c.gameObject.AddComponent<Rigidbody>();
                rb.mass = 40f;
                rb.AddForce(new Vector3(-Random.Range(25f, 55f), Random.Range(8f, 22f), Random.Range(-14f, 14f)) * rb.mass, ForceMode.Impulse);
                rb.AddTorque(Random.insideUnitSphere * 200f, ForceMode.Impulse);
                var chunk = c;
                pending.Add((d.x - 2f, () => Carry(chunk, false, null)));
            }
            if (waterfallPrefab) { waterfall = Instantiate(waterfallPrefab, d, Quaternion.Euler(0f, -90f, 0f), valley).transform; waterfall.localScale = Vector3.one * damScale * 3f; }
            foreach (var b in beavers)
            {
                if (!b.t) continue;
                Play(b, "Tumble");
                var c = Carry(b.t, false, null);
                c.vel = new Vector3(-Random.Range(8f, 16f), Random.Range(8f, 14f), Random.Range(-5f, 5f));
                b.mode = (BeaverMode)(-1);
            }
            Destructible.Blast(d, 3f, 5f);
        }

        void StartWave()
        {
            var at = new Vector3(damPosition.x - 2f, Floor, damPosition.z);
            wave = new GameObject("Tsunami").transform;
            wave.SetParent(valley, false);
            wave.SetPositionAndRotation(at, Quaternion.identity);
            waveMesh = new Mesh { name = "Tsunami" };
            waveMesh.MarkDynamic();
            int rows = BackRows + WaveFace.Length;
            waveVerts = new Vector3[rows * WaveCols];
            waveCols = new Color[waveVerts.Length];
            var tris = new int[(rows - 1) * (WaveCols - 1) * 6];
            for (int r = 0, k = 0; r < rows - 1; r++)
                for (int c = 0; c < WaveCols - 1; c++)
                {
                    int i = r * WaveCols + c;
                    tris[k++] = i; tris[k++] = i + WaveCols; tris[k++] = i + 1;
                    tris[k++] = i + 1; tris[k++] = i + WaveCols; tris[k++] = i + WaveCols + 1;
                }
            waveMesh.vertices = waveVerts;
            waveMesh.triangles = tris;
            wave.gameObject.AddComponent<MeshFilter>().sharedMesh = waveMesh;
            var mr = wave.gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = WaveBodyMaterial();
            waveRenderer = mr;
            waveAge = 0f;
            waveH = tsunamiHeight * .06f;
            waveSpeedNow = 8f;
            BuildWaveFx();
            flood = Box("Flood", at, Vector3.one, floodMaterial ? floodMaterial : water, false).transform;
            floodTop = Floor + .3f;
            flooding = this;
            UpdateWaveMesh();
            waveActive = true;
            QueueSweep();
            UpdateFlood();
        }

        // Opaque so the wall reads as a solid mass of water; the colour comes from the vertices (deep body, pale crest, foam).
        Material WaveBodyMaterial()
        {
            var sh = Shader.Find("Universal Render Pipeline/Particles/Lit");
            if (!sh) sh = Shader.Find("Universal Render Pipeline/Lit");
            var m = new Material(sh) { name = "Tsunami Body" };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", .35f); // higher reflects the sky at grazing angles and washes the wall out
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            m.renderQueue = 2000;
            return m;
        }

        void UpdateWaveMesh()
        {
            float h = Mathf.Max(.5f, waveH), t = waveAge;
            float tail = Mathf.Clamp(floodTop - Floor, .4f, h * .6f);
            float back = h * 4.5f;
            var deep = new Color(0f, .24f, .3f);
            var pale = new Color(.05f, .6f, .62f);
            var foam = new Color(.9f, .93f, .92f);
            int rows = BackRows + WaveFace.Length;
            for (int r = 0; r < rows; r++)
            {
                float x, y, baseFoam, tint;
                if (r < BackRows)
                {
                    // Long back slope: flat rushing water far behind, rising ever steeper into the crest.
                    float u = r / (float)BackRows;
                    x = Mathf.Lerp(back, h * .32f, u);
                    y = Mathf.Lerp(tail, h * .975f, Mathf.Pow(u, 2.1f));
                    baseFoam = Mathf.Pow(u, 6f) * .5f;
                    tint = Mathf.Lerp(.1f, .7f, u * u);
                }
                else
                {
                    var f = WaveFace[r - BackRows];
                    x = f.x * h; y = f.y * h; baseFoam = f.z;
                    tint = Mathf.Lerp(.25f, 1f, Mathf.Clamp01(f.y));
                }
                for (int c = 0; c < WaveCols; c++)
                {
                    float z = (c / (WaveCols - 1f) - .5f) * WaveSpan;
                    float px = x, py = y, fm = baseFoam;
                    if (r < BackRows)
                    {
                        // Swells running back over the slope, and streaks of foam riding on it.
                        float k = Mathf.Clamp01(y / h);
                        py += (Mathf.Sin(x * .09f + t * 3.1f + z * .031f) * .7f + Mathf.Sin(x * .23f + t * 4.7f - z * .07f) * .3f) * (.4f + k);
                        float n = Mathf.PerlinNoise(x * .045f + t * .5f, z * .05f);
                        fm = Mathf.Max(fm, Mathf.Clamp01((n - .62f) * 3f) * .6f);
                    }
                    else
                    {
                        // The face churns: it bulges and sags, and foam pours down it in streaks.
                        float n = Mathf.PerlinNoise(z * .05f + 7f, y * .05f - t * 1.2f);
                        px += (n - .5f) * h * .06f;
                        py += Mathf.Sin(z * .06f + t * 2.3f) * h * .008f;
                        fm = Mathf.Clamp01(fm + Mathf.Clamp01((n - .56f) * 2.6f) * .55f);
                    }
                    int i = r * WaveCols + c;
                    waveVerts[i] = new Vector3(px, py, z);
                    waveCols[i] = Color.Lerp(Color.Lerp(deep, pale, tint), foam, fm);
                }
            }
            waveMesh.vertices = waveVerts;
            waveMesh.colors = waveCols;
            waveMesh.RecalculateNormals();
            waveMesh.RecalculateBounds();

            // Spray rides the crest and lip, foam churns at the foot.
            float grow = Mathf.Clamp01(waveH / tsunamiHeight);
            for (int i = 0; i < waveFx.Count; i++)
            {
                var (ps, rate) = waveFx[i];
                if (!ps) continue;
                ps.transform.localPosition = i switch
                {
                    0 => new Vector3(.05f * h, h * .98f, 0f),
                    1 => new Vector3(-.2f * h, h * .76f, 0f),
                    2 => new Vector3(-.18f * h, 1f, 0f),
                    _ => new Vector3(.1f * h, h, 0f),
                };
                var em = ps.emission;
                em.rateOverTimeMultiplier = waveDone ? 0f : rate * grow;
            }
        }

        void BuildWaveFx()
        {
            waveFx.Clear();
            Material spray = null, foamMat = null;
            if (sprayFx)
                foreach (var r in sprayFx.GetComponentsInChildren<ParticleSystemRenderer>(true))
                {
                    if (!r.sharedMaterial) continue;
                    if (r.sharedMaterial.name.Contains("Foam")) foamMat = r.sharedMaterial; else spray = r.sharedMaterial;
                }
            if (!spray) spray = foamMat;
            if (!foamMat) foamMat = spray;
            if (!spray) return;
            // Order matters (see UpdateWaveMesh): crest spray thrown up and left behind, the curtain pouring off the lip,
            // churn at the foot, and a haze of mist over the crest.
            Emitter("Crest Spray", spray, 520f, new(.9f, 1.7f), new(4f, 9f), .5f, new Color(1f, 1f, 1f, .85f), new(5f, 2f, WaveSpan), new(-12f, -1f), new(4f, 11f));
            Emitter("Lip Curtain", spray, 300f, new(.8f, 1.4f), new(3f, 7f), 1.3f, new Color(.95f, .98f, .98f, .8f), new(3f, 3f, WaveSpan), new(-9f, -2f), new(-3f, 3f));
            Emitter("Foot Foam", foamMat, 380f, new(1f, 2.2f), new(6f, 14f), .6f, new Color(.93f, .95f, .94f, .9f), new(4f, 1f, WaveSpan), new(-36f, -24f), new(2f, 9f));
            Emitter("Crest Mist", spray, 30f, new(2.5f, 3.5f), new(16f, 28f), -.03f, new Color(1f, 1f, 1f, .16f), new(10f, 4f, WaveSpan), new(-8f, 4f), new(2f, 6f));
        }

        ParticleSystem Emitter(string name, Material mat, float rate, Vector2 life, Vector2 size, float gravity, Color col, Vector3 box, Vector2 vx, Vector2 vy,
                               Transform parent = null, Vector3 at = default)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent ? parent : wave, false);
            if (parent) go.transform.position = at;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = gravity;
            main.startColor = col;
            main.simulationSpace = ParticleSystemSimulationSpace.World; // left behind as the wave races on
            main.maxParticles = 5000;
            var em = ps.emission; em.rateOverTime = rate;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = box;
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(vx.x, vx.y);
            vel.y = new ParticleSystem.MinMaxCurve(vy.x, vy.y);
            vel.z = new ParticleSystem.MinMaxCurve(-3f, 3f);
            var sol = ps.sizeOverLifetime; sol.enabled = true; sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, .55f, 1f, 1.6f));
            var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-.8f, .8f);
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .15f), new GradientAlphaKey(.6f, .6f), new GradientAlphaKey(0f, 1f) });
            var colm = ps.colorOverLifetime; colm.enabled = true; colm.color = grad;
            if (mat.mainTexture && mat.mainTexture.name.Contains("4x4"))
            {
                var sheet = ps.textureSheetAnimation; sheet.enabled = true; sheet.numTilesX = 4; sheet.numTilesY = 4;
                sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 15f);
            }
            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat;
            pr.renderMode = ParticleSystemRenderMode.Billboard;
            pr.maxParticleSize = 3f;
            ps.Play();
            if (!parent) waveFx.Add((ps, rate));
            return ps;
        }

        // Everything the wave will pick up, keyed by the x at which the front reaches it.
        void QueueSweep()
        {
            foreach (var dd in Destructible.All)
            {
                if (!dd || dd.IsDestroyed || !dd.gameObject.activeInHierarchy) continue; // e.g. the cottage the campfire burned down
                var d = dd;
                pending.Add((d.Bounds.max.x, () =>
                {
                    if (d.IsDestroyed) return;
                    d.Wash();
                    Material mat = null;
                    var r = d.GetComponentInChildren<Renderer>();
                    if (r) mat = r.sharedMaterial;
                    Carry(d.transform, d.Type == Destructible.Kind.House, mat, d.Bounds, d.Type == Destructible.Kind.Tree);
                }));
            }
            foreach (var t in valleyTrees) { var tt = t; pending.Add((t.position.x + 2f, () => Carry(tt, false, null, default, true))); }
            foreach (var l in lilies) { var ll = l; pending.Add((l.position.x, () => Carry(ll, false, null))); }
            foreach (var cart in FindObjectsByType<TntCart>(FindObjectsSortMode.None))
            {
                var c = cart;
                pending.Add((c.transform.position.x, () => { if (!c) return; foreach (var m in c.GetComponentsInChildren<MonoBehaviour>()) m.enabled = false; foreach (var rb in c.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true; Carry(c.transform, false, null); }));
            }
            foreach (var boat in FindObjectsByType<BoatDrift>(FindObjectsSortMode.None))
            {
                var b = boat;
                if (!b.Hull || !b.Hull.gameObject.activeInHierarchy) continue;
                pending.Add((b.Hull.position.x, () => { if (!b) return; b.enabled = false; Carry(b.Hull, false, null); }));
            }
            pending.Sort((a, b) => b.x.CompareTo(a.x)); // biggest x (east, hit first) first
        }

        Carried Carry(Transform t, bool house, Material mat, Bounds bounds = default, bool tree = false)
        {
            if (!t) return null;
            foreach (var rb in t.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true;
            foreach (var col in t.GetComponentsInChildren<Collider>()) col.enabled = false;
            var c = new Carried
            {
                t = t,
                house = house,
                mat = mat,
                bounds = bounds.size == Vector3.zero ? new Bounds(t.position, Vector3.one * 2f) : bounds,
                rends = t.GetComponentsInChildren<Renderer>(),
                vel = new Vector3(-waveSpeedNow * Random.Range(1f, 1.15f), Random.Range(6f, 12f) * (house ? 1.2f : 1f), Random.Range(-3f, 3f)),
                axis = tree ? Vector3.forward : Random.onUnitSphere,
                spin = tree ? Random.Range(140f, 220f) : Random.Range(50f, 140f),
            };
            if (tree) c.axis = Quaternion.Euler(0f, Random.Range(-35f, 35f), 0f) * Vector3.forward; // topple west
            if (house)
            {
                c.breakAt = Random.Range(.6f, 1.2f);
                c.axis = (Vector3.forward + Random.insideUnitSphere * .5f).normalized;
                c.spin = Random.Range(35f, 75f);
                // The impact: a burst of splinters and spray, and big timbers that ride the wave.
                var b = c.bounds;
                BlastFx.Debris(b, mat, 26, b.center + new Vector3(6f, -2f, 0f), 18f, 14f);
                BlastFx.Splash(new Vector3(b.center.x, Mathf.Max(floodTop, b.min.y), b.center.z), 8f);
                if (impactFx) Destroy(Instantiate(impactFx, new Vector3(b.center.x, b.min.y, b.center.z), Quaternion.identity), 6f);
                SpawnWreckage(b, 4);
            }
            carried.Add(c);
            return c;
        }

        void SpawnWreckage(Bounds b, int count)
        {
            if (debrisPrefabs == null || debrisPrefabs.Length == 0) return;
            for (int i = 0; i < count; i++)
            {
                var at = new Vector3(Random.Range(b.min.x, b.max.x), Random.Range(b.center.y, b.max.y), Random.Range(b.min.z, b.max.z));
                var w = Instantiate(debrisPrefabs[Random.Range(0, debrisPrefabs.Length)], at, Random.rotation, valley).transform;
                w.localScale = Vector3.one * Random.Range(2f, 3.5f);
                var c = Carry(w, false, null);
                c.vel += new Vector3(-Random.Range(4f, 10f), Random.Range(4f, 10f), Random.Range(-6f, 6f));
            }
        }

        void MoveWave(float dt)
        {
            waveAge += dt;
            waveSpeedNow = Mathf.MoveTowards(waveSpeedNow, tsunamiSpeed, dt * 9f);
            var p = wave.position;
            if (!waveDone) p.x -= waveSpeedNow * dt;
            wave.position = p;

            // Grows out of the lake and surges as it goes; collapses into the flood at the far side.
            float grow = Mathf.SmoothStep(0f, 1f, waveAge / 2.8f);
            float surge = 1f + Mathf.Sin(waveAge * 2.1f) * .05f + Mathf.Sin(waveAge * 5.3f) * .02f;
            float h = tsunamiHeight * Mathf.Lerp(.06f, 1f, grow) * surge;
            if (waveDone) h = Mathf.MoveTowards(waveH, 0f, dt * 14f);
            waveH = Mathf.Max(.01f, h);
            UpdateWaveMesh();

            // Lake drains through the breach.
            if (lake)
            {
                var s = lake.localScale; var lp = lake.position;
                float top = Mathf.MoveTowards(lp.y + s.y * .5f, Floor + .2f, dt * 2.5f);
                float bottom = lp.y - s.y * .5f;
                lake.localScale = new Vector3(s.x, Mathf.Max(.05f, top - bottom), s.z);
                lake.position = new Vector3(lp.x, (top + bottom) * .5f, lp.z);
            }

            float front = FrontX;
            while (pending.Count > 0 && pending[0].x >= front)
            {
                var hit = pending[0].hit;
                pending.RemoveAt(0);
                hit();
            }
            // Spray and thunder along the foot of the wave.
            if (!waveDone && Random.value < dt * 4f)
                BlastFx.Splash(new Vector3(front - 2f, Floor + 1f, damPosition.z + Random.Range(-100f, 100f)), Random.Range(5f, 10f));
            if (!waveDone && Random.value < dt * 3f) Kick(.9f);

            if (!waveDone && p.x < westEdge) { waveDone = true; Sfx(crashClip); }
            if (waveDone && h <= .01f)
            {
                waveActive = false;
                // Let the last spray drift and fade instead of vanishing with the wave.
                foreach (var (ps, _) in waveFx) if (ps) { ps.transform.SetParent(valley, true); ps.Stop(true, ParticleSystemStopBehavior.StopEmitting); Destroy(ps.gameObject, 5f); }
                waveFx.Clear();
                Destroy(wave.gameObject); if (waterfall) Destroy(waterfall.gameObject); }
            UpdateFlood();
        }

        void UpdateFlood()
        {
            if (!flood) return;
            float front = waveDone ? westEdge - 20f : (wave ? FrontX + 6f : westEdge - 20f);
            float travelled = Mathf.Clamp01((damPosition.x - front) / (damPosition.x - westEdge));
            floodTop = Mathf.Lerp(Floor + .5f, floodHeight, Mathf.SmoothStep(0f, 1f, travelled * 2.2f));
            float east = mapMaxX + 25f, bottom = Floor - 2.5f;
            float height = floodTop - bottom;
            flood.localScale = new Vector3(Mathf.Max(1f, east - front), height, 260f);
            flood.position = new Vector3((east + front) * .5f, bottom + height * .5f, damPosition.z);
        }

        void UpdateCarried(float dt)
        {
            if (carried.Count == 0) return;
            float front = FrontX;
            for (int i = carried.Count - 1; i >= 0; i--)
            {
                var c = carried[i];
                if (!c.t) { carried.RemoveAt(i); continue; }
                c.age += dt;
                var pos = c.t.position;
                // Riding the wave: pushed along just inside the face, high up; once it has passed, bob on the flood.
                bool riding = waveActive && !waveDone && pos.x > front - 6f && c.age < 14f;
                float targetVx = riding ? -waveSpeedNow : -.4f;
                float ride = riding ? Floor + WaveHeightNow * Mathf.Lerp(.25f, .55f, Mathf.PerlinNoise(c.age * .6f, i * .37f)) : floodTop - c.sink;
                if (draining)
                {
                    // The water is going: settle on the ground instead of sinking into it, and stop turning.
                    ride = Mathf.Max(ride, WinWalker.GroundY(pos, Floor) + .2f);
                    c.spin = Mathf.Lerp(c.spin, 0f, dt * 2f);
                }
                c.vel.x = Mathf.MoveTowards(c.vel.x, targetVx, dt * 45f);
                c.vel.z *= 1f - dt * .6f;
                c.vel.y = Mathf.Lerp(c.vel.y, (ride - pos.y) * 2.2f, dt * 2.2f);
                pos += c.vel * dt;
                c.t.position = pos;
                if (!riding && !draining) c.spin = Mathf.Lerp(c.spin, 4f, dt * .6f);
                c.t.rotation = Quaternion.AngleAxis(c.spin * dt, c.axis) * c.t.rotation;

                // Houses split apart a moment after they're hit, then go under.
                if (c.house && !c.broken && c.age >= c.breakAt)
                {
                    c.broken = true;
                    var b = new Bounds(c.t.position + Vector3.up * c.bounds.extents.y, c.bounds.size);
                    BlastFx.Debris(b, c.mat, 22, b.center + Vector3.right * 4f, 14f, 12f);
                    SpawnWreckage(b, 3);
                    c.t.localScale *= .8f;
                    c.sink = c.bounds.size.y * .8f;
                    c.spin *= 1.6f;
                }
                if (c.house && !c.sunk && c.age >= c.breakAt + 3f)
                {
                    c.sunk = true;
                    BlastFx.Splash(new Vector3(pos.x, floodTop, pos.z), 9f);
                    foreach (var r in c.rends) if (r) r.enabled = false;
                    carried.RemoveAt(i);
                }
            }
        }

        // ---------------------------------------------------------------- Helpers

        // Flat (non-positional) sound so the cutscene camera hears everything.
        AudioSource Sfx(AudioClip clip, bool loop = false)
        {
            if (!clip) return null;
            var go = new GameObject("Sfx " + clip.name);
            var a = go.AddComponent<AudioSource>();
            a.outputAudioMixerGroup = Amusnet.Audio.AudioManager.SfxGroup;
            a.clip = clip; a.loop = loop; a.spatialBlend = 0f; a.volume = GameSettings.SfxVolume * .8f; a.Play();
            if (!loop) Destroy(go, clip.length + .5f);
            return a;
        }

        GameObject Box(string name, Vector3 centre, Vector3 size, Material mat, bool collider)
        {
            var go = Shape(PrimitiveType.Cube, valley, centre, size, mat, collider);
            go.name = name;
            return go;
        }

        static GameObject Shape(PrimitiveType type, Transform parent, Vector3 worldPos, Vector3 scale, Material mat, bool collider)
        {
            var go = GameObject.CreatePrimitive(type);
            if (!collider) Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, true);
            go.transform.position = worldPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        static Material Flat(Color c, bool transparent = false)
        {
            if (transparent) return new Material(Shader.Find("Sprites/Default")) { color = c };
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
            mat.color = c;
            return mat;
        }
    }
}
