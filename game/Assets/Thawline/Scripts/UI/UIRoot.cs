using System;
using System.Collections.Generic;
using Thawline.View;
using UnityEngine;
using UnityEngine.UIElements;

namespace Thawline.UI
{
    /// <summary>All game UI, built in code with UI Toolkit: title, HUD, panels, modals, toasts and hints.</summary>
    public sealed partial class UIRoot : MonoBehaviour
    {
        public static readonly Color Info = new Color(0.75f, 0.9f, 1f);
        public static readonly Color Warn = new Color(1f, 0.62f, 0.45f);
        public static readonly Color Muted = new Color(0.62f, 0.7f, 0.82f);
        public static readonly Color Good = new Color(0.6f, 1f, 0.7f);
        public static readonly Color Gold = new Color(1f, 0.84f, 0.48f);
        public static readonly Color ShardPink = new Color(1f, 0.42f, 0.92f);

        GameRoot G;
        UIDocument doc;
        PanelSettings ps;
        VisualElement root;
        VisualElement hud, overlay, toastLayer, achLayer, panelLayer, modalLayer, titleLayer, loadingLayer;
        VisualElement currentPanel, currentModal, pauseModal;
        string currentPanelId;
        bool pauseMenuOpen;
        public bool ConstellationOpen => currentPanelId == "constellation";
        public string PanelId => currentPanelId;
        public VisualElement Root => root;
        public VisualElement CurrentModal => currentModal;
        public VisualElement CurrentPanel => currentPanel;

        public bool ModalOpen => currentPanel != null || currentModal != null || G == null || G.State != GameState.Playing;
        public bool SimPaused => (currentModal != null && modalPausesSim) || pauseMenuOpen;
        /// <summary>Short screens (phones, or a big interface size) get tighter spacing.</summary>
        public bool Compact { get; private set; }
        public float UiScale { get; private set; } = 1f;
        /// <summary>Forces the interface size (used by the UI audit to emulate phones).</summary>
        public float ScaleOverride;

        public void Init(GameRoot g)
        {
            G = g;
            GameSounds.Play = n => G.Audio.UI(n);
            K.Regular = Resources.Load<Font>("UI/Fonts/Oxanium-SemiBold");
            K.Bold = Resources.Load<Font>("UI/Fonts/Oxanium-ExtraBold");

            var go = new GameObject("UI");
            go.transform.SetParent(transform, false);
            go.SetActive(false);
            ps = ScriptableObject.CreateInstance<PanelSettings>();
            ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            ps.referenceResolution = new Vector2Int(1920, 1080);
            ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            ps.match = 0.65f;
            ps.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/ThawlineTheme");
            ps.sortingOrder = 100;
            ps.clearColor = false;
            doc = go.AddComponent<UIDocument>();
            doc.panelSettings = ps;
            go.SetActive(true);
            ApplyUiScale();

            root = doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            var uss = Resources.Load<StyleSheet>("UI/Thawline");
            if (uss != null) root.styleSheets.Add(uss);
            root.AddToClassList("root");
            if (K.Regular != null) root.style.unityFontDefinition = FontDefinition.FromFont(K.Regular);
            root.RegisterCallback<GeometryChangedEvent>(_ => OnRootGeometry());

            // bottom to top: HUD, toasts, title screen, panels, modals, loading screen
            hud = K.Div(root, "layer");
            overlay = K.Div(root, "layer");
            toastLayer = K.Div(overlay, "toasts");
            achLayer = K.Div(overlay, "ach-toasts");
            titleLayer = K.Div(root, "layer");
            panelLayer = K.Div(root, "layer");
            modalLayer = K.Div(root, "layer");
            loadingLayer = K.Div(root, "layer");
            safeEls.Add(hud);
            safeEls.Add(overlay);
            BuildHud();
            K.Show(hud, false);
            if (root.panel != null) InstallNav();
            else root.RegisterCallback<AttachToPanelEvent>(_ => InstallNav());
        }

        public bool IsOverUI(Vector2 screen)
        {
            if (root?.panel == null) return false;
            var p = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(screen.x, Screen.height - screen.y));
            var picked = root.panel.Pick(p);
            return picked != null && picked != root;
        }

