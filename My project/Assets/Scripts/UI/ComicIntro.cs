using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Directs the scene's six 3D shots and hands off to the village camera.</summary>
public sealed class ComicIntro : MonoBehaviour
{
    public const string SceneName = "Forest Council Intro";

    [Serializable]
    sealed class Shot
    {
        public Transform cameraFrom, cameraTo, lookFrom, lookTo;
        public CanvasGroup dialogue;
        public int speaker;
        [Min(.1f)] public float duration = 5f;
        [Range(25f, 75f)] public float fieldOfView = 44f;
        public bool takeoff;
    }

    [Serializable]
    sealed class Actor
    {
        public Transform body, head, jaw, gesture, leftEar, rightEar, tail;
        [NonSerialized] public Vector3 bodyPosition;
        [NonSerialized] public Quaternion headRest, jawRest, gestureRest, leftEarRest, rightEarRest, tailRest;

        public void CapturePose()
        {
            bodyPosition = body.localPosition;
            headRest = head.localRotation;
            if (jaw) jawRest = jaw.localRotation;
            if (gesture) gestureRest = gesture.localRotation;
            if (leftEar) leftEarRest = leftEar.localRotation;
            if (rightEar) rightEarRest = rightEar.localRotation;
            if (tail) tailRest = tail.localRotation;
        }

        public void Pose(float age, float clock, float emphasis, float reaction, int index)
        {
            float breathing = Mathf.Sin(clock * (2.6f + .22f * index) + index) * .014f;
            float syllable = Mathf.PerlinNoise(age * 9.5f, index * 3.1f) * .8f + .2f;
            float nod = Mathf.Sin(age * 7.5f + index) * emphasis;
            body.localPosition = bodyPosition + Vector3.up * (breathing + .026f * Mathf.Abs(nod));
            head.localRotation = headRest * Quaternion.Euler(8f * nod + 14f * reaction, reaction * (index == 2 ? 13f : -12f), 4f * nod);
            if (jaw) jaw.localRotation = jawRest * Quaternion.Euler(-syllable * 23f * emphasis, 0f, 0f);
            if (gesture) gesture.localRotation = gestureRest * Quaternion.Euler(-32f * emphasis - 12f * nod, 0f, nod * 9f);
            float earTwitch = Mathf.Sin(clock * 5f + index) * (2f + 3f * emphasis);
            if (leftEar) leftEar.localRotation = leftEarRest * Quaternion.Euler(earTwitch + reaction * 15f, 0f, -3f * nod);
            if (rightEar) rightEar.localRotation = rightEarRest * Quaternion.Euler(-earTwitch + reaction * 19f, 0f, 3f * nod);
            if (tail) tail.localRotation = tailRest * Quaternion.Euler(4f * nod - 5f * reaction, Mathf.Sin(clock * 2.1f) * 7f, 0f);
        }
    }

    [SerializeField] Camera cutsceneCamera;
    [SerializeField] Transform clearing;
    [SerializeField] Transform[] groundedProps;
    [SerializeField, Min(0f)] float clearingRadius = 5.8f;
    [SerializeField] Shot[] shots;
    [SerializeField] Actor[] animals;
    [SerializeField] Transform monarch, hoverPoint, takeoffArc, flightExit;
    [SerializeField] Graphic transitionCurtain;
    [SerializeField] CanvasGroup canvas;
    [SerializeField] GameObject controls, fallbackEventSystem;
    [SerializeField] Button back, next, takeFlight;
    [SerializeField] GameObject[] shotIndicators;

    Animator monarchAnimator;
    Quaternion hoverRotation;
    Vector3 hoverPosition;
    float openedAt;
    int current;
    bool ready, handingOff;
    float openingFade;
    TerrainData trimmedTerrain;
    int trimX, trimZ;
    readonly List<int[,]> originalDetails = new();
    readonly List<Renderer> hiddenPlaceholders = new();

