using UnityEngine;

namespace Thawline.View
{
    /// <summary>Player preferences, stored in PlayerPrefs.</summary>
    public sealed class Settings
    {
        public float master = 1f, music = 0.6f, sfx = 0.8f;
        public bool bloom = true, hints = true, streamBuy = true, showFps, flashes = true;
        public float uiScale;   // 0 = automatic (bigger on phones)

        public static Settings Load()
        {
            var s = new Settings();
            s.master = PlayerPrefs.GetFloat("vol_master", s.master);
            s.music = PlayerPrefs.GetFloat("vol_music", s.music);
            s.sfx = PlayerPrefs.GetFloat("vol_sfx", s.sfx);
            s.bloom = PlayerPrefs.GetInt("bloom", 1) == 1;
            s.hints = PlayerPrefs.GetInt("hints", 1) == 1;
            s.streamBuy = PlayerPrefs.GetInt("stream_buy", 1) == 1;
            s.showFps = PlayerPrefs.GetInt("show_fps", 0) == 1;
            s.flashes = PlayerPrefs.GetInt("flashes", 1) == 1;
            s.uiScale = PlayerPrefs.GetFloat("ui_scale", 0f);
            return s;
        }

        public void Save()
        {
            PlayerPrefs.SetFloat("vol_master", master);
            PlayerPrefs.SetFloat("vol_music", music);
            PlayerPrefs.SetFloat("vol_sfx", sfx);
            PlayerPrefs.SetInt("bloom", bloom ? 1 : 0);
            PlayerPrefs.SetInt("hints", hints ? 1 : 0);
            PlayerPrefs.SetInt("stream_buy", streamBuy ? 1 : 0);
            PlayerPrefs.SetInt("show_fps", showFps ? 1 : 0);
            PlayerPrefs.SetInt("flashes", flashes ? 1 : 0);
            PlayerPrefs.SetFloat("ui_scale", uiScale);
            PlayerPrefs.Save();
        }
    }
}