        // ================================================================== interface size, compact mode, safe area
        public static readonly float[] UiScaleValues = { 0f, 0.8f, 0.9f, 1f, 1.15f, 1.3f, 1.5f };

        public void ApplyUiScale()
        {
            float s = ScaleOverride > 0 ? ScaleOverride : G.Settings.uiScale > 0 ? G.Settings.uiScale : AutoUiScale();
            UiScale = s;
            ps.referenceResolution = new Vector2Int(Mathf.RoundToInt(1920f / s), Mathf.RoundToInt(1080f / s));
        }

        /// <summary>Phones get a bigger interface so text stays readable on a small screen.</summary>
        public static float AutoUiScale()
        {
            float dpi = Screen.dpi;
            if (dpi < 1f || !Application.isMobilePlatform) return 1f;
            float shortInches = Mathf.Min(Screen.width, Screen.height) / dpi;
            return Mathf.Clamp(Mathf.Round(4.4f / shortInches * 10f) / 10f, 1f, 1.5f);
        }

        static string UiScaleLabel(int i)
        {
            float v = UiScaleValues[i];
            return v <= 0 ? $"Auto ({Mathf.RoundToInt(AutoUiScale() * 100)}%)" : $"{Mathf.RoundToInt(v * 100)}%";
        }

        readonly List<VisualElement> safeEls = new List<VisualElement>();
        Rect lastSafe;
        Vector2 lastRootSize;
        Vector4 safeInsets;  // left, top, right, bottom in panel units

        void OnRootGeometry()
        {
            var r = root.layout;
            if (float.IsNaN(r.height) || r.height < 10) return;
            bool compact = r.height < 860f;
            if (compact != Compact)
            {
                Compact = compact;
                root.EnableInClassList("compact", compact);
            }
            ApplySafeArea(true);
        }

        /// <summary>Keep menus and the HUD out of notches and rounded corners.</summary>
        void ApplySafeArea(bool force)
        {
            var sa = Screen.safeArea;
            var size = new Vector2(root.layout.width, root.layout.height);
            if (!force && sa == lastSafe && size == lastRootSize) return;
            lastSafe = sa;
            lastRootSize = size;
            float k = size.x / Mathf.Max(1, Screen.width);
            if (float.IsNaN(k) || k <= 0) return;
            safeInsets = new Vector4(sa.xMin * k, (Screen.height - sa.yMax) * k, (Screen.width - sa.xMax) * k, sa.yMin * k);
            safeEls.RemoveAll(e => e.panel == null && e != hud && e != overlay);
            foreach (var e in safeEls) SetInsets(e);
        }

        void SetInsets(VisualElement e)
        {
            e.style.left = safeInsets.x;
            e.style.top = safeInsets.y;
            e.style.right = safeInsets.z;
            e.style.bottom = safeInsets.w;
        }

        /// <summary>A full-screen layer inset by the safe area.</summary>
        VisualElement Safe(VisualElement parent, string cls = "layer")
        {
            var s = K.Div(parent, cls);
            safeEls.Add(s);
            SetInsets(s);
            return s;
        }

        // ================================================================== title
        public void ShowTitle(bool hasSave)
        {
            HideAll();
            titleLayer.Clear();
            K.Show(titleLayer, true);
            var v = K.Div(titleLayer, "vignette");
            v.style.backgroundColor = new Color(0.01f, 0.015f, 0.04f, 0.42f);
            var safe = Safe(titleLayer);
            var col = K.Div(safe, "layer title col");
            var logoTex = Resources.Load<Texture2D>("UI/logo");
            if (logoTex != null)
            {
                var logo = K.Div(col, "logo");
                logo.style.backgroundImage = logoTex;
            }
            else K.Text(col, "THAWLINE", "logo-text", true);
            K.Text(col, "Twelve million blocks of ice. One sleeping sun.", "tagline");
            Button first = null;
            if (hasSave) first = K.Btn(col, "Continue", () => { HideAll(); G.ContinueGame(); }, "btn btn-big btn-primary");
            var ng = K.Btn(col, hasSave ? "New Thaw" : "Begin the Thaw", () =>
            {
                if (hasSave) Confirm("Start over?", "Your current thaw will be replaced. This cannot be undone.", "Start over", () => { HideAll(); G.NewGame(); });
                else { HideAll(); G.NewGame(); }
            }, hasSave ? "btn btn-big" : "btn btn-big btn-primary");
            first ??= ng;
            first.AddToClassList("nav-default");
            K.Btn(col, "Settings", () => OpenSettings(true), "btn btn-big");
            K.Btn(col, "Credits", ShowCredits, "btn btn-big");
            if (!Application.isMobilePlatform && Application.platform != RuntimePlatform.WebGLPlayer)
                K.Btn(col, "Quit", Application.Quit, "btn btn-big");
            K.Text(safe, $"v{Application.version}  ·  Made with Unity, Blender and ElevenLabs  ·  Open source", "footer");
            FocusSoon(titleLayer, null);
        }

