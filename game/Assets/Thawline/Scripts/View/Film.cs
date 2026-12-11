using System.Collections;
using System.IO;
using UnityEngine;

namespace Thawline.View
{
    /// <summary>
    /// -thawFilm &lt;dir&gt;: records the marketing footage, frame by frame. Every captured frame moves the game on by
    /// exactly 1/30 s, so the clips play smoothly however long a frame takes to save. Each clip is a folder of JPEG
    /// frames; tools/film.sh turns them into videos. The bot plays, and the game runs silent like every automated run.
    /// </summary>
    public sealed partial class GameRoot
    {
        string filmDir;
        const int FilmFps = 30;

        IEnumerator Record(string clip, float seconds, System.Action<float> perFrame = null)
        {
            string dir = Path.Combine(filmDir, clip);
            Directory.CreateDirectory(dir);
            Time.captureFramerate = FilmFps;
            int frames = Mathf.RoundToInt(seconds * FilmFps);
            for (int f = 0; f < frames; f++)
            {
                perFrame?.Invoke(f / (float)frames);
                yield return new WaitForEndOfFrame();
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(dir, $"f{f:00000}.jpg"), tex.EncodeToJPG(93));
                Destroy(tex);
            }
            Time.captureFramerate = 0;
            Debug.Log($"[Film] {clip}: {frames} frames, {Sim.Count} embers, {World.Progress * 100:0.00}% melted");
        }

        /// <summary>Keep the melted ground in frame, drifting gently rather than snapping.</summary>
        void FilmFollow(float zoomMul, float ease = 0.03f)
        {
            float want = Mathf.Max(24f, Mathf.Sqrt(World.Destroyed / Mathf.PI) * 1.6f) * zoomMul;
            var c = Vector2.Lerp(Cam.Pos, new Vector2(World.Cx, World.Cy), ease);
            Cam.Jump(c, Mathf.Lerp(Cam.Zoom, want, ease));
        }

        /// <summary>Let the bot play on at high speed until the given play time, filming the first relic card it finds.</summary>
        IEnumerator FastForward(double until, float speed = 16f)
        {
            SpeedMult = speed;
            while (P.PlayTime < until && P.CompletedAt < 0)
            {
                FilmFollow(1f, 0.08f);
                if (UI.CurrentModal != null)
                {
                    SpeedMult = 1f;
                    if (!filmedRelic && P.RelicsFound > 0)
                    {
                        filmedRelic = true;
                        yield return Record("08_relic_card", 5f);
                    }
                    UI.HandleBack(false);
                    SpeedMult = speed;
                }
                yield return null;
            }
            SpeedMult = 1f;
            // settle the camera before the next clip
            for (int i = 0; i < 40; i++) { FilmFollow(1f, 0.12f); yield return null; }
        }
        bool filmedRelic;

        /// <summary>Where the most embers are busy melting right now: the middle of the busiest patch of ice.</summary>
        Vector2 BusiestEmbers(float bin)
        {
            var counts = new System.Collections.Generic.Dictionary<long, int>();
            long best = 0;
            int bestN = -1;
            for (int i = 0; i < Sim.Count; i++)
            {
                ref var e = ref Sim.Embers[i];
                if ((e.flags & 1) != 0) continue;
                long k = ((long)Mathf.FloorToInt((float)(e.x / bin)) << 32) ^ (uint)Mathf.FloorToInt((float)(e.y / bin));
                counts.TryGetValue(k, out int n);
                counts[k] = ++n;
                if (n > bestN) { bestN = n; best = k; }
            }
            if (bestN < 0) return new Vector2(World.Cx, World.Cy);
            var c = new Vector2(((int)(best >> 32) + 0.5f) * bin, ((int)(uint)best + 0.5f) * bin);
            return Centroid(c, bin) ?? c;
        }

        Vector2? Centroid(Vector2 around, float radius)
        {
            double sx = 0, sy = 0, r2 = radius * radius;
            int n = 0;
            for (int i = 0; i < Sim.Count; i++)
            {
                ref var e = ref Sim.Embers[i];
                if ((e.flags & 1) != 0) continue;
                double dx = e.x - around.x, dy = e.y - around.y;
                if (dx * dx + dy * dy > r2) continue;
                sx += e.x; sy += e.y; n++;
            }
            return n >= 3 ? new Vector2((float)(sx / n), (float)(sy / n)) : (Vector2?)null;
        }

