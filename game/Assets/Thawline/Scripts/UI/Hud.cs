using System.Collections.Generic;
using Thawline.View;
using UnityEngine;
using UnityEngine.UIElements;

namespace Thawline.UI
{
    public sealed partial class UIRoot
    {
        Label dropsLabel, rateLabel, progressLabel, speedLabel, fpsLabel, hintLabel;
        VisualElement progressFill, progressCol, topLeft, slotsCol, actionsRow, compass, padCursor, topRight;
        Button btnConst, btnRelic, btnDawn, btnRecall, btnHeat, btnZoomIn, btnZoomOut;
        Label constBadge, relicBadge, dawnBadge;
        VisualElement recallCd, heatCd;
        readonly List<SlotView> slots = new List<SlotView>();
        int slotsVersion = -1;
        float fpsT; int fpsFrames; float fps;

        sealed class SlotView
        {
            public int slot;
            public VisualElement root;
            public Label name, price, count;
            public VisualElement dropIcon;
            // what the labels show now, so they are only reformatted when it changes
            public double shownPrice = double.NaN;
            public int shownHand = -1, shownWorld = -1, shownLeft = -1;
        }

        // HUD numbers are formatted only when they change (the fast-moving ones at most 20 times a second), so a
        // steady HUD makes no garbage strings
        double shownDrops = double.NaN, shownRate = double.NaN;
        long shownDestroyed = -1, shownTotal = -1; // the label also shows the world's total, which differs between seeds
        int shownPoints = -1, shownRelicKey = int.MinValue;
        readonly long[] radarShown = { -1, -1, -1, -1, -1, -1 };
        float numT;
        VisualElement captionFor;
        bool captionPad;

        void BuildHud()
        {
            shownDrops = shownRate = double.NaN; shownDestroyed = -1; shownTotal = -1; shownPoints = -1; shownRelicKey = int.MinValue;
            for (int i = 0; i < radarShown.Length; i++) radarShown[i] = -1;
            captionFor = null;
            var tl = topLeft = K.Div(hud, "hud-topleft col");
            var dr = K.Div(tl, "row");
            K.Icon(dr, "drop", new Color(0.55f, 0.88f, 1f), "icon").style.marginRight = 8;
            dropsLabel = K.Text(dr, "0", "drops", true);
            rateLabel = K.Text(tl, "+0 / s", "drops-rate");

            var pc = progressCol = K.Div(hud, "hud-progress col");
            var bar = K.Div(pc, "bar");
            progressFill = K.Div(bar, "bar-fill");
            progressLabel = K.Text(pc, "", "progress-text");

            topRight = K.Div(hud, "hud-topright");
            btnConst = K.IconBtn(topRight, "constellation", ShardPink, OpenConstellation);
            constBadge = Badge(btnConst);
            btnRelic = K.IconBtn(topRight, "relic", Gold, OpenRelics);
            relicBadge = Badge(btnRelic);
            btnDawn = K.IconBtn(topRight, "sun", Gold, OpenDawn);
            dawnBadge = Badge(btnDawn);
            K.IconBtn(topRight, "stats", Info, () => OpenStats());
            K.IconBtn(topRight, "trophy", Gold, () => OpenAchievements());
            K.IconBtn(topRight, "pause", Info, () => OpenPause());

            slotsCol = K.Div(hud, "hud-left col");

            actionsRow = K.Div(hud, "hud-bottomright");
            btnZoomOut = K.IconBtn(actionsRow, "zoom_out", Info, () => G.Cam.ZoomBy(1.6f, new Vector2(Screen.width / 2f, Screen.height / 2f)), "icon-btn");
            btnZoomIn = K.IconBtn(actionsRow, "zoom_in", Info, () => G.Cam.ZoomBy(1 / 1.6f, new Vector2(Screen.width / 2f, Screen.height / 2f)), "icon-btn");
            btnHeat = K.IconBtn(actionsRow, "heatwave", new Color(1f, 0.55f, 0.3f), () =>
            {
                if (G.Sim.TriggerHeatwave()) { G.Post.Flash(0.5f); G.Cam.Shake(0.4f); }
            }, "icon-btn action");
            heatCd = K.Div(btnHeat, "cooldown");
            K.Text(btnHeat, "H", "action-label");
            btnRecall = K.IconBtn(actionsRow, "recall", new Color(0.7f, 0.9f, 1f), () =>
            {
                G.RecallMode = !G.RecallMode;
                Toast(G.RecallMode ? "Recall: click or tap where to gather embers" : "Recall cancelled", Info);
            }, "icon-btn action");
            recallCd = K.Div(btnRecall, "cooldown");
            K.Text(btnRecall, "R", "action-label");

            hintLabel = K.Text(hud, "", "hint");
            hintLabel.style.opacity = 0;
            compass = K.Div(hud, "compass");
            K.SetIcon(compass, "play", Gold);
            for (int i = 0; i < radar.Length; i++)
            {
                radar[i] = K.Div(hud, "radar");
                radarArrow[i] = K.Div(radar[i], "radar-arrow");
                K.SetIcon(radarArrow[i], "play", RadarColor);
                radarCount[i] = K.Text(radar[i], "", "radar-count");
                K.Show(radar[i], false);
            }
            padCursor = K.Div(hud, "pad-cursor");
            speedLabel = K.Text(hud, "", "speed");
            fpsLabel = K.Text(hud, "", "fps");
            // HUD buttons never take keyboard/gamepad focus: Space, Enter and the D-pad belong to the game while playing.
            // The gamepad presses them by pointing its cursor and pressing (A) instead (UIRoot.PadClick).
            hud.Query<Button>().ForEach(b =>
            {
                b.focusable = false;
                b.RegisterCallback<PointerEnterEvent>(e => { if (e.pointerType == UnityEngine.UIElements.PointerType.mouse) mouseHover = b; });
                b.RegisterCallback<PointerLeaveEvent>(_ => { if (mouseHover == b) mouseHover = null; });
            });
            // runtime UI has no tooltips: a caption names the hovered button and its shortcut
            caption = K.Text(hud, "", "hud-caption");
            K.Show(caption, false);
        }