        public void ShowCredits()
        {
            OpenModal(card =>
            {
                K.Text(card, "CREDITS", "modal-kicker");
                K.Text(card, "Thawline", "modal-title", true);
                K.Text(card,
                    "An original game built with Unity 6 and the Universal Render Pipeline.\n" +
                    "Art modelled and rendered in Blender. Music and sound effects generated with ElevenLabs.\n" +
                    "Fonts: Oxanium and Silkscreen (SIL Open Font License).\n" +
                    "Inspired by the joy of watching ten thousand things bounce at once.\n\n" +
                    "Source code: github.com/nearbycoder/thawline",
                    "modal-body");
                K.Btn(card, "Close", CloseModal, "btn btn-primary nav-default");
            }, pauseSim: false);
        }

        // ================================================================== loading
        Label loadingText;
        VisualElement loadingFill;
        static readonly string[] loadingLines =
        {
            "Freezing twelve million blocks of ice...", "Hiding the Dawnstone...", "Burying twelve relics...",
            "Carving the old kingdom into the ice...", "Waking the embers...",
        };

        public void ShowLoading()
        {
            HideAll();
            loadingLayer.Clear();
            K.Show(loadingLayer, true);
            var l = K.Div(loadingLayer, "layer loading col");
            l.pickingMode = PickingMode.Position;
            var logoTex = Resources.Load<Texture2D>("UI/logo");
            if (logoTex != null) { var lg = K.Div(l, "logo logo-small"); lg.style.backgroundImage = logoTex; }
            else K.Text(l, "THAWLINE", "logo-text", true).style.fontSize = 90;
            var bar = K.Div(l, "bar loading-bar");
            loadingFill = K.Div(bar, "bar-fill");
            loadingFill.style.width = Length.Percent(0);
            loadingText = K.Text(l, loadingLines[0], "loading-text");
        }

        // ================================================================== play
        public void ShowHud(bool fresh)
        {
            HideAll();
            K.Show(hud, true);
            hintSeen.Clear();
            achQueue.Clear();
            RebuildSlots();
            if (fresh) ShowIntro();
        }

        public void HideAll()
        {
            K.Show(titleLayer, false);
            K.Show(loadingLayer, false);
            CloseAll(false, false);
            CloseModal(false);
            K.Show(hud, false);
            pauseMenuOpen = false;
            FocusedElement()?.Blur();
        }

        void ShowIntro()
        {
            OpenModal(card =>
            {
                card.RemoveFromClassList("glass");
                card.AddToClassList("story-card");
                card.style.backgroundColor = new Color(0, 0, 0, 0);
                string[] lines =
                {
                    "One winter, the sun went out.",
                    "The kingdom froze beneath twelve million blocks of ice.",
                    "Somewhere in the ice sleeps the Dawnstone.",
                    "Throw embers. Melt everything. Bring back the dawn.",
                };
                var labels = new List<Label>();
                foreach (var s in lines)
                {
                    var l = K.Text(card, s, "story");
                    l.style.opacity = 0;
                    labels.Add(l);
                }
                var b = K.Btn(card, "Begin", CloseModal, "btn btn-big btn-primary nav-default");
                b.style.opacity = 0;
                for (int i = 0; i < labels.Count; i++)
                {
                    var l = labels[i];
                    l.schedule.Execute(() => l.style.opacity = 1).StartingIn(300 + i * 1300);
                }
                b.schedule.Execute(() => { b.style.opacity = 1; b.Focus(); }).StartingIn(300 + labels.Count * 1300);
            }, pauseSim: true, backdropAlpha: 0.88f);
        }

