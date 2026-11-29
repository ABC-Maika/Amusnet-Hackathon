using System;
using System.Collections;
using Amusnet.Mess;
using Amusnet.World;
using Butterfly.Death;
using Amusnet.Audio;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Random = UnityEngine.Random;

/// <summary>
/// Rare ending: at the start of every in-game day (WeatherSystem's day cycle) there is a 1 in 50 chance that a
/// meteorite hits the village at a random moment that day. The screen goes black, a shot follows the meteorite
/// down through the sky, then a wide shot shows it hit the village and blow it apart in a mushroom cloud. The run
/// ends through the win screen ("You lost, but your enemies lost too."). Plays through GameFlow.Win(), so gameplay, deaths and pause stop meanwhile.
/// Everything is built from primitives and particles, no assets. Village carries a "Meteor Strike" object; in maps
/// without one it is added to the GameFlow object at load.
/// </summary>
public class MeteorStrike : MonoBehaviour
{
    [Tooltip("Chance per in-game day that the meteorite comes.")]
    [Range(0f, 1f)] public float chancePerDay = 1f / 50f;
    [Tooltip("Day length used when the map has no WeatherSystem.")]
    public float fallbackDayLength = 180f;
    [Tooltip("Earliest strike after the roll, in seconds.")]
    public float minDelay = 8f;

    [Header("Cinematic")]
    public float fadeToBlack = 0.8f;
    public float blackHold = 1.6f;
    public float skyShot = 4f;
    public float impactShot = 2.2f;
    public float aftermath = 7f;
    public float meteorRadius = 17.5f;

    WeatherSystem weather;
    int rolledDay = -1;
    float strikeIn = -1f;
    float runTime;
    bool playing;

    // Screen overlay (drawn with OnGUI on top of everything).
    Color overlay = new Color(0f, 0f, 0f, 0f);
    string caption;
    float captionAlpha;
    // Fog is thinned while the cinematic plays so the meteorite can be seen from afar.
    bool thinFog;
    // From the strike until the next run: lift the night lighting so the blast and the ruins can be seen.
    bool lit;
    float shake;

    /// <summary>Raised the frame the meteorite lands (impact point, village radius), so other endings can react:
    /// the tsunami's flood boils away, for one.</summary>
    public static event Action<Vector3, float> Impacted;

    /// <summary>Starts the meteorite right now (testing). Only during live play.</summary>
    [ContextMenu("Strike now")]
    public void StrikeNow()
    {
        var flow = GameFlow.Instance;
        if (flow == null || !flow.IsRunning || playing) return;
        if (Amusnet.World.EndingProgress.IsDone(Amusnet.World.EndingProgress.Meteor)) return; // already seen: saved
        if (!Amusnet.World.EndingProgress.Unlocked(Amusnet.World.EndingProgress.Meteor)) return; // the meteor is the grand finale, after every other ending
        if (DeathManager.Instance != null && DeathManager.Instance.IsDying) return; // the death camera owns the view
        var previous = flow.WinCinematic;
        flow.WinCinematic = Play;
        Amusnet.World.EndingProgress.MarkDone(Amusnet.World.EndingProgress.Meteor);
        flow.Win();
        flow.WinCinematic = previous;
    }