        // ------------------------------------------------------------------ captions for the icon buttons
        Label caption;
        VisualElement mouseHover;
        static readonly Dictionary<string, string[]> Captions = new Dictionary<string, string[]>
        {
            // name, keyboard, gamepad
            { "constellation", new[] { "Constellation", "Tab", "(Y)" } },
            { "relic", new[] { "Relics", "T", "View" } },
            { "sun", new[] { "Dawn", null, null } },
            { "stats", new[] { "Statistics", null, null } },
            { "trophy", new[] { "Achievements", null, null } },
            { "pause", new[] { "Pause", "Esc", "Start" } },
            { "zoom_out", new[] { "Zoom out", "Q", "LT" } },
            { "zoom_in", new[] { "Zoom in", "E", "RT" } },
            { "heatwave", new[] { "Heatwave", "H", "D-pad up" } },
            { "recall", new[] { "Recall", "R", "(X)" } },
        };

        void TickCaption()
        {
            var b = padHover ?? mouseHover;
            if (b == null || b.panel == null || b.resolvedStyle.display == DisplayStyle.None || !Captions.TryGetValue(b.name, out var c))
            {
                K.Show(caption, false);
                return;
            }
            bool pad = G.Input.LastDevice == Device.Gamepad;
            if (b != captionFor || pad != captionPad)
            {
                captionFor = b; captionPad = pad;
                string key = pad ? c[2] : c[1];
                K.SetText(caption, key != null ? $"{c[0]}   <color=#8fa6c4>{key}</color>" : c[0]);
            }
            K.Show(caption, true);
            var r = b.ChangeCoordinatesTo(hud, b.contentRect);
            float W = hud.layout.width, w = caption.layout.width;
            if (float.IsNaN(w) || w < 1) w = 160;
            caption.style.left = Mathf.Clamp(r.center.x - w * 0.5f, 12f, W - 12f - w);
            bool below = r.center.y < hud.layout.height * 0.5f;
            caption.style.top = below ? r.yMax + 14f : r.yMin - 14f - Mathf.Max(caption.layout.height, 30f);
        }

        // ------------------------------------------------------------------ last-ice radar
        static readonly Color RadarColor = new Color(0.62f, 0.89f, 1f);
        readonly VisualElement[] radar = new VisualElement[6], radarArrow = new VisualElement[6];
        readonly Label[] radarCount = new Label[6];
        readonly int[] radarPick = new int[6];