        // ================================================================== modal plumbing
        bool modalPausesSim;
        VisualElement modalReturnFocus;

        public void OpenModal(Action<VisualElement> build, bool pauseSim, float backdropAlpha = 0.72f, string focus = null)
        {
            var prev = FocusedElement();
            bool had = currentModal != null;
            CloseModal(false);
            var layer = K.Div(modalLayer, "layer", true);
            var bd = K.Div(layer, "backdrop", true);
            bd.style.backgroundColor = new Color(0.008f, 0.015f, 0.04f, backdropAlpha);
            var safe = Safe(layer, "layer center");
            var card = K.Div(safe, "glass modal-card", true);
            build(card);
            currentModal = layer;
            modalPausesSim = pauseSim;
            CoverBelow();
            if (prev != null && !IsIn(prev, modalLayer)) modalReturnFocus = prev;
            else if (!had) modalReturnFocus = null;
            G.Audio.UI("open");
            FocusSoon(layer, focus);
        }

        public void CloseModal() => CloseModal(true);

        void CloseModal(bool restore)
        {
            if (currentModal == null) return;
            if (currentModal == pauseModal) pauseModal = null;
            currentModal.RemoveFromHierarchy();
            currentModal = null;
            G.Audio.UI("close");
            CoverBelow();
            if (!restore) return;
            var scope = NavScope();
            RestoreFocus(modalReturnFocus != null && scope != null && IsIn(modalReturnFocus, scope) ? modalReturnFocus : null, scope);
            modalReturnFocus = null;
            FlushQueued();
        }

        /// <summary>Whatever sits under an open menu is hidden, so menu text never shows through a backdrop.</summary>
        void CoverBelow()
        {
            bool menu = MenuOpen;
            if (G.State == GameState.Title) K.Show(titleLayer, !menu);
            if (G.State == GameState.Playing) K.Show(hud, !menu && !Cinematic);
            K.Show(overlay, !menu && !Cinematic);
        }

        public void Confirm(string title, string body, string yes, Action onYes)
        {
            OpenModal(card =>
            {
                K.Text(card, title, "modal-title modal-title-small", true);
                K.Text(card, body, "modal-body");
                var row = K.Div(card, "row");
                K.Btn(row, "Cancel", CloseModal, "btn nav-default");
                K.Btn(row, yes, () => { CloseModal(); onYes(); }, "btn btn-primary");
            }, pauseSim: true);
        }

        /// <summary>Esc / (B) / Start: close the top-most thing, or open the pause menu.</summary>
        public void HandleBack(bool pausePressed)
        {
            if (G.State == GameState.Title)
            {
                if (currentModal != null) CloseModal();
                else if (currentPanel != null) CloseAll();
                return;
            }
            if (G.State != GameState.Playing) return;
            if (currentModal != null)
            {
                bool wasPause = currentModal == pauseModal;
                CloseModal();
                if (wasPause) pauseMenuOpen = false;
                return;
            }
            if (currentPanel != null) { CloseAll(); return; }
            if (pausePressed) OpenPause();
        }

