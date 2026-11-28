using System.Collections.Generic;
using Amusnet.Mess;
using Amusnet.World;
using Butterfly.Death;
using Butterfly.NPC;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

namespace Amusnet.Audio
{
    public enum SoundCue
    {
        Countryside, Rain, Creek, Fire,
        Wings, Footstep, Hooves, Voice, Bark, Chicken, Goat, Bee, Bird, Frog,
        Wood, Branch, Gate, Metal, Bell, Ceramic, Cloth, Splash, Wet, Zap, Thunder,
        // Synthesized for the audio pass. Append new cues at the end: scripts store cues by number.
        Score, TaskDone, TierUp, Win, Boost, Pollen, Hide, Sparkle, Warning, Screech, Swish, Meteor,
        Wind, Crickets, MusicVillage, MusicMenu
    }

    public sealed class AudioManager : MonoBehaviour
    {
        const int VoiceLimit = 14;
        const string ClipFolder = "VillageAudio/";
        // Optional mixer. Until it exists every source plays straight to the listener.
        const string MixerPath = "Audio/GameMixer";
        static AudioManager instance;

        public sealed class Loop
        {
            public float Gain { get; set; }
            internal AudioSource Source { get; }
            internal bool IsBackdrop { get; }
            internal bool IsAmbience { get; }

            internal Loop(AudioSource source, bool isBackdrop, bool isAmbience = false)
            {
                Source = source;
                IsBackdrop = isBackdrop;
                IsAmbience = isAmbience;
            }
        }

        sealed class Voice
        {
            public AudioSource Source;
            public float Gain, Started;
            public bool IsUi;
        }

        readonly Dictionary<SoundCue, AudioClip> clips = new();
        readonly List<Voice> voices = new(VoiceLimit);
        readonly List<Loop> loops = new();
        readonly System.Random variation = new();
        GameFlow flow;
        WeatherSystem weather;
        RiverLane river;
        Loop countryside, rain, stream, wind, crickets;
        float sfxVolume, musicVolume, ambienceVolume, interfaceVolume;
        AudioMixerGroup musicGroup, ambienceGroup, sfxGroup, uiGroup;
        AudioSource music, fadingMusic;
        SoundCue? musicCue;
        MessManager mess;
        float nextMessLookup;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => instance = null;

        internal static void Install(GameFlow game)
        {
            instance = game.gameObject.AddComponent<AudioManager>();
            instance.flow = game;
            game.StateChanged += instance.OnStateChanged;
            MapLoader.WhenReady(instance.PrepareVillage);
        }

        static AudioManager Get()
        {
            if (!instance)
            {
                // No GameFlow (a scene played on its own): treat the open scene as the village.
                instance = new GameObject("Game Audio").AddComponent<AudioManager>();
                instance.PrepareVillage(SceneManager.GetActiveScene());
            }
            return instance;
        }

        void Awake()
        {
            ReadVolume();
            var mixer = Resources.Load<AudioMixer>(MixerPath);
            musicGroup = FindGroup(mixer, "Music");
            ambienceGroup = FindGroup(mixer, "Ambience");
            sfxGroup = FindGroup(mixer, "SFX");
            uiGroup = FindGroup(mixer, "UI");
        }

        void OnEnable()
        {
            GameSettings.Changed += ReadVolume;
            AngerLevels.TierChanged += OnTierChanged;
            PredatorMeter.StageChanged += OnPredatorStage;
        }

        void OnDisable()
        {
            GameSettings.Changed -= ReadVolume;
            AngerLevels.TierChanged -= OnTierChanged;
            PredatorMeter.StageChanged -= OnPredatorStage;
            MapLoader.MapReady -= PrepareVillage;
            if (mess) mess.MessCreated -= OnMessCreated;
            mess = null;
        }

        void OnDestroy()
        {
            if (flow) flow.StateChanged -= OnStateChanged;
            if (instance == this) instance = null;
        }

        void ReadVolume()
        {
            AudioListener.volume = Mathf.Clamp01(GameSettings.MasterVolume);
            sfxVolume = Mathf.Clamp01(GameSettings.SfxVolume);
            musicVolume = Mathf.Clamp01(GameSettings.MusicVolume);
            ambienceVolume = Mathf.Clamp01(GameSettings.AmbienceVolume);
            interfaceVolume = Mathf.Clamp01(GameSettings.InterfaceVolume);
        }

        float VoiceVolume(bool ui) => ui ? interfaceVolume : sfxVolume;

        static AudioMixerGroup FindGroup(AudioMixer mixer, string name)
        {
            if (!mixer) return null;
            foreach (var group in mixer.FindMatchingGroups(name))
                if (group.name == name) return group;
            Debug.LogWarning($"[Audio] {MixerPath} has no '{name}' group; those sounds bypass the mixer.");
            return null;
        }

        public static bool IsNear(Vector3 point, float range)
        {
            var camera = Camera.main;
            return !camera || (camera.transform.position - point).sqrMagnitude < range * range;
        }