    IEnumerator Start()
    {
        controls.SetActive(false);
        SetCurtain(1f);
        if (!GameFlow.Instance)
        {
            yield return SceneManager.LoadSceneAsync("MainMenu", LoadSceneMode.Additive);
            yield return null;
        }
        var menu = FindAnyObjectByType<MainMenu>();
        if (menu) menu.HideForIntro();

        // The village behind the council is the backdrop in the scene that owns the menu.
        var backdrop = GameFlow.Instance.gameObject.scene;
        foreach (var terrain in Terrain.activeTerrains)
        {
            if (terrain.gameObject.scene != backdrop) continue;
            GroundOn(terrain, clearing);
            foreach (var actor in animals) GroundOn(terrain, actor.body.parent, actor.body.parent.localPosition.y);
            foreach (var prop in groundedProps) GroundOn(terrain, prop, prop.localPosition.y);
            TrimClearing(terrain);
            break;
        }
        HidePlaceholderAnimals();

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        if (EventSystem.current == null) fallbackEventSystem.SetActive(true);

        foreach (Actor actor in animals) actor.CapturePose();
        monarchAnimator = monarch.GetComponentInChildren<Animator>();
        hoverPosition = hoverPoint.position;
        hoverRotation = hoverPoint.rotation;
        if (monarchAnimator)
        {
            monarchAnimator.SetBool("Flapping", true);
            monarchAnimator.SetFloat("FlightFlapRate", 1f);
        }

        ShowShot(0);
        SetCurtain(1f);
        PoseShot(0f);
        controls.SetActive(true);
        openedAt = Time.unscaledTime; // the scene setup above can hitch; start the clock only now
        ready = true;
    }

    static void GroundOn(Terrain terrain, Transform target, float offset = 0f)
    {
        Vector3 position = target.position;
        position.y = terrain.transform.position.y + terrain.SampleHeight(position) + offset;
        target.position = position;
    }

