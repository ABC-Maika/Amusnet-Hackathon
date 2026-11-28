using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(ParticleSystem))]
public sealed class ButterflyPollen : MonoBehaviour
{
    private ParticleSystem trail;
    private ButterflyController player;
    public bool IsEmitting { get; private set; }

    /// <summary>The player's pollen that is live right now. Map content saved with the map's own preview
    /// butterfly switches to this one when the game turns that preview rig off.</summary>
    public static ButterflyPollen Active { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Active = null;

    private Amusnet.Audio.AudioManager.Loop sparkle;

    private void OnEnable() => Active = this;

    private void Awake()
    {
        trail = GetComponent<ParticleSystem>();
        player = GetComponentInParent<ButterflyController>();
        var main = trail.main;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        var emission = trail.emission;
        emission.enabled = false;
    }

    private void Update()
    {
        SetEmitting((!player || !player.InGoatCinematic) && Keyboard.current?.spaceKey.isPressed == true);
    }

    private void OnDisable()
    {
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
