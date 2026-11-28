using System.Collections;
using System.Collections.Generic;
using Amusnet.Mess;
using Amusnet.NPC;
using Butterfly.UI;
using UnityEngine;

namespace Amusnet.World
{
    /// <summary>
    /// Finale: the first bridge blast opens the east border. Behind the mountains a beaver dam holds back a lake; when the butterfly
    /// sees the beavers a cutscene plays, the dam bursts, a tsunami sweeps west and the village floods for good.
    /// Everything is built from placeholder shapes at run time. Assign the prefabs below to swap in real art:
    ///   beaverPrefab  - one beaver (an Animator with Idle/Gnaw/Panic states is used if present),
    ///   damPrefab     - the intact dam; each direct child is one chunk that breaks off,
    ///   lodgePrefab   - the beaver lodge,
    ///   wavePrefab    - the tsunami wall (pivot at its base centre, front facing -X).
    /// </summary>
    public sealed class BeaverFinale : MonoBehaviour
    {
        enum Phase { Closed, Waiting, Cutscene, Flooded }

        [Header("Art (leave empty for placeholders)")]
        [SerializeField] GameObject beaverPrefab;
        [SerializeField] GameObject damPrefab;
        [SerializeField] GameObject lodgePrefab;
        [SerializeField] GameObject wavePrefab;
        [SerializeField, Tooltip("Water material for the tsunami (placeholder if empty).")] Material waterMaterial;
        [SerializeField] Material pondMaterial;
        [SerializeField] Material floodMaterial;
        [SerializeField] GameObject explosionFx, sprayFx, impactFx;
        [SerializeField] AudioClip revealClip, explosionClip, crackClip, rumbleClip, crashClip, rushLoop, squeakClip, chatterClip;

        [Header("Valley (east of the map)")]
        [SerializeField] Vector3 damPosition = new Vector3(215f, -0.8f, -19f);
        [SerializeField] float damWidth = 28f;
        [SerializeField] int beaverCount = 5;
        [SerializeField] float mapMaxX = 330f;

        [Header("Sequence")]
        [SerializeField, Tooltip("Cutscene starts when the butterfly is this close to the beavers and looking at them.")] float seeDistance = 80f;
        [SerializeField] float waveSpeed = 30f;
        [SerializeField] float waveHeight = 9f;
        [SerializeField, Tooltip("Height of the permanent flood above sea level.")] float floodLevel = 3f;
        [SerializeField] float westEdge = -130f;

        Phase phase;
        Transform valley, dam, wave;
        readonly List<Beaver> beavers = new();
        readonly List<Transform> chunks = new();
        Transform flood;
        Material water, wood, mud, fur;
        Vector3 BeaverCentre => damPosition + new Vector3(-6f, 1.5f, 0f);

        sealed class Beaver
        {
            public Transform t;
            public Animator anim;
            public Vector3 home;
            public float phase, panicUntil;
            public Rigidbody rb;
        }

        void OnEnable() => Destructible.Collapsed += OnCollapsed;
        void OnDisable() => Destructible.Collapsed -= OnCollapsed;

        void OnCollapsed(Destructible d)
        {
            if (phase == Phase.Closed && d.Type == Destructible.Kind.Bridge) OpenBorders();
        }

        // ---------- Opening the border and building the valley ----------

        void OpenBorders()
        {
            phase = Phase.Waiting;
            // Stretch the north/south walls and the ceiling out to the new edge, and push the east wall back behind the valley.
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

            BuildValley();
            HudNotice.Show("The east border is open! Something is rumbling behind the mountains...", 6f);
            TaskPointers.Add(() => phase == Phase.Waiting ? BeaverCentre : (Vector3?)null, new Color(.85f, .6f, .35f));
        }