    void TrimClearing(Terrain terrain)
    {
        TerrainData data = terrain.terrainData;
        if (clearingRadius <= 0f || data.detailWidth == 0 || data.detailHeight == 0 || data.detailPrototypes.Length == 0) return;

        Vector3 center = terrain.transform.InverseTransformPoint(clearing.position);
        float cellX = data.size.x / data.detailWidth;
        float cellZ = data.size.z / data.detailHeight;
        trimX = Mathf.Clamp(Mathf.FloorToInt((center.x - clearingRadius) / cellX), 0, data.detailWidth);
        trimZ = Mathf.Clamp(Mathf.FloorToInt((center.z - clearingRadius) / cellZ), 0, data.detailHeight);
        int width = Mathf.Clamp(Mathf.CeilToInt((center.x + clearingRadius) / cellX), 0, data.detailWidth) - trimX;
        int height = Mathf.Clamp(Mathf.CeilToInt((center.z + clearingRadius) / cellZ), 0, data.detailHeight) - trimZ;
        if (width <= 0 || height <= 0) return;

        trimmedTerrain = data;
        for (int layer = 0; layer < data.detailPrototypes.Length; layer++)
        {
            int[,] original = data.GetDetailLayer(trimX, trimZ, width, height, layer);
            originalDetails.Add(original);
            var cropped = (int[,])original.Clone();
            for (int z = 0; z < height; z++)
            for (int x = 0; x < width; x++)
            {
                float dx = (trimX + x + .5f) * cellX - center.x;
                float dz = (trimZ + z + .5f) * cellZ - center.z;
                float density = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(clearingRadius * .68f, clearingRadius, Mathf.Sqrt(dx * dx + dz * dz)));
                cropped[z, x] = Mathf.FloorToInt(original[z, x] * density);
            }
            data.SetDetailLayer(trimX, trimZ, layer, cropped);
        }
    }

    void HidePlaceholderAnimals()
    {
        if (!GameFlow.Instance) return;
        foreach (var root in GameFlow.Instance.gameObject.scene.GetRootGameObjects())
        foreach (var item in root.GetComponentsInChildren<Transform>())
        {
            if (item.name != "SimAnimal") continue;
            foreach (var renderer in item.GetComponentsInChildren<Renderer>())
            {
                if (renderer.forceRenderingOff) continue;
                renderer.forceRenderingOff = true;
                hiddenPlaceholders.Add(renderer);
            }
        }
    }

    void RestoreVillage()
    {
        if (trimmedTerrain)
            for (int layer = 0; layer < originalDetails.Count; layer++)
                trimmedTerrain.SetDetailLayer(trimX, trimZ, layer, originalDetails[layer]);
        originalDetails.Clear();
        trimmedTerrain = null;

        foreach (var renderer in hiddenPlaceholders)
            if (renderer) renderer.forceRenderingOff = false;
        hiddenPlaceholders.Clear();
    }

    void OnDestroy() => RestoreVillage();

    void Update()
    {
        if (!ready || handingOff) return;

        var keyboard = Keyboard.current;
        var pad = Gamepad.current;
        if (keyboard?.leftArrowKey.wasPressedThisFrame == true || pad?.dpad.left.wasPressedThisFrame == true)
            Previous();
        else if (keyboard?.rightArrowKey.wasPressedThisFrame == true || keyboard?.spaceKey.wasPressedThisFrame == true ||
            keyboard?.enterKey.wasPressedThisFrame == true || pad?.dpad.right.wasPressedThisFrame == true ||
            pad?.buttonSouth.wasPressedThisFrame == true)
            Next();
        if (handingOff) return;

        float age = Time.unscaledTime - openedAt;
        PoseShot(age);
        if (openingFade < 1f)
        {
            // Clamp the step so a load hitch can't eat the fade, and start moving on the very first frame.
            openingFade = Mathf.Min(1f, openingFade + Mathf.Min(Time.unscaledDeltaTime, 1f / 30f) / 1f);
            SetCurtain((1f - openingFade) * (1f - openingFade));
            if (openingFade >= 1f) GameFlow.PreloadGame(); // load Village while the story plays, after the fade
        }
        if (age >= shots[current].duration) Next();
    }

    public void Previous()
    {
        if (ready && !handingOff && current > 0) ShowShot(current - 1);
    }

    public void Next()
    {
        if (!ready || handingOff) return;
        if (current + 1 < shots.Length) ShowShot(current + 1);
        else BeginFlight();
    }

    void ShowShot(int index)
    {
        current = index;
        openedAt = Time.unscaledTime;
        // The scene stores each balloon under a shot container so it can be previewed in isolation.
        for (int i = 0; i < shots.Length; i++)
        {
            CanvasGroup dialogue = shots[i].dialogue;
            dialogue.transform.parent.gameObject.SetActive(i == index);
            if (i != index) continue;
            dialogue.gameObject.SetActive(true);
            dialogue.alpha = 1f;
        }
        SetCurtain(0f);
        bool last = current == shots.Length - 1;
        back.interactable = current > 0;
        next.gameObject.SetActive(!last);
        takeFlight.gameObject.SetActive(last);
        for (int i = 0; i < shotIndicators.Length; i++) shotIndicators[i].SetActive(i == index);
    }

    void PoseShot(float age)
    {
        Shot shot = shots[current];
        float clock = Time.unscaledTime;
        float progress = Mathf.SmoothStep(0f, 1f, age / shot.duration);
        Vector3 position = Vector3.Lerp(shot.cameraFrom.position, shot.cameraTo.position, progress);
        Vector3 look = Vector3.Lerp(shot.lookFrom.position, shot.lookTo.position, progress);
        cutsceneCamera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(look - position, Vector3.up));
        cutsceneCamera.fieldOfView = shot.fieldOfView;

        for (int i = 0; i < animals.Length; i++)
        {
            float speaking = i == shot.speaker
                ? Mathf.SmoothStep(0f, 1f, age / .25f) * (1f - Mathf.SmoothStep(0f, 1f, (age - shot.duration * .8f) / .65f))
                : 0f;
            float reaction = (current == 3 || current == 4) && i != shot.speaker
                ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(age / shot.duration)) : 0f;
            animals[i].Pose(age, clock, speaking, reaction, i);
        }

        float flight = shot.takeoff ? Mathf.SmoothStep(0f, 1f, (age - shot.duration * .39f) / (shot.duration * .61f)) : 0f;
        Vector3 p0 = Vector3.Lerp(hoverPosition, takeoffArc.position, flight);
        Vector3 p1 = Vector3.Lerp(takeoffArc.position, flightExit.position, flight);
        Vector3 path = Vector3.Lerp(p0, p1, flight);
        monarch.position = path + new Vector3(Mathf.Sin(clock * 1.9f) * .18f, Mathf.Sin(clock * 3.6f) * .11f, 0f) * (1f - flight);
        Quaternion bank = Quaternion.Euler(Mathf.Sin(clock * 2f) * 7f, Mathf.Sin(clock * 1.25f) * 11f, Mathf.Sin(clock * 2.8f) * 8f);
        // The butterfly model's head points along -Z, so face it away from the camera along the flight path,
        // turning (with a bank into the turn) over the first part of the takeoff before it flies off.
        float turn = Mathf.SmoothStep(0f, 1f, flight * 2.2f);
        Quaternion heading = Quaternion.LookRotation(p1 - p0, Vector3.up) * Quaternion.Euler(0f, 180f, 0f);
        Quaternion turning = Quaternion.Slerp(hoverRotation * bank, heading, turn);
        monarch.rotation = turning * Quaternion.Euler(0f, 0f, Mathf.Sin(turn * Mathf.PI) * 35f);
        if (monarchAnimator) monarchAnimator.SetFloat("FlightFlapRate", 1f + .65f * flight);

    }

    public void BeginFlight()
    {
        if (!ready || handingOff || current != shots.Length - 1) return;
        handingOff = true;
        canvas.blocksRaycasts = false;
        controls.SetActive(false);
        StartCoroutine(HandOff());
    }

    IEnumerator HandOff()
    {
        float age = Time.unscaledTime - openedAt;
        float end = shots[current].duration;
        float finishFlight = Mathf.Clamp(end - age, 0f, 1.5f);
        // The last half second fades to the game's cover colour; the game scene starts covered and fades out of it.
        const float fadeOut = .5f;
        float total = Mathf.Max(finishFlight, fadeOut);
        transitionCurtain.color = new Color(.153f, .145f, .169f, 0f);
        for (float t = 0f; t < total; t += Mathf.Min(Time.unscaledDeltaTime, 1f / 30f))
        {
            PoseShot(Mathf.Lerp(age, end, finishFlight > 0f ? Mathf.Min(1f, t / finishFlight) : 1f));
            SetCurtain(Mathf.SmoothStep(0f, 1f, (t - (total - fadeOut)) / fadeOut));
            yield return null;
        }
        SetCurtain(1f);

        // The cutscene camera stays on until the game scene replaces this one,
        // so the last flight frame is what shows while it activates (no blank or backdrop frame).
        // The player picks up exactly where the butterfly ended, flying the same way (toward the fountain).
        Vector3 heading = flightExit.position - takeoffArc.position;
        heading.y = 0f;
        if (heading.sqrMagnitude > .0001f)
            GameFlow.SetIntroPose(flightExit.position, Quaternion.LookRotation(heading).eulerAngles.y);
        GameFlow.EnterGame();
    }

    void SetCurtain(float opacity)
    {
        Color tint = transitionCurtain.color;
        tint.a = opacity;
        transitionCurtain.color = tint;
    }
}
