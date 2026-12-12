using System.Collections;
using System.Collections.Generic;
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
    ///   -thawBench &lt;save&gt;  continue a copy of that save with vsync off while the bot plays, then write frame times,
    ///                       the cost of each part of a frame, the autosave, garbage and a screenshot next to it
    ///                       (-thawBenchSeconds &lt;n&gt;, default 30; -thawBenchVsync to run at 60 fps; -thawBenchAlloc
    ///                       to count garbage per part instead of time)
    /// </summary>
    public sealed partial class GameRoot
    {
        /// <summary>Main-thread time per part of the frame, collected only while benchmarking.</summary>
        static class Prof
        {
            public const int Input = 0, Sim = 1, Events = 2, Upload = 3, Embers = 4, Fx = 5, Ui = 6, Bot = 7, Camera = 8, Save = 9, Music = 10;
            public static readonly string[] Names = { "input", "simulation", "sim events", "world upload", "embers", "effects", "interface", "bench bot (not in real play)", "camera and menus", "autosave", "music" };
            public static bool On;
            public static int Frames;
            public static readonly long[] Ticks = new long[11];
            /// <summary>-thawBenchAlloc: count managed bytes allocated per part instead of time.</summary>
            public static bool Alloc;
            static long Clock() => Alloc ? System.GC.GetTotalMemory(false) : System.Diagnostics.Stopwatch.GetTimestamp();
            public static long Now() => On ? Clock() : 0;
            public static void Add(int part, ref long t)
            {
                if (!On) return;
                long now = Clock();
                if (now > t) Ticks[part] += now - t; // a collection in between makes the difference negative
                t = now;
            }
            public static long LiveSum, DrawnSum;
            public static int LiveMax;
            public static void Particles(int live, int drawn)
            {
                if (!On) return;
                LiveSum += live; DrawnSum += drawn;
                if (live > LiveMax) LiveMax = live;
            }
            public static void Reset() { Frames = 0; LiveSum = DrawnSum = 0; LiveMax = 0; System.Array.Clear(Ticks, 0, Ticks.Length); }
            public static string Report()
            {
                var sb = new System.Text.StringBuilder("main thread per frame:");
                double per = (Alloc ? 1.0 : 1000.0 / System.Diagnostics.Stopwatch.Frequency) / System.Math.Max(1, Frames);
                for (int i = 0; i < Ticks.Length; i++) sb.Append(Alloc ? $" {Names[i]} {Ticks[i] * per:0} bytes;" : $" {Names[i]} {Ticks[i] * per:0.000} ms;");
                int f = System.Math.Max(1, Frames);
                sb.Append($"\nparticles: {LiveSum / f} live and {DrawnSum / f} drawn on average, {LiveMax} at most");
                return sb.ToString();
            }
        }

        Bot playBot;
        string tourDir;
        float botSpeed;
        float tourMinutes = 40f;
        uint forcedSeed;
        string benchSave;
        float benchSeconds = 30f;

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
                    case "-thawBench": benchSave = a[i + 1]; break;
                    case "-thawBenchSeconds": float.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out benchSeconds); break;
                }
            }
            bool automated = tourDir != null || botSpeed > 0 || auditDir != null || filmDir != null || benchSave != null;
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
            else if (benchSave != null)
            {
                SaveFile = "bench.sav";
                try { File.Copy(benchSave, SavePath, true); } catch (System.Exception e) { Debug.LogError("[Bench] can't read " + benchSave + ": " + e.Message); }
                StartCoroutine(Bench());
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

        IEnumerator Bench()
        {
            while (State != GameState.Title) yield return null;
            yield return WaitReal(1f);
            float t0 = Time.realtimeSinceStartup;
            ContinueGame();
            while (State != GameState.Playing) yield return null;
            float load = Time.realtimeSinceStartup - t0;
            // uncapped, so the frame time is the work the game does
            // uncapped by default; -thawBenchVsync keeps 60 Hz so the per-part times are per real frame
            bool vsync = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-thawBenchVsync") >= 0;
            Prof.Alloc = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-thawBenchAlloc") >= 0;
            QualitySettings.vSyncCount = vsync ? 1 : 0;
            Application.targetFrameRate = vsync ? 60 : -1;
            UI.CloseModal();
            playBot = new Bot(Sim, 7) { ClearEvents = false };
            yield return WaitReal(3f);

            Prof.Reset();
            // one autosave before measuring, so the measured one shows the steady state (its buffers are reused)
            BeginAutosave();
            while (autosave != null) yield return null;
            Prof.On = true;
            var frames = new List<float>(1 << 15);
            int gc0 = System.GC.CollectionCount(0);
            long heap0 = System.GC.GetTotalMemory(false);
            float start = Time.realtimeSinceStartup, last = start;
            float saveAt = start + Mathf.Min(5f, benchSeconds * 0.25f);
            bool saveStarted = false;
            string saveNote = "not run";
            long allocBytes = 0, memPrev = System.GC.GetTotalMemory(false);
            int allocFrames = 0, gcPrev = System.GC.CollectionCount(0), gcFrames = 0;
            float gcFrameMs = 0, worstNonGc = 0;
            while (Time.realtimeSinceStartup < start + benchSeconds)
            {
                if (UI.CurrentModal != null) UI.HandleBack(false);
                yield return null;
                float now = Time.realtimeSinceStartup;
                float ms = (now - last) * 1000f;
                frames.Add(ms);
                last = now;
                // garbage made per frame (between collections), and how long frames with a collection take
                long mem = System.GC.GetTotalMemory(false);
                int gcNow = System.GC.CollectionCount(0);
                if (gcNow == gcPrev) { if (mem > memPrev) { allocBytes += mem - memPrev; allocFrames++; } else allocFrames++; worstNonGc = Mathf.Max(worstNonGc, ms); }
                else { gcFrames++; gcFrameMs = Mathf.Max(gcFrameMs, ms); }
                memPrev = mem; gcPrev = gcNow;
                if (!saveStarted && now >= saveAt) { saveStarted = true; BeginAutosave(); }
                if (saveStarted && autosave == null && saveNote == "not run")
                    saveNote = $"{AutosaveFrames} frames, worst {AutosaveWorstMs:0.00} ms in a frame, {AutosaveTotalMs:0.0} ms in all";
            }
            Prof.On = false;
            int gcs = System.GC.CollectionCount(0) - gc0;
            long heap = System.GC.GetTotalMemory(false) - heap0;
            playBot = null;
            QualitySettings.vSyncCount = 1;

            var sorted = new List<float>(frames);
            sorted.Sort();
            float sum = 0; foreach (var f in frames) sum += f;
            float Q(float q) => sorted.Count == 0 ? 0 : sorted[Mathf.Min(sorted.Count - 1, (int)(q * sorted.Count))];
            int hitches = 0; foreach (var f in frames) if (f > 33.4f) hitches++;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"save {Path.GetFileName(benchSave)}: {World.Progress * 100:0.0}% melted, {Sim.Count} embers, {Screen.width}x{Screen.height}, {SystemInfo.graphicsDeviceName}");
            sb.AppendLine($"load {load:0.00} s; camera at {Cam.Pos.x:0},{Cam.Pos.y:0} zoom {Cam.Zoom:0.#}");
            sb.AppendLine($"{frames.Count} frames in {benchSeconds:0} s: {frames.Count / Mathf.Max(0.001f, sum / 1000f):0} fps uncapped; frame ms p50 {Q(0.5f):0.00} p95 {Q(0.95f):0.00} p99 {Q(0.99f):0.00} max {Q(1f):0.0}; over 33 ms: {hitches}");
            sb.AppendLine($"autosave: {saveNote}");
            sb.AppendLine(Prof.Report());
            sb.AppendLine($"gen-0 collections {gcs}; managed heap change {heap / 1024} KB; garbage {allocBytes / Mathf.Max(1, allocFrames)} bytes per frame; slowest frame with a collection {gcFrameMs:0.0} ms, without {worstNonGc:0.0} ms");
            string outPath = Path.ChangeExtension(benchSave, ".bench.txt");
            try { File.WriteAllText(outPath, sb.ToString()); } catch (System.Exception e) { Debug.LogError("[Bench] " + e.Message); }
            Debug.Log("[Bench] " + sb.ToString().Replace("\n", " | "));
            // a picture of the last frame, to check the world and effects still draw as they should
            yield return new WaitForEndOfFrame();
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            try { File.WriteAllBytes(Path.ChangeExtension(benchSave, ".png"), shot.EncodeToPNG()); } catch (System.Exception e) { Debug.LogError("[Bench] " + e.Message); }
            Destroy(shot);
            Application.Quit();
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
