using System;
using System.Collections;
using System.IO;
using System.Text;
using Thawline.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace Thawline.View
{
    /// <summary>
    /// -thawUiAudit &lt;dir&gt;: opens every menu at several screen sizes (desktop to phone), screenshots each one, runs the
    /// layout checks in UIRoot.Audit, then drives the menus with virtual keyboard, gamepad, mouse and touch devices
    /// through the real input pipeline. Writes ui_audit.txt and quits. Muted like every automated run.
    /// </summary>
    public sealed partial class GameRoot
    {
        string auditDir;
        readonly StringBuilder auditLog = new StringBuilder();
        int auditIssues, auditPass, auditFail;
        string auditSize = "";

        struct AuditSize { public string name; public int w, h; public float scale; }

        static readonly AuditSize[] AuditSizes =
        {
            new AuditSize { name = "desktop", w = 1920, h = 1080, scale = 1f },
            new AuditSize { name = "laptop", w = 1440, h = 900, scale = 1f },
            new AuditSize { name = "tablet43", w = 1200, h = 900, scale = 1f },
            new AuditSize { name = "phone", w = 1560, h = 720, scale = 1.5f },
            new AuditSize { name = "phone169", w = 1280, h = 720, scale = 1.5f },
            new AuditSize { name = "ultrawide", w = 1920, h = 800, scale = 1f },
        };

        void AuditNote(string s)
        {
            auditLog.AppendLine(s);
            Debug.Log("[Audit] " + s);
        }

        IEnumerator SetAuditSize(AuditSize s)
        {
            auditSize = s.name;
            Screen.SetResolution(s.w, s.h, FullScreenMode.Windowed);
            UI.ScaleOverride = s.scale;
            UI.ApplyUiScale();
            yield return null;
            yield return null;
            yield return WaitReal(0.7f);
            AuditNote($"== size {s.name}: screen {Screen.width}x{Screen.height}, ui scale {s.scale}, panel {UI.Root.layout.width:0}x{UI.Root.layout.height:0}, compact={UI.Compact}");
        }

        IEnumerator AuditCheck(string menu)
        {
            yield return WaitReal(0.55f);
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(auditDir, $"{auditSize}_{menu}.png"), tex.EncodeToPNG());
            Destroy(tex);
            var issues = UI.Audit(out string summary);
            AuditNote($"[{auditSize}] {menu}: {summary}; {issues.Count} issue(s)");
            foreach (var i in issues)
            {
                auditLog.AppendLine($"    ISSUE [{auditSize}] {menu}: {i}");
                auditIssues++;
            }
        }

        void AuditTest(string name, bool ok, string detail = "")
        {
            if (ok) auditPass++; else auditFail++;
            AuditNote($"  {(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 ? "  (" + detail + ")" : "")}");
        }

        IEnumerator UiAuditRun()
        {
            Directory.CreateDirectory(auditDir);
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            while (State != GameState.Title) yield return null;
            yield return WaitReal(2f);

            // ---------------- title screen and its menus
            foreach (var s in AuditSizes)
            {
                yield return SetAuditSize(s);
                yield return AuditCheck("01_title");
                UI.OpenSettings(true);
                yield return AuditCheck("02_settings");
                UI.OpenControls();
                yield return AuditCheck("03_controls");
                UI.CloseAll();
                UI.ShowCredits();
                yield return AuditCheck("04_credits");
                UI.CloseModal();
                UI.Confirm("Start over?", "Your current thaw will be replaced. This cannot be undone.", "Start over", () => { });
                yield return AuditCheck("05_confirm");
                UI.CloseModal();
            }
            yield return SetAuditSize(AuditSizes[0]);
            yield return AuditInputTitle();

            // ---------------- loading and the intro story
            NewGame();
            bool loadShot = false;
            while (State != GameState.Playing)
            {
                if (!loadShot && State == GameState.Loading && LoadProgress > 0.3f) { loadShot = true; yield return AuditCheck("06_loading"); }
                yield return null;
            }
            yield return WaitReal(6.5f);
            foreach (var s in AuditSizes) { yield return SetAuditSize(s); yield return AuditCheck("07_intro"); }
            UI.CloseModal();

            // ---------------- early game (the bot plays two minutes)
            yield return SetAuditSize(AuditSizes[0]);
            playBot = new Bot(Sim, 7) { ClearEvents = false };
            SpeedMult = 8f;
            while (P.PlayTime < 150) { Cam.Jump(new Vector2(World.Cx, World.Cy), 26f); yield return null; }
            SpeedMult = 1f;
            playBot = null;
            Paused = true;   // nothing pops up mid-check (relic cards, achievements)
            foreach (var s in AuditSizes)
            {
                yield return SetAuditSize(s);
                yield return AuditMenusInGame("early");
            }

            // ---------------- late game: everything unlocked and visible
            AuditLateState();
            foreach (var s in AuditSizes)
            {
                yield return SetAuditSize(s);
                yield return AuditMenusInGame("late");
                UI.OpenRelics();
                yield return WaitReal(0.3f);
                var tb = UI.CurrentPanel?.Q<Button>(className: "type-btn");
                (tb?.userData as Action)?.Invoke();
                yield return AuditCheck("late_15_relics_fusing");
                UI.CloseAll();
                UI.OpenDawn();
                yield return AuditCheck("late_16_dawn");
                UI.CloseAll();
                UI.OnRelicFound(7);
                yield return AuditCheck("late_17_relic_modal");
                UI.CloseModal();
                UI.OnDawn();
                yield return AuditCheck("late_18_dawn_modal");
                UI.CloseModal();
                UI.OnComplete();
                yield return AuditCheck("late_19_complete_modal");
                UI.CloseModal();
                UI.Toast("Lance unlocked! Press 2 to throw one.", UIRoot.Info);
                UI.Toast("+1 Aurora Shard", UIRoot.ShardPink);
                UI.OnAchievement(GameConfig.Achievements[3]);
                UI.OnAchievement(GameConfig.Achievements[9]);
                yield return AuditCheck("late_20_hud_toasts");
                yield return WaitReal(4.5f);
            }

            yield return SetAuditSize(AuditSizes[0]);
            yield return AuditInputGame();

            AuditNote($"== SUMMARY: {auditIssues} layout issue(s); input tests {auditPass} passed, {auditFail} failed");
            File.WriteAllText(Path.Combine(auditDir, "ui_audit.txt"), auditLog.ToString());
            playBot = null;
            Application.Quit();
        }

        IEnumerator AuditMenusInGame(string stage)
        {
            yield return AuditCheck($"{stage}_08_hud");
            UI.OpenPause();
            yield return AuditCheck($"{stage}_09_pause");
            UI.HandleBack(false);
            UI.OpenConstellation();
            yield return AuditCheck($"{stage}_10_constellation");
            UI.CloseAll();
            if (P.RelicsFound > 0)
            {
                UI.OpenRelics();
                yield return AuditCheck($"{stage}_11_relics");
                UI.CloseAll();
            }
            UI.OpenStats();
            yield return AuditCheck($"{stage}_12_stats");
            UI.CloseAll();
            UI.OpenAchievements();
            yield return AuditCheck($"{stage}_13_achievements");
            UI.CloseAll();
            if (stage == "early")
            {
                UI.OpenSettings(false);
                yield return AuditCheck($"{stage}_14_settings");
                UI.CloseAll();
            }
        }

        /// <summary>A believable late-game state so every menu is as full as it gets.</summary>
        void AuditLateState()
        {
            var p = P;
            foreach (var n in GameConfig.Nodes)
            {
                int L;
                if (n.tree == TreeKind.Constellation) L = n.parent == null ? Mathf.Max(1, n.max / 2) : (n.index % 4 == 0 ? 0 : Mathf.Min(n.max, 1 + n.index % 3));
                else if (n.tree == TreeKind.Relic) L = n.id == "fusion1" || n.id == "fusion2" || n.id == "autothrow" || n.id == "heatwave" || n.id == "autorecall" ? 1 : 0;
                else L = n.id == "sunrise" || n.id == "flare" ? 1 : 0;
                p.Levels[n.index] = L;
            }
            p.Points = 12;
            p.PointsEarned = 140;
            p.RelicPoints = 2;
            p.RelicsFound = 7;
            for (int r = 0; r < 7; r++) p.RelicTaken[r] = true;
            p.DawnFound = true;
            p.DawnFoundAt = p.PlayTime;
            p.Drops = 4.2e7;
            p.DropsEarned = 9.8e8;
            p.Dowsers = 2;
            p.Seekers = 3;
            p.CrystalsCollected = 3;
            p.Fusion[0] = 1;
            p.Fusion[1] = 3;
            for (int a = 0; a < p.Achieved.Length; a += 2) { p.Achieved[a] = true; p.AchievedAt[a] = 600 + a * 97; }
            for (int t = 0; t < GameConfig.EmberTypes; t++)
            {
                p.Owned[t] = 12 + t * 37;
                p.Stats[t].thrown = 40 + t * 900;
                p.Stats[t].cells = 120000 + t * 380000;
                p.Stats[t].damage = 300000 + t * 990000;
                p.Stats[t].drops = 1.5e6 + t * 4.1e7;
            }
            p.Recompute();
            p.Version++;
            UI.RebuildSlots();
        }

        // ------------------------------------------------------------------ virtual devices
        Keyboard vKb;
        Gamepad vPad;
        Mouse vMouse;
        Touchscreen vTouch;

        static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        IEnumerator PressKey(Key k)
        {
            InputSystem.QueueStateEvent(vKb, new KeyboardState(k));
            yield return Frames(3);
            InputSystem.QueueStateEvent(vKb, new KeyboardState());
            yield return Frames(4);
            yield return WaitReal(0.1f);
        }

        IEnumerator PressPad(GamepadButton b)
        {
            InputSystem.QueueStateEvent(vPad, new GamepadState().WithButton(b));
            yield return Frames(3);
            InputSystem.QueueStateEvent(vPad, new GamepadState());
            yield return Frames(4);
            yield return WaitReal(0.1f);
        }

        Vector2 ScreenOf(VisualElement e)
        {
            var wb = e.worldBound;
            float k = Screen.width / UI.Root.layout.width;
            return new Vector2(wb.center.x * k, Screen.height - wb.center.y * k);
        }

        IEnumerator ClickAt(VisualElement e)
        {
            if (e == null) yield break;
            var pos = ScreenOf(e);
            InputSystem.QueueStateEvent(vMouse, new MouseState { position = pos });
            yield return Frames(3);
            InputSystem.QueueStateEvent(vMouse, new MouseState { position = pos }.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
            yield return Frames(3);
            InputSystem.QueueStateEvent(vMouse, new MouseState { position = pos });
            yield return Frames(4);
            yield return WaitReal(0.1f);
        }

        IEnumerator MoveMouseTo(VisualElement e)
        {
            if (e == null) yield break;
            var pos = ScreenOf(e);
            InputSystem.QueueStateEvent(vMouse, new MouseState { position = pos - new Vector2(4, 0), delta = new Vector2(-4, 0) });
            yield return Frames(2);
            InputSystem.QueueStateEvent(vMouse, new MouseState { position = pos, delta = new Vector2(4, 0) });
            yield return Frames(3);
            InputSystem.QueueStateEvent(vMouse, new MouseState { position = pos });
            yield return Frames(2);
        }

        int touchId = 1;

        IEnumerator TapAt(VisualElement e)
        {
            if (e == null) yield break;
            var pos = ScreenOf(e);
            int id = touchId++;
            InputSystem.QueueStateEvent(vTouch, new TouchState { touchId = id, phase = UnityEngine.InputSystem.TouchPhase.Began, position = pos, startPosition = pos, pressure = 1f });
            yield return Frames(3);
            InputSystem.QueueStateEvent(vTouch, new TouchState { touchId = id, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = pos, startPosition = pos });
            yield return Frames(4);
            yield return WaitReal(0.1f);
        }

        string FocusName()
        {
            var f = UI.FocusedElement();
            if (f == null) return "none";
            return string.IsNullOrEmpty(f.name) ? f.GetType().Name : f.name;
        }

        VisualElement Find(string name) => UI.Root.Q<VisualElement>(name);

        void AddVirtualDevices()
        {
            vKb = InputSystem.AddDevice<Keyboard>("AuditKeyboard");
            vPad = InputSystem.AddDevice<Gamepad>("AuditGamepad");
            vMouse = InputSystem.AddDevice<Mouse>("AuditMouse");
            vTouch = InputSystem.AddDevice<Touchscreen>("AuditTouch");
        }

        IEnumerator AuditInputTitle()
        {
            AddVirtualDevices();
            AuditNote("== input tests: title");
            yield return WaitReal(0.5f);
            string first = FocusName();
            AuditTest("title opens with a button focused", first == "Begin the Thaw" || first == "Continue", first);

            // keyboard
            yield return PressKey(Key.DownArrow);
            AuditTest("keyboard: Down moves focus", FocusName() == "Settings", FocusName());
            yield return PressKey(Key.Enter);
            yield return WaitReal(0.2f);
            AuditTest("keyboard: Enter opens Settings", UI.PanelId == "settings", UI.PanelId ?? "none");
            yield return WaitReal(0.2f);
            string sf = FocusName();
            AuditTest("keyboard: Settings focuses its first control", sf == "Master volume", sf);
            float before = Settings.master;
            yield return PressKey(Key.LeftArrow);
            AuditTest("keyboard: Left lowers the focused slider", Settings.master < before - 0.05f, $"{before:0.00} -> {Settings.master:0.00}");
            yield return PressKey(Key.RightArrow);
            AuditTest("keyboard: Right raises it again", Mathf.Abs(Settings.master - before) < 0.01f, $"{Settings.master:0.00}");
            yield return PressKey(Key.DownArrow);
            AuditTest("keyboard: Down from Master volume reaches Music", FocusName() == "Music", FocusName());
            yield return PressKey(Key.Escape);
            yield return WaitReal(0.2f);
            AuditTest("keyboard: Esc closes Settings", UI.PanelId == null, UI.PanelId ?? "none");
            AuditTest("keyboard: focus returns to the Settings button", FocusName() == "Settings", FocusName());

            // gamepad
            yield return PressPad(GamepadButton.DpadDown);
            AuditTest("gamepad: D-pad down moves focus", FocusName() == "Credits", FocusName());
            yield return PressPad(GamepadButton.South);
            yield return WaitReal(0.2f);
            AuditTest("gamepad: (A) opens Credits", UI.CurrentModal != null);
            yield return PressPad(GamepadButton.East);
            yield return WaitReal(0.2f);
            AuditTest("gamepad: (B) closes Credits", UI.CurrentModal == null);
            AuditTest("gamepad: focus returns to Credits", FocusName() == "Credits", FocusName());
            yield return PressPad(GamepadButton.DpadUp);
            yield return PressPad(GamepadButton.DpadUp);
            AuditTest("gamepad: D-pad up twice reaches the first button", FocusName() == first, FocusName());

            // mouse
            yield return ClickAt(Find("Settings"));
            yield return WaitReal(0.2f);
            AuditTest("mouse: click opens Settings", UI.PanelId == "settings", UI.PanelId ?? "none");
            var sw = UI.CurrentPanel?.Q<Button>("Tutorial hints");
            bool hintsBefore = Settings.hints;
            yield return ClickAt(sw);
            AuditTest("mouse: click flips a switch", Settings.hints != hintsBefore);
            yield return ClickAt(sw);
            yield return ClickAt(UI.CurrentPanel?.Q<Button>(className: "close-btn"));
            yield return WaitReal(0.2f);
            AuditTest("mouse: the X closes Settings", UI.PanelId == null, UI.PanelId ?? "none");
            yield return MoveMouseTo(Find("Credits"));
            yield return PressKey(Key.Space);
            yield return WaitReal(0.2f);
            AuditTest("keyboard: Space presses the button under the mouse", UI.CurrentModal != null);
            yield return ClickAt(UI.CurrentModal?.Q<Button>("Close"));
            yield return WaitReal(0.2f);

            // touch
            yield return TapAt(Find("Credits"));
            yield return WaitReal(0.2f);
            AuditTest("touch: tap opens Credits", UI.CurrentModal != null);
            var closeBtn = UI.CurrentModal?.Q<Button>("Close");
            string at = closeBtn != null ? UI.PickName(ScreenOf(closeBtn)) : "no button";
            yield return TapAt(closeBtn);
            yield return WaitReal(0.2f);
            AuditTest("touch: tap Close closes it", UI.CurrentModal == null, "picked " + at);
            yield return TapAt(Find("Settings"));
            yield return WaitReal(0.3f);
            var ms = UI.CurrentPanel?.Q<ThawSlider>("Music");
            float music = Settings.music;
            if (ms != null)
            {
                // tap near the left end of the Music slider
                var wb = ms.worldBound;
                float k = Screen.width / UI.Root.layout.width;
                var pos = new Vector2((wb.xMin + 20f) * k, Screen.height - wb.center.y * k);
                InputSystem.QueueStateEvent(vTouch, new TouchState { touchId = 90, phase = UnityEngine.InputSystem.TouchPhase.Began, position = pos, startPosition = pos, pressure = 1f });
                yield return Frames(3);
                InputSystem.QueueStateEvent(vTouch, new TouchState { touchId = 90, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = pos, startPosition = pos });
                yield return Frames(4);
            }
            AuditTest("touch: tapping a slider sets it", ms != null && Settings.music < music - 0.2f, $"{music:0.00} -> {Settings.music:0.00}");
            Settings.music = music;
            ApplySettings();
            UI.CloseAll();
            yield return WaitReal(0.3f);
        }

        IEnumerator AuditInputGame()
        {
            AuditNote("== input tests: in game");
            UI.CloseAll();
            UI.CloseModal();
            yield return WaitReal(0.4f);

            // gamepad: pause menu round trip
            yield return PressPad(GamepadButton.Start);
            yield return WaitReal(0.2f);
            AuditTest("gamepad: Start opens the pause menu", UI.CurrentModal != null && UI.SimPaused);
            AuditTest("gamepad: pause focuses Resume", FocusName() == "Resume", FocusName());
            yield return PressPad(GamepadButton.DpadDown);
            AuditTest("gamepad: D-pad down reaches Settings", FocusName() == "Settings", FocusName());
            yield return PressPad(GamepadButton.South);
            yield return WaitReal(0.2f);
            AuditTest("gamepad: (A) opens Settings from pause", UI.PanelId == "settings");
            AuditTest("game stays paused under Settings", UI.SimPaused);
            yield return PressPad(GamepadButton.East);
            yield return WaitReal(0.2f);
            AuditTest("gamepad: (B) returns to the pause menu", UI.CurrentModal != null && UI.PanelId == null);
            AuditTest("gamepad: focus back on Settings", FocusName() == "Settings", FocusName());
            yield return PressPad(GamepadButton.East);
            yield return WaitReal(0.2f);
            AuditTest("gamepad: (B) resumes", UI.CurrentModal == null && !UI.SimPaused);

            // gamepad: constellation grid navigation
            yield return PressPad(GamepadButton.North);
            yield return WaitReal(0.3f);
            AuditTest("gamepad: (Y) opens the Constellation", UI.PanelId == "constellation");
            string n0 = FocusName();
            AuditTest("gamepad: a star is focused", n0 != "none" && n0 != "close", n0);
            yield return PressPad(GamepadButton.DpadRight);
            string n1 = FocusName();
            AuditTest("gamepad: D-pad right moves to another star", n1 != n0 && n1 != "none", $"{n0} -> {n1}");
            yield return PressPad(GamepadButton.DpadDown);
            string n2 = FocusName();
            AuditTest("gamepad: D-pad down moves down the column", n2 != n1, $"{n1} -> {n2}");
            yield return PressPad(GamepadButton.North);
            yield return WaitReal(0.2f);
            AuditTest("gamepad: (Y) again closes it", UI.PanelId == null);

            // gamepad cursor presses HUD buttons
            yield return PressPad(GamepadButton.LeftShoulder);
            var stats = UI.Root.Q<Button>("stats");
            Input.GamepadCursor = ScreenOf(stats);
            yield return Frames(3);
            yield return PressPad(GamepadButton.South);
            yield return WaitReal(0.2f);
            AuditTest("gamepad: cursor + (A) presses a HUD button", UI.PanelId == "stats", UI.PanelId ?? "none");
            yield return PressPad(GamepadButton.East);
            yield return WaitReal(0.2f);
            AuditTest("gamepad: (B) closes Statistics", UI.PanelId == null);

            // keyboard
            yield return PressKey(Key.Tab);
            yield return WaitReal(0.2f);
            AuditTest("keyboard: Tab opens the Constellation", UI.PanelId == "constellation");
            yield return PressKey(Key.Tab);
            yield return WaitReal(0.2f);
            AuditTest("keyboard: Tab closes it", UI.PanelId == null);
            yield return PressKey(Key.T);
            yield return WaitReal(0.2f);
            AuditTest("keyboard: T opens Relics", UI.PanelId == "relics");
            yield return PressKey(Key.Escape);
            yield return WaitReal(0.2f);
            AuditTest("keyboard: Esc closes Relics", UI.PanelId == null);
            yield return PressKey(Key.Escape);
            yield return WaitReal(0.2f);
            AuditTest("keyboard: Esc opens pause", UI.CurrentModal != null);
            yield return PressKey(Key.Escape);
            yield return WaitReal(0.2f);
            AuditTest("keyboard: Esc resumes", UI.CurrentModal == null && !UI.SimPaused);

            // mouse
            yield return ClickAt(UI.Root.Q<Button>("pause"));
            yield return WaitReal(0.2f);
            AuditTest("mouse: the pause button opens the menu", UI.CurrentModal != null);
            yield return ClickAt(UI.CurrentModal?.Q<Button>("Resume"));
            yield return WaitReal(0.2f);
            AuditTest("mouse: Resume closes it", UI.CurrentModal == null && !UI.SimPaused);
            yield return ClickAt(UI.Root.Q<Button>("trophy"));
            yield return WaitReal(0.3f);
            AuditTest("mouse: the trophy button opens Achievements", UI.PanelId == "achievements");
            var sv = UI.CurrentPanel?.Q<ScrollView>();
            AuditTest("achievements scroll when they do not fit", sv != null);
            UI.CloseAll();
            yield return WaitReal(0.2f);

            // Space presses whatever the mouse points at
            yield return MoveMouseTo(UI.Root.Q<Button>("stats"));
            yield return PressKey(Key.Space);
            yield return WaitReal(0.3f);
            AuditTest("keyboard: Space on a HUD button presses it", UI.PanelId == "stats", UI.PanelId ?? "none");
            UI.CloseAll();
            yield return WaitReal(0.2f);
            yield return PressKey(Key.Tab);
            yield return WaitReal(0.3f);
            var ready = UI.CurrentPanel?.Q<Button>(className: "node-ready");
            var rdef = ready != null ? GameConfig.NodeById[ready.name] : null;
            int rl = rdef != null ? P.Level(rdef) : -1;
            yield return MoveMouseTo(ready);
            yield return PressKey(Key.Space);
            AuditTest("keyboard: Space buys the star under the mouse", rdef != null && P.Level(rdef) == rl + 1, rdef != null ? $"{rdef.id} level {rl} -> {P.Level(rdef)}" : "no star");

            // a star you can't afford shakes in place and says what it needs
            int pts = P.Points;
            P.Points = 0;
            P.Version++;
            yield return WaitReal(0.3f);
            Button poor = null;
            UI.CurrentPanel?.Query<Button>(className: "node").ForEach(b =>
            {
                if (poor == null && !b.ClassListContains("node-unknown") && b.enabledInHierarchy && P.NodeAvailable(GameConfig.NodeById[b.name])) poor = b;
            });
            var pdef = poor != null ? GameConfig.NodeById[poor.name] : null;
            int pl = pdef != null ? P.Level(pdef) : -1;
            yield return MoveMouseTo(poor);
            yield return WaitReal(0.25f);
            Vector2 c0 = poor != null ? poor.worldBound.center : Vector2.zero;
            float maxDx = 0f, maxDy = 0f;
            InputSystem.QueueStateEvent(vKb, new KeyboardState(Key.Space));
            float until = Time.unscaledTime + 0.5f;
            for (int f = 0; Time.unscaledTime < until; f++)
            {
                yield return null;
                if (f == 2) InputSystem.QueueStateEvent(vKb, new KeyboardState());
                if (poor == null) continue;
                var d = poor.worldBound.center - c0;
                maxDx = Mathf.Max(maxDx, Mathf.Abs(d.x));
                maxDy = Mathf.Max(maxDy, Mathf.Abs(d.y));
            }
            var flash = UI.CurrentPanel?.Q<Label>(className: "detail-flash");
            AuditTest("a star you can't afford stays unbought", pdef != null && P.Level(pdef) == pl, pdef?.id ?? "no star");
            AuditTest("it shakes in place instead of jumping away", poor != null && maxDx >= 2f && maxDx <= 9f && maxDy <= 1f, $"moved up to {maxDx:0.0} x {maxDy:0.0}");
            AuditTest("and says what it needs", flash != null && flash.text.StartsWith("You need"), flash?.text ?? "no message");
            P.Points = pts;
            P.Version++;
            yield return PressKey(Key.Tab);
            yield return WaitReal(0.2f);
            AuditTest("keyboard: Tab closes the Constellation", UI.PanelId == null);

            // touch
            yield return TapAt(UI.Root.Q<Button>("constellation"));
            yield return WaitReal(0.3f);
            AuditTest("touch: tap opens the Constellation", UI.PanelId == "constellation");
            var star = UI.CurrentPanel?.Q<Button>(className: "node-ready");
            var def = star != null ? GameConfig.NodeById[star.name] : null;
            int lvl = def != null ? P.Level(def) : -1;
            yield return TapAt(star);
            AuditTest("touch: first tap on a star only reads it", def != null && P.Level(def) == lvl, def?.id ?? "no star");
            yield return TapAt(star);
            AuditTest("touch: second tap buys it", def != null && P.Level(def) == lvl + 1, def != null ? $"level {lvl} -> {P.Level(def)}" : "");
            yield return TapAt(UI.CurrentPanel?.Q<Button>(className: "close-btn"));
            yield return WaitReal(0.2f);
            AuditTest("touch: tap the X closes it", UI.PanelId == null);
            yield return TapAt(UI.Root.Q<Button>("pause"));
            yield return WaitReal(0.2f);
            AuditTest("touch: tap pause opens the menu", UI.CurrentModal != null);
            yield return TapAt(UI.CurrentModal?.Q<Button>("Resume"));
            yield return WaitReal(0.2f);
            AuditTest("touch: tap Resume closes it", UI.CurrentModal == null);

            InputSystem.RemoveDevice(vKb);
            InputSystem.RemoveDevice(vPad);
            InputSystem.RemoveDevice(vMouse);
            InputSystem.RemoveDevice(vTouch);
        }
    }
}