        void BuildValley()
        {
            water = waterMaterial ? waterMaterial : Flat(new Color(.25f, .55f, .8f, .72f), true);
            wood = Flat(new Color(.45f, .3f, .17f));
            mud = Flat(new Color(.35f, .27f, .18f));
            fur = Flat(new Color(.5f, .33f, .2f));

            valley = new GameObject("Beaver Valley").transform;
            valley.SetParent(transform, false);
            float floor = damPosition.y;

            // Ground, canyon walls and the lake held back by the dam.
            var ground = Shape(PrimitiveType.Cube, valley, new Vector3((mapMaxX + 125f) * 0.5f - 6f, floor - 1f, -19f), new Vector3(mapMaxX - 119f + 10f, 2f, 212f), Flat(new Color(.4f, .55f, .27f)), true);
            ground.name = "Valley Ground";
            Shape(PrimitiveType.Cube, valley, damPosition + new Vector3(10f, 8f, 48f), new Vector3(150f, 18f, 44f), Flat(new Color(.46f, .44f, .4f)), true);
            Shape(PrimitiveType.Cube, valley, damPosition + new Vector3(10f, 8f, -48f), new Vector3(150f, 18f, 44f), Flat(new Color(.46f, .44f, .4f)), true);
            var lake = Shape(PrimitiveType.Cube, valley, damPosition + new Vector3(44f, 2.0f, 0f), new Vector3(78f, 4.4f, damWidth + 4f), pondMaterial ? pondMaterial : water, false);
            lake.name = "Lake";

            BuildDam();
            if (lodgePrefab) Instantiate(lodgePrefab, damPosition + new Vector3(-12f, 0f, 14f), Quaternion.identity, valley);
            else
            {
                var lodge = Shape(PrimitiveType.Sphere, valley, damPosition + new Vector3(-12f, 0.6f, 14f), new Vector3(7f, 5f, 7f), mud, false);
                lodge.name = "Lodge";
            }

            for (int i = 0; i < beaverCount; i++)
            {
                var pos = damPosition + new Vector3(-4f - (i % 2) * 4f, 0f, -damWidth * 0.5f + damWidth * (i + .5f) / beaverCount);
                beavers.Add(MakeBeaver(pos, i));
            }
        }

        void BuildDam()
        {
            if (damPrefab)
            {
                dam = Instantiate(damPrefab, damPosition, Quaternion.Euler(0f, -90f, 0f), valley).transform;
                foreach (Transform c in dam) chunks.Add(c);
                return;
            }
            dam = new GameObject("Dam").transform;
            dam.SetParent(valley, false);
            dam.position = damPosition;
            const int cols = 5, rows = 2;
            float w = damWidth / cols;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    var log = Shape(PrimitiveType.Cylinder, dam, damPosition + new Vector3(0f, 1.8f + r * 3.5f, -damWidth * 0.5f + (c + .5f) * w), new Vector3(3.6f, w * 0.52f, 3.6f), r == 0 ? mud : wood, false);
                    log.transform.rotation = Quaternion.Euler(90f + Random.Range(-6f, 6f), Random.Range(-8f, 8f), 0f);
                    log.name = "Dam Chunk " + chunks.Count;
                    chunks.Add(log.transform);
                }
        }

        Beaver MakeBeaver(Vector3 pos, int i)
        {
            Transform t;
            Animator anim = null;
            if (beaverPrefab)
            {
                t = Instantiate(beaverPrefab, pos, Quaternion.Euler(0f, 90f + Random.Range(-40f, 40f), 0f), valley).transform;
                anim = t.GetComponentInChildren<Animator>();
            }
            else
            {
                t = new GameObject("Beaver " + i).transform;
                t.SetParent(valley, false);
                t.SetPositionAndRotation(pos, Quaternion.Euler(0f, 90f + Random.Range(-40f, 40f), 0f));
                Shape(PrimitiveType.Capsule, t, pos + Vector3.up * 0.45f, new Vector3(.8f, .6f, .8f), fur, false).transform.rotation = t.rotation * Quaternion.Euler(0f, 0f, 90f);
                Shape(PrimitiveType.Sphere, t, pos + t.forward * .75f + Vector3.up * .6f, Vector3.one * .55f, fur, false);
                Shape(PrimitiveType.Cube, t, pos - t.forward * .95f + Vector3.up * .22f, new Vector3(.55f, .08f, .8f), mud, false);
            }
            return new Beaver { t = t, anim = anim, home = pos, phase = Random.value * 6f };
        }

