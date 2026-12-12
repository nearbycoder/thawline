using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Thawline.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

namespace Thawline.View
{
    public enum GameState { Boot, Title, Loading, Playing }

    /// <summary>Owns the simulation, renderers, audio, input and UI; drives the fixed-step loop.</summary>
    public sealed partial class GameRoot : MonoBehaviour
    {
        public static GameRoot I { get; private set; }

        public CameraController Cam { get; private set; }
        public WorldRenderer WorldR { get; private set; }
        public EmberRenderer EmberR { get; private set; }
        public FxRenderer Fx { get; private set; }
        public AudioManager Audio { get; private set; }
        public InputController Input { get; private set; }
        public PostFx Post { get; private set; }
        public UIRoot UI { get; private set; }
        public Settings Settings { get; private set; }

        public Simulation Sim { get; private set; }
        public World World => Sim?.World;
        public Progress P => Sim?.P;
        public uint Seed { get; private set; }
        public GameState State { get; private set; } = GameState.Boot;
        public bool Paused;
        public float SpeedMult = 1f;
        public int Selected;
        public bool RecallMode;
        public bool LowEnd { get; private set; }
        public float LoadProgress { get; private set; }
        public List<RelicAnchor> Anchors { get; private set; } = new List<RelicAnchor>();
        public List<MuralRegion> Regions { get; private set; } = new List<MuralRegion>();

        Bot attractBot;
        float acc, saveT, streamT, streamAcc;
        bool aiming, streamed;
        Vector2 aimAnchorWorld;
        int lastSelectedEmber;
        float time;
        float lastFailToast;
        bool ending;
        string screenshotPath;
        int screenshotFrames;

        public static string SaveFile = "thawline.sav";
        public static string SavePath => Path.Combine(Application.persistentDataPath, SaveFile);

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void ThawlineSyncFs();
#else
        static void ThawlineSyncFs() { }
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (I != null) return;
            var go = new GameObject("Thawline");
            go.AddComponent<GameRoot>();
        }

        void Awake()
        {
            I = this;
            LowEnd = Application.isMobilePlatform || Application.platform == RuntimePlatform.WebGLPlayer;
            Application.targetFrameRate = Application.isMobilePlatform ? 60 : -1;
            QualitySettings.vSyncCount = Application.isMobilePlatform ? 0 : 1;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            foreach (var c in FindObjectsByType<Camera>(FindObjectsSortMode.None)) if (c.gameObject != gameObject) c.gameObject.SetActive(false);
            foreach (var es in FindObjectsByType<EventSystem>(FindObjectsSortMode.None)) Destroy(es.gameObject);

            var camGo = new GameObject("Camera");
            camGo.transform.SetParent(transform, false);
            Cam = camGo.AddComponent<CameraController>();
            Cam.Init();
            camGo.AddComponent<AudioListener>();

            var esGo = new GameObject("EventSystem");
            esGo.transform.SetParent(transform, false);
            esGo.AddComponent<EventSystem>();
            var module = esGo.AddComponent<InputSystemUIInputModule>();
            module.AssignDefaultActions();

            Post = new GameObject("PostFx").AddComponent<PostFx>();
            Post.transform.SetParent(transform, false);
            Post.Init(LowEnd);

            WorldR = new GameObject("World").AddComponent<WorldRenderer>();
            WorldR.transform.SetParent(transform, false);
            EmberR = new GameObject("Embers").AddComponent<EmberRenderer>();
            EmberR.transform.SetParent(transform, false);
            Fx = new GameObject("Fx").AddComponent<FxRenderer>();
            Fx.transform.SetParent(transform, false);
            Fx.Quality = LowEnd ? 0.6f : 1f;

            Audio = gameObject.AddComponent<AudioManager>();
            Audio.Init();
            Input = gameObject.AddComponent<InputController>();

            Settings = Settings.Load();
            ApplySettings();

            LoadMuralLayout();

            UI = gameObject.AddComponent<UIRoot>();
            UI.Init(this);
            Input.IsOverUI = UI.IsOverUI;

            ParseCommandLine();
            StartAttract();
        }

