using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Thawline.View
{
    /// <summary>Runtime global volume: bloom carries the whole look (ember glow, shard pulses).</summary>
    public sealed class PostFx : MonoBehaviour
    {
        public Volume Volume { get; private set; }
        Bloom bloom;
        Vignette vignette;
        ColorAdjustments color;
        ChromaticAberration chroma;
        float flash, heatTint, dawnWarm;

        public void Init(bool lowEnd)
        {
            Volume = gameObject.AddComponent<Volume>();
            Volume.isGlobal = true;
            Volume.priority = 10;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(0.85f);
            bloom.intensity.Override(lowEnd ? 0.9f : 1.15f);
            bloom.scatter.Override(0.72f);
            bloom.highQualityFiltering.Override(!lowEnd);
            bloom.maxIterations.Override(lowEnd ? 4 : 6);
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.Neutral);
            vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.28f);
            vignette.smoothness.Override(0.5f);
            vignette.color.Override(new Color(0.01f, 0.02f, 0.06f));
            color = profile.Add<ColorAdjustments>(true);
            color.postExposure.Override(0f);
            color.saturation.Override(8f);
            color.contrast.Override(6f);
            chroma = profile.Add<ChromaticAberration>(true);
            chroma.intensity.Override(0f);
            Volume.sharedProfile = profile;
        }

        /// <summary>1 normally; 0 when the player turned screen flashes off.</summary>
        public float FlashScale = 1f;

        public void SetBloom(bool on) { if (bloom != null) bloom.active = on; }
        public void Flash(float amount) => flash = Mathf.Max(flash, amount * FlashScale);
        public void SetHeatwave(float t) => heatTint = t;
        public void SetDawn(float t) => dawnWarm = t;

        void Update()
        {
            if (color == null) return;
            float dt = Time.unscaledDeltaTime;
            flash = Mathf.Max(0, flash - dt * 1.4f);
            color.postExposure.Override(flash * 1.6f);
            color.colorFilter.Override(Color.Lerp(Color.white, new Color(1f, 0.82f, 0.68f), Mathf.Clamp01(heatTint * 0.35f + dawnWarm * 0.12f)));
            chroma.intensity.Override(Mathf.Clamp01(flash * 0.6f + heatTint * 0.12f));
            vignette.color.Override(Color.Lerp(new Color(0.01f, 0.02f, 0.06f), new Color(0.25f, 0.06f, 0.0f), Mathf.Clamp01(heatTint)));
        }
    }
}