        public void OpenPause(string focus = null)
        {
            pauseMenuOpen = true;
            OpenModal(card =>
            {
                K.Text(card, "PAUSED", "modal-kicker");
                K.Text(card, $"{Fmt.Time(G.P.PlayTime)} into the thaw  ·  {Fmt.Pct(G.World.Progress)} melted", "modal-body");
                var menu = K.Div(card, "pause-menu col");
                K.Btn(menu, "Resume", () => { pauseMenuOpen = false; CloseModal(); }, "btn btn-big btn-primary nav-default");
                K.Btn(menu, "Settings", () => SubMenu(() => OpenSettings(false, () => OpenPause("Settings"))), "btn btn-big");
                K.Btn(menu, "Controls", () => SubMenu(() => OpenControls(() => OpenPause("Controls"))), "btn btn-big");
                K.Btn(menu, "Statistics", () => SubMenu(() => OpenStats(() => OpenPause("Statistics"))), "btn btn-big");
                K.Btn(menu, "Achievements", () => SubMenu(() => OpenAchievements(() => OpenPause("Achievements"))), "btn btn-big");
                K.Btn(menu, "Save and return to title", () => { pauseMenuOpen = false; CloseModal(false); G.QuitToTitle(); }, "btn btn-big pause-gap");
                if (!Application.isMobilePlatform && Application.platform != RuntimePlatform.WebGLPlayer)
                    K.Btn(menu, "Save and quit", () => { G.Save(); Application.Quit(); }, "btn btn-big");
            }, pauseSim: true, focus: focus);
            pauseModal = currentModal;
        }

        /// <summary>Leave the pause menu for one of its pages. The game stays paused until the player resumes.</summary>
        void SubMenu(Action open)
        {
            CloseModal(false);
            open();
        }

        // ================================================================== events
        public void OnRelicFound(int r)
        {
            int item = G.World.RelicAt(r);
            string name = item < GameConfig.RelicNames.Length ? GameConfig.RelicNames[item] : "A relic";
            string lore = item < GameConfig.RelicLore.Length ? GameConfig.RelicLore[item] : "";
            string where = r < G.World.RelicNames.Count ? G.World.RelicNames[r] : "";
            G.Post.Flash(0.6f);
            G.Cam.Shake(0.5f);
            OpenModal(card =>
            {
                K.Icon(card, "relic", Gold, "modal-icon");
                K.Text(card, $"RELIC {G.P.RelicsFound} OF {GameConfig.RelicCount}", "modal-kicker");
                K.Text(card, name, "modal-title", true);
                if (!string.IsNullOrEmpty(where) && !where.StartsWith("Relic")) K.Text(card, "Found near " + where, "panel-sub");
                K.Text(card, lore, "modal-body");
                K.Text(card, "+1 relic point   ·   +1 Dawnseeker", "modal-body gold");
                var row = K.Div(card, "row");
                K.Btn(row, "Continue", CloseModal, "btn nav-default");
                K.Btn(row, "Open Relics", () => { CloseModal(false); OpenRelics(); }, "btn btn-primary");
            }, pauseSim: true);
            RebuildSlots();
        }

        public void OnDawn()
        {
            OpenModal(card =>
            {
                K.Icon(card, "dawnstone", Gold, "modal-icon");
                K.Text(card, "THE DAWNSTONE", "modal-kicker");
                K.Text(card, "Daybreak", "modal-title modal-title-huge gold", true);
                K.Text(card, $"Found at {Fmt.Time(G.P.DawnFoundAt)} with {Fmt.Pct(G.World.Progress)} of the ice melted.\nThe sun stirs. Light seeps back into the world, and the last of the ice has nowhere left to hide.", "modal-body");
                K.Text(card, "Dawn upgrades unlocked   ·   +3 Dawnseekers", "modal-body gold");
                var row = K.Div(card, "row");
                K.Btn(row, "Keep melting", CloseModal, "btn nav-default");
                K.Btn(row, "Open Dawn", () => { CloseModal(false); OpenDawn(); }, "btn btn-primary");
            }, pauseSim: true, backdropAlpha: 0.55f);
            RebuildSlots();
        }

        public void OnComplete()
        {
            var p = G.P;
            OpenModal(card =>
            {
                K.Icon(card, "sun", Gold, "modal-icon");
                K.Text(card, "EVERY LAST FLAKE", "modal-kicker");
                K.Text(card, "The Thaw is Complete", "modal-title gold", true);
                var grid = K.Div(card, "summary");
                SummaryRow(grid, "Total time", Fmt.Time(p.PlayTime));
                SummaryRow(grid, "Dawnstone found", Fmt.Time(p.DawnFoundAt));
                SummaryRow(grid, "Cells melted", Fmt.N(G.World.Destroyed));
                SummaryRow(grid, "Embers thrown", Fmt.N(p.TotalThrown));
                SummaryRow(grid, "Achievements", $"{p.AchievedCount} / {GameConfig.Achievements.Count}");
                K.Text(card, "The kingdom wakes. Thank you for playing.", "modal-body ice");
                var row = K.Div(card, "row");
                K.Btn(row, "Admire the view", CloseModal, "btn btn-primary nav-default");
                K.Btn(row, "Statistics", () => { CloseModal(false); OpenStats(); });
            }, pauseSim: true, backdropAlpha: 0.5f);
        }

