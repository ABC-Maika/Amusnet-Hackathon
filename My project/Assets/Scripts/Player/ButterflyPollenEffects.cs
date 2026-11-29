using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Optional visual replacement for a ButterflyPollen emitter.</summary>
[DisallowMultipleComponent]
public sealed class ButterflyPollenEffects : MonoBehaviour
{
    [SerializeField] ParticleSystem cloud, squares, flowerRing;
    [SerializeField] Color pollenPink = new(1f, .38f, .66f, .94f);
    [SerializeField] Color pollenGold = new(1f, .86f, .22f);
    [SerializeField] Color flowerCloud = new(.35f, .94f, 1f, .68f);
    [SerializeField] Color flowerGlints = new(.81f, .61f, 1f);
    [SerializeField] Color flowerHalo = new(.48f, 1f, .91f, .75f);
    [SerializeField] bool hideOriginalVisual = true;
    [Tooltip("Optional. Assign a marker at the top of the special flower where the butterfly lands.")]
    [SerializeField] Transform specialFlower;
    [Tooltip("When no marker is assigned, find the mutant flower's collection point in the loaded Village.")]
    [SerializeField] bool useVillageFlower;
    [SerializeField, Min(.05f)] float landingRadius = .65f;
    [SerializeField, Min(.05f)] float landingHeightTolerance = .45f;

    readonly List<ParticleSystemRenderer> hiddenRenderers = new();
    const float TrailSpacing = .19f;
    const float TrailLifetime = 1.12f;
    const int MaxSamplesPerFrame = 64;
    ButterflyPollen pollen;
    CharacterController motor;
    Vector3 previousTrailOrigin;
    float distanceSinceSample, nextGlint, lastTrailSample;
    bool wasEmitting, wasOnFlower;
    Transform villageFlower;
    Transform Flower => specialFlower ? specialFlower : villageFlower;

    void Awake()
    {
        pollen = GetComponentInParent<ButterflyPollen>();
        motor = GetComponentInParent<CharacterController>();
        Configure(cloud, 220, .75f, 1f, .18f, holdAlpha: true);
        var cloudMain = cloud.main;
        cloudMain.startSize3D = true;
        Configure(squares, 180, .55f, .90f, .018f);
        Configure(flowerRing, 8, .08f, 1f, .24f);
    }

    void OnEnable()
    {
        if (useVillageFlower && !specialFlower)
        {
            FindVillageFlower(gameObject.scene);
        }
        if (!pollen || !hideOriginalVisual) return;
        foreach (var renderer in pollen.GetComponentsInChildren<ParticleSystemRenderer>())
        {
            // Never hide an overlay's own (or a sibling overlay's) renderers, only the original pollen.
            if (renderer.GetComponentInParent<ButterflyPollenEffects>() || renderer.forceRenderingOff) continue;
            renderer.forceRenderingOff = true;
            hiddenRenderers.Add(renderer);
        }
    }

