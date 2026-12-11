using System.Collections.Generic;
using UnityEngine;

namespace Thawline.View
{
    /// <summary>Pooled, throttled sound effects plus cross-faded music. All clips were generated with ElevenLabs.</summary>
    public sealed class AudioManager : MonoBehaviour
    {
        readonly Dictionary<string, List<AudioClip>> sfx = new Dictionary<string, List<AudioClip>>();
        readonly Dictionary<string, float> last = new Dictionary<string, float>();
        AudioSource[] pool;
        int poolNext;
        AudioSource musicA, musicB, wind, meltLoop;
        bool musicOnA = true;
        string currentMusic;
        float musicFade = 1f, musicFadeDur = 3f;
        AudioClip pendingUnload;
        public float Master = 1f, MusicVol = 0.55f, SfxVol = 0.8f;
        float meltLevel;
        readonly System.Random rnd = new System.Random(3);

        public void Init()
        {
            foreach (var clip in Resources.LoadAll<AudioClip>("Audio/sfx"))
            {
                string n = clip.name;
                int us = n.LastIndexOf('_');
                string key = us > 0 && int.TryParse(n.Substring(us + 1), out _) ? n.Substring(0, us) : n;
                if (!sfx.TryGetValue(key, out var list)) sfx[key] = list = new List<AudioClip>();
                list.Add(clip);
            }
            pool = new AudioSource[28];
            for (int i = 0; i < pool.Length; i++)
            {
                var src = gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.spatialBlend = 0f;
                pool[i] = src;
            }
            musicA = MakeLoop(); musicB = MakeLoop();
            wind = MakeLoop();
            meltLoop = MakeLoop();
            if (sfx.TryGetValue("wind_loop", out var w)) { wind.clip = w[0]; wind.volume = 0; wind.Play(); }
            if (sfx.TryGetValue("melt_loop", out var m)) { meltLoop.clip = m[0]; meltLoop.volume = 0; meltLoop.Play(); }
        }

        AudioSource MakeLoop()
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.loop = true;
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            return s;
        }

        public void Play(string name, float vol = 1f, float pitchVar = 0.06f, float minGap = 0.025f, float pan = 0f, float pitch = 1f)
        {
            if (!sfx.TryGetValue(name, out var list) || list.Count == 0) return;
            float now = Time.unscaledTime;
            if (last.TryGetValue(name, out float t) && now - t < minGap) return;
            last[name] = now;
            var src = pool[poolNext];
            poolNext = (poolNext + 1) % pool.Length;
            src.clip = list[rnd.Next(list.Count)];
            src.volume = Mathf.Clamp01(vol) * SfxVol * Master;
            src.pitch = pitch * (1f + ((float)rnd.NextDouble() * 2f - 1f) * pitchVar);
            src.panStereo = Mathf.Clamp(pan, -1f, 1f);
            src.Play();
        }

        public void UI(string name) => Play(name, 0.55f, 0.04f, 0.04f);

        public void PlayMusic(string name, float fade = 3f)
        {
            if (name == currentMusic) return;
            var clip = Resources.Load<AudioClip>("Audio/music/" + name);
            if (clip == null) return;
            currentMusic = name;
            var from = musicOnA ? musicA : musicB;
            var to = musicOnA ? musicB : musicA;
            musicOnA = !musicOnA;
            if (pendingUnload != null && pendingUnload != clip && to.clip == pendingUnload) { to.Stop(); }
            pendingUnload = from.clip;
            to.clip = clip;
            to.volume = 0f;
            to.Play();
            musicFade = 0f;
            musicFadeDur = Mathf.Max(0.1f, fade);
        }