        // Once the world is nearly melted the leftovers are tiny and scattered: point at the nearest patches.
        void TickRadar()
        {
            var S = G.Sim;
            var W = G.World;
            int shown = 0;
            if (S.IceClusters.Count > 0 && W.Progress > 0.97 && root.panel != null)
            {
                var cam = G.Cam.Pos;
                // the six nearest patches (partial selection; the list is small)
                int n = 0;
                for (int i = 0; i < S.IceClusters.Count; i++)
                {
                    float d = Dist2(S.IceClusters[i], cam);
                    int k = n < radarPick.Length ? n++ : radarPick.Length;
                    if (k == radarPick.Length) { if (d >= Dist2(S.IceClusters[radarPick[k - 1]], cam)) continue; k--; }
                    while (k > 0 && Dist2(S.IceClusters[radarPick[k - 1]], cam) > d) { radarPick[k] = radarPick[k - 1]; k--; }
                    radarPick[k] = i;
                }
                var pr = root.layout;
                var center = new Vector2(pr.width * 0.5f, pr.height * 0.5f);
                float mx = pr.width * 0.5f - 64f, my = pr.height * 0.5f - 64f;
                for (int j = 0; j < n; j++)
                {
                    var ic = S.IceClusters[radarPick[j]];
                    Vector2 sp = G.Cam.WorldToScreen(new Vector2(ic.x, ic.y));
                    Vector2 pp = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(sp.x, Screen.height - sp.y));
                    Vector2 d = pp - center;
                    bool onScreen = Mathf.Abs(d.x) < mx && Mathf.Abs(d.y) < my;
                    if (!onScreen)
                    {
                        float sc = Mathf.Min(mx / Mathf.Max(1e-3f, Mathf.Abs(d.x)), my / Mathf.Max(1e-3f, Mathf.Abs(d.y)));
                        d *= sc;
                    }
                    var e = radar[shown];
                    e.style.left = center.x + d.x;
                    e.style.top = center.y + d.y;
                    e.EnableInClassList("radar-here", onScreen);
                    radarArrow[shown].style.rotate = new Rotate(new Angle(onScreen ? 90f : Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, AngleUnit.Degree));
                    if (radarShown[shown] != ic.cells) { radarShown[shown] = ic.cells; K.SetText(radarCount[shown], Fmt.N(ic.cells)); }
                    K.Show(e, true);
                    shown++;
                }
            }
            for (int k = shown; k < radar.Length; k++) K.Show(radar[k], false);
        }

        static float Dist2(in IceCluster c, Vector2 p) { float dx = c.x - p.x, dy = c.y - p.y; return dx * dx + dy * dy; }

        static Label Badge(VisualElement b)
        {
            var l = K.Text(b, "", "badge");
            l.style.display = DisplayStyle.None;
            return l;
        }

        public void RebuildSlots()
        {
            if (slotsCol == null || G.P == null) return;
            slotsCol.Clear();
            slots.Clear();
            for (int t = 0; t < GameConfig.EmberTypes; t++)
            {
                if (!G.P.IsUnlocked(t)) continue;
                slots.Add(MakeSlot(t, (t + 1).ToString(), GameConfig.Embers[t].icon, K.TypeColor(t), GameConfig.Embers[t].name));
            }
            if (G.P.Dowsers > 0 || G.Selected == 7) slots.Add(MakeSlot(7, "8", "dowser", K.TypeColor((int)EK.Dowser), "Dowser"));
            if (G.P.Seekers > 0 || G.Selected == 8) slots.Add(MakeSlot(8, "9", "seeker", K.TypeColor((int)EK.Seeker), "Dawnseeker"));
            slotsVersion = G.P.Version;
        }

        SlotView MakeSlot(int slot, string key, string icon, Color color, string name)
        {
            var sv = new SlotView { slot = slot };
            var r = K.Div(slotsCol, "slot", true);
            r.name = "slot" + slot;
            r.userData = (System.Action)(() => G.Select(slot));
            r.RegisterCallback<ClickEvent>(_ => { G.Select(slot); });
            r.RegisterCallback<PointerEnterEvent>(_ => GameSounds.Hover());
            K.Text(r, key, "slot-key");
            K.Icon(r, icon, color, "slot-icon");
            var c = K.Div(r, "col grow");
            sv.name = K.Text(c, name, "slot-name");
            var pr = K.Div(c, "row");
            sv.dropIcon = K.Icon(pr, "drop", new Color(0.55f, 0.88f, 1f), "slot-drop");
            sv.price = K.Text(pr, "", "slot-price");
            sv.count = K.Text(r, "", "slot-count");
            sv.root = r;
            return sv;
        }

        int lastUnlocked = -1;

