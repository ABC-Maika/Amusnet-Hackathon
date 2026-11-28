using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// The "wasted" death look under the lose screen: the world fades to grey, the camera slowly pushes in,
/// and a synthesized boom plays as the banner lands. Runs on unscaled time (the game is frozen while Lost).
/// </summary>
public class WastedEffect : MonoBehaviour
{
    const float FadeTime = 1.2f, PushTime = 5f, PushAmount = 0.85f, HitAt = 0.9f;

    static WastedEffect active;
    static AudioClip clip;

    Volume volume;
    Camera cam;
    float startFov, t;
    readonly List<(UniversalAdditionalCameraData data, bool post)> postFlags = new();

    /// <summary>Starts the effect when <paramref name="on"/> and none is running; stops and undoes it otherwise.</summary>
    public static void Set(bool on)
    {
        if (on && active == null) active = new GameObject("Wasted Effect").AddComponent<WastedEffect>();
        else if (!on && active != null) Destroy(active.gameObject);
    }

    void Start()
    {
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        var grade = profile.Add<ColorAdjustments>(true);
        grade.saturation.Override(-100f);
        grade.contrast.Override(18f);
        grade.postExposure.Override(-0.25f);
        var vignette = profile.Add<Vignette>(true);
        vignette.intensity.Override(0.35f);
        vignette.smoothness.Override(0.5f);

        volume = gameObject.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 1000f;
        volume.weight = 0f;
        volume.sharedProfile = profile;

        // The scene's cameras ship with post-processing off; the grade needs it on.
        foreach (var c in Camera.allCameras)
            if (c.TryGetComponent(out UniversalAdditionalCameraData data))
            {
                postFlags.Add((data, data.renderPostProcessing));
                data.renderPostProcessing = true;
            }

        cam = Camera.main;
        if (cam != null) startFov = cam.fieldOfView;

        var source = gameObject.AddComponent<AudioSource>();
        source.ignoreListenerPause = true;
        source.spatialBlend = 0f;
        source.outputAudioMixerGroup = Amusnet.Audio.AudioManager.SfxGroup;
        source.clip = clip ??= BuildClip();
        source.Play();
    }

    void Update()
    {
        t += Time.unscaledDeltaTime;
        volume.weight = Mathf.SmoothStep(0f, 1f, t / FadeTime);
        if (cam != null) cam.fieldOfView = startFov * Mathf.Lerp(1f, PushAmount, 1f - Mathf.Pow(1f - Mathf.Clamp01(t / PushTime), 3f));
    }

    void OnDestroy()
    {
        if (active == this) active = null;
        if (cam != null) cam.fieldOfView = startFov;
        foreach (var (data, post) in postFlags)
            if (data != null) data.renderPostProcessing = post;
        if (volume != null) Destroy(volume.sharedProfile);
    }

    // A rising whoosh into a deep, slow-decaying boom with a dark metallic ring and an echo tail.
    static AudioClip BuildClip()
    {
        const int rate = 44100;
        const float length = 4.5f;
        int n = (int)(rate * length);
        var s = new float[n];
        var rng = new System.Random(7);
        float lp = 0f, phase = 0f;
        float[] ring = { 98f, 146.8f, 196f, 277f, 392f };
        float[] ringAmp = { 0.32f, 0.22f, 0.16f, 0.09f, 0.05f };

        for (int i = 0; i < n; i++)
        {
            float time = i / (float)rate;
            float v = 0f;

            // Whoosh: filtered noise swelling up to the hit.
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            float sw = Mathf.Clamp01((time - 0.25f) / (HitAt - 0.25f));
            lp += (noise - lp) * (0.02f + 0.25f * sw * sw);
            if (time < HitAt) v += lp * sw * sw * 0.9f;

            float h = time - HitAt;
            if (h >= 0f)
            {
                // Sub boom with a falling pitch.
                float f = Mathf.Lerp(62f, 34f, 1f - Mathf.Exp(-h * 3f));
                phase += 2f * Mathf.PI * f / rate;
                v += Mathf.Sin(phase) * Mathf.Exp(-h * 1.1f) * 0.95f;
                // Short noisy crack on the hit.
                v += noise * Mathf.Exp(-h * 28f) * 0.6f;
                // Low inharmonic ring.
                for (int k = 0; k < ring.Length; k++)
                    v += Mathf.Sin(2f * Mathf.PI * ring[k] * h) * ringAmp[k] * Mathf.Exp(-h * (1.2f + k * 0.5f));
            }
            s[i] = v;
        }

        // Echo tail.
        int[] taps = { (int)(0.13f * rate), (int)(0.29f * rate), (int)(0.47f * rate) };
        float[] gains = { 0.35f, 0.22f, 0.14f };
        for (int i = n - 1; i >= 0; i--)
            for (int k = 0; k < taps.Length; k++)
                if (i - taps[k] >= 0) s[i] += s[i - taps[k]] * gains[k];

        float peak = 0f;
        foreach (float x in s) peak = Mathf.Max(peak, Mathf.Abs(x));
        float scale = peak > 0f ? 0.9f / peak : 1f;
        for (int i = 0; i < n; i++) s[i] = (float)System.Math.Tanh(s[i] * scale * 1.3f) * 0.85f;

        var c = AudioClip.Create("Wasted", n, 1, rate, false);
        c.SetData(s, 0);
        return c;
    }
}