        void ParseCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-thawShot" && i + 1 < args.Length) { screenshotPath = args[i + 1]; screenshotFrames = 240; }
            }
            ParseDirectorArgs(args);
        }

        public void ApplySettings()
        {
            Audio.ApplyVolumes(Settings.master, Settings.music, Settings.sfx);
            Post.SetBloom(Settings.bloom);
            Post.FlashScale = Settings.flashes ? 1f : 0f;
            Cam.ShakeScale = Settings.flashes ? 1f : 0f;
        }

        // ------------------------------------------------------------------
        // Title / attract mode: a tiny world played by the bot behind the menu.
        void StartAttract()
        {
            CancelAutosave();
            State = GameState.Title;
            var w = WorldGen.Generate(512, 250f, 4242u, null, 0, null);
            var p = new Progress();
            p.NewGame();
            p.Drops = 400;
            foreach (var id in new[] { "lance_unlock", "arc_unlock", "comet_unlock", "nova_unlock", "ember_heat", "ember_heat", "ember_pierce", "ember_pierce" })
            {
                var n = GameConfig.NodeById[id];
                if (p.Levels[n.index] < n.max) p.Levels[n.index]++;
            }
            p.Recompute();
            Sim = new Simulation(w, p, 99);
            attractBot = new Bot(Sim, 5) { Aggression = 0.5f, UseUpgrades = false, ClearEvents = false };
            WorldR.Init(w, LowEnd);
            for (int i = 0; i < 40; i++) WorldR.UploadDirty(4096);
            Cam.SetWorld(new Vector2(w.Cx, w.Cy), w.Radius);
            Cam.Jump(new Vector2(w.Cx, w.Cy), 34f);
            // warm up so the title opens on something lively
            for (int i = 0; i < 60 * 40; i++) { Sim.Step(GameConfig.Dt); attractBot.AfterStep(GameConfig.Dt); Sim.Events.Clear(); attractBot.EventsCleared(); }
            Audio.PlayMusic("title", 1.5f);
            UI.ShowTitle(File.Exists(SavePath));
        }

        public bool HasSave => File.Exists(SavePath);

        public void NewGame()
        {
            if (File.Exists(SavePath))
            {
                try { File.Copy(SavePath, SavePath + ".bak", true); } catch { }
                File.Delete(SavePath);
            }
            StartCoroutine(LoadGame(null));
        }

        public void ContinueGame()
        {
            SaveData sd = null;
            try
            {
                if (File.Exists(SavePath)) sd = SaveSystem.Parse(File.ReadAllBytes(SavePath));
            }
            catch (Exception e)
            {
                Debug.LogWarning("Save could not be read: " + e.Message);
                UI.Toast("Your save could not be read, so a new thaw begins.", UIRoot.Warn);
            }
            StartCoroutine(LoadGame(sd));
        }

        IEnumerator LoadGame(SaveData sd)
        {
            CancelAutosave();
            State = GameState.Loading;
            attractBot = null;
            UI.ShowLoading();
            LoadProgress = 0f;
            yield return null;

            Seed = sd != null ? sd.Seed : forcedSeed != 0 ? forcedSeed : (uint)UnityEngine.Random.Range(1, int.MaxValue);
            int size = GameConfig.WorldSize;
            float radius = GameConfig.WorldRadius;
            byte[] mural = LoadMural(out int muralSize);
            LoadProgress = 0.05f;
            yield return null;

            World w = null;
            float lastYield = Time.realtimeSinceStartup;
            foreach (float p in WorldGen.Steps(size, radius, Seed, mural, muralSize, Anchors, r => w = r, finish: sd == null))
            {
                LoadProgress = 0.05f + p * 0.8f;
                if (Time.realtimeSinceStartup - lastYield > 0.05f) { lastYield = Time.realtimeSinceStartup; yield return null; }
            }
            mural = null;

            var prog = sd != null ? sd.Progress : new Progress();
            if (sd == null) prog.NewGame();
            if (sd != null) SaveSystem.ApplyWorld(sd, w);
            Sim = new Simulation(w, prog, Seed ^ 0x5DEECE66Du);
            if (sd != null) SaveSystem.ApplySim(sd, Sim);
            HookSim();
            LoadProgress = 0.88f;
            yield return null;

            WorldR.Init(w, LowEnd);
            int guard = 0;
            while (WorldR.PendingChunks > 0 && guard++ < 400)
            {
                WorldR.UploadDirty(4096);
                LoadProgress = 0.88f + 0.12f * (1f - WorldR.PendingChunks / (float)(w.ChunksX * w.ChunksY));
                // At most two batches a frame: the renderer has three staging atlases, and refilling one in the frame
                // that already used it overwrites data the GPU has not copied yet (most of the world loads black).
                if (guard % 2 == 0) yield return null;
            }
            Cam.SetWorld(new Vector2(w.Cx, w.Cy), w.Radius);
            if (sd == null) Cam.Jump(new Vector2(w.Cx + 0.5f, w.Cy + 0.5f), 22f);
            else if (sd.ViewZoom > 0f && w.InBounds((int)sd.ViewX, (int)sd.ViewY)) Cam.Jump(new Vector2(sd.ViewX, sd.ViewY), sd.ViewZoom);
            else
            {
                // older saves don't say where the camera was: show everything melted so far
                float thawed = Mathf.Sqrt(w.Destroyed / Mathf.PI);
                Cam.Jump(new Vector2(w.Cx + 0.5f, w.Cy + 0.5f), Mathf.Max(48f, thawed * 1.15f));
            }
            Selected = 0;
            acc = 0;
            saveT = 0;
            ending = P.CompletedAt >= 0;
            State = GameState.Playing;
            Paused = false;
            UI.ShowHud(sd == null);
            UpdateMusic(true);
        }

        void HookSim()
        {
            Sim.OnRelic += r => UI.OnRelicFound(r);
            Sim.OnDawn += () => { UI.OnDawn(); Post.Flash(1.2f); Cam.Shake(1f); };
            Sim.OnComplete += () => UI.OnComplete();
            Sim.OnFinale += () =>
            {
                UI.Toast("The sun stirs. The last of the ice melts on its own.", new Color(1f, 0.84f, 0.48f));
                Post.Flash(0.6f);
                Audio.Play("unlock", 0.9f);
            };
            P.OnAchievement += a => UI.OnAchievement(a);
        }

        public void QuitToTitle()
        {
            Save();
            UI.HideAll();
            StartAttract();
        }

        // ------------------------------------------------------------------
        [Serializable] class LayoutItem { public string id; public string name; public float cx; public float cy; public float radius; }
        [Serializable] class LayoutList { public LayoutItem[] items; }

        public struct MuralRegion { public string id, name; public Vector2 center; public float radius; }

        void LoadMuralLayout()
        {
            Anchors.Clear();
            Regions.Clear();
            var ta = Resources.Load<TextAsset>("World/layout");
            if (ta == null) return;
            LayoutList list;
            try { list = JsonUtility.FromJson<LayoutList>("{\"items\":" + ta.text + "}"); }
            catch { return; }
            if (list?.items == null) return;
            float s = GameConfig.WorldSize / 3904f;
            var cands = new List<(float d, RelicAnchor a)>();
            foreach (var it in list.items)
            {
                var c = new Vector2(it.cx * s, (3903 - it.cy) * s);
                Regions.Add(new MuralRegion { id = it.id, name = it.name, center = c, radius = it.radius * s });
                if (it.id == "hearth") continue;
                float d = Vector2.Distance(c, new Vector2(GameConfig.WorldSize / 2f, GameConfig.WorldSize / 2f));
                if (d < 170) continue;
                // hide the relic on the near side of its picture (toward the Hearth), inside the ice
                var toward = (new Vector2(GameConfig.WorldSize / 2f, GameConfig.WorldSize / 2f) - c).normalized;
                var spot = c + toward * (it.radius * s * 0.45f);
                cands.Add((d, new RelicAnchor { x = (int)spot.x, y = (int)spot.y, name = it.name }));
            }
            cands.Sort((a, b) => a.d.CompareTo(b.d));
            foreach (var c in cands) if (Anchors.Count < GameConfig.RelicCount) Anchors.Add(c.a);
        }

        byte[] LoadMural(out int size)
        {
            size = 0;
            var tex = Resources.Load<Texture2D>("World/Mural");
            if (tex == null) return null;
            size = tex.width;
            byte[] bytes = new byte[tex.width * tex.height];
            var fmt = tex.format;
            if (fmt == TextureFormat.R8 || fmt == TextureFormat.Alpha8)
            {
                var raw = tex.GetPixelData<byte>(0);
                for (int i = 0; i < bytes.Length; i++) bytes[i] = raw[i] > 127 ? (byte)1 : (byte)0;
            }
            else
            {
                var px = tex.GetPixels32();
                for (int i = 0; i < bytes.Length; i++) bytes[i] = (px[i].r > 127 || px[i].a > 200 && px[i].g > 127) ? (byte)1 : (byte)0;
            }
            Resources.UnloadAsset(tex);
            return bytes;
        }

        // ------------------------------------------------------------------
        /// <summary>Save everything now (quitting, pausing, leaving to the title).</summary>
        public void Save()
        {
            CancelAutosave();
            if (State != GameState.Playing || Sim == null) return;
            try { WriteSave(SaveSystem.Serialize(Seed, Sim, Cam.Pos.x, Cam.Pos.y, Cam.TargetZoom)); }
            catch (Exception e) { Debug.LogWarning("Save failed: " + e.Message); }
        }

        // The autosave reads the world a slice at a time, a millisecond or so per frame, so it never stalls the game.
        SaveWriter autosave;
        Simulation autosaveSim;
        readonly SaveBuffers autosaveBuffers = new SaveBuffers();
        readonly System.Diagnostics.Stopwatch autosaveClock = new System.Diagnostics.Stopwatch();
        /// <summary>Milliseconds the last autosave spent per frame at most, and in all (for the benchmark).</summary>
        public float AutosaveWorstMs { get; private set; }
        public float AutosaveTotalMs { get; private set; }
        public int AutosaveFrames { get; private set; }

        // also lets go of the simulation, so a world left behind (quit to title) can be freed
        void CancelAutosave() { autosave = null; autosaveSim = null; }

        void BeginAutosave()
        {
            if (State != GameState.Playing || Sim == null) return;
            autosave = new SaveWriter(Seed, Sim, Cam.Pos.x, Cam.Pos.y, Cam.TargetZoom, autosaveBuffers);
            autosaveSim = Sim;
            AutosaveWorstMs = AutosaveTotalMs = 0;
            AutosaveFrames = 0;
        }

        void StepAutosave()
        {
            if (autosave == null) return;
            if (Sim != autosaveSim || State != GameState.Playing) { CancelAutosave(); return; }
            autosaveClock.Restart();
            try
            {
                if (autosave.Done)
                {
                    // the file is written in the frame after the last slice, so the two costs don't add up
                    if (autosave.Stale) BeginAutosave(); // something was found while the world was read: start over
                    else { WriteSave(autosave.Bytes); CancelAutosave(); }
                }
                else
                {
                    while (!autosave.Step(2) && autosaveClock.Elapsed.TotalMilliseconds < 1.0) { }
                }
            }
            catch (Exception e) { Debug.LogWarning("Save failed: " + e.Message); CancelAutosave(); }
            float ms = (float)autosaveClock.Elapsed.TotalMilliseconds;
            AutosaveWorstMs = Mathf.Max(AutosaveWorstMs, ms);
            AutosaveTotalMs += ms;
            AutosaveFrames++;
        }

        static void WriteSave(byte[] data) => WriteSave(new ArraySegment<byte>(data));

        static void WriteSave(ArraySegment<byte> data)
        {
            string tmp = SavePath + ".tmp";
            using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096))
                f.Write(data.Array, data.Offset, data.Count);
            if (File.Exists(SavePath)) File.Delete(SavePath);
            File.Move(tmp, SavePath);
            ThawlineSyncFs();
        }

        void OnApplicationPause(bool pause) { if (pause) Save(); }
        void OnApplicationQuit() { Save(); }
        // Losing focus is the last dependable moment to save: a closed browser tab never gets OnApplicationQuit, and
        // phones may kill a backgrounded app. A full save takes a few milliseconds, so do it on every platform.
        void OnApplicationFocus(bool focus) { if (!focus) Save(); }

        // ------------------------------------------------------------------
        void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            time += dt;
            long pt = Prof.Now();
            var it = Input.Read(dt);
            Prof.Add(Prof.Input, ref pt);
            if (it.fullscreen) ToggleFullscreen();
            if (it.screenshot) TakeScreenshot();

            bool modal = UI.ModalOpen;
            if (it.back || it.pause) UI.HandleBack(it.pause);
            // Space presses the menu control or HUD button under the mouse cursor, and only throws when there is none
            if (it.quickThrow && Input.LastDevice == Device.Mouse && State != GameState.Loading && UI.SpacePress(it.pointer))
            {
                it.quickThrow = false;
                it.quickHeld = false;
            }
            if (State == GameState.Playing && !modal)
            {
                if (it.constellation) UI.OpenConstellation();
                if (it.relics && (P.RelicsFound > 0 || P.CrystalsCollected > 0)) UI.OpenRelics();
                if (it.padClick) UI.PadClick(it.pointer);
            }
            else if (State == GameState.Playing && modal && UI.CurrentModal == null)
            {
                // the same key closes the panel it opened
                if (it.constellation && UI.ConstellationOpen) UI.CloseAll();
                else if (it.relics && UI.PanelId == "relics") UI.CloseAll();
            }

            Prof.Add(Prof.Camera, ref pt);
            // camera
            if (State != GameState.Loading)
            {
                bool camFree = State == GameState.Playing && !modal;
                if (camFree)
                {
                    if (it.zoomFactor != 1f) Cam.ZoomBy(it.zoomFactor, it.zoomAnchor);
                    if (Mathf.Abs(it.zoomAxis) > 0.01f) Cam.ZoomBy(Mathf.Pow(0.25f, it.zoomAxis * dt), it.device == Device.Gamepad ? it.zoomAnchor : new Vector2(Screen.width / 2f, Screen.height / 2f));
                    if (it.panPixels.sqrMagnitude > 0) Cam.PanPixels(it.panPixels);
                    if (it.panEnded) Cam.ReleasePan(true);
                    Cam.PanAxis(Vector2.ClampMagnitude(it.panAxis, 1f), dt);
                }
                Cam.Tick(dt);
            }

            Prof.Add(Prof.Camera, ref pt);
            if (State == GameState.Playing)
            {
                if (!modal) HandleWorldInput(it, dt);
                else if (aiming) aiming = false;
                Prof.Add(Prof.Input, ref pt);
                StepSim(dt, !Paused && !UI.SimPaused);
                pt = Prof.Now();
                if (it.debugSpeed && Debug.isDebugBuild) SpeedMult = SpeedMult >= 16f ? 1f : SpeedMult * 4f;
                saveT += dt;
                if (saveT > 45f) { saveT = 0; BeginAutosave(); }
                StepAutosave();
                Prof.Add(Prof.Save, ref pt);
                UpdateMusic(false);
                Prof.Add(Prof.Music, ref pt);
            }
            else if (State == GameState.Title && Sim != null)
            {
                StepSim(dt, true);
                Cam.Follow = true;
                Cam.FollowTarget = new Vector2(World.Cx, World.Cy) + new Vector2(Mathf.Sin(time * 0.05f), Mathf.Cos(time * 0.04f)) * 30f;
            }
            if (State != GameState.Title) Cam.Follow = false;

            Prof.Add(Prof.Camera, ref pt);
            Render(dt);
            pt = Prof.Now();
            UI.Tick(dt, it);
            Prof.Add(Prof.Ui, ref pt);
            Prof.Frames++;

            if (screenshotFrames > 0 && --screenshotFrames == 0 && screenshotPath != null)
            {
                ScreenCapture.CaptureScreenshot(screenshotPath);
                screenshotPath = null;
            }
        }

        void StepSim(float dt, bool running)
        {
            if (Sim == null) return;
            long pt = Prof.Now();
            if (running)
            {
                acc += dt * SpeedMult;
                int maxSteps = Mathf.Max(4, (int)(6 * SpeedMult));
                int steps = 0;
                while (acc >= GameConfig.Dt && steps < maxSteps)
                {
                    Sim.Step(GameConfig.Dt);
                    Prof.Add(Prof.Sim, ref pt);
                    attractBot?.AfterStep(GameConfig.Dt);
                    playBot?.AfterStep(GameConfig.Dt);
                    Prof.Add(Prof.Bot, ref pt);
                    acc -= GameConfig.Dt;
                    steps++;
                }
                if (steps >= maxSteps) acc = Mathf.Min(acc, GameConfig.Dt);
            }
            var view = Cam.ViewRect;
            Fx.Consume(Sim.Events, view, Cam.CellsPerPixel);
            if (State == GameState.Playing) Audio.Consume(Sim.Events, view, time);
            UI.Consume(Sim.Events);
            Sim.Events.Clear();
            Prof.Add(Prof.Events, ref pt);
            attractBot?.EventsCleared();
            playBot?.EventsCleared();
            Prof.Add(Prof.Bot, ref pt);
        }

        void Render(float dt)
        {
            if (Sim == null || State == GameState.Loading) return;
            int budget = LowEnd ? 96 : 256;
            long pt = Prof.Now();
            WorldR.UploadDirty(budget);
            Prof.Add(Prof.Upload, ref pt);
            float dawn = P.DawnFound ? Mathf.Clamp01((float)(P.PlayTime - P.DawnFoundAt) / 6f) : 0f;
            WorldR.SetParams(time, dawn * 0.85f, 0f, 1f);
            float alpha = Mathf.Clamp01(acc / GameConfig.Dt);
            var view = Cam.ViewRect;
            EmberR.Draw(Sim, alpha, Cam.CellsPerPixel, view, time);
            Prof.Add(Prof.Embers, ref pt);
            Fx.Tick(dt);
            DrawAim();
            Fx.Draw(view);
            Prof.Particles(Fx.Count, Fx.Drawn);
            Post.SetHeatwave(Sim.HeatwaveLeft > 0 ? Mathf.Clamp01(Sim.HeatwaveLeft / 2f) : 0f);
            Post.SetDawn(dawn);
            Prof.Add(Prof.Fx, ref pt);
        }

        // ------------------------------------------------------------------
        void HandleWorldInput(Intent it, float dt)
        {
            if (it.select >= 0) Select(it.select);
            if (it.cycle != 0) Cycle(it.cycle);
            if (it.heatwave)
            {
                if (Sim.TriggerHeatwave()) { Post.Flash(0.5f); Cam.Shake(0.4f); }
                else if (P.Has("heatwave")) UI.Toast($"Heatwave recharging ({Mathf.CeilToInt(Sim.HeatwaveCd)}s)", UIRoot.Muted);
            }
            if (it.recall) DoRecall(Cam.ScreenToWorld(it.recallAt));

            if (it.aimStart)
            {
                aiming = true;
                streamed = false;
                streamT = 0;
                streamAcc = 0;
                aimAnchorWorld = Cam.ScreenToWorld(it.aimAnchor);
            }
            if (it.aimCancel) aiming = false;
            if (aiming)
            {
                Vector2 cur = Cam.ScreenToWorld(it.pointer);
                Vector2 dir = cur - aimAnchorWorld;
                float dragPx = (it.pointer - it.aimAnchor).magnitude;
                if (it.aimHeld && !RecallMode && P.Has("autothrow") && Selected < GameConfig.EmberTypes)
                {
                    streamT += dt;
                    if (streamT > 0.22f)
                    {
                        streamAcc += dt * P.AutoThrowRate;
                        while (streamAcc >= 1f)
                        {
                            streamAcc -= 1f;
                            Vector2 d = dragPx > 14f ? dir : UnityEngine.Random.insideUnitCircle;
                            float spread = 0.08f;
                            d = Rotate(d, UnityEngine.Random.Range(-spread, spread));
                            if (TryThrow(aimAnchorWorld, d, !Settings.streamBuy)) streamed = true;
                            else { streamAcc = 0; break; }
                        }
                    }
                }
                if (it.aimRelease)
                {
                    aiming = false;
                    if (RecallMode)
                    {
                        RecallMode = false;
                        DoRecall(aimAnchorWorld);
                    }
                    else if (!streamed)
                    {
                        Vector2 d = dragPx > 14f ? dir : Vector2.zero;
                        TryThrow(aimAnchorWorld, d, false);
                    }
                }
            }

            if (it.quickThrow && !it.pointerOverUI)
            {
                streamAcc = 0;
                TryThrow(Cam.ScreenToWorld(it.pointer), Vector2.zero, false);
            }
            else if (it.quickHeld && P.Has("autothrow") && !it.pointerOverUI && Selected < GameConfig.EmberTypes)
            {
                streamAcc += dt * P.AutoThrowRate;
                while (streamAcc >= 1f)
                {
                    streamAcc -= 1f;
                    if (!TryThrow(Cam.ScreenToWorld(it.pointer), Vector2.zero, !Settings.streamBuy)) { streamAcc = 0; break; }
                }
            }

            Sim.HasAim = true;
            var aw = Cam.ScreenToWorld(it.pointer);
            Sim.AimX = aw.x; Sim.AimY = aw.y;
        }

        static Vector2 Rotate(Vector2 v, float a)
        {
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        public bool TryThrow(Vector2 at, Vector2 dir, bool handOnly)
        {
            int kind = Selected < GameConfig.EmberTypes ? Selected : (Selected == 7 ? (int)EK.Dowser : (int)EK.Seeker);
            if (kind < GameConfig.EmberTypes && handOnly && P.InHand[kind] <= 0 && P.Drops < P.Price(kind)) return false;
            string fail = Sim.Throw(kind, at.x, at.y, dir.x, dir.y, true);
            if (fail != null)
            {
                if (Time.unscaledTime - lastFailToast > 1.2f)
                {
                    lastFailToast = Time.unscaledTime;
                    if (kind < GameConfig.EmberTypes && fail == "Not enough drops")
                        fail = $"{GameConfig.Embers[kind].name} costs {Fmt.N(P.Price(kind))} drops. You have {Fmt.N(P.Drops)}.";
                    UI.Toast(fail, UIRoot.Warn);
                    Audio.UI("error");
                }
                return false;
            }
            if (Selected == 7 && P.Dowsers <= 0) Selected = lastSelectedEmber;
            if (Selected == 8 && P.Seekers <= 0) Selected = lastSelectedEmber;
            return true;
        }

        void DoRecall(Vector2 at)
        {
            if (!P.Has("recall")) { UI.Toast("Unlock Recall in the Constellation first", UIRoot.Muted); return; }
            if (Sim.RecallCd > 0) { UI.Toast($"Recall recharging ({Mathf.CeilToInt(Sim.RecallCd)}s)", UIRoot.Muted); Audio.UI("error"); return; }
            int n = Sim.Recall(at.x, at.y);
            Fx.RingAt(at.x, at.y, new Color(0.7f, 0.9f, 1f), P.RecallRadius * 0.2f, P.RecallRadius, 0.4f, 1.6f);
            if (n > 0) UI.Toast($"Recalled {n} ember{(n == 1 ? "" : "s")}", UIRoot.Info);
        }

        public void Select(int slot)
        {
            if (slot < GameConfig.EmberTypes)
            {
                if (!P.IsUnlocked(slot)) return;
                Selected = lastSelectedEmber = slot;
            }
            else if (slot == 7)
            {
                if (P.Dowsers > 0) Selected = 7;
                else if (P.Seekers > 0) Selected = 8;
            }
            else if (slot == 8 && P.Seekers > 0) Selected = 8;
            Audio.UI("click");
        }

        void Cycle(int dir)
        {
            var slots = new List<int>();
            for (int t = 0; t < GameConfig.EmberTypes; t++) if (P.IsUnlocked(t)) slots.Add(t);
            if (P.Dowsers > 0) slots.Add(7);
            if (P.Seekers > 0) slots.Add(8);
            int i = slots.IndexOf(Selected);
            if (i < 0) i = 0;
            i = (i + dir + slots.Count) % slots.Count;
            Select(slots[i]);
        }

        void DrawAim()
        {
            if (State != GameState.Playing || !aiming || Sim == null) return;
            var it = Input;
            Vector2 cur = Cam.ScreenToWorld(Input.LastDevice == Device.Gamepad ? Input.GamepadCursor : (Vector2)UnityEngine.InputSystem.Pointer.current?.position.ReadValue());
            Vector2 d = cur - aimAnchorWorld;
            int kind = Selected < GameConfig.EmberTypes ? Selected : (Selected == 7 ? (int)EK.Dowser : (int)EK.Seeker);
            Color c = ((Color)Palette.Ember[kind]).linear;
            Fx.Flash(aimAnchorWorld.x, aimAnchorWorld.y, c, Mathf.Max(1.3f, Cam.CellsPerPixel * 6f), 0.0001f, 0, 1.4f);
            if (RecallMode)
            {
                Fx.RingAt(aimAnchorWorld.x, aimAnchorWorld.y, new Color(0.7f, 0.9f, 1f), P.RecallRadius, P.RecallRadius, 0.0001f, 1f);
                return;
            }
            if (d.magnitude * (1f / Cam.CellsPerPixel) < 14f) return;
            Vector2 n = d.normalized;
            if (kind == (int)EK.Lance) n = Mathf.Abs(n.x) >= Mathf.Abs(n.y) ? new Vector2(Mathf.Sign(n.x), 0) : new Vector2(0, Mathf.Sign(n.y));
            float len = Mathf.Clamp(d.magnitude, 6f, 40f);
            float step = Mathf.Max(1.2f, Cam.CellsPerPixel * 10f);
            for (float s = step; s < len; s += step)
            {
                var p = aimAnchorWorld + n * s;
                Fx.Flash(p.x, p.y, c, Mathf.Max(0.35f, Cam.CellsPerPixel * 2.5f), 0.0001f, 0, 0.9f * (1f - s / len));
            }
            _ = it;
        }

        // ------------------------------------------------------------------
        void UpdateMusic(bool force)
        {
            if (P == null) return;
            string want;
            if (P.DawnFound) want = "dawn";
            else
            {
                double pr = World.Progress;
                want = pr < 0.12 ? "frost" : pr < 0.45 ? "glacier" : "aurora";
            }
            if (force || Audio.CurrentMusic != want) Audio.PlayMusic(want, force ? 2f : 6f);
        }

        void ToggleFullscreen()
        {
            if (Application.isMobilePlatform) return;
            Screen.fullScreenMode = Screen.fullScreenMode == FullScreenMode.Windowed ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
        }

        void TakeScreenshot()
        {
            string dir = Path.Combine(Application.persistentDataPath, "Screenshots");
            Directory.CreateDirectory(dir);
            string p = Path.Combine(dir, $"thawline_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            ScreenCapture.CaptureScreenshot(p);
            UI?.Toast("Screenshot saved", UIRoot.Info);
        }

        /// <summary>Wipe the save and start fresh (from Settings).</summary>
        public void ResetProgress()
        {
            try { if (File.Exists(SavePath)) File.Delete(SavePath); ThawlineSyncFs(); } catch { }
            UI.HideAll();
            StartAttract();
        }
    }
}
