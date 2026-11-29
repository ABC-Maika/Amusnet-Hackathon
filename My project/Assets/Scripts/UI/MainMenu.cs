using Amusnet.Audio;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

/// <summary>
/// Drives the main-menu screen in GameUI.uxml. The menu sits over the live village while
/// MenuCamera circles it; Play swoops the camera down to the player, then starts the run.
/// </summary>
[RequireComponent(typeof(UIDocument), typeof(GameFlow), typeof(GameHUD))]
public class MainMenu : MonoBehaviour
{
    GameFlow flow;
    GameHUD hud;
    VisualElement menuScreen;
    bool starting;

    void Awake()
    {
        flow = GetComponent<GameFlow>();
        hud = GetComponent<GameHUD>();
    }

    void OnEnable()
    {
        var root = GetComponent<UIDocument>().rootVisualElement;
        menuScreen = root.Q("menuScreen");
        root.Q<Button>("playButton").clicked += Play;
        root.Q<Button>("settingsButton").clicked += () =>
        {
            UIAnim.SetShown(menuScreen, false);
            hud.OpenSettings(() => UIAnim.SetShown(menuScreen, true));
        };
        root.Q<Button>("quitButton").clicked += Quit;
        UIAnim.Loop(root.Q("logo"), "bob-loop--b");
    }

    // In Start, not OnEnable: GameFlow decides the opening state in its Awake, which may run after our OnEnable.
    void Start()
    {
        if (flow.Arriving) Arrive();
        else UIAnim.SetShown(menuScreen, flow.Current == GameFlow.State.Menu);
    }

    // The game scene was loaded after the menu and intro: fade in from black while the camera swoops down to the player.
    void Arrive()
    {
        starting = true;
        UIAnim.SetShown(menuScreen, false);
        if (flow.HasIntroPose)
        {
            flow.StartRun();
            return;
        }
        var root = menuScreen.panel.visualTree;
        var curtain = new VisualElement { pickingMode = PickingMode.Ignore };
        curtain.style.position = Position.Absolute;
        curtain.style.left = curtain.style.top = curtain.style.right = curtain.style.bottom = 0;
        curtain.style.backgroundColor = Color.black;
        root.Add(curtain);
        // Give the orbit camera a few frames to render so Cinemachine has a shot to blend from.
        menuScreen.schedule.Execute(() =>
        {
            // From the intro the player is already where the butterfly stopped: cut to the follow camera, no swoop.
            if (MenuCamera.Instance != null) MenuCamera.Instance.FlyToPlayer(flow.StartRun);
            else flow.StartRun();
            float t = 0f;
            menuScreen.schedule.Execute(() =>
            {
                t += Time.unscaledDeltaTime / FadeInSeconds;
                curtain.style.opacity = 1f - Mathf.SmoothStep(0f, 1f, t);
                if (t >= 1f) curtain.RemoveFromHierarchy();
            }).Every(16).Until(() => t >= 1f);
        }).ExecuteLater(60);
    }

    const float FadeInSeconds = 1.1f;

    void Play()
    {
        if (starting) return;
        starting = true;
        AudioManager.Tap();
        // The logo drifts up and the buttons drop (MainMenu.uss, .menu--exit); the camera swoops once they're gone.
        menuScreen.pickingMode = PickingMode.Ignore;
        menuScreen.AddToClassList("menu--exit");
        menuScreen.schedule.Execute(() =>
        {
            UIAnim.SetShown(menuScreen, false);
            if (gameObject.scene.name != GameFlow.GameScene)
            {
                // Menu scene: the story plays over the village backdrop, then the game scene loads.
                if (Application.CanStreamedLevelBeLoaded(ComicIntro.SceneName))
                    SceneManager.LoadSceneAsync(ComicIntro.SceneName, LoadSceneMode.Additive);
                else GameFlow.EnterGame();
            }
            else if (MenuCamera.Instance != null) MenuCamera.Instance.FlyToPlayer(flow.StartRun);
            else flow.StartRun();
        }).ExecuteLater(UiExitMs);
    }

    const long UiExitMs = 300; // matches the .menu--exit transitions in MainMenu.uss

    internal void HideForIntro()
    {
        starting = true;
        UIAnim.SetShown(menuScreen, false);
    }

    static void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
