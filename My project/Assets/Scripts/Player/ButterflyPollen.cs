using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(ParticleSystem))]
public sealed class ButterflyPollen : MonoBehaviour
{
    private ParticleSystem trail;
    private ButterflyController player;
    private Amusnet.Audio.AudioManager.Loop sparkle;
    public bool IsEmitting { get; private set; }

    /// <summary>The player's pollen that is live right now. Map content saved with the map's own preview
    /// butterfly switches to this one when the game turns that preview rig off.</summary>
    public static ButterflyPollen Active { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Active = null;

    private void OnEnable()
    {
        Active = this;
        MapLoader.MapReady += ConfigureForMap;
        ConfigureForMap(gameObject.scene.name == "Village" ? gameObject.scene : MapLoader.ReadyMap);
    }

    private void Awake()
    {
        trail = GetComponent<ParticleSystem>();
        player = GetComponentInParent<ButterflyController>();
        var main = trail.main;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        var emission = trail.emission;
        emission.enabled = false;
    }

    private void ConfigureForMap(Scene map)
    {
        if (map.name != "Village")
            return;

        var main = trail.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = new ParticleSystem.MinMaxCurve(.58f, .76f);
        main.startLifetime = new ParticleSystem.MinMaxCurve(4.4f, 5.2f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(.3f, .7f);

        var collision = trail.collision;
        collision.type = ParticleSystemCollisionType.World;
        collision.mode = ParticleSystemCollisionMode.Collision3D;
        collision.quality = ParticleSystemCollisionQuality.High;
        collision.collidesWith = Physics.DefaultRaycastLayers;
        collision.enableDynamicColliders = false;
        collision.bounce = 0f;
        collision.dampen = 1f;
        collision.lifetimeLoss = 1f;
        collision.enabled = true;
    }

    private void Update()
    {
        bool live = GameFlow.Instance == null || GameFlow.Instance.IsRunning; // no pollen on menus, end screens or while paused
        SetEmitting(live && (!player || !player.InGoatCinematic) && Keyboard.current?.spaceKey.isPressed == true);
    }

    private void OnDisable()
    {
        MapLoader.MapReady -= ConfigureForMap;
        if (Active == this) Active = null;
        if (trail != null)
            SetEmitting(false);
    }

    private void SetEmitting(bool held)
    {
        if (IsEmitting == held)
            return;

        IsEmitting = held;
        if (held && sparkle == null) sparkle = Amusnet.Audio.AudioManager.StartLoop(Amusnet.Audio.SoundCue.Pollen, transform, 0f);
        if (sparkle != null) sparkle.Gain = held ? .16f : 0f;
        var emission = trail.emission;
        emission.enabled = held;
        if (held)
            trail.Play(false);
        else
            trail.Stop(false, ParticleSystemStopBehavior.StopEmitting);
    }
}