        public static void Play(SoundCue cue, Vector3 point, float gain = .45f, float pitch = 1f, float range = 24f)
        {
            if (!CanPlayWorld(point, range)) return;
            var audio = Get();
            float variation = .94f + (float)audio.variation.NextDouble() * .12f;
            audio.PlayVoice(audio.Clip(cue), point, gain, pitch * variation, range);
        }

        public static void Play(AudioClip clip, Vector3 point, float gain = .45f, float pitch = 1f, float range = 24f)
        {
            if (clip && CanPlayWorld(point, range))
                Get().PlayVoice(clip, point, gain, pitch, range);
        }

        static bool CanPlayWorld(Vector3 point, float range)
        {
            var game = GameFlow.Instance;
            return (!game || game.Current == GameFlow.State.Playing) && IsNear(point, range);
        }

        public static void Tap() => PlayFlat(SoundCue.Wood, .12f, 1.55f);

        /// <summary>The mixer's SFX group (null when there is no mixer), for sources other scripts create.</summary>
        public static AudioMixerGroup SfxGroup => Get().sfxGroup;

        /// <summary>Plays a cue with no position (HUD, player feedback, cinematics). It is heard on menus and while paused.
        /// Uses the Interface volume.</summary>
        public static void PlayFlat(SoundCue cue, float gain = .4f, float pitch = 1f)
        {
            var audio = Get();
            audio.PlayVoice(audio.Clip(cue), Vector3.zero, gain, pitch, 0f);
        }

        public static Loop StartLoop(SoundCue cue, Transform emitter, float range) =>
            Get().CreateLoop(cue, emitter, range);

        // ---------- game events ----------

        void OnStateChanged(GameFlow.State state)
        {
            if (state == GameFlow.State.Won) PlayFlat(SoundCue.Win, .5f);
        }

        void OnMessCreated(Interactable source, int points)
        {
            if (points > 0) PlayFlat(SoundCue.Score, .2f, 1f + Mathf.Min(points, 10) * .015f);
        }

        static void OnTierChanged(AngerTier now, AngerTier previous)
        {
            if (now > previous) PlayFlat(SoundCue.TierUp, .5f);
        }

        static void OnPredatorStage(PredatorMeter.Stage stage)
        {
            if (stage == PredatorMeter.Stage.Hide) PlayFlat(SoundCue.Warning, .42f, .9f);
            else if (stage == PredatorMeter.Stage.LandOnFlower) PlayFlat(SoundCue.Warning, .26f, 1.15f);
        }

        // The scorekeeper can arrive after the audio does, so look for it now and then until it is found.
        void FindScorekeeper()
        {
            if (mess || Time.unscaledTime < nextMessLookup) return;
            nextMessLookup = Time.unscaledTime + 1f;
            mess = FindAnyObjectByType<MessManager>();
            if (mess) mess.MessCreated += OnMessCreated;
        }

        void UpdateMusic()
        {
            SoundCue? wanted = !flow ? SoundCue.MusicVillage : flow.WinPending ? null : flow.Current switch
            {
                GameFlow.State.Menu => SoundCue.MusicMenu,
                GameFlow.State.Playing or GameFlow.State.Paused => SoundCue.MusicVillage,
                _ => null
            };
            if (wanted != musicCue)
            {
                musicCue = wanted;
                if (fadingMusic) fadingMusic.Stop();
                (fadingMusic, music) = (music, fadingMusic);
                if (wanted is SoundCue cue)
                {
                    if (!music)
                    {
                        music = CreateSource("Music", transform, musicGroup);
                        music.loop = true;
                        music.priority = 0;
                        music.spatialBlend = 0f;
                    }
                    music.clip = Clip(cue);
                    music.volume = 0f;
                    music.Play();
                }
            }
            float step = Time.unscaledDeltaTime * .5f;
            if (fadingMusic && fadingMusic.isPlaying)
            {
                fadingMusic.volume = Mathf.MoveTowards(fadingMusic.volume, 0f, step);
                if (fadingMusic.volume <= 0f) fadingMusic.Stop();
            }
            if (music && musicCue != null)
            {
                bool ducked = flow && (flow.Current == GameFlow.State.Paused || flow.ActivityActive);
                music.volume = Mathf.MoveTowards(music.volume, .42f * musicVolume * (ducked ? .45f : 1f), step);
            }
        }

        AudioClip Clip(SoundCue cue)
        {
            if (!clips.TryGetValue(cue, out var clip))
            {
                clip = Resources.Load<AudioClip>(ClipFolder + cue);
                clips.Add(cue, clip);
            }
            return clip;
        }

        AudioSource CreateSource(string label, Transform parent, AudioMixerGroup group)
        {
            var emitter = new GameObject(label);
            emitter.transform.SetParent(parent, false);
            var source = emitter.AddComponent<AudioSource>();
            source.outputAudioMixerGroup = group;
            source.playOnAwake = false;
            source.dopplerLevel = 0f;
            source.reverbZoneMix = 0f;
            source.rolloffMode = AudioRolloffMode.Linear;
            return source;
        }

