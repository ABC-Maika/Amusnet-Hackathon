using System;
using Amusnet.Audio;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Owns the run state and Time.timeScale. The game scene opens on the main menu (State.Menu);
/// StartRun() begins play. Other systems call Win() / Lose() and should only act while Current is Playing.
/// The UI listens to StateChanged.
/// </summary>
public class GameFlow : MonoBehaviour
{
    public enum State { Menu, Playing, Paused, Won, Lost }

    public static GameFlow Instance { get; private set; }
    public State Current { get; private set; }
    public event Action<State> StateChanged;
    /// <summary>Raised by <see cref="Continue"/> just before play resumes after a death.</summary>
    public static event Action Continuing;
    MonoBehaviour activityOwner;
    float prePauseTime, prePauseFixedDelta;
    bool prePauseAudio, prePauseCursorVisible;
    CursorLockMode prePauseCursorLock;

    void RestorePauseState()
    {
        Time.timeScale = prePauseTime;
        Time.fixedDeltaTime = prePauseFixedDelta;
        AudioListener.pause = prePauseAudio;
        Cursor.lockState = prePauseCursorLock;
        Cursor.visible = prePauseCursorVisible;
    }

    public const string MenuScene = "MainMenu", GameScene = "Village";

    // Set by Restart so the reloaded scene skips the menu and drops straight into play.
    static bool skipMenu;
    // Set by EnterGame so the game scene opens with the swoop down to the player instead of the menu.
    static bool arriving;
    /// <summary>True when this scene was just loaded by <see cref="EnterGame"/> (the menu and intro are done).</summary>
    public bool Arriving { get; private set; }

    // Where the intro's butterfly ended its flight; the player starts here so the story flows into play.
    static bool hasIntroPose;
    static Vector3 introPosition;
    static float introYaw;
    /// <summary>Set when this scene was entered straight from the intro: the player's start position and heading (world yaw, degrees).</summary>
    public bool HasIntroPose { get; private set; }
    public Vector3 IntroPosition { get; private set; }
    public float IntroYaw { get; private set; }

    public static void SetIntroPose(Vector3 position, float yaw)
    {
        hasIntroPose = true;
        introPosition = position;
        introYaw = yaw;
    }

    // Domain reload is off in this project, so statics must be reset for each Play Mode session.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        skipMenu = false;
        arriving = false;
        hasIntroPose = false;
        Instance = null;
        Continuing = null;
    }

    void Awake()
    {
        Instance = this;
        Current = skipMenu ? State.Playing : State.Menu;
        Arriving = arriving && !skipMenu;
        HasIntroPose = Arriving && hasIntroPose;
        IntroPosition = introPosition;
        IntroYaw = introYaw;
        hasIntroPose = false;
        skipMenu = false;
        arriving = false;
        Time.timeScale = 1f;
        AudioManager.Install(this);
    }

    void OnDestroy()
    {
        if (Current == State.Paused) RestorePauseState();
        if (Instance == this) Instance = null;
        Time.timeScale = 1f;
        // Leaving the run (restart, main menu, closing the game) forgets its progress; a death does not.
        Amusnet.World.EndingProgress.ResetAll();
    }

    public void StartRun() { if (Current == State.Menu) SetState(State.Playing); }

    /// <summary>
    /// Optional cinematic that Win() runs before entering Won (set by WinSequence). It must call the
    /// given callback when finished. Time keeps running meanwhile; pause and Lose() are ignored.
    /// </summary>
    public Action<Action> WinCinematic { get; set; }
    public bool WinPending { get; private set; }

    /// <summary>True only during live play: Playing and not in the win cinematic. Gameplay systems should tick only while this holds.</summary>
    public bool ActivityActive => activityOwner != null;
    public bool IsRunning => Current == State.Playing && !WinPending && !ActivityActive;

    public bool TryBeginActivity(MonoBehaviour owner)
    {
        if (!owner || !IsRunning) return false;
        activityOwner = owner;
        StateChanged?.Invoke(Current);
        return true;
    }

    public void EndActivity(MonoBehaviour owner)
    {
        if (activityOwner != owner) return;
        activityOwner = null;
        StateChanged?.Invoke(Current);
    }

    public void TogglePause()
    {
        if (WinPending || ActivityActive) return;
        if (Current == State.Playing) SetState(State.Paused);
        else if (Current == State.Paused) SetState(State.Playing);
    }

    public void Win()
    {
        if (!IsRunning) return;
        if (WinCinematic == null) { SetState(State.Won); return; }
        WinPending = true;
        WinCinematic(() =>
        {
            WinPending = false;
            if (Current == State.Playing) SetState(State.Won);
        });
    }

    public void Lose() { if (IsRunning) SetState(State.Lost); }

    /// <summary>After a death: respawn the butterfly and keep playing the same run (the world keeps its changes).</summary>
    public void Continue()
    {
        if (Current != State.Lost) return;
        Continuing?.Invoke();
        SetState(State.Playing);
    }

    public void Restart()
    {
        skipMenu = true;
        ReloadScene();
    }

    public void QuitToMenu() => SceneManager.LoadScene(MenuScene);

    /// <summary>Leaves the menu scene for the game scene; the game opens with the camera swoop to the player.</summary>
    public static void EnterGame()
    {
        arriving = true;
        if (preload != null) { preload.allowSceneActivation = true; preload = null; }
        else SceneManager.LoadScene(GameScene);
    }

    static AsyncOperation preload;

    /// <summary>Loads the game scene in the background (held at 90%) so <see cref="EnterGame"/> only has to activate it.</summary>
    public static void PreloadGame()
    {
        if (preload != null || !Application.CanStreamedLevelBeLoaded(GameScene)) return;
        preload = SceneManager.LoadSceneAsync(GameScene);
        preload.allowSceneActivation = false;
    }

    void ReloadScene() => SceneManager.LoadScene(gameObject.scene.buildIndex);

    void SetState(State next)
    {
        if (next == State.Paused)
        {
            prePauseTime = Time.timeScale;
            prePauseFixedDelta = Time.fixedDeltaTime;
            prePauseAudio = AudioListener.pause;
            prePauseCursorLock = Cursor.lockState;
            prePauseCursorVisible = Cursor.visible;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
        else if (Current == State.Paused) RestorePauseState();
        else Time.timeScale = next is State.Playing or State.Menu ? 1f : 0f;
        Current = next;
        StateChanged?.Invoke(next);
    }
}
