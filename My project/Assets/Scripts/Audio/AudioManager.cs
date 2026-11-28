using System.Collections.Generic;
using Amusnet.Mess;
using Amusnet.World;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Amusnet.Audio
{
    public enum SoundCue
    {
        Countryside, Rain, Creek, Fire,
        Wings, Footstep, Hooves, Voice, Bark, Chicken, Goat, Bee, Bird, Frog,
        Wood, Branch, Gate, Metal, Bell, Ceramic, Cloth, Splash, Wet, Zap, Thunder
    }

    public sealed class AudioManager : MonoBehaviour
    {
        const int VoiceLimit = 14;
        const string ClipFolder = "VillageAudio/";
        static AudioManager instance;

        public sealed class Loop
        {
            public float Gain { get; set; }
            internal AudioSource Source { get; }
            internal bool IsBackdrop { get; }

            internal Loop(AudioSource source, bool isBackdrop)
            {
                Source = source;
                IsBackdrop = isBackdrop;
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
        Loop countryside, rain, stream;
        float sfxVolume;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => instance = null;

        internal static void Install(GameFlow game)
        {
            instance = game.gameObject.AddComponent<AudioManager>();
            instance.flow = game;
            MapLoader.WhenReady(instance.PrepareVillage);
        }

        static AudioManager Get()
        {
            if (!instance)
                instance = new GameObject("Game Audio").AddComponent<AudioManager>();
            return instance;
        }

        void Awake() => ReadVolume();
        void OnEnable() => GameSettings.Changed += ReadVolume;

        void OnDisable()
        {
            GameSettings.Changed -= ReadVolume;
            MapLoader.MapReady -= PrepareVillage;
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        void ReadVolume() => sfxVolume = Mathf.Clamp01(GameSettings.SfxVolume);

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

        public static void Tap()
        {
            var audio = Get();
            audio.PlayVoice(audio.Clip(SoundCue.Wood), Vector3.zero, .12f, 1.55f, 0f);
        }

        public static Loop StartLoop(SoundCue cue, Transform emitter, float range) =>
            Get().CreateLoop(cue, emitter, range);

        AudioClip Clip(SoundCue cue)
        {
            if (!clips.TryGetValue(cue, out var clip))
            {
                clip = Resources.Load<AudioClip>(ClipFolder + cue);
                clips.Add(cue, clip);
            }
            return clip;
        }

        AudioSource CreateSource(string label, Transform parent)
        {
            var emitter = new GameObject(label);
            emitter.transform.SetParent(parent, false);
            var source = emitter.AddComponent<AudioSource>();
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
            if (!clip || sfxVolume <= 0f) return;
            bool ui = range <= 0f;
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
                free = new Voice { Source = CreateSource("Sound effect", transform) };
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
            source.volume = gain * sfxVolume;
            source.priority = ui || gain >= .65f ? 84 : 128;
            SetRange(source, range);
            free.IsUi = ui;
            free.Gain = gain;
            free.Started = now;
            source.Play();
        }

        Loop CreateLoop(SoundCue cue, Transform emitter, float range, bool isBackdrop = false)
        {
            var source = CreateSource(cue.ToString(), emitter);
            source.clip = Clip(cue);
            source.loop = true;
            source.volume = 0f;
            source.priority = 155;
            SetRange(source, range);
            var loop = new Loop(source, isBackdrop);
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
            if (river) stream = CreateLoop(SoundCue.Creek, river.transform, 19f);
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
            if (stream != null && river && camera)
            {
                stream.Source.transform.position = river.NearestPoint(camera.transform.position);
                stream.Gain = .33f;
            }

            foreach (var voice in voices)
                if (voice.Source.isPlaying)
                    voice.Source.volume = voice.Gain * sfxVolume * (voice.IsUi || Time.timeScale > 0f ? 1f : .3f);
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
                float target = inRange ? loop.Gain * sfxVolume * (loop.IsBackdrop ? backdrop : world) : 0f;
                source.volume = Mathf.MoveTowards(source.volume, target, Time.unscaledDeltaTime * .45f);
                if (source.volume > .001f && !source.isPlaying && source.clip)
                    source.Play();
                else if (source.volume <= .001f && source.isPlaying)
                    source.Stop();
            }
        }
    }
}