        // ---------- Triggering the cutscene ----------

        void Update()
        {
            if (phase == Phase.Waiting)
            {
                var cam = Camera.main;
                var player = FindAnyObjectByType<ButterflyController>();
                if (cam && player)
                {
                    var c = BeaverCentre;
                    bool near = (player.transform.position - c).sqrMagnitude < seeDistance * seeDistance;
                    var vp = cam.WorldToViewportPoint(c);
                    bool seen = vp.z > 0f && vp.x > .05f && vp.x < .95f && vp.y > .05f && vp.y < .95f;
                    if (near && seen && (GameFlow.Instance == null || GameFlow.Instance.IsRunning)) StartCoroutine(Cutscene(cam, player));
                }
            }
            Animate();
        }

        void Animate()
        {
            foreach (var b in beavers)
            {
                if (!b.t || b.rb) continue;
                bool panic = Time.time < b.panicUntil;
                if (b.anim) { PlayState(b.anim, panic ? "Panic" : "Gnaw"); continue; }
                float k = Time.time * (panic ? 14f : 4f) + b.phase;
                var pos = b.t.position;
                if (panic) pos += new Vector3(-Time.deltaTime * 5f, 0f, Mathf.Sin(b.phase) * Time.deltaTime * 2f);
                pos.y = b.home.y + Mathf.Abs(Mathf.Sin(k)) * (panic ? .25f : .06f);
                b.t.position = pos;
            }
        }

        static void PlayState(Animator a, string state)
        {
            int h = Animator.StringToHash(state);
            if (a.HasState(0, h) && a.GetCurrentAnimatorStateInfo(0).shortNameHash != h) a.CrossFade(h, .15f);
        }

        // ---------- Cutscene ----------

