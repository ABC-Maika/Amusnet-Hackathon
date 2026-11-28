using System;
using UnityEngine;

/// <summary>
/// Player settings, saved in PlayerPrefs. Master volume, fullscreen and VSync apply themselves; the audio,
/// flight, camera and HUD code read the rest (and can listen to Changed).
/// </summary>
public static class GameSettings
{
    public static event Action Changed;

    public static float MasterVolume
    {
        get => PlayerPrefs.GetFloat("settings.masterVolume", 0.8f);
        set { PlayerPrefs.SetFloat("settings.masterVolume", value); AudioListener.volume = value; Changed?.Invoke(); }
    }

    public static float MusicVolume
    {
        get => PlayerPrefs.GetFloat("settings.musicVolume", 0.8f);
        set { PlayerPrefs.SetFloat("settings.musicVolume", value); Changed?.Invoke(); }
    }

    public static float SfxVolume
    {
        get => PlayerPrefs.GetFloat("settings.sfxVolume", 0.8f);
        set { PlayerPrefs.SetFloat("settings.sfxVolume", value); Changed?.Invoke(); }
    }

    /// <summary>Wind, creek, crickets and other background loops.</summary>
    public static float AmbienceVolume
    {
        get => PlayerPrefs.GetFloat("settings.ambienceVolume", 0.8f);
        set { PlayerPrefs.SetFloat("settings.ambienceVolume", value); Changed?.Invoke(); }
    }

    /// <summary>Menu clicks and HUD stings.</summary>
    public static float InterfaceVolume
    {
        get => PlayerPrefs.GetFloat("settings.interfaceVolume", 0.8f);
        set { PlayerPrefs.SetFloat("settings.interfaceVolume", value); Changed?.Invoke(); }
    }

    // ---- Controls

    /// <summary>Mouse up dives instead of climbing.</summary>
    public static bool InvertFlight
    {
        get => GetBool("settings.invertFlight", false);
        set { SetBool("settings.invertFlight", value); Changed?.Invoke(); }
    }

    /// <summary>Shift switches boost on and off instead of being held.</summary>
    public static bool ToggleBoost
    {
        get => GetBool("settings.toggleBoost", false);
        set { SetBool("settings.toggleBoost", value); Changed?.Invoke(); }
    }

    // ---- General

    public static bool VSync
    {
        get => GetBool("settings.vsync", true);
        set { SetBool("settings.vsync", value); QualitySettings.vSyncCount = value ? 1 : 0; Changed?.Invoke(); }
    }

    /// <summary>Screen shake from blasts, quakes and the endings. Off for players who get motion sick.</summary>
    public static bool CameraShake
    {
        get => GetBool("settings.cameraShake", true);
        set { SetBool("settings.cameraShake", value); Changed?.Invoke(); }
    }

    /// <summary>Multiply shake strength by this.</summary>
    public static float ShakeScale => CameraShake ? 1f : 0f;

    /// <summary>The on-screen arrows pointing at tasks.</summary>
    public static bool TaskArrows
    {
        get => GetBool("settings.taskArrows", true);
        set { SetBool("settings.taskArrows", value); Changed?.Invoke(); }
    }

    static bool GetBool(string key, bool fallback) => PlayerPrefs.GetInt(key, fallback ? 1 : 0) != 0;
    static void SetBool(string key, bool value) => PlayerPrefs.SetInt(key, value ? 1 : 0);

    // Unity already remembers fullscreen between launches.
    public static bool Fullscreen
    {
        get => Screen.fullScreen;
        set { Screen.fullScreen = value; Changed?.Invoke(); }
    }

    public static void Save() => PlayerPrefs.Save();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void ApplySaved()
    {
        AudioListener.volume = MasterVolume;
        QualitySettings.vSyncCount = VSync ? 1 : 0;
        // Mouse sensitivity is no longer a setting.
        PlayerPrefs.DeleteKey("settings.mouseSensitivity");
        // Quality is no longer a player setting: drop any level saved by older builds.
        PlayerPrefs.DeleteKey("settings.quality");
    }
}