        void TickHud(float dt, Intent it)
        {
            var P = G.P;
            var S = G.Sim;
            var W = G.World;
            if (P == null) return;

            numT += dt;
            bool tick = numT >= 0.05f;
            if (tick) numT = 0f;
            // spending shows at once; income ticks up at most 20 times a second
            if (P.Drops != shownDrops && (tick || P.Drops < shownDrops || double.IsNaN(shownDrops)))
            {
                shownDrops = P.Drops;
                K.SetText(dropsLabel, Fmt.N(P.Drops));
            }
            if (S.DropRate != shownRate)
            {
                shownRate = S.DropRate;
                K.SetText(rateLabel, "+" + Fmt.N(S.DropRate) + " / s");
            }
            if (W.TotalDestructible != shownTotal || shownDestroyed < 0 || (W.Destroyed != shownDestroyed && tick))
            {
                shownTotal = W.TotalDestructible;
                shownDestroyed = W.Destroyed;
                progressFill.style.width = Length.Percent((float)(W.Progress * 100.0));
                K.SetText(progressLabel, $"{Fmt.N(W.Destroyed)} / {Fmt.N(W.TotalDestructible)} melted  ·  {Fmt.Pct(W.Progress)}");
            }

            int unlocked = P.UnlockedTypes;
            if (P.Version != slotsVersion && (unlocked != lastUnlocked || SlotsStale())) { RebuildSlots(); lastUnlocked = unlocked; }
            foreach (var sv in slots)
            {
                bool sel = sv.slot == G.Selected;
                if (sel != sv.root.ClassListContains("slot-selected")) sv.root.EnableInClassList("slot-selected", sel);
                if (sv.slot < GameConfig.EmberTypes)
                {
                    int t = sv.slot;
                    int inHand = P.InHand[t];
                    bool hand = inHand > 0;
                    double price = P.Price(t);
                    if (hand)
                    {
                        if (sv.shownHand != inHand) { sv.shownHand = inHand; K.SetText(sv.price, $"{inHand} in hand"); }
                    }
                    else if (sv.shownHand != 0 || sv.shownPrice != price)
                    {
                        sv.shownHand = 0; sv.shownPrice = price;
                        K.SetText(sv.price, Fmt.N(price));
                    }
                    K.Show(sv.dropIcon, !hand);
                    bool poor = !hand && P.Drops < price;
                    if (poor != sv.price.ClassListContains("slot-poor")) sv.price.EnableInClassList("slot-poor", poor);
                    sv.price.EnableInClassList("slot-hand", hand);
                    int inWorld = S.InWorld[t];
                    if (sv.shownWorld != inWorld) { sv.shownWorld = inWorld; K.SetText(sv.count, inWorld > 0 ? "×" + Fmt.N(inWorld) : ""); }
                    K.Show(sv.count, inWorld > 0);
                }
                else
                {
                    int left = sv.slot == 7 ? P.Dowsers : P.Seekers;
                    if (sv.shownLeft != left) { sv.shownLeft = left; K.SetText(sv.price, $"{left} left"); }
                    K.Show(sv.count, false);
                }
            }

            // top-right buttons
            if (P.Points != shownPoints) { shownPoints = P.Points; K.SetText(constBadge, P.Points.ToString()); }
            K.Show(constBadge, P.Points > 0);
            bool relicVisible = P.RelicsFound > 0 || P.CrystalsCollected > 0;
            K.Show(btnRelic, relicVisible);
            bool fuse = P.RelicPoints == 0 && P.FusionSlots > P.FusedCount;
            int relicKey = fuse ? -1 : P.RelicPoints;
            if (relicKey != shownRelicKey) { shownRelicKey = relicKey; K.SetText(relicBadge, fuse ? "!" : P.RelicPoints.ToString()); }
            K.Show(relicBadge, P.RelicPoints > 0 || fuse);
            K.Show(btnDawn, P.DawnFound);
            bool dawnAffordable = false;
            if (P.DawnFound) foreach (var n in GameConfig.Nodes) if (n.tree == TreeKind.Dawn && P.CanBuy(n)) { dawnAffordable = true; break; }
            K.Show(dawnBadge, dawnAffordable);
            K.SetText(dawnBadge, "!");

            // actions
            bool touch = G.Input.LastDevice == Device.Touch || Application.isMobilePlatform;
            K.Show(btnZoomIn, touch);
            K.Show(btnZoomOut, touch);
            K.Show(btnRecall, P.Has("recall"));
            float rc = P.RecallCooldown > 0 ? Mathf.Clamp01(S.RecallCd / P.RecallCooldown) : 0;
            recallCd.style.height = Length.Percent(rc * 100f);
            btnRecall.EnableInClassList("slot-selected", G.RecallMode);
            K.Show(btnHeat, P.Has("heatwave"));
            float hc = S.HeatwaveLeft > 0 ? 0 : Mathf.Clamp01(S.HeatwaveCd / GameConfig.HeatwaveCooldown);
            heatCd.style.height = Length.Percent(hc * 100f);

            // compass toward the nearest hidden relic
            bool showCompass = P.Has("sight") && P.RelicsFound < GameConfig.RelicCount;
            if (showCompass)
            {
                var c = G.Cam.Pos;
                int r = S.NearestHiddenRelic(c.x, c.y);
                if (r >= 0)
                {
                    int rc2 = W.Relics[r];
                    Vector2 target = new Vector2(rc2 % W.W + 0.5f, rc2 / W.W + 0.5f);
                    Vector2 d = target - c;
                    Vector2 sp = G.Cam.WorldToScreen(target);
                    bool onScreen = sp.x > 60 && sp.x < Screen.width - 60 && sp.y > 60 && sp.y < Screen.height - 60;
                    if (onScreen && d.magnitude < G.Cam.Zoom * 0.5f) showCompass = false;
                    else
                    {
                        float ang = Mathf.Atan2(d.y, d.x);
                        var pr = root.panel != null ? root.layout : new Rect(0, 0, 1920, 1080);
                        float rad = Mathf.Min(pr.width, pr.height) * 0.4f;
                        compass.style.left = pr.width * 0.5f + Mathf.Cos(ang) * rad;
                        compass.style.top = pr.height * 0.5f - Mathf.Sin(ang) * rad;
                        compass.style.rotate = new Rotate(new Angle(-ang * Mathf.Rad2Deg, AngleUnit.Degree));
                    }
                }
                else showCompass = false;
            }
            K.Show(compass, showCompass);
            TickRadar();

            // gamepad cursor; HUD buttons under it light up and (A) presses them
            bool padOn = G.Input.GamepadCursorVisible && currentPanel == null && currentModal == null;
            K.Show(padCursor, padOn);
            TickPadHover(padOn, G.Input.GamepadCursor);
            TickCaption();
            KeepCentreClear();
            if (G.Input.GamepadCursorVisible)
            {
                var pp = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(G.Input.GamepadCursor.x, Screen.height - G.Input.GamepadCursor.y));
                padCursor.style.left = pp.x;
                padCursor.style.top = pp.y;
            }