        IEnumerator Cutscene(Camera cam, ButterflyController player)
        {
            phase = Phase.Cutscene;
            Sfx(revealClip);
            var brain = cam.GetComponent<Unity.Cinemachine.CinemachineBrain>();
            if (brain) brain.enabled = false;
            player.enabled = false;
            var startPos = cam.transform.position;
            var startRot = cam.transform.rotation;
            var centre = BeaverCentre;

            // Shot 1: glide in on the beavers at work.
            HudNotice.Show("Beavers! Their dam holds back a whole lake...", 4f);
            var shot1 = centre + new Vector3(-26f, 10f, -20f);
            for (float t = 0f; t < 4f; t += Time.unscaledDeltaTime)
            {
                float k = Mathf.SmoothStep(0f, 1f, t / 2f);
                Look(cam, Vector3.Lerp(startPos, shot1, k), centre, startRot, Mathf.Clamp01(t / 1.2f));
                yield return null;
            }

            // Shot 2: wide on the dam. The blast from the bridge reaches it and it cracks.
            HudNotice.Show("The blast has cracked the dam!", 3f);
            foreach (var b in beavers) b.panicUntil = Time.time + 30f;
            var shot2 = damPosition + new Vector3(-34f, 7f, 30f);
            Shake(cam, shot2, centre, 1.6f, 0f);
            yield return null;
            Sfx(crackClip); Sfx(chatterClip);
            BlastFx.Boom(damPosition + Vector3.up * 4f, 14f);
            Sfx(explosionClip);
            if (explosionFx) Destroy(Instantiate(explosionFx, damPosition + Vector3.up * 3f, Quaternion.identity, valley), 8f);
            if (impactFx) Destroy(Instantiate(impactFx, damPosition + new Vector3(-6f, 0f, 0f), Quaternion.identity, valley), 8f);
            BreakDam();
            Shake(cam, shot2, centre, 1.4f, .9f);
            yield return Shaking(cam, shot2, centre, 1.2f, 1.1f);

            // The wave.
            StartWave();
            Sfx(rumbleClip);
            if (rushLoop) { rush = Sfx(rushLoop, true); }
            VillagerLull.Begin(100000f); // nobody comes back
            HudNotice.Show("TSUNAMI!", 3f);
            float x = damPosition.x;
            while (wave && wave.position.x > 112f)
            {
                MoveWave(Time.deltaTime);
                Look(cam, new Vector3(wave.position.x - 36f, 9f, damPosition.z + 16f), wave.position + Vector3.up * 3f, cam.transform.rotation, .08f);
                yield return null;
            }

            Sfx(crashClip);
            // Over the village from the east hills.
            var overview = new Vector3(112f, 48f, -19f);
            while (wave && wave.position.x > westEdge)
            {
                MoveWave(Time.deltaTime);
                Look(cam, overview, new Vector3(wave.position.x, 2f, -19f), cam.transform.rotation, .05f);
                yield return null;
            }
            foreach (var cart in FindObjectsByType<TntCart>(FindObjectsSortMode.None)) cart.gameObject.SetActive(false);
            HudNotice.Show("The whole village is underwater.", 4f);
            for (float t = 0f; t < 2.5f; t += Time.unscaledDeltaTime) { Look(cam, overview, new Vector3(0f, floodLevel, -19f), cam.transform.rotation, .05f); yield return null; }

            // Hand control back.
            var fromPos = cam.transform.position; var fromRot = cam.transform.rotation;
            for (float t = 0f; t < 1.5f; t += Time.unscaledDeltaTime)
            {
                float k = Mathf.SmoothStep(0f, 1f, t / 1.5f);
                cam.transform.SetPositionAndRotation(Vector3.Lerp(fromPos, startPos, k), Quaternion.Slerp(fromRot, startRot, k));
                yield return null;
            }
            if (brain) brain.enabled = true;
            player.enabled = true;
            if (wave) Destroy(wave.gameObject);
            if (rush) Destroy(rush.gameObject);
            phase = Phase.Flooded;
        }

        static void Look(Camera cam, Vector3 pos, Vector3 target, Quaternion from, float turn)
        {
            var t = cam.transform;
            t.position = Vector3.Lerp(t.position, pos, 1f - Mathf.Exp(-3f * Time.unscaledDeltaTime)) ;
            var want = Quaternion.LookRotation(target - t.position);
            t.rotation = Quaternion.Slerp(t.rotation, want, Mathf.Max(turn, 1f - Mathf.Exp(-4f * Time.unscaledDeltaTime)));
        }

        // Camera shake (fire-and-forget helper plus a timed version).
        static void Shake(Camera cam, Vector3 pos, Vector3 target, float amount, float unused) { }

        IEnumerator Shaking(Camera cam, Vector3 pos, Vector3 target, float seconds, float amount)
        {
            for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
            {
                var jitter = Random.insideUnitSphere * amount * (1f - t / seconds);
                Look(cam, pos + jitter, target, cam.transform.rotation, .1f);
                yield return null;
            }
        }

        // ---------- Dam, wave and flood ----------

        void BreakDam()
        {
            foreach (var c in chunks)
            {
                if (!c) continue;
                foreach (var col in c.GetComponentsInChildren<Collider>()) col.enabled = true;
                if (!c.GetComponent<Collider>()) c.gameObject.AddComponent<BoxCollider>();
                var rb = c.gameObject.AddComponent<Rigidbody>();
                rb.mass = 40f;
                rb.AddForce(new Vector3(-Random.Range(18f, 40f), Random.Range(4f, 14f), Random.Range(-12f, 12f)) * rb.mass, ForceMode.Impulse);
                rb.AddTorque(Random.insideUnitSphere * 120f, ForceMode.Impulse);
            }
            foreach (var b in beavers)
            {
                if (!b.t) continue;
                if (b.anim) PlayState(b.anim, "Tumble");
                b.rb = b.t.gameObject.AddComponent<Rigidbody>();
                if (!b.t.GetComponentInChildren<Collider>()) b.t.gameObject.AddComponent<SphereCollider>().radius = .6f;
                b.rb.AddForce(new Vector3(-Random.Range(6f, 14f), Random.Range(5f, 10f), Random.Range(-5f, 5f)), ForceMode.Impulse);
                b.rb.AddTorque(Random.insideUnitSphere * 12f, ForceMode.Impulse);
            }
            Destructible.Blast(damPosition, 3f, 5f);
        }

