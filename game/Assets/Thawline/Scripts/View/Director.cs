using System.Collections;
using System.IO;
using UnityEngine;

namespace Thawline.View
{
    /// <summary>
    /// Command-line automation for QA and marketing captures.
    ///   -thawTour &lt;dir&gt;     play a scripted tour with the bot and save screenshots plus a progression report, then quit
    ///   -thawBot &lt;speed&gt;    let the bot play a new game at the given speed (watch it, or record footage)
    ///   -thawMinutes &lt;n&gt;   sim minutes the bot plays during a tour (default 40)
    ///   -thawSave &lt;name&gt;   use a separate save file (tours never touch the player's save)
    ///   -thawSeed &lt;n&gt;      world seed for a new game
    ///   -thawUiAudit &lt;dir&gt;  check every menu at several screen sizes and test keyboard, gamepad, mouse and touch (see Audit.cs)
    ///   -thawFilm &lt;dir&gt;    record the marketing clips frame by frame (see Film.cs), then quit
    ///   -thawSound          keep audio on during automated runs (muted by default)
    /// </summary>
    public sealed partial class GameRoot
    {
        Bot playBot;
        string tourDir;
        float botSpeed;
        float tourMinutes = 40f;
        uint forcedSeed;

        void ParseDirectorArgs(string[] a)
        {
            bool sound = System.Array.IndexOf(a, "-thawSound") >= 0;
            for (int i = 0; i < a.Length - 1; i++)
            {
                switch (a[i])
                {
                    case "-thawTour": tourDir = a[i + 1]; break;
                    case "-thawUiAudit": auditDir = a[i + 1]; break;
                    case "-thawFilm": filmDir = a[i + 1]; break;
                    case "-thawBot": float.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out botSpeed); break;
                    case "-thawMinutes": float.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out tourMinutes); break;
                    case "-thawSave": SaveFile = a[i + 1] + ".sav"; break;
                    case "-thawSeed": uint.TryParse(a[i + 1], out forcedSeed); break;
                }
            }
            bool automated = tourDir != null || botSpeed > 0 || auditDir != null || filmDir != null;
            if (automated) Application.runInBackground = true;
            // automated runs are silent unless -thawSound is passed
            if ((automated || Application.isBatchMode) && !sound) AudioListener.volume = 0f;
            if (auditDir != null)
            {
                // a fresh save every time, so the title screen always starts the same way
                SaveFile = "audit.sav";
                try { if (File.Exists(SavePath)) File.Delete(SavePath); } catch { }
                StartCoroutine(UiAuditRun());
            }
            else if (filmDir != null)
            {
                SaveFile = "film.sav";
                try { if (File.Exists(SavePath)) File.Delete(SavePath); } catch { }
                StartCoroutine(Film());
            }
            else if (tourDir != null)
            {
                if (SaveFile == "thawline.sav") SaveFile = "tour.sav";
                StartCoroutine(Tour());
            }
            else if (botSpeed > 0) StartCoroutine(BotGame());
        }

        static IEnumerator WaitReal(float s)
        {
            float end = Time.realtimeSinceStartup + s;
            while (Time.realtimeSinceStartup < end) yield return null;
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(tourDir, name + ".png"), tex.EncodeToPNG());
            Destroy(tex);
            Debug.Log("[Tour] " + name);
        }

        IEnumerator StartBotGame(float speed)
        {
            NewGame();
            while (State != GameState.Playing) yield return null;
            yield return WaitReal(0.5f);
            UI.CloseModal();
            playBot = new Bot(Sim, 7) { ClearEvents = false };
            SpeedMult = speed;
        }

        IEnumerator BotGame()
        {
            while (State != GameState.Title) yield return null;
            yield return WaitReal(1f);
            yield return StartBotGame(botSpeed);
            // relic, dawn and finale cards pause the game: let each one show for a moment, then carry on
            while (playBot != null)
            {
                if (UI.CurrentModal != null) { yield return WaitReal(2.5f); UI.HandleBack(false); }
                yield return null;
            }
        }

        IEnumerator Tour()
        {
            Directory.CreateDirectory(tourDir);
            while (State != GameState.Title) yield return null;
            yield return WaitReal(3f);
            yield return Shot("01_title");

            NewGame();
            while (State != GameState.Playing) yield return null;
            yield return WaitReal(6f);
            yield return Shot("02_intro");
            UI.CloseModal();
            yield return WaitReal(1f);
            yield return Shot("03_start");

            playBot = new Bot(Sim, 7) { ClearEvents = false };
            SpeedMult = botSpeed > 0 ? botSpeed : 12f;
            double next = 20, end = tourMinutes * 60.0;
            int k = 0, modalShots = 0;
            float lastLog = 0;
            while (P.PlayTime < end && P.CompletedAt < 0)
            {
                // keep the melted area in frame
                float want = Mathf.Max(22f, Mathf.Sqrt(World.Destroyed / Mathf.PI) * 1.5f);
                Cam.Jump(new Vector2(World.Cx, World.Cy), Mathf.Lerp(Cam.Zoom, want, 0.05f));
                if (UI.CurrentModal != null)
                {
                    // relic / dawn / finale cards pause the game: capture the first of each, then dismiss
                    SpeedMult = 1f;
                    yield return WaitReal(1.2f);
                    if (modalShots++ < 4) yield return Shot($"04_modal_{modalShots}_{(int)(P.PlayTime / 60)}m");
                    UI.HandleBack(false);
                    SpeedMult = botSpeed > 0 ? botSpeed : 12f;
                }
                if (P.PlayTime >= next)
                {
                    yield return Shot($"04_play_{k++:00}_{(int)(P.PlayTime / 60)}m");
                    next *= 1.8;
                }
                if (Time.realtimeSinceStartup - lastLog > 10f)
                {
                    lastLog = Time.realtimeSinceStartup;
                    Debug.Log($"[Tour] t={Bot.Fmt(P.PlayTime)} melted={World.Progress * 100:0.00}% embers={Sim.Count} fps={1f / Time.smoothDeltaTime:0}");
                }
                yield return null;
            }
            SpeedMult = 1f;
            yield return WaitReal(2f);
            yield return Shot("05_hud");
            playBot.Aggression = 0f;

            UI.OpenConstellation(); yield return WaitReal(1f); yield return Shot("06_constellation"); UI.CloseAll();
            UI.OpenRelics(); yield return WaitReal(1f); yield return Shot("07_relics"); UI.CloseAll();
            UI.OpenStats(); yield return WaitReal(1f); yield return Shot("08_stats"); UI.CloseAll();
            UI.OpenAchievements(); yield return WaitReal(1f); yield return Shot("09_achievements"); UI.CloseAll();
            UI.OpenSettings(false); yield return WaitReal(1f); yield return Shot("10_settings"); UI.CloseAll();
            UI.OpenPause(); yield return WaitReal(1f); yield return Shot("11_pause"); UI.HandleBack(false);

            Cam.Jump(new Vector2(World.Cx, World.Cy), World.Radius * 1.08f);
            yield return WaitReal(1.5f);
            yield return Shot("12_overview");

            File.WriteAllText(Path.Combine(tourDir, "bot_report.txt"), playBot.Report.ToString());
            Debug.Log("[Tour] done");
            playBot = null;
            Application.Quit();
        }
    }
}