        static void SummaryRow(VisualElement grid, string k, string v)
        {
            var r = K.Div(grid, "summary-row");
            K.Text(r, k, "summary-k");
            K.Text(r, v, "summary-v", true);
        }

        // ------------------------------------------------------------------ toasts
        readonly List<AchievementDef> achQueue = new List<AchievementDef>();
        readonly List<(string text, Color color)> toastQueue = new List<(string, Color)>();

        bool MenuOpen => currentPanel != null || currentModal != null;

        public void OnAchievement(AchievementDef a)
        {
            // never on top of a menu: hold it until the player is back in the world
            if (MenuOpen || G.State != GameState.Playing) { achQueue.Add(a); return; }
            ShowAchToast(a);
        }

        void ShowAchToast(AchievementDef a)
        {
            while (achLayer.childCount >= 3) achLayer.RemoveAt(0);
            var t = K.Div(achLayer, "ach-toast");
            K.Icon(t, a.icon, Gold, "ach-icon");
            var c = K.Div(t, "col grow");
            K.Text(c, "ACHIEVEMENT UNLOCKED", "ach-title");
            K.Text(c, a.name, "ach-name", true);
            K.Text(c, a.desc, "ach-desc");
            t.style.opacity = 0;
            t.style.translate = new Translate(40, 0);
            t.schedule.Execute(() => { t.style.opacity = 1; t.style.translate = new Translate(0, 0); }).StartingIn(20);
            t.schedule.Execute(() => { t.style.opacity = 0; }).StartingIn(4200);
            t.schedule.Execute(() => t.RemoveFromHierarchy()).StartingIn(4700);
            G.Audio.Play("achievement", 0.8f, 0f, 0.3f);
        }

        /// <summary>Show whatever arrived while a menu was open.</summary>
        void FlushQueued()
        {
            if (MenuOpen || G.State != GameState.Playing) return;
            for (int i = Math.Max(0, achQueue.Count - 3); i < achQueue.Count; i++) ShowAchToast(achQueue[i]);
            achQueue.Clear();
            for (int i = Math.Max(0, toastQueue.Count - 3); i < toastQueue.Count; i++) ShowToast(toastQueue[i].text, toastQueue[i].color);
            toastQueue.Clear();
        }

        public void Toast(string text, Color color)
        {
            if (toastLayer == null) return;
            // inside a tree panel, messages go to the description box; behind other menus they wait
            if (currentPanel != null && detail != null) { DetailFlash(text, color); return; }
            if (MenuOpen && G.State == GameState.Playing) { toastQueue.Add((text, color)); return; }
            ShowToast(text, color);
        }

        void ShowToast(string text, Color color)
        {
            while (toastLayer.childCount > 3) toastLayer.RemoveAt(0);
            var l = K.Text(toastLayer, text, "toast");
            l.style.color = color;
            l.style.opacity = 0;
            l.schedule.Execute(() => l.style.opacity = 1).StartingIn(10);
            l.schedule.Execute(() => l.style.opacity = 0).StartingIn(2400);
            l.schedule.Execute(() => l.RemoveFromHierarchy()).StartingIn(2800);
        }

        /// <summary>Pickup toasts and other per-frame reactions to simulation events.</summary>
        public void Consume(SimEvents ev)
        {
            if (G.State != GameState.Playing) return;
            for (int i = 0; i < ev.Count; i++)
            {
                var e = ev.Buf[i];
                if (e.type != FxType.Pickup) continue;
                if (e.kind == Cell.Crystal) RebuildSlots();
                if (MenuOpen) continue; // the counters in the menu already show it
                if (e.kind == Cell.Shard) Toast("+1 Aurora Shard", ShardPink);
                else if (e.kind == Cell.Crystal) Toast("+1 Dowsing Crystal", new Color(0.6f, 1f, 0.95f));
            }
        }