        public string CurrentMusic => currentMusic;

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (musicFade < 1f)
            {
                musicFade = Mathf.Min(1f, musicFade + dt / musicFadeDur);
                if (musicFade >= 1f && pendingUnload != null)
                {
                    var old = musicOnA ? musicB : musicA;
                    old.Stop();
                    old.clip = null;
                    // free decoded music memory (matters on WebGL and phones)
                    if (pendingUnload != null && pendingUnload != (musicOnA ? musicA : musicB).clip) Resources.UnloadAsset(pendingUnload);
                    pendingUnload = null;
                }
            }
            var cur = musicOnA ? musicA : musicB;
            var prev = musicOnA ? musicB : musicA;
            cur.volume = musicFade * MusicVol * Master * 0.8f;
            prev.volume = (1f - musicFade) * MusicVol * Master * 0.8f;
            wind.volume = 0.16f * SfxVol * Master;
            meltLevel = Mathf.Max(0, meltLevel - dt * 0.8f);
            meltLoop.volume = Mathf.Clamp01(meltLevel) * 0.35f * SfxVol * Master;
            // browsers decode audio in the background, so a loop started too early waits here until its clip is ready
            KeepPlaying(wind); KeepPlaying(meltLoop); KeepPlaying(cur);
        }

        static void KeepPlaying(AudioSource s)
        {
            if (s.clip != null && !s.isPlaying && s.clip.loadState == AudioDataLoadState.Loaded) s.Play();
        }

        /// <summary>Map simulation events to throttled one-shots.</summary>
        public void Consume(SimEvents ev, Rect view, float time)
        {
            float cx = view.center.x, hw = Mathf.Max(1f, view.width * 0.5f);
            int melts = ev.Melts;
            if (melts > 0)
            {
                int hard = 0;
                for (int k = 7; k <= 10; k++) hard += ev.MeltsByTier[k];
                float lv = Mathf.Log10(1 + melts);
                meltLevel = Mathf.Min(1.2f, meltLevel + lv * 0.08f);
                if (hard > 0 && rnd.NextDouble() < 0.6) Play("melt_hard", 0.22f + 0.1f * lv, 0.1f, 0.09f);
                else Play("melt_soft", 0.22f + 0.12f * lv, 0.12f, 0.06f);
            }
            int hits = 0;
            for (int i = 0; i < ev.Hits.Length; i++) hits += ev.Hits[i];
            if (hits > 0) Play("bounce", Mathf.Min(0.18f, 0.04f + 0.02f * Mathf.Log(1 + hits)), 0.25f, 0.07f);

            var b = ev.Buf;
            for (int i = 0; i < ev.Count; i++)
            {
                var e = b[i];
                bool on = view.Contains(new Vector2(e.x, e.y));
                float pan = Mathf.Clamp((e.x - cx) / hw, -1f, 1f) * 0.5f;
                switch (e.type)
                {
                    case FxType.Zap: if (on) Play("zap", 0.16f, 0.15f, 0.09f, pan); break;
                    case FxType.Blast: if (on) Play("nova", 0.22f, 0.12f, 0.12f, pan); break;
                    case FxType.Split: if (on) Play("split", 0.14f, 0.15f, 0.12f, pan); break;
                    case FxType.Pickup:
                        Play(e.kind == Cell.Shard ? "pickup_shard" : "pickup_crystal", 0.85f, 0.03f, 0.05f, pan);
                        break;
                    case FxType.Throw:
                        if (e.kind == (byte)EK.Dowser) Play("dowser", 0.7f, 0.03f, 0.2f);
                        else if (e.kind == (byte)EK.Seeker) Play("seeker", 0.7f, 0.03f, 0.2f);
                        else if (e.kind == (byte)EK.Comet) Play("comet", 0.3f, 0.08f, 0.08f, pan);
                        else if (e.kind == (byte)EK.Lance) Play("lance", 0.3f, 0.08f, 0.08f, pan);
                        else Play("throw", 0.32f, 0.1f, 0.05f, pan);
                        break;
                    case FxType.Recall: Play("recall", 0.5f, 0.04f, 0.25f); break;
                    case FxType.Relic: Play("relic", 1f, 0f, 0.5f); break;
                    case FxType.Dawn: Play("dawn", 1f, 0f, 1f); break;
                    case FxType.Heatwave: Play("heatwave", 0.9f, 0f, 0.5f); break;
                    case FxType.Fizzle: Play("close", 0.2f, 0.2f, 0.2f, pan, 1.5f); break;
                }
            }
        }

        public void ApplyVolumes(float master, float music, float sfxVol)
        {
            Master = master; MusicVol = music; SfxVol = sfxVol;
        }
    }
}