        /// <summary>A close shot that drifts along with a pack of embers as they carve through the ice.</summary>
        IEnumerator Tracking(string clip, float seconds, float zoom, bool hud)
        {
            UI.Cinematic = !hud;
            var target = BusiestEmbers(zoom * 1.2f);
            Cam.Jump(target, zoom);
            yield return Record(clip, seconds, t =>
            {
                var c = Centroid(target, zoom * 0.9f);
                if (c.HasValue) target = Vector2.Lerp(target, c.Value, 0.03f);
                Cam.Jump(Vector2.Lerp(Cam.Pos, target, 0.08f), zoom);
            });
            UI.Cinematic = false;
        }

        IEnumerator Film()
        {
            Directory.CreateDirectory(filmDir);
            while (State != GameState.Title) yield return null;
            yield return WaitReal(3f);
            yield return Record("01_title", 8f);

            NewGame();
            while (State != GameState.Playing) yield return null;
            yield return Record("02_intro", 7f);
            UI.CloseModal();
            Cam.Jump(new Vector2(World.Cx, World.Cy), 24f);
            Settings.hints = false;  // in memory only: the trailer has its own captions
            playBot = new Bot(Sim, 7) { ClearEvents = false };
            SpeedMult = 1f;
            yield return Record("03_first_throws", 10f, t => FilmFollow(1f));

            yield return FastForward(4 * 60);
            yield return Record("04_early", 10f, t => FilmFollow(1f));

            yield return FastForward(16 * 60);
            yield return Record("05_mid", 10f, t => FilmFollow(1.05f));
            yield return Tracking("05b_front", 8f, 34f, false);

            yield return FastForward(45 * 60, 20f);
            yield return Record("06_late", 12f, t => FilmFollow(1.1f));
            yield return Tracking("06b_front", 8f, 46f, false);

            // a Heatwave: keep the bot from using it, let it recharge, then fire it on camera
            if (P.Has("heatwave"))
            {
                playBot.UseHeatwave = false;
                SpeedMult = 20f;
                while (Sim.HeatwaveCd > 0 || Sim.HeatwaveLeft > 0) { FilmFollow(1f, 0.08f); yield return null; }
                SpeedMult = 1f;
                var target = BusiestEmbers(140f);
                Cam.Jump(target, 120f);
                bool fired = false;
                yield return Record("07_heatwave", 7f, t =>
                {
                    if (!fired && t > 0.12f && Sim.TriggerHeatwave()) { fired = true; Post.Flash(0.5f); Cam.Shake(0.4f); }
                    Cam.Jump(Vector2.Lerp(Cam.Pos, target, 0.05f), Mathf.Lerp(Cam.Zoom, 105f, 0.01f));
                });
                playBot.UseHeatwave = true;
                FilmFollow(1.1f, 1f);
            }
            // close in on the mural at the middle of the world
            UI.Cinematic = true;
            FilmFollow(1.1f, 1f);
            float z0 = Cam.Zoom;
            yield return Record("07_close", 8f, t => Cam.Jump(Cam.Pos, Mathf.Lerp(z0, z0 * 0.45f, Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, t * 1.6f)))));

            // pull all the way out to show how much ice is left
            float za = Cam.Zoom, zb = World.Radius * 1.08f;
            Vector2 pa = Cam.Pos, pb = new Vector2(World.Cx, World.Cy);
            yield return Record("09_pullout", 9f, t =>
            {
                float e = Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, t * 1.25f));
                Cam.Jump(Vector2.Lerp(pa, pb, e), Mathf.Exp(Mathf.Lerp(Mathf.Log(za), Mathf.Log(zb), e)));
            });
            Cam.Jump(pa, za);
            UI.Cinematic = false;

            playBot.Aggression = 0.4f;
            UI.OpenConstellation(); yield return Record("10_constellation", 5f); UI.CloseAll();
            if (P.RelicsFound > 0 || P.CrystalsCollected > 0) { UI.OpenRelics(); yield return Record("11_relics", 4f); UI.CloseAll(); }
            UI.OpenStats(); yield return Record("12_stats", 4f); UI.CloseAll();

            File.WriteAllText(Path.Combine(filmDir, "bot_report.txt"), playBot.Report.ToString());
            Debug.Log("[Film] done");
            playBot = null;
            Application.Quit();
        }
    }
}