        static void SetRange(AudioSource source, float range)
        {
            source.spatialBlend = range > 0f ? 1f : 0f;
            source.minDistance = Mathf.Max(1f, range * .26f);
            source.maxDistance = Mathf.Max(2f, range);
        }

        void PlayVoice(AudioClip clip, Vector3 point, float gain, float pitch, float range)
        {
            bool ui = range <= 0f;
            if (!clip || VoiceVolume(ui) <= 0f) return;
            float now = Time.unscaledTime;
            Voice free = null, quietest = null;
            foreach (var voice in voices)
            {
                if (voice.IsUi == ui && voice.Source.clip == clip && now - voice.Started < .19f &&
                    (ui || (voice.Source.transform.position - point).sqrMagnitude < 25f))
                    return;
                if (!voice.Source.isPlaying)
                {
                    free ??= voice;
                    continue;
                }
                if (!voice.IsUi && (quietest == null || quietest.Gain > voice.Gain)) quietest = voice;
            }
            if (free == null && voices.Count < VoiceLimit)
            {
                free = new Voice { Source = CreateSource("Sound effect", transform, sfxGroup) };
                voices.Add(free);
            }
            if (free == null && quietest != null && (ui || gain > quietest.Gain + .12f))
                free = quietest;
            if (free == null) return;

            var source = free.Source;
            source.Stop();
            source.clip = clip;
            source.transform.position = point;
            source.pitch = pitch;
            source.volume = gain * VoiceVolume(ui);
            source.priority = ui || gain >= .65f ? 84 : 128;
            source.outputAudioMixerGroup = ui ? uiGroup : sfxGroup;
            SetRange(source, range);
            free.IsUi = ui;
            free.Gain = gain;
            free.Started = now;
            source.Play();
        }

        Loop CreateLoop(SoundCue cue, Transform emitter, float range, bool isBackdrop = false, bool isAmbience = false)
        {
            var source = CreateSource(cue.ToString(), emitter, isBackdrop || isAmbience ? ambienceGroup : sfxGroup);
            source.clip = Clip(cue);
            source.loop = true;
            source.volume = 0f;
            source.priority = 155;
            SetRange(source, range);
            var loop = new Loop(source, isBackdrop, isBackdrop || isAmbience);
            loops.Add(loop);
            return loop;
        }

        void PrepareVillage(Scene map)
        {
            foreach (var root in map.GetRootGameObjects())
            {
                if (!weather) weather = root.GetComponentInChildren<WeatherSystem>();
                if (!river) river = root.GetComponentInChildren<RiverLane>();
            }
            countryside = CreateLoop(SoundCue.Countryside, transform, 0f, true);
            if (weather) rain = CreateLoop(SoundCue.Rain, transform, 0f, true);
            if (river) stream = CreateLoop(SoundCue.Creek, river.transform, 19f, isAmbience: true);
            wind = CreateLoop(SoundCue.Wind, transform, 0f, true);
            crickets = CreateLoop(SoundCue.Crickets, transform, 0f, true);
        }

        void LateUpdate()
        {
            var camera = Camera.main;
            bool inVillage = !flow || flow.IsRunning;
            float world = inVillage ? 1f : .18f;
            float backdrop = flow && flow.Current == GameFlow.State.Menu ? .75f : inVillage ? 1f : .25f;
            float rainAmount = weather ? weather.Rain : 0f;
            float daylight = weather ? weather.Daylight : 1f;
            if (countryside != null) countryside.Gain = Mathf.Lerp(.035f, .21f, daylight) * (1f - rainAmount * .65f);
            if (rain != null) rain.Gain = .24f * rainAmount;
            if (wind != null) wind.Gain = .06f + .12f * rainAmount;
            if (crickets != null) crickets.Gain = .12f * (1f - daylight) * (1f - rainAmount);
            FindScorekeeper();
            UpdateMusic();
            if (stream != null && river && camera)
            {
                stream.Source.transform.position = river.NearestPoint(camera.transform.position);
                stream.Gain = .33f;
            }

            foreach (var voice in voices)
                if (voice.Source.isPlaying)
                    voice.Source.volume = voice.Gain * VoiceVolume(voice.IsUi) * (voice.IsUi || Time.timeScale > 0f ? 1f : .3f);
            for (int i = loops.Count - 1; i >= 0; i--)
            {
                var loop = loops[i];
                var source = loop.Source;
                if (!source)
                {
                    loops.RemoveAt(i);
                    continue;
                }
                bool inRange = !camera || source.spatialBlend == 0f ||
                    (source.transform.position - camera.transform.position).sqrMagnitude < source.maxDistance * source.maxDistance;
                float target = inRange ? loop.Gain * (loop.IsAmbience ? ambienceVolume : sfxVolume) * (loop.IsBackdrop ? backdrop : world) : 0f;
                source.volume = Mathf.MoveTowards(source.volume, target, Time.unscaledDeltaTime * .45f);
                if (source.volume > .001f && !source.isPlaying && source.clip)
                    source.Play();
                else if (source.volume <= .001f && source.isPlaying)
                    source.Stop();
            }
        }
    }
}