    void OnDisable()
    {
        villageFlower = null;
        foreach (var renderer in hiddenRenderers)
            if (renderer) renderer.forceRenderingOff = false;
        hiddenRenderers.Clear();
        wasEmitting = wasOnFlower = false;
        foreach (var system in new[] { cloud, squares, flowerRing })
            system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    void FindVillageFlower(Scene scene)
    {
        if (!scene.isLoaded || scene.name != "Village") return;
        foreach (var root in scene.GetRootGameObjects())
            foreach (var item in root.GetComponentsInChildren<Transform>())
                if (item.name == "Pollen Collection Point")
                {
                    villageFlower = item;
                    return;
                }
    }

    void LateUpdate()
    {
        bool emitting = pollen && pollen.isActiveAndEnabled && pollen.IsEmitting;
        if (emitting) ExtendSpaceTrail();
        wasEmitting = emitting;

        bool onFlower = false;
        var flower = Flower;
        if (flower && motor && motor.enabled && motor.isGrounded)
        {
            Bounds body = motor.bounds;
            Vector3 offset = new Vector3(body.center.x, body.min.y, body.center.z) - flower.position;
            onFlower = Mathf.Abs(offset.y) <= landingHeightTolerance &&
                offset.x * offset.x + offset.z * offset.z <= landingRadius * landingRadius;
        }
        if (onFlower && !wasOnFlower) PlayFlowerLanding(flower.position);
        wasOnFlower = onFlower;
    }

    public void PlaySpacePuff()
    {
        Vector3 origin = TrailOrigin;
        EmitTrailSample(origin);
        EmitSpaceGlints(origin, 6);
    }

    public void PlayFlowerLanding() => PlayFlowerLanding(Flower ? Flower.position : transform.position);

    /// <summary>Call from the flower's landing event when it uses a scripted perch.</summary>
    public void PlayFlowerLanding(Vector3 position)
    {
        Emit(cloud, position + Vector3.up * .42f, Vector3.up * .43f, 2.1f, 1.65f, flowerCloud);
        for (int i = 0; i < 27; i++)
        {
            float angle = i * 137.508f * Mathf.Deg2Rad;
            Vector3 radial = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Emit(squares, position + radial * Random.Range(.12f, .65f),
                radial * Random.Range(.43f, 1.65f) + Vector3.up * Random.Range(.85f, 2.38f),
                Random.Range(.048f, .092f), Random.Range(.70f, 1.48f), i % 3 == 0 ? pollenGold : flowerGlints);
        }
        Emit(flowerRing, position + Vector3.up * .06f, Vector3.zero, 2.35f, .88f, flowerHalo);
        Emit(flowerRing, position + Vector3.up * .31f, Vector3.up * .12f, 1.62f, 1.15f, flowerHalo * new Color(1f, 1f, 1f, .6f));
    }

    Vector3 TrailOrigin => transform.position + Vector3.up * .19f - transform.forward * .4f;

    void ExtendSpaceTrail()
    {
        Vector3 origin = TrailOrigin;
        Vector3 step = origin - previousTrailOrigin;
        float length = step.magnitude;
        // Sample by distance so fast flight or a low frame rate does not leave holes.
        if (!wasEmitting || length > TrailSpacing * MaxSamplesPerFrame)
        {
            EmitTrailSample(origin);
            EmitSpaceGlints(origin, 6);
            distanceSinceSample = 0f;
            nextGlint = Time.time + .10f;
        }
        else
        {
            float next = TrailSpacing - distanceSinceSample;
            for (; length > 0f && next <= length; next += TrailSpacing)
                EmitTrailSample(previousTrailOrigin + step * (next / length));
            distanceSinceSample = Mathf.Clamp(TrailSpacing + length - next, 0f, TrailSpacing);

            if (Time.time - lastTrailSample >= .44f)
            {
                EmitTrailSample(origin);
                distanceSinceSample = 0f;
            }
            if (Time.time >= nextGlint)
            {
                EmitSpaceGlints(origin, 2);
                nextGlint = Time.time + .10f;
            }
        }
        previousTrailOrigin = origin;
    }

    void EmitTrailSample(Vector3 origin)
    {
        Emit(cloud, origin, Vector3.up * .045f, .92f, TrailLifetime, pollenPink, rotation: 0f, heightRatio: .43f);
        lastTrailSample = Time.time;
    }

    void EmitSpaceGlints(Vector3 origin, int glints)
    {
        Camera camera = Camera.main;
        Vector3 facing = camera ? (camera.transform.position - origin).normalized : -transform.forward;
        Vector3 horizontal = camera ? camera.transform.right : transform.right;
        Vector3 vertical = camera ? camera.transform.up : Vector3.up;

        for (int i = 0; i < glints; i++)
        {
            Vector2 speck = Random.insideUnitCircle;
            Emit(squares, origin + horizontal * (speck.x * .30f) + vertical * (speck.y * .12f) + facing * .15f,
                Vector3.up * .045f,
                Random.Range(.024f, .043f), Random.Range(.42f, .74f), pollenGold);
        }
    }

    static void Configure(ParticleSystem system, int capacity, float initialSize, float peakAlpha, float screenSizeLimit,
        bool holdAlpha = false)
    {
        system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = system.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        // Shape mode keeps inherited rig scale from enlarging particle billboards.
        main.scalingMode = ParticleSystemScalingMode.Shape;
        main.startSize3D = false;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        main.maxParticles = capacity;
        main.gravityModifier = 0f;
        var renderer = system.GetComponent<ParticleSystemRenderer>();
        renderer.minParticleSize = 0f;
        renderer.maxParticleSize = screenSizeLimit;
        var emission = system.emission;
        emission.enabled = false;
        var shape = system.shape;
        shape.enabled = false;
        var collision = system.collision;
        collision.enabled = false;

        var size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, initialSize, 1f, 1f));
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(peakAlpha, holdAlpha ? .08f : .17f),
                new GradientAlphaKey(holdAlpha ? peakAlpha : peakAlpha * .7f, .58f), new GradientAlphaKey(0f, 1f) });
        var tint = system.colorOverLifetime;
        tint.enabled = true;
        tint.color = fade;
    }

    static void Emit(ParticleSystem system, Vector3 position, Vector3 velocity, float size, float lifetime, Color color,
        float? rotation = null, float heightRatio = 1f)
    {
        if (!system.isPlaying) system.Play(false);
        var settings = new ParticleSystem.EmitParams
        {
            position = position, velocity = velocity, startSize = size, startLifetime = lifetime,
            startColor = color, rotation = rotation ?? Random.Range(0f, 90f)
        };
        if (system.main.startSize3D) settings.startSize3D = new Vector3(size, size * heightRatio, size);
        system.Emit(settings, 1);
    }
}