            K.SetText(speedLabel, G.SpeedMult > 1 ? $"x{G.SpeedMult:0} speed" : "");
            fpsFrames++;
            fpsT += Time.unscaledDeltaTime;
            bool fpsNew = fpsT > 0.5f;
            if (fpsNew) { fps = fpsFrames / fpsT; fpsFrames = 0; fpsT = 0; }
            if (!G.Settings.showFps) K.SetText(fpsLabel, "");
            else if (fpsNew || fpsLabel.text.Length == 0) K.SetText(fpsLabel, $"{fps:0} fps · {S.Count} embers · {G.Fx.Count} fx");

            TickHints(dt);
        }

        /// <summary>The progress bar and hints sit in the middle; keep them clear of the corner clusters on narrow screens.</summary>
        void KeepCentreClear()
        {
            float W = hud.layout.width;
            if (float.IsNaN(W) || W < 10) return;
            float half = W * 0.5f;
            float left = topLeft.layout.xMax, right = topRight.layout.xMin;
            if (float.IsNaN(left) || float.IsNaN(right)) return;
            float pw = Mathf.Clamp(2f * (Mathf.Min(half - left, right - half) - 28f), 260f, 560f);
            if (Mathf.Abs(progressCol.resolvedStyle.width - pw) > 1f) progressCol.style.width = pw;
            float act = actionsRow.layout.xMin;
            float slots = slotsCol.layout.xMax;
            float hw = 980f;
            if (!float.IsNaN(act) && actionsRow.layout.width > 1) hw = Mathf.Min(hw, 2f * (act - half - 24f));
            if (!float.IsNaN(slots) && slotsCol.layout.width > 1) hw = Mathf.Min(hw, 2f * (half - slots - 24f));
            hw = Mathf.Max(320f, hw);
            if (Mathf.Abs(hintLabel.resolvedStyle.maxWidth.value - hw) > 1f) hintLabel.style.maxWidth = hw;
        }

        bool SlotsStale()
        {
            int want = 0;
            for (int t = 0; t < GameConfig.EmberTypes; t++) if (G.P.IsUnlocked(t)) want++;
            if (G.P.Dowsers > 0 || G.Selected == 7) want++;
            if (G.P.Seekers > 0 || G.Selected == 8) want++;
            return want != slots.Count;
        }

        // ------------------------------------------------------------------ hints
        string shownHint;
        // how long each hint has been on screen, so timed hints retire for good instead of flickering back
        readonly Dictionary<string, float> hintSeen = new Dictionary<string, float>();
        float Seen(string h) => hintSeen.TryGetValue(h, out var t) ? t : 0f;

        void TickHints(float dt)
        {
            if (!G.Settings.hints || currentModal != null || currentPanel != null) { SetHint(null); return; }
            var P = G.P;
            bool pad = G.Input.LastDevice == Device.Gamepad;
            bool touch = G.Input.LastDevice == Device.Touch;
            string h = null;
            string zoom = pad ? "Right stick pans, triggers zoom. LB/RB switch embers." : touch ? "Two fingers pan and pinch to zoom." : "Scroll to zoom. Right-drag or WASD to pan. Number keys pick an ember type.";
            if (P.TotalThrown == 0)
                h = pad ? "Hold (A) in the open water, aim with the stick, and release to throw an ember."
                    : touch ? "Drag from the open water and release to throw an ember."
                    : "Click and drag in the open water, then release to throw an ember.";
            else if (P.TotalThrown < 4 && P.PlayTime < 60)
                h = "Embers bounce forever. Every bit of ice they melt earns drops. Spend drops on more embers.";
            else if (P.PointsEarned == 0 && P.PlayTime < 240)
                h = "See the pulsing pink shards in the dark? Melt one to earn a Constellation point.";
            else if (P.Points > 0 && !P.Got("first_upgrade"))
                h = pad ? "You have a point! Press (Y) to open the Constellation." : touch ? "You have a point! Tap the pink constellation button." : "You have a point! Press Tab to open the Constellation.";
            else if (!P.Has("recall") && P.Got("first_upgrade") && P.PlayTime < 900 && Seen(zoom) < 14)
                h = zoom;
            else if (P.Has("recall") && P.Recalled == 0)
                h = pad ? "Press (X) to recall embers near the cursor and throw them again for free." : touch ? "Tap Recall, then tap the map to gather nearby embers back into your hand." : "Right-click to recall nearby embers into your hand. Throwing them again is free.";
            else if (P.Dowsers > 0 && P.Stats[(int)EK.Dowser].thrown == 0)
                h = pad ? "A dowsing crystal! Press D-pad down to pick the dowser, then throw it. It burrows toward the nearest relic."
                    : touch ? "A dowsing crystal! Tap the Dowser slot, then throw it. It burrows toward the nearest relic."
                    : "A dowsing crystal! Press 8 (or pick the Dowser slot) and throw it. It burrows toward the nearest relic.";
            else if (P.Seekers > 0 && !P.DawnFound && P.Stats[(int)EK.Seeker].thrown == 0)
                h = pad ? "A Dawnseeker! Pick it with LB or RB and throw it. Its path curves toward the hidden Dawnstone."
                    : touch ? "A Dawnseeker! Tap its slot and throw it. Its path curves toward the hidden Dawnstone."
                    : "A Dawnseeker! Press 9 (or pick its slot) and throw it. Its path curves toward the hidden Dawnstone.";
            else if (P.RelicPoints > 0 && P.RelicsFound <= 1 && currentPanel == null)
                h = pad ? "You have a relic point. Press View (Select) to open the Relics."
                    : touch ? "You have a relic point. Tap the key button to open the Relics."
                    : "You have a relic point. Press T or the key button to open the Relics.";
            else if (G.Sim.IceClusters.Count > 0 && G.World.Progress > 0.97 && Seen("lastice") < 20)
            {
                hintSeen["lastice"] = Seen("lastice") + dt;
                h = "The last ice is marked with arrows at the edge of the screen. Follow them to finish the thaw.";
            }
            if (h != null) hintSeen[h] = Seen(h) + dt;
            SetHint(h);
        }

        void SetHint(string h)
        {
            if (h == shownHint) return;
            shownHint = h;
            if (h == null) { hintLabel.style.opacity = 0; return; }
            hintLabel.text = h;
            hintLabel.style.opacity = 1;
        }
    }
}
