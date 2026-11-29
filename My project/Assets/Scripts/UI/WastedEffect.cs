using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// The "wasted" death look under the lose screen: the world fades to grey, the camera slowly pushes in,
/// and the death sound plays; its boom is cut to land with the WASTED title (0.9 s, .wasted-title in GameUI.uss).
/// Runs on unscaled time (the game is frozen while Lost).
/// </summary>
public class WastedEffect : MonoBehaviour
{
    const float FadeTime = 1.2f, PushTime = 5f, PushAmount = 0.85f;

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
        if (!clip) clip = Resources.Load<AudioClip>("VillageAudio/Wasted"); // not ??=: it skips Unity's destroyed-object check
        source.clip = clip;
        if (source.clip) source.Play();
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
}