    // Rides along with GameFlow in whichever scene runs the game, so no scene has to carry it.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
        Attach();
    }

    static void OnSceneLoaded(UnityEngine.SceneManagement.Scene _, UnityEngine.SceneManagement.LoadSceneMode __) => Attach();

    static void Attach()
    {
        var flow = GameFlow.Instance;
        if (flow != null && !FindAnyObjectByType<MeteorStrike>()) flow.gameObject.AddComponent<MeteorStrike>();
    }

    // A meteorite placed in the map (Village has one) wins over the copy riding on GameFlow, so only one rolls.
    void Awake()
    {
        var flow = GameFlow.Instance;
        if (flow == null || flow.gameObject == gameObject) return;
        var rider = flow.GetComponent<MeteorStrike>();
        if (rider != null && !rider.playing) Destroy(rider);
    }

    void Update()
    {
        var flow = GameFlow.Instance;
        if (playing || flow == null || !flow.IsRunning) return;
        // ` (key above Tab) calls the meteorite in at once.
        if (Keyboard.current != null && Keyboard.current.backquoteKey.wasPressedThisFrame) { StrikeNow(); return; }
        if (!weather) weather = FindAnyObjectByType<WeatherSystem>();
        runTime += Time.deltaTime;

        float dayLength = weather ? weather.dayLength : fallbackDayLength;
        float progress = weather ? weather.DayProgress : runTime / fallbackDayLength;
        int day = Mathf.FloorToInt(progress);
        if (rolledDay < 0) rolledDay = day; // the day the run starts on is not a new day: no roll until the next one
        if (day != rolledDay)
        {
            rolledDay = day;
            float left = (1f - (progress - day)) * dayLength;
            strikeIn = Random.value < chancePerDay ? Random.Range(minDelay, Mathf.Max(minDelay, left)) : -1f;
        }
        if (strikeIn < 0f) return;
        strikeIn -= Time.deltaTime;
        bool dying = DeathManager.Instance != null && DeathManager.Instance.IsDying;
        if (strikeIn <= 0f && !dying) { strikeIn = -1f; StrikeNow(); }
    }

    void Play(Action onDone)
    {
        playing = true;
        StartCoroutine(Run(onDone));
    }

    IEnumerator Run(Action onDone)
    {
        var cam = Camera.main;
        GameHUD.Instance?.SetWinText("GAME OVER?", "You lost,", "", "but your enemies lost too.");
        // No dark scrim over the ruins: the end screen should show what is left.
        GameHUD.Instance?.GetComponent<UIDocument>()?.rootVisualElement.Q("winScreen")?.RemoveFromClassList("screen--scrim");
        lit = true;

        // 1. The screen turns black.
        for (float t = 0f; t < fadeToBlack; t += Time.deltaTime) { overlay.a = t / fadeToBlack; yield return null; }
        overlay.a = 1f;

        // Take the camera off Cinemachine for the rest of the run.
        if (cam)
        {
            foreach (var mb in cam.GetComponents<MonoBehaviour>())
                if (mb != null && mb.GetType().Name.Contains("CinemachineBrain")) mb.enabled = false;
            cam.farClipPlane = Mathf.Max(cam.farClipPlane, 2000f);
        }
        thinFog = true;

        FindVillage(out Vector3 center, out float radius);
        // The meteorite comes in from a random side, steep and fast.
        float yaw = Random.Range(0f, 360f);
        Vector3 side = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        Vector3 start = center + side * (radius + 320f) + Vector3.up * 260f;
        var meteor = BuildMeteor(start);
        // Aim so the path ends where the rock's underside meets the ground, not where its middle would.
        Vector3 path = center + Vector3.up * (meteorRadius * 0.5f) - start;

        caption = "Meanwhile, far above the village...";
        for (float t = 0f; t < blackHold; t += Time.deltaTime)
        {
            captionAlpha = Mathf.Clamp01(Mathf.Min(t / 0.4f, (blackHold - t) / 0.4f));
            yield return null;
        }
        captionAlpha = 0f;

        // 2. Sky shot: the camera rides beside the meteorite as it dives towards the village below.
        // The roar is timed to land with the impact (skyShot + impactShot is about its length).
        AudioManager.PlayFlat(SoundCue.Meteor, .9f);
        float skyEnd = 0.7f;
        for (float t = 0f; t < skyShot; t += Time.deltaTime)
        {
            float k = t / skyShot;
            overlay.a = 1f - Mathf.Clamp01(t / 0.5f);
            meteor.position = start + path * (k * skyEnd);
            meteor.Rotate(Vector3.one * 120f * Time.deltaTime, Space.Self);
            if (cam)
            {
                Vector3 across = Vector3.Cross(Vector3.up, path.normalized).normalized;
                cam.transform.position = meteor.position - path.normalized * (meteorRadius * 5f) + across * (meteorRadius * 4.5f) + Vector3.up * (meteorRadius * 1.2f);
                // Look past the meteorite at the village so both are in frame.
                Vector3 look = Vector3.Lerp(meteor.position, center, 0.12f) - cam.transform.position;
                cam.transform.rotation = Quaternion.LookRotation(look, Vector3.up);
            }
            yield return null;
        }

        thinFog = false;

        // 3. Impact shot: a wide view of the village; the meteorite falls in and explodes.
        Vector3 camPos = center - side * (radius + 45f) + Vector3.up * (radius * 0.35f + 18f);
        camPos += Vector3.Cross(Vector3.up, side) * 25f;
        for (float t = 0f; t < impactShot; t += Time.deltaTime)
        {
            float k = Mathf.Lerp(skyEnd, 1f, t / impactShot);
            meteor.position = start + path * k;
            meteor.Rotate(Vector3.one * 120f * Time.deltaTime, Space.Self);
            if (cam)
            {
                cam.transform.position = camPos;
                Vector3 look = Vector3.Lerp(center, meteor.position, 0.25f) - camPos;
                cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, Quaternion.LookRotation(look), t < 0.05f ? 1f : 5f * Time.deltaTime);
            }
            yield return null;
        }

        // The flash goes up the very frame the rock touches down; the heavy blast work runs behind it.
        foreach (var r in meteor.GetComponentsInChildren<Renderer>()) r.enabled = false;
        foreach (var ps in meteor.GetComponentsInChildren<ParticleSystem>()) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        Destroy(meteor.gameObject);
        overlay = new Color(1f, 0.95f, 0.85f, 1f);
        AudioManager.PlayFlat(SoundCue.MeteorImpact, 1f); // full volume, not distance-faded: the blast is huge
        yield return null;
        Explode(center, radius);
        shake = 4f;

        // 4. Aftermath: the flash fades, the ground shakes, the camera backs away and tilts up to the mushroom cloud.
        for (float t = 0f; t < aftermath; t += Mathf.Min(Time.deltaTime, 1f / 30f))
        {
            float k = t / aftermath;
            overlay.a = Mathf.Clamp01(1f - t / 1.5f);
            shake = Mathf.MoveTowards(shake, 0f, Time.deltaTime * 0.7f);
            if (cam)
            {
                float back = 1f - (1f - k) * (1f - k);
                Vector3 drift = (Flat(camPos - center)).normalized * (back * radius * 1.6f) + Vector3.up * (back * radius * 0.5f);
                cam.transform.position = camPos + drift + Random.insideUnitSphere * shake * 0.8f * GameSettings.ShakeScale;
                Vector3 look = center + Vector3.up * Mathf.Lerp(8f, radius * 1.1f, back);
                cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation,
                    Quaternion.LookRotation(look - cam.transform.position), 3f * Time.deltaTime);
            }
            yield return null;
        }

        overlay.a = 0f;
        playing = false;
        onDone();
    }

    void LateUpdate()
    {
        // WeatherSystem and VillageAtmosphere set the fog every frame; thin it after them.
        if (thinFog) RenderSettings.fogDensity *= 0.2f;

        if (lit && !playing && (GameFlow.Instance == null || GameFlow.Instance.Current != GameFlow.State.Won)) lit = false;
        if (!lit) return;
        if (!weather) weather = FindAnyObjectByType<WeatherSystem>();
        float night = weather ? 1f - weather.Daylight : 0f;
        if (night <= 0f) return;
        // Night: bright ambient, warm smoky fog, and a moon-like key light from above.
        RenderSettings.ambientLight = Color.Lerp(RenderSettings.ambientLight, new Color(0.85f, 0.8f, 0.76f), night);
        RenderSettings.fogColor = Color.Lerp(RenderSettings.fogColor, new Color(0.5f, 0.44f, 0.4f), night);
        var sun = weather.sun;
        if (sun)
        {
            if (sun.transform.forward.y > -0.3f) sun.transform.rotation = Quaternion.Euler(40f, -32f, 0f);
            sun.intensity = Mathf.Max(sun.intensity, 1.4f * night);
        }
    }

    void OnGUI()
    {
        if (overlay.a > 0.001f)
        {
            GUI.color = overlay;
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        }
        if (caption != null && captionAlpha > 0.001f)
        {
            GUI.color = new Color(1f, 1f, 1f, captionAlpha);
            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(34 * Screen.height / 1080f),
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Italic
            };
            GUI.Label(new Rect(0, 0, Screen.width, Screen.height), caption, style);
        }
        GUI.color = Color.white;
    }

    // The village is where its houses are; without any, around the fountain or the camera.
    static void FindVillage(out Vector3 center, out float radius)
    {
        var houses = FindObjectsByType<Destructible>();
        Vector3 sum = Vector3.zero;
        int n = 0;
        // Bounds, not the transform: the tsunami carries the houses' transforms off west before hiding them.
        foreach (var d in houses) if (d.Type == Destructible.Kind.House) { sum += d.Bounds.center; n++; }
        if (n > 0) center = sum / n;
        else if (GameObject.Find("Fountain") is { } fountain) center = fountain.transform.position;
        else center = Camera.main ? Camera.main.transform.position : Vector3.zero;
        center.y = WinWalker.GroundY(center, center.y);

        radius = 25f;
        foreach (var d in houses)
            if (d.Type == Destructible.Kind.House) radius = Mathf.Max(radius, Vector3.Distance(Flat(d.Bounds.center), Flat(center)));
        radius = Mathf.Min(radius, 120f);
    }

    static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

    void Explode(Vector3 center, float radius)
    {
        float blast = radius + 15f;
        Impacted?.Invoke(center, radius);
        MushroomCloud(center, radius);
        // Houses going up all over the village.
        for (int i = 0; i < 12; i++)
        {
            Vector2 r = Random.insideUnitCircle * radius;
            Vector3 p = center + new Vector3(r.x, 0f, r.y);
            p.y = WinWalker.GroundY(p, center.y) + 1f;
            BlastFx.Boom(p, Random.Range(12f, 22f));
        }
        DustRing(center, blast);

        // Every house, tree and bridge falls; every prop goes flying.
        Destructible.Blast(center, blast, 40f);
        var done = new System.Collections.Generic.HashSet<IChainReactionTarget>();
        foreach (var h in Physics.OverlapSphere(center, blast, ~0, QueryTriggerInteraction.Collide))
        {
            foreach (var target in h.GetComponentsInParent<IChainReactionTarget>())
                if (done.Add(target)) target.TriggerChain(center, 3f);
            var body = h.attachedRigidbody;
            if (body != null && !body.isKinematic)
                body.AddExplosionForce(40f, center, blast, 3f, ForceMode.Impulse);
        }

        // A scorched crater.
        var crater = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        crater.name = "Meteor Crater";
        Destroy(crater.GetComponent<Collider>());
        crater.transform.position = center + Vector3.up * 0.05f;
        crater.transform.localScale = new Vector3(radius * 1.1f, 0.05f, radius * 1.1f);
        Tint(crater.GetComponent<Renderer>(), new Color(0.08f, 0.06f, 0.05f), Color.black, 0.1f);
        var embers = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(embers.GetComponent<Collider>());
        embers.transform.SetParent(crater.transform, false);
        embers.transform.localScale = new Vector3(0.45f, 1.2f, 0.45f);
        Tint(embers.GetComponent<Renderer>(), new Color(0.3f, 0.08f, 0.02f), new Color(2.5f, 0.6f, 0.1f), 0.2f);
    }

    // The main blast: a white-hot fireball, a rising stem of fire and smoke topped by a billowing mushroom cap,
    // a shockwave racing over the ground, flaming rocks thrown out of the crater and a hard light fading to red.
    void MushroomCloud(Vector3 center, float radius)
    {
        float s = radius;
        var root = new GameObject("Meteor Blast").transform;
        root.position = center;
        Destroy(root.gameObject, 30f);

        // At night the smoke is lit from below by the fire, so it reads against the dark sky.
        if (!weather) weather = FindAnyObjectByType<WeatherSystem>();
        float night = weather ? 1f - weather.Daylight : 0f;
        Color Smoke(Color c) => Color.Lerp(c, new Color(0.62f, 0.42f, 0.32f), night * 0.65f);
        var fireToSmoke = Grad((new Color(1f, 1f, 0.9f), 1f, 0f), (new Color(1f, 0.78f, 0.3f), 1f, 0.1f), (new Color(1f, 0.4f, 0.08f), 0.95f, 0.25f),
                               (Smoke(new Color(0.45f, 0.16f, 0.07f)), 0.9f, 0.45f), (Smoke(new Color(0.16f, 0.14f, 0.13f)), 0.8f, 0.7f), (Smoke(new Color(0.1f, 0.1f, 0.1f)), 0f, 1f));
        var smokeFromFire = Grad((new Color(1f, 0.6f, 0.2f), 0.9f, 0f), (Smoke(new Color(0.5f, 0.22f, 0.1f)), 0.9f, 0.25f), (Smoke(new Color(0.22f, 0.2f, 0.19f)), 0.85f, 0.55f),
                                 (Smoke(new Color(0.14f, 0.13f, 0.13f)), 0f, 1f));

        // Fireball: a dome of fire bursting out of the impact and slowing down.
        var ball = Particles(root, "Fireball", center + Vector3.up * 2f, 0.3f, new Vector2(1.8f, 3.5f), new Vector2(s * 0.3f, s * 0.7f), new Vector2(s * 0.35f, s * 0.7f), fireToSmoke, -0.05f, 700);
        Bursts(ball, (0f, 320), (0.12f, 200));
        var shape = ball.shape; shape.shapeType = ParticleSystemShapeType.Hemisphere; shape.radius = s * 0.12f;
        Grow(ball, 0.5f, 1.7f);
        Brake(ball, s * 0.04f, 0.12f);

        // Stem: a column of fire and smoke climbing up from the crater.
        var stem = Particles(root, "Stem", center, 2.5f, new Vector2(3.5f, 5f), new Vector2(s * 0.35f, s * 0.45f), new Vector2(s * 0.25f, s * 0.45f), smokeFromFire, 0f, 900);
        var e = stem.emission; e.rateOverTime = 160f;
        shape = stem.shape; shape.shapeType = ParticleSystemShapeType.Cone; shape.angle = 5f; shape.radius = s * 0.12f; shape.rotation = new Vector3(-90f, 0f, 0f);
        Grow(stem, 0.6f, 1.5f);
        Brake(stem, s * 0.05f, 0.045f);

        // Cap: the mushroom head rolling outwards at the top of the stem, drifting higher.
        var cap = Particles(root, "Cap", center + Vector3.up * s * 0.9f, 3f, new Vector2(5f, 7.5f), new Vector2(s * 0.06f, s * 0.16f), new Vector2(s * 0.5f, s * 0.9f), smokeFromFire, 0f, 700);
        Bursts(cap, (0.35f, 140), (0.8f, 90));
        e = cap.emission; e.rateOverTime = 45f;
        shape = cap.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = s * 0.4f; shape.scale = new Vector3(1.3f, 0.4f, 1.3f);
        Grow(cap, 0.5f, 1.4f);
        cap.gameObject.AddComponent<Rise>().speed = s * 0.12f;

        // Shockwave: a bright ring and a skirt of dust racing out over the ground.
        var ring = new GameObject("Shockwave").AddComponent<Shockwave>();
        ring.transform.SetParent(root, false);
        ring.Init(center + Vector3.up * 1.5f, s * 3.2f, 1.6f);
        var skirt = Particles(root, "Shock Dust", center + Vector3.up * 1.5f, 0.2f, new Vector2(2f, 3.2f), new Vector2(s * 1.1f, s * 1.5f), new Vector2(s * 0.2f, s * 0.4f),
                              Grad((new Color(0.75f, 0.65f, 0.5f), 0.9f, 0f), (new Color(0.5f, 0.42f, 0.34f), 0.7f, 0.5f), (new Color(0.4f, 0.36f, 0.32f), 0f, 1f)), 0f, 600);
        Bursts(skirt, (0f, 400));
        shape = skirt.shape; shape.shapeType = ParticleSystemShapeType.Circle; shape.radius = s * 0.1f; shape.radiusThickness = 0f; shape.rotation = new Vector3(-90f, 0f, 0f);
        Grow(skirt, 0.6f, 1.8f);
        Brake(skirt, s * 0.1f, 0.06f);

        // Embers raining down.
        var embers = Particles(root, "Embers", center + Vector3.up * 4f, 0.5f, new Vector2(2f, 4.5f), new Vector2(s * 0.4f, s * 1f), new Vector2(0.5f, 1.6f),
                               Grad((new Color(1f, 0.95f, 0.6f), 1f, 0f), (new Color(1f, 0.5f, 0.1f), 1f, 0.6f), (new Color(0.6f, 0.15f, 0.05f), 0f, 1f)), 1f, 800);
        Bursts(embers, (0f, 500), (0.2f, 250));
        shape = embers.shape; shape.shapeType = ParticleSystemShapeType.Hemisphere; shape.radius = s * 0.1f;

        // Flaming chunks of the meteorite flung out of the crater.
        var rockMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        if (rockMat.HasProperty("_BaseColor")) rockMat.SetColor("_BaseColor", new Color(0.18f, 0.16f, 0.15f));
        var trailMat = new Material(Shader.Find("Sprites/Default"));
        var trailGrad = Grad((new Color(1f, 0.85f, 0.4f), 1f, 0f), (new Color(1f, 0.4f, 0.1f), 0.9f, 0.25f), (new Color(0.2f, 0.18f, 0.17f), 0f, 1f));
        for (int i = 0; i < 40; i++)
        {
            var chunk = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            chunk.name = "Meteor Chunk";
            chunk.transform.SetParent(root, false);
            chunk.transform.position = center + Vector3.up * 3f + Random.insideUnitSphere * s * 0.1f;
            float size = Random.Range(0.8f, 3.2f);
            chunk.transform.localScale = new Vector3(size, size * Random.Range(0.6f, 1f), size * Random.Range(0.7f, 1.1f));
            chunk.GetComponent<Renderer>().sharedMaterial = rockMat;
            Vector3 dir = Random.onUnitSphere; dir.y = Mathf.Abs(dir.y) + 0.5f;
            var body = chunk.AddComponent<Rigidbody>();
            body.mass = size * 5f;
            body.linearVelocity = dir.normalized * Random.Range(s * 0.35f, s * 0.75f);
            body.angularVelocity = Random.insideUnitSphere * 6f;
            var trail = chunk.AddComponent<TrailRenderer>();
            trail.time = 1.1f; trail.minVertexDistance = 0.5f; trail.material = trailMat; trail.colorGradient = trailGrad;
            trail.widthCurve = AnimationCurve.EaseInOut(0f, size * 1.6f, 1f, 0f);
            Destroy(chunk, Random.Range(6f, 9f));
        }

        // The flash lights up the whole valley, then cools to a red glow.
        var light = new GameObject("Blast Light").AddComponent<Light>();
        light.transform.SetParent(root, false);
        light.transform.position = center + Vector3.up * s * 0.5f;
        light.range = s * 9f;
        light.gameObject.AddComponent<BlastLight>();

        foreach (var ps in root.GetComponentsInChildren<ParticleSystem>()) ps.Play();
    }

    // One code-built, one-shot particle system with the soft round sprite.
    static ParticleSystem Particles(Transform parent, string name, Vector3 pos, float duration, Vector2 life, Vector2 speed, Vector2 size, Gradient color, float gravity, int max)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = pos;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = false; main.duration = duration; main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
        main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = gravity;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = max;
        var emission = ps.emission; emission.rateOverTime = 0f;
        var col = ps.colorOverLifetime; col.enabled = true; col.color = color;
        var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);
        go.GetComponent<ParticleSystemRenderer>().sharedMaterial = SoftMaterial();
        return ps;
    }

    static void Bursts(ParticleSystem ps, params (float time, short count)[] bursts)
    {
        var list = new ParticleSystem.Burst[bursts.Length];
        for (int i = 0; i < bursts.Length; i++) list[i] = new ParticleSystem.Burst(bursts[i].time, bursts[i].count);
        var e = ps.emission; e.SetBursts(list);
    }

    static void Grow(ParticleSystem ps, float from, float to)
    {
        var sz = ps.sizeOverLifetime; sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, from, 1f, to));
    }

    static void Brake(ParticleSystem ps, float limit, float dampen)
    {
        var lim = ps.limitVelocityOverLifetime; lim.enabled = true; lim.limit = limit; lim.dampen = dampen;
    }

    static Gradient Grad(params (Color color, float alpha, float time)[] keys)
    {
        var c = new GradientColorKey[keys.Length];
        var a = new GradientAlphaKey[keys.Length];
        for (int i = 0; i < keys.Length; i++) { c[i] = new GradientColorKey(keys[i].color, keys[i].time); a[i] = new GradientAlphaKey(keys[i].alpha, keys[i].time); }
        var g = new Gradient();
        g.SetKeys(c, a);
        return g;
    }

    // Keeps the mushroom cap climbing while it billows.
    sealed class Rise : MonoBehaviour
    {
        public float speed;
        float t;
        void Update() { t += Time.deltaTime; transform.position += Vector3.up * speed * Mathf.Exp(-t * 0.35f) * Time.deltaTime; }
    }

    // A bright ring of air racing outwards along the ground, fading as it goes.
    sealed class Shockwave : MonoBehaviour
    {
        LineRenderer line;
        Vector3 center;
        float reach, duration, t;
        const int Points = 96;

        public void Init(Vector3 at, float maxRadius, float seconds)
        {
            center = at; reach = maxRadius; duration = seconds;
            line = gameObject.AddComponent<LineRenderer>();
            line.loop = true; line.positionCount = Points; line.useWorldSpace = true;
            line.material = new Material(Shader.Find("Sprites/Default"));
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Update();
        }

        void Update()
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / duration);
            float r = reach * (1f - (1f - k) * (1f - k));
            for (int i = 0; i < Points; i++)
            {
                float a = i * Mathf.PI * 2f / Points;
                Vector3 p = center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
                p.y = WinWalker.GroundY(p, center.y) + 1.5f;
                line.SetPosition(i, p);
            }
            line.widthMultiplier = Mathf.Lerp(reach * 0.08f, reach * 0.02f, k);
            var c = Color.Lerp(new Color(1f, 0.95f, 0.85f), new Color(0.8f, 0.7f, 0.55f), k);
            c.a = 1f - k;
            line.startColor = line.endColor = c;
            if (k >= 1f) Destroy(gameObject);
        }
    }

    // White-hot for an instant, then orange, then a dim red glow from the crater.
    sealed class BlastLight : MonoBehaviour
    {
        Light l;
        float t;
        void Awake() { l = GetComponent<Light>(); Update(); }
        void Update()
        {
            t += Time.deltaTime;
            l.intensity = Mathf.Lerp(8f, 200f, Mathf.Exp(-t * 1.2f));
            l.color = Color.Lerp(new Color(1f, 0.35f, 0.12f), new Color(1f, 0.92f, 0.8f), Mathf.Exp(-t * 2f));
        }
    }

    // A wall of dust rolling out from the impact.
    static void DustRing(Vector3 center, float radius)
    {
        var go = new GameObject("Meteor Dust");
        go.transform.position = center + Vector3.up;
        Destroy(go, 12f);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = false; main.duration = 0.5f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(3f, 5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(radius * 0.3f, radius * 0.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(8f, 16f);
        main.startColor = new Color(0.45f, 0.38f, 0.3f, 0.75f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 400;
        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 220) });
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 2f;
        shape.rotation = new Vector3(-90f, 0f, 0f); // flat on the ground, flying outwards
        var limit = ps.limitVelocityOverLifetime;
        limit.enabled = true; limit.dampen = 0.08f; limit.limit = 2f;
        var color = ps.colorOverLifetime;
        color.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(new Color(0.55f, 0.45f, 0.35f), 0f), new GradientColorKey(new Color(0.3f, 0.28f, 0.27f), 1f) },
                  new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
        color.color = g;
        go.GetComponent<ParticleSystemRenderer>().sharedMaterial = SoftMaterial();
        ps.Play();
    }

    Transform BuildMeteor(Vector3 at)
    {
        var root = new GameObject("Meteorite").transform;
        root.position = at;

        // A grey, cratered space rock.
        var rock = new GameObject("Rock");
        rock.transform.SetParent(root, false);
        rock.transform.localScale = Vector3.one * meteorRadius;
        BuildRock(rock);

        var trail = root.gameObject.AddComponent<TrailRenderer>();
        trail.time = 1.6f;
        trail.widthCurve = AnimationCurve.EaseInOut(0f, meteorRadius * 1.6f, 1f, 0f);
        trail.minVertexDistance = 1f;
        trail.material = new Material(Shader.Find("Sprites/Default"));
        var tg = new Gradient();
        tg.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.95f, 0.6f), 0f), new GradientColorKey(new Color(1f, 0.45f, 0.1f), 0.3f), new GradientColorKey(new Color(0.25f, 0.22f, 0.2f), 1f) },
                   new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.4f), new GradientAlphaKey(0f, 1f) });
        trail.colorGradient = tg;

        // Fire and smoke streaming off it.
        var fire = new GameObject("Fire").AddComponent<ParticleSystem>();
        fire.transform.SetParent(root, false);
        fire.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = fire.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 2f);
        main.startSize = new ParticleSystem.MinMaxCurve(meteorRadius * 0.5f, meteorRadius * 1.1f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 900;
        var emission = fire.emission;
        emission.rateOverTime = 220f;
        var shape = fire.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = meteorRadius * 0.9f;
        var color = fire.colorOverLifetime;
        color.enabled = true;
        var fg = new Gradient();
        fg.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.9f, 0.5f), 0f), new GradientColorKey(new Color(1f, 0.35f, 0.08f), 0.35f), new GradientColorKey(new Color(0.2f, 0.18f, 0.17f), 1f) },
                   new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.7f, 0.4f), new GradientAlphaKey(0f, 1f) });
        color.color = fg;
        fire.GetComponent<ParticleSystemRenderer>().sharedMaterial = SoftMaterial();
        fire.Play();

        var glow = new GameObject("Glow").AddComponent<Light>();
        glow.transform.SetParent(root, false);
        glow.color = new Color(1f, 0.6f, 0.25f);
        glow.range = meteorRadius * 18f;
        glow.intensity = 60f;
        return root;
    }

    // ---------- the rock ----------
    // A dense lat-long sphere pushed into a lumpy potato pitted with craters of every size, and a generated
    // grey stone texture darkened in the hollows, like a real meteorite. Plain URP Lit (no keywords), so it
    // renders the same in a build as in the Editor.

    struct Crater { public Vector3 dir; public float size, cosReach; }

    static Crater[] Craters(int count, float min, float max)
    {
        var list = new Crater[count];
        for (int i = 0; i < count; i++)
        {
            float size = Random.Range(min, max);
            list[i] = new Crater { dir = Random.onUnitSphere, size = size, cosReach = Mathf.Cos(Mathf.Min(Mathf.PI, size * 1.8f)) };
        }
        return list;
    }

    // Bowl below the surface, raised rim around it.
    static float CraterHeight(Vector3 n, Crater[] craters, float depth)
    {
        float h = 0f;
        foreach (var c in craters)
        {
            float dot = Vector3.Dot(n, c.dir);
            if (dot < c.cosReach) continue;
            float d = Mathf.Acos(Mathf.Clamp(dot, -1f, 1f)) / c.size;
            if (d < 1f) h += c.size * depth * (d * d - 1f);
            float rim = (d - 1f) / 0.25f;
            h += c.size * depth * 0.3f * Mathf.Exp(-rim * rim);
        }
        return h;
    }

    static Vector3 Dir(float u, float v)
    {
        float lon = u * Mathf.PI * 2f, lat = (v - 0.5f) * Mathf.PI;
        return new Vector3(Mathf.Cos(lat) * Mathf.Cos(lon), Mathf.Sin(lat), Mathf.Cos(lat) * Mathf.Sin(lon));
    }

    static void BuildRock(GameObject rock)
    {
        var lumps = new (Vector3 dir, float size, float amount)[8];
        for (int i = 0; i < lumps.Length; i++)
            lumps[i] = (Random.onUnitSphere, Random.Range(0.6f, 1.2f), Random.Range(-0.13f, 0.15f));
        var big = Craters(3, 0.3f, 0.45f);
        var medium = Craters(14, 0.1f, 0.2f);
        var small = Craters(90, 0.035f, 0.08f);
        Vector3 squash = new Vector3(1f, Random.Range(0.82f, 0.92f), Random.Range(0.88f, 0.98f));
        Vector3 seed = Random.insideUnitSphere * 50f;

        float Shape(Vector3 n)
        {
            float r = 1f;
            foreach (var (dir, size, amount) in lumps)
            {
                float d = Mathf.Acos(Mathf.Clamp(Vector3.Dot(n, dir), -1f, 1f)) / size;
                if (d < 1f) r += amount * (1f - d * d) * (1f - d * d);
            }
            r += CraterHeight(n, big, 0.4f) + CraterHeight(n, medium, 0.45f) + Detail(n);
            r += (Fbm(n * 2.5f + seed, 3) - 0.5f) * 0.12f;
            return r;
        }
        // Small craters and rough grit.
        float Detail(Vector3 n) => CraterHeight(n, small, 0.5f) + (Fbm(n * 14f + seed, 4) - 0.5f) * 0.04f;

        // Mesh.
        const int W = 384, H = 192;
        var verts = new Vector3[(W + 1) * (H + 1)];
        var uvs = new Vector2[verts.Length];
        for (int j = 0; j <= H; j++)
            for (int i = 0; i <= W; i++)
            {
                float u = (float)i / W, v = (float)j / H;
                Vector3 n = Dir(i == W ? 0f : u, v);
                verts[j * (W + 1) + i] = Vector3.Scale(n * Shape(n), squash);
                uvs[j * (W + 1) + i] = new Vector2(u, v);
            }
        // Smooth normals from the grid itself, wrapping around the seam so it doesn't show.
        var normals = new Vector3[verts.Length];
        for (int j = 0; j <= H; j++)
            for (int i = 0; i <= W; i++)
            {
                Vector3 p = verts[j * (W + 1) + i];
                Vector3 east = verts[j * (W + 1) + (i + 1) % W] - verts[j * (W + 1) + (i + W - 1) % W];
                Vector3 north = verts[Mathf.Min(H, j + 1) * (W + 1) + i] - verts[Mathf.Max(0, j - 1) * (W + 1) + i];
                Vector3 nrm = Vector3.Cross(north, east);
                if (nrm.sqrMagnitude < 1e-10f) nrm = p;
                if (Vector3.Dot(nrm, p) < 0f) nrm = -nrm;
                normals[j * (W + 1) + i] = nrm.normalized;
            }
        var tris = new int[W * H * 6];
        int k = 0;
        for (int j = 0; j < H; j++)
            for (int i = 0; i < W; i++)
            {
                int a = j * (W + 1) + i, b = a + 1, c = a + W + 1, d = c + 1;
                tris[k++] = a; tris[k++] = c; tris[k++] = b;
                tris[k++] = b; tris[k++] = c; tris[k++] = d;
            }
        // Face outwards: Unity's front faces are clockwise seen from outside.
        int t0 = (H / 2) * W * 6;
        Vector3 fa = verts[tris[t0]], fb = verts[tris[t0 + 1]], fc = verts[tris[t0 + 2]];
        if (Vector3.Dot(Vector3.Cross(fb - fa, fc - fa), fa) < 0f)
            for (int i = 0; i < tris.Length; i += 3) (tris[i + 1], tris[i + 2]) = (tris[i + 2], tris[i + 1]);
        var mesh = new Mesh { name = "Meteorite", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.vertices = verts; mesh.uv = uvs; mesh.normals = normals; mesh.triangles = tris;
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        rock.AddComponent<MeshFilter>().sharedMesh = mesh;

        // Texture: grey stone, grainy, darker in pits and hollows.
        const int TW = 1024, TH = 512;
        var albedo = new Color32[TW * TH];
        for (int y = 0; y < TH; y++)
            for (int x = 0; x < TW; x++)
            {
                Vector3 n = Dir((x + 0.5f) / TW, (y + 0.5f) / TH);
                float cavity = CraterHeight(n, small, 0.5f) + CraterHeight(n, medium, 0.45f) * 0.5f;
                float grain = Fbm(n * 60f + seed * 2f, 3);
                float tone = 0.4f + (Fbm(n * 5f - seed, 3) - 0.5f) * 0.25f + (grain - 0.5f) * 0.22f + Mathf.Clamp(cavity * 3f, -0.14f, 0.05f);
                byte g = (byte)(Mathf.Clamp01(tone) * 255f);
                albedo[y * TW + x] = new Color32(g, g, (byte)(g * 0.97f), 255);
            }
        var albedoTex = new Texture2D(TW, TH, TextureFormat.RGBA32, true) { wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, anisoLevel = 4 };
        albedoTex.SetPixels32(albedo); albedoTex.Apply(true, true);

        var mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedoTex);
        mat.mainTexture = albedoTex;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.08f);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
        rock.AddComponent<MeshRenderer>().sharedMaterial = mat;
    }

    // Value noise in 3D, layered.
    static float Fbm(Vector3 p, int octaves)
    {
        float sum = 0f, amp = 0.5f, norm = 0f;
        for (int o = 0; o < octaves; o++) { sum += Noise(p) * amp; norm += amp; amp *= 0.5f; p *= 2.03f; }
        return sum / norm;
    }

    static float Noise(Vector3 p)
    {
        int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y), z = Mathf.FloorToInt(p.z);
        float fx = p.x - x, fy = p.y - y, fz = p.z - z;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy); fz = fz * fz * (3f - 2f * fz);
        float Lx(int yy, int zz) => Mathf.Lerp(Hash(x, yy, zz), Hash(x + 1, yy, zz), fx);
        return Mathf.Lerp(Mathf.Lerp(Lx(y, z), Lx(y + 1, z), fy), Mathf.Lerp(Lx(y, z + 1), Lx(y + 1, z + 1), fy), fz);
    }

    static float Hash(int x, int y, int z)
    {
        unchecked
        {
            int h = x * 374761393 + y * 668265263 + z * 1274126177;
            h = (h ^ (h >> 13)) * 1274126177;
            return ((h ^ (h >> 16)) & 0xffff) / 65535f;
        }
    }

    static void Tint(Renderer r, Color color, Color emission, float smoothness)
    {
        var m = r.material;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color); else m.color = color;
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_EmissionColor"))
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emission);
        }
    }

    static Material soft;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        soft = null;
        Impacted = null; // domain reload is off: drop listeners left from the previous Play Mode session
    }

    // A round soft-edged particle.
    static Material SoftMaterial()
    {
        if (soft) return soft;
        var tex = new Texture2D(32, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                float d = Mathf.Clamp01(1f - new Vector2(x - 15.5f, y - 15.5f).magnitude / 16f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, d * d));
            }
        tex.Apply();
        soft = new Material(Shader.Find("Sprites/Default")) { mainTexture = tex };
        return soft;
    }
}