        void StartWave()
        {
            float zSpan = 220f;
            if (wavePrefab)
            {
                // The curl is 40 m wide along X with its front on +Z: turn it to face west and stretch it across the valley.
                wave = Instantiate(wavePrefab, new Vector3(damPosition.x - 4f, damPosition.y, damPosition.z), Quaternion.Euler(0f, -90f, 0f), valley).transform;
                wave.localScale = new Vector3(zSpan / 40f, waveHeight / 9f, 1f);
                if (waterMaterial) foreach (var r in wave.GetComponentsInChildren<Renderer>()) r.sharedMaterial = waterMaterial;
                if (sprayFx) for (float z = -zSpan * .5f + 20f; z < zSpan * .5f; z += 40f)
                    Instantiate(sprayFx, wave.position + new Vector3(0f, waveHeight, z), Quaternion.identity, wave);
            }
            else
            {
                wave = Shape(PrimitiveType.Cube, valley, new Vector3(damPosition.x - 4f, damPosition.y + waveHeight * 0.5f, damPosition.z), new Vector3(7f, waveHeight, zSpan), water, false).transform;
                wave.name = "Tsunami";
            }
            flood = Shape(PrimitiveType.Cube, valley, new Vector3(0f, damPosition.y, damPosition.z), Vector3.one, floodMaterial ? floodMaterial : water, false).transform;
            flood.name = "Flood";
            UpdateFlood();
        }

        float lastBlastX = float.MaxValue;

        void MoveWave(float dt)
        {
            var p = wave.position;
            p.x -= waveSpeed * dt;
            wave.position = p;
            // The crest bobs a little and everything in its path is wrecked.
            wave.localScale = new Vector3(wave.localScale.x, wave.localScale.y, wave.localScale.z);
            if (lastBlastX - p.x > 8f)
            {
                lastBlastX = p.x;
                for (float z = -110f; z <= 80f; z += 28f) Destructible.Blast(new Vector3(p.x - 4f, 1f, z), 18f, 10f);
            }
            UpdateFlood();
        }

        void UpdateFlood()
        {
            if (!flood || !wave) return;
            float front = wave.position.x;
            float k = Mathf.Clamp01((damPosition.x - front) / (damPosition.x - westEdge));
            float top = Mathf.Lerp(damPosition.y + .5f, floodLevel, Mathf.Clamp01(k * 3f));
            float east = mapMaxX;
            float height = top - (damPosition.y - 2f);
            flood.localScale = new Vector3(east - front, height, 230f);
            flood.position = new Vector3((east + front) * 0.5f, damPosition.y - 2f + height * 0.5f, damPosition.z);
        }

        // ---------- Helpers ----------

        AudioSource rush;

        // Flat (non-positional) sound so the cutscene camera hears everything.
        AudioSource Sfx(AudioClip clip, bool loop = false)
        {
            if (!clip) return null;
            var go = new GameObject("Sfx " + clip.name);
            var a = go.AddComponent<AudioSource>();
            a.clip = clip; a.loop = loop; a.spatialBlend = 0f; a.volume = GameSettings.SfxVolume * .8f; a.Play();
            if (!loop) Destroy(go, clip.length + .5f);
            return a;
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
            if (transparent)
            {
                var m = new Material(Shader.Find("Sprites/Default")) { color = c };
                return m;
            }
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
            mat.color = c;
            return mat;
        }
    }
}
