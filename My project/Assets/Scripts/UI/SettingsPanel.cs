using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>Connects the controls in Settings.uxml to GameSettings. Used by both the main menu and the pause menu.</summary>
public sealed class SettingsPanel
{
    public event Action BackClicked;

    readonly List<Action> refreshers = new();

    static readonly string[] Tabs = { "Audio", "Controls", "General" };

    readonly VisualElement root;

    public SettingsPanel(VisualElement root)
    {
        this.root = root;

        // Audio
        BindSlider(root, "masterVolume", () => GameSettings.MasterVolume, v => GameSettings.MasterVolume = v, Percent);
        BindSlider(root, "musicVolume", () => GameSettings.MusicVolume, v => GameSettings.MusicVolume = v, Percent);
        BindSlider(root, "ambienceVolume", () => GameSettings.AmbienceVolume, v => GameSettings.AmbienceVolume = v, Percent);
        BindSlider(root, "sfxVolume", () => GameSettings.SfxVolume, v => GameSettings.SfxVolume = v, Percent);
        BindSlider(root, "interfaceVolume", () => GameSettings.InterfaceVolume, v => GameSettings.InterfaceVolume = v, Percent);

        // Controls
        BindToggle(root, "invertFlight", () => GameSettings.InvertFlight, v => GameSettings.InvertFlight = v);
        BindToggle(root, "toggleBoost", () => GameSettings.ToggleBoost, v => GameSettings.ToggleBoost = v);

        // General
        BindToggle(root, "fullscreen", () => GameSettings.Fullscreen, v => GameSettings.Fullscreen = v);
        BindToggle(root, "vsync", () => GameSettings.VSync, v => GameSettings.VSync = v);
        BindToggle(root, "cameraShake", () => GameSettings.CameraShake, v => GameSettings.CameraShake = v);
        BindToggle(root, "taskArrows", () => GameSettings.TaskArrows, v => GameSettings.TaskArrows = v);

        foreach (var tab in Tabs)
        {
            var name = tab;
            root.Q<Button>("settingsTab" + name).clicked += () =>
            {
                Amusnet.Audio.AudioManager.Tap();
                ShowTab(name);
            };
        }
        ShowTab(Tabs[0]);

        root.Q<Button>("settingsBack").clicked += Back;
        Refresh();
    }

    void ShowTab(string selected)
    {
        foreach (var tab in Tabs)
        {
            bool on = tab == selected;
            root.Q<Button>("settingsTab" + tab).EnableInClassList("settings-tab--active", on);
            root.Q("settingsPage" + tab).EnableInClassList("settings-page--hidden", !on);
        }
    }

    /// <summary>Shows the saved values. Call before opening the panel.</summary>
    public void Refresh()
    {
        foreach (var refresh in refreshers) refresh();
    }

    public void Back()
    {
        GameSettings.Save();
        BackClicked?.Invoke();
    }

    void BindSlider(VisualElement root, string name, Func<float> get, Action<float> set, Func<float, string> format)
    {
        var slider = root.Q<Slider>(name);
        var value = root.Q<Label>(name + "Value");
        slider.RegisterValueChangedCallback(e =>
        {
            set(e.newValue);
            value.text = format(e.newValue);
        });
        refreshers.Add(() =>
        {
            slider.SetValueWithoutNotify(get());
            value.text = format(get());
        });
    }

    void BindToggle(VisualElement root, string name, Func<bool> get, Action<bool> set)
    {
        var toggle = root.Q<Toggle>(name);
        toggle.RegisterValueChangedCallback(e => set(e.newValue));
        refreshers.Add(() => toggle.SetValueWithoutNotify(get()));
    }

    static string Percent(float v) => $"{Mathf.RoundToInt(v * 100)}%";
}