        // ================================================================== per frame
        float hudT, safeT;

        /// <summary>Hides the HUD and toasts for cinematic shots (film mode).</summary>
        public bool Cinematic;

        public void Tick(float dt, Intent it)
        {
            safeT += dt;
            if (safeT > 0.5f) { safeT = 0; ApplySafeArea(false); }
            K.Show(overlay, !MenuOpen && !Cinematic);
            if (G.State == GameState.Playing) K.Show(hud, !MenuOpen && !Cinematic);
            if (G.State == GameState.Loading && loadingFill != null)
            {
                loadingFill.style.width = Length.Percent(G.LoadProgress * 100f);
                int li = Mathf.Clamp((int)(G.LoadProgress * loadingLines.Length), 0, loadingLines.Length - 1);
                K.SetText(loadingText, loadingLines[li]);
            }
            if (G.State == GameState.Playing)
            {
                hudT += dt;
                TickHud(dt, it);
                if (currentPanel != null) TickPanel(dt);
            }
            TickNav(it);
            if (Mathf.Abs(it.scroll) > 0.15f && NavScope() != null) ScrollActive(-it.scroll * dt * 1.6f);
        }

        // ================================================================== settings
        public void OpenSettings(bool fromTitle, Action back = null)
        {
            var s = G.Settings;
            OpenPanel("settings", p =>
            {
                K.Text(p, "SETTINGS", "panel-title", true);
                var body = ScrollBody(p);
                var box = K.Div(body, "glass settings", true);
                SliderRow(box, "Master volume", s.master, v => { s.master = v; G.ApplySettings(); });
                SliderRow(box, "Music", s.music, v => { s.music = v; G.ApplySettings(); });
                SliderRow(box, "Sound effects", s.sfx, v => { s.sfx = v; G.ApplySettings(); });
                int si = Array.IndexOf(UiScaleValues, s.uiScale);
                var row = SettingRow(box, "Interface size", "Bigger text and buttons");
                var st = new Stepper(UiScaleValues.Length, si < 0 ? 0 : si, UiScaleLabel) { name = "Interface size" };
                st.Changed = i => { s.uiScale = UiScaleValues[i]; ApplyUiScale(); };
                row.Add(st);
                SwitchRow(box, "Bloom glow", null, s.bloom, v => { s.bloom = v; G.ApplySettings(); });
                SwitchRow(box, "Screen flashes and shake", "For relics, the Dawnstone and Heatwave", s.flashes, v => { s.flashes = v; G.ApplySettings(); });
                SwitchRow(box, "Tutorial hints", null, s.hints, v => s.hints = v);
                SwitchRow(box, "Stream buys embers", "When your hand is empty, Ember Stream spends drops", s.streamBuy, v => s.streamBuy = v);
                SwitchRow(box, "Show FPS", null, s.showFps, v => s.showFps = v);
                if (!Application.isMobilePlatform && Application.platform != RuntimePlatform.WebGLPlayer)
                    SwitchRow(box, "Fullscreen", "F11 or Alt+Enter", Screen.fullScreenMode != FullScreenMode.Windowed,
                        v => Screen.fullScreenMode = v ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
                var actions = K.Div(box, "settings-actions row");
                K.Btn(actions, "Controls", () => OpenControls(() => OpenSettings(fromTitle, back)), "btn");
                if (!fromTitle || G.HasSave)
                    K.Btn(actions, "Reset all progress", () => Confirm("Reset everything?", "This deletes your thaw, upgrades and achievements.", "Reset", () => { s.Save(); G.ResetProgress(); }), "btn btn-danger");
            }, onClose: () => s.Save(), back: back);
        }

        VisualElement SettingRow(VisualElement parent, string label, string desc)
        {
            var row = K.Div(parent, "setting");
            var l = K.Div(row, "setting-text col");
            K.Text(l, label, "setting-label");
            if (desc != null) K.Text(l, desc, "setting-desc");
            return row;
        }

        void SliderRow(VisualElement parent, string label, float value, Action<float> set)
        {
            var row = SettingRow(parent, label, null);
            var sl = new ThawSlider(value) { name = label };
            row.Add(sl);
            var pct = K.Text(row, Mathf.RoundToInt(value * 100) + "%", "setting-value");
            sl.Changed = v => { set(v); K.SetText(pct, Mathf.RoundToInt(v * 100) + "%"); };
        }

        void SwitchRow(VisualElement parent, string label, string desc, bool value, Action<bool> set)
        {
            var row = SettingRow(parent, label, desc);
            bool on = value;
            Button b = null;
            b = K.Btn(row, "", () =>
            {
                on = !on;
                set(on);
                b.text = on ? "On" : "Off";
                b.EnableInClassList("switch-on", on);
            }, "switch");
            b.name = label;
            b.text = on ? "On" : "Off";
            b.EnableInClassList("switch-on", on);
        }

        // ================================================================== controls
        public void OpenControls(Action back = null)
        {
            OpenPanel("controls", p =>
            {
                K.Text(p, "CONTROLS", "panel-title", true);
                K.Text(p, "Play with a mouse and keyboard, touch, or a gamepad. Prompts follow whichever you touched last.", "panel-sub");
                var body = ScrollBody(p);
                var cols = K.Div(body, "controls-cols");
                ControlsCol(cols, "MOUSE AND KEYBOARD", Device.Mouse, new[]
                {
                    ("Throw", "Drag in open water, release"),
                    ("Quick throw", "Space at the cursor"),
                    ("Pick ember", "1 – 9, or comma and period"),
                    ("Recall", "Right-click or R"),
                    ("Pan", "Right-drag, middle-drag or WASD"),
                    ("Zoom", "Scroll wheel, or Q and E"),
                    ("Heatwave", "H"),
                    ("Constellation", "Tab or U"),
                    ("Relics", "T"),
                    ("Pause, back", "Esc"),
                    ("Menus", "Arrow keys and Enter"),
                    ("Press a button", "Click it, or point and press Space"),
                    ("Fullscreen", "F11 or Alt+Enter"),
                    ("Screenshot", "F12"),
                });
                ControlsCol(cols, "TOUCH", Device.Touch, new[]
                {
                    ("Throw", "Drag in open water, release"),
                    ("Pick ember", "Tap a slot on the left"),
                    ("Recall", "Tap Recall, then the map"),
                    ("Pan", "Drag with two fingers"),
                    ("Zoom", "Pinch, or the zoom buttons"),
                    ("Heatwave", "The Heatwave button"),
                    ("Menus", "Buttons at the top right"),
                    ("Buy a star", "Tap to read it, tap again to buy"),
                    ("Scroll a page", "Drag it up or down"),
                });
                ControlsCol(cols, "GAMEPAD", Device.Gamepad, new[]
                {
                    ("Cursor", "Left stick"),
                    ("Throw", "Hold (A), aim, release"),
                    ("Pick ember", "LB and RB, or D-pad left and right"),
                    ("Recall", "(X)"),
                    ("Pan", "Right stick"),
                    ("Zoom", "LT and RT"),
                    ("Heatwave", "D-pad up"),
                    ("Dowser", "D-pad down"),
                    ("Constellation", "(Y)"),
                    ("Relics", "View or Select"),
                    ("Pause", "Menu or Start"),
                    ("HUD buttons", "Point the cursor, press (A)"),
                    ("Menus", "D-pad, (A) to choose, (B) back"),
                });
            }, back: back);
        }

        void ControlsCol(VisualElement parent, string title, Device dev, (string action, string how)[] rows)
        {
            var c = K.Div(parent, "glass controls-col", true);
            if (G.Input.LastDevice == dev) c.AddToClassList("controls-col-active");
            K.Text(c, title, "col-title");
            foreach (var (action, how) in rows)
            {
                var r = K.Div(c, "ctrl-row");
                K.Text(r, action, "ctrl-action");
                K.Text(r, how, "ctrl-how");
            }
        }
    }
}
