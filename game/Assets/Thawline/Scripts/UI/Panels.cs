using System;
using System.Collections.Generic;
using Thawline.View;
using UnityEngine;
using UnityEngine.UIElements;

namespace Thawline.UI
{
    /// <summary>Draws the dotted constellation links behind the nodes.</summary>
    sealed class LinksElement : VisualElement
    {
        public struct Link { public Vector2 a, b; public Color color; public bool lit; public int child; }
        public readonly List<Link> Links = new List<Link>();

        public LinksElement()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        void Draw(MeshGenerationContext mgc)
        {
            var p = mgc.painter2D;
            foreach (var l in Links)
            {
                Vector2 d = l.b - l.a;
                float len = d.magnitude;
                if (len < 1) continue;
                Vector2 n = d / len;
                p.strokeColor = l.lit ? l.color : new Color(l.color.r, l.color.g, l.color.b, 0.28f);
                p.lineWidth = l.lit ? 3f : 2f;
                float dash = l.lit ? len : 6f, gap = l.lit ? 0f : 6f;
                for (float s = 0; s < len; s += dash + gap)
                {
                    p.BeginPath();
                    p.MoveTo(l.a + n * s);
                    p.LineTo(l.a + n * Mathf.Min(len, s + dash));
                    p.Stroke();
                }
            }
        }
    }

    public sealed partial class UIRoot
    {
        Action panelTick, panelClose, panelBack;
        VisualElement panelReturnFocus;

        /// <param name="back">Runs when the player closes the panel (Esc, (B), the X): used to return to the menu that opened it.</param>
        void OpenPanel(string id, Action<VisualElement> build, Action onClose = null, Action back = null, string focus = null)
        {
            var prev = FocusedElement();
            if (G.State == GameState.Title && prev != null && IsIn(prev, titleLayer)) panelReturnFocus = prev;
            CloseAll(false, false);
            G.RecallMode = false;
            var layer = K.Div(panelLayer, "layer", true);
            K.Div(layer, "backdrop", true);
            var safe = Safe(layer);
            var p = K.Div(safe, "panel col");
            detail = null;
            detailFlash = null;
            armedNode = null;
            build(p);
            if (detail != null) p.AddToClassList("panel-has-detail");
            K.IconBtn(safe, "close", Info, () => CloseAll(), "icon-btn close-btn");
            currentPanel = layer;
            currentPanelId = id;
            panelClose = onClose;
            panelBack = back;
            CoverBelow();
            G.Audio.UI("open");
            FocusSoon(layer, focus);
        }

        public void CloseAll() => CloseAll(true, true);

        void CloseAll(bool runBack, bool restore)
        {
            if (currentPanel == null) return;
            currentPanel.RemoveFromHierarchy();
            currentPanel = null;
            currentPanelId = null;
            panelTick = null;
            detail = null;
            detailFlash = null;
            CoverBelow();
            var c = panelClose;
            panelClose = null;
            c?.Invoke();
            var b = panelBack;
            panelBack = null;
            G.Audio.UI("close");
            if (runBack && b != null) { b(); return; }
            if (!restore) return;
            if (G.State == GameState.Title) RestoreFocus(panelReturnFocus, titleLayer);
            else FocusedElement()?.Blur();
            FlushQueued();
        }

        void TickPanel(float dt) => panelTick?.Invoke();

        /// <summary>Title, one-line subtitle and the currency pill shared by every tree panel.</summary>
        Label PanelHeader(VisualElement p, string title, string titleCls, string sub, string icon, Color iconColor, string unit, out VisualElement headRow)
        {
            K.Text(p, title, "panel-title " + titleCls, true);
            K.Text(p, sub, "panel-sub");
            headRow = K.Div(p, "head-row row");
            var pill = K.Div(headRow, "points-pill", true);
            pill.style.borderTopColor = pill.style.borderBottomColor = pill.style.borderLeftColor = pill.style.borderRightColor = new Color(iconColor.r, iconColor.g, iconColor.b, 0.55f);
            K.Icon(pill, icon, iconColor, "icon");
            var num = K.Text(pill, "0", "points-num", true);
            num.style.color = iconColor;
            K.Text(pill, unit, "points-unit");
            return num;
        }

        /// <summary>A vertical scroll area filling the rest of the panel (mouse wheel, touch drag, gamepad right stick).</summary>
        ScrollView ScrollBody(VisualElement p, string cls = "panel-scroll")
        {
            var sv = new ScrollView(ScrollViewMode.Vertical);
            foreach (var c in cls.Split(' ')) sv.AddToClassList(c);
            sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.verticalScrollerVisibility = ScrollerVisibility.Auto;
            sv.touchScrollBehavior = ScrollView.TouchScrollBehavior.Clamped;
            sv.mouseWheelScrollSize = 60f;
            p.Add(sv);
            return sv;
        }

        // ================================================================== node trees (shared)
        sealed class NodeView
        {
            public NodeDef def;
            public Button btn;
            public VisualElement icon, pips;
            public Label cost;
            public Vector2 pos;
            public Color color;
            public int shake;    // bumped by each "can't buy" shake, so a newer one takes over
        }

        VisualElement detail;    // fixed description box at the bottom of tree panels
        Label detailFlash;       // short message pinned to the box's top edge ("Lance unlocked!")
        int flashVersion;
        string detailHint;
        NodeView detailNode, armedNode;

        void MakeDetail(VisualElement p, string hint)
        {
            detail = K.Div(p, "detail glass", true);
            detailHint = hint;
            detailNode = null;
            ShowHint();
        }

        void ShowHint()
        {
            if (detail == null) return;
            detail.Clear();
            detailNode = null;
            bool pad = G.Input.LastDevice == Device.Gamepad;
            bool touch = G.Input.LastDevice == Device.Touch || Application.isMobilePlatform;
            string how = pad ? "Move to a star to read it. (A) buys it." : touch ? "Tap a star to read it. Tap it again to buy it." : "Hover a star to read it. Click it or press Space to buy it.";
            K.Text(detail, detailHint + "  " + how, "detail-hint");
            KeepFlash();
        }

        void KeepFlash()
        {
            if (detailFlash != null && detailFlash.parent != detail) detail.Add(detailFlash);
        }

        void DetailFlash(string text, Color c)
        {
            if (detail == null) return;
            if (detailFlash == null) detailFlash = K.Text(null, "", "detail-flash");
            detailFlash.text = text;
            detailFlash.style.color = c;
            detailFlash.style.borderTopColor = detailFlash.style.borderBottomColor = detailFlash.style.borderLeftColor = detailFlash.style.borderRightColor = new Color(c.r, c.g, c.b, 0.7f);
            KeepFlash();
            K.Show(detailFlash, true);
            int v = ++flashVersion;
            detailFlash.schedule.Execute(() => { if (v == flashVersion && detailFlash != null) K.Show(detailFlash, false); }).StartingIn(3200);
        }

        /// <summary>Fill the description box with anything that is not a star (relics, ember types, traits).</summary>
        void DetailInfo(string icon, Color c, string title, string desc, string stat = null, string value = null, Color? valueColor = null)
        {
            if (detail == null) return;
            detailNode = null;
            detail.Clear();
            K.Icon(detail, icon, c, "detail-icon");
            var mid = K.Div(detail, "col grow detail-mid");
            K.Text(mid, title, "tip-name", true).style.color = c;
            K.Text(mid, desc, "tip-desc");
            if (stat != null || value != null)
            {
                var right = K.Div(detail, "col detail-right");
                if (stat != null) K.Text(right, stat, "detail-stat");
                if (value != null)
                {
                    var l = K.Text(right, value, "tip-value");
                    if (valueColor.HasValue) l.style.color = valueColor.Value;
                }
            }
            KeepFlash();
        }

        List<NodeView> BuildNodes(VisualElement anchor, TreeKind tree, Func<NodeDef, Color> color)
        {
            var views = new List<NodeView>();
            foreach (var n in GameConfig.Nodes)
            {
                if (n.tree != tree) continue;
                var nv = new NodeView { def = n, color = color(n) };
                var b = new Button(() => OnNodeClicked(nv)) { text = "", name = n.id };
                b.AddToClassList("node");
                nv.icon = K.Icon(b, n.icon, nv.color, "node-icon");
                nv.pips = K.Div(b, "node-pips");
                for (int i = 0; i < n.max && n.max > 1; i++) K.Div(nv.pips, "pip");
                nv.cost = K.Text(b, "", "node-cost");
                b.RegisterCallback<PointerEnterEvent>(e => { if (e.pointerType == UnityEngine.UIElements.PointerType.mouse) { if (detailNode != nv) GameSounds.Hover(); ShowTip(nv); } });
                b.RegisterCallback<FocusInEvent>(_ => ShowTip(nv));
                nv.btn = b;
                anchor.Add(b);
                views.Add(nv);
            }
            return views;
        }

        /// <summary>Position the stars and rebuild the links between them (called whenever the panel is resized).</summary>
        static void PlaceNodes(List<NodeView> views, LinksElement links, Func<NodeDef, Vector2> place, int keepLinks)
        {
            var byId = new Dictionary<string, int>();
            for (int i = 0; i < views.Count; i++)
            {
                var nv = views[i];
                nv.pos = place(nv.def);
                nv.btn.style.left = nv.pos.x;
                nv.btn.style.top = nv.pos.y;
                byId[nv.def.id] = i;
            }
            if (links.Links.Count > keepLinks) links.Links.RemoveRange(keepLinks, links.Links.Count - keepLinks);
            for (int i = 0; i < views.Count; i++)
            {
                var nv = views[i];
                if (nv.def.parent != null && byId.TryGetValue(nv.def.parent, out int pi))
                    links.Links.Add(new LinksElement.Link { a = views[pi].pos, b = nv.pos, color = nv.color, child = i });
            }
            links.MarkDirtyRepaint();
        }

        // Touch has no hover: the first tap reads a star, the second buys it. Mouse and gamepad buy straight away.
        void OnNodeClicked(NodeView nv)
        {
            bool touch = G.Input.LastDevice == Device.Touch;
            if (touch && armedNode != nv) { armedNode = nv; ShowTip(nv); GameSounds.Hover(); return; }
            TryBuy(nv);
        }

        void RefreshNodes(List<NodeView> views, LinksElement links)
        {
            var P = G.P;
            foreach (var nv in views)
            {
                var n = nv.def;
                int L = P.Level(n);
                bool visible = P.NodeVisible(n);
                bool parentVisible = n.parent == null || P.NodeVisible(GameConfig.NodeById[n.parent]);
                K.Show(nv.btn, visible || parentVisible);
                Color c = nv.color;
                bool maxed = L >= n.max;
                bool can = P.CanBuy(n);
                bool avail = P.NodeAvailable(n);
                nv.btn.SetEnabled(visible);
                nv.btn.EnableInClassList("node-ready", visible && can);
                nv.btn.EnableInClassList("node-unknown", !visible);
                if (!visible)
                {
                    nv.btn.style.borderTopColor = nv.btn.style.borderBottomColor = nv.btn.style.borderLeftColor = nv.btn.style.borderRightColor = new Color(0.4f, 0.45f, 0.55f, 0.25f);
                    nv.btn.style.backgroundColor = new Color(0.03f, 0.05f, 0.1f, 0.7f);
                    nv.icon.style.unityBackgroundImageTintColor = new Color(0.4f, 0.45f, 0.55f, 0.25f);
                    K.SetText(nv.cost, "");
                    K.Show(nv.cost, false);
                    K.Show(nv.pips, false);
                    continue;
                }
                K.Show(nv.pips, true);
                Color border = maxed ? c : can ? Color.Lerp(c, Color.white, 0.35f) : L > 0 ? c * 0.8f : new Color(0.45f, 0.5f, 0.6f, 0.7f);
                nv.btn.style.borderTopColor = nv.btn.style.borderBottomColor = nv.btn.style.borderLeftColor = nv.btn.style.borderRightColor = border;
                nv.btn.style.backgroundColor = maxed ? new Color(c.r * 0.35f, c.g * 0.35f, c.b * 0.35f, 0.95f) : L > 0 ? new Color(c.r * 0.16f, c.g * 0.16f, c.b * 0.16f, 0.95f) : new Color(0.03f, 0.055f, 0.11f, 0.95f);
                nv.icon.style.unityBackgroundImageTintColor = (L > 0 || can) ? c : new Color(c.r * 0.5f, c.g * 0.5f, c.b * 0.5f, 0.8f);
                for (int i = 0; i < nv.pips.childCount; i++) nv.pips[i].EnableInClassList("pip-on", i < L);
                if (!maxed && avail)
                {
                    double cost = P.NodeCost(n);
                    K.SetText(nv.cost, n.tree == TreeKind.Dawn ? Fmt.N(cost) : cost.ToString());
                    K.Show(nv.cost, true);
                    // a dimmer ring and number when it's too expensive, but never a see-through badge
                    nv.cost.EnableInClassList("node-cost-poor", !can);
                }
                else K.Show(nv.cost, false);
            }
            if (links != null)
            {
                // a link is lit once its child star has a level
                for (int i = 0; i < links.Links.Count; i++)
                {
                    var l = links.Links[i];
                    if (l.child < 0 || l.child >= views.Count) continue;
                    l.lit = P.Level(views[l.child].def) > 0;
                    links.Links[i] = l;
                }
                links.MarkDirtyRepaint();
            }
            if (detailNode != null) ShowTip(detailNode);
        }

        void TryBuy(NodeView nv)
        {
            var n = nv.def;
            if (G.P.Buy(n))
            {
                G.Audio.Play(n.id.EndsWith("_unlock") || n.tree != TreeKind.Constellation ? "unlock" : "upgrade", 0.75f, 0.04f, 0.05f);
                nv.btn.style.scale = new Scale(new Vector3(1.3f, 1.3f, 1));
                nv.btn.schedule.Execute(() => nv.btn.style.scale = StyleKeyword.Null).StartingIn(120);
                if (n.id.EndsWith("_unlock"))
                {
                    int t = n.branch;
                    if (t >= 0 && t < GameConfig.EmberTypes) { G.Select(t); Toast($"{GameConfig.Embers[t].name} unlocked! Press {t + 1} to throw one.", K.TypeColor(t)); }
                }
                if (n.id == "recall") Toast("Recall unlocked: right-click (or R) gathers embers.", Info);
                if (n.id == "heatwave") Toast("Heatwave unlocked: press H.", Warn);
                if (n.id == "autothrow") Toast("Ember Stream: hold the throw to pour embers.", Gold);
                if (n.id == "wayfind" && G.P.Level(n) == 1) Toast("Wayfinding: idle embers drift toward ice.", Info);
                RebuildSlots();
                panelTick?.Invoke();
                ShowTip(nv);
            }
            else
            {
                G.Audio.UI("error");
                Shake(nv);
                int v = nv.shake;
                nv.cost.AddToClassList("node-cost-deny");
                nv.cost.schedule.Execute(() => { if (v == nv.shake) nv.cost.RemoveFromClassList("node-cost-deny"); }).StartingIn(600);
                DetailFlash(WhyNot(n), Warn);
            }
        }

        /// <summary>
        /// A quick side-to-side shake for a star that can't be bought. It moves the star's left edge: the star's translate
        /// is what centers it on its spot, and overwriting it made the star jump away and back.
        /// </summary>
        static void Shake(NodeView nv)
        {
            int v = ++nv.shake;
            float start = Time.unscaledTime;
            bool done = false;
            nv.btn.schedule.Execute(() =>
            {
                if (v != nv.shake) { done = true; return; }
                float t = Mathf.Clamp01((Time.unscaledTime - start) / 0.32f);
                nv.btn.style.left = nv.pos.x + 7f * Mathf.Sin(t * Mathf.PI * 6f) * (1f - t);
                if (t >= 1f) done = true;
            }).Every(16).Until(() => done);
        }

        /// <summary>Why a star can't be bought right now, in a few words.</summary>
        string WhyNot(NodeDef n)
        {
            var P = G.P;
            if (!P.NodeVisible(n)) return "Light the star before it first.";
            if (P.Level(n) >= n.max) return $"{n.name} is already fully lit.";
            if (!P.NodeAvailable(n))
            {
                if (n.tree == TreeKind.Dawn && !P.DawnFound) return "Find the Dawnstone first.";
                return $"Raise {GameConfig.NodeById[n.parent].name} to level {n.parentLevel} first.";
            }
            double have = n.tree == TreeKind.Constellation ? P.Points : n.tree == TreeKind.Relic ? P.RelicPoints : P.Drops;
            double need = System.Math.Ceiling(P.NodeCost(n) - have);
            string unit = n.tree == TreeKind.Constellation ? (need == 1 ? "aurora shard" : "aurora shards")
                : n.tree == TreeKind.Relic ? (need == 1 ? "relic point" : "relic points") : "drops";
            return $"You need {Fmt.N(need)} more {unit}.";
        }

        void ShowTip(NodeView nv)
        {
            if (detail == null) return;
            detailNode = nv;
            var n = nv.def;
            var P = G.P;
            var c = nv.color;
            detail.Clear();
            int L = P.Level(n);
            bool visible = P.NodeVisible(n);
            K.Icon(detail, visible ? n.icon : "lock", visible ? c : Muted, "detail-icon");
            var mid = K.Div(detail, "col grow detail-mid");
            if (!visible)
            {
                K.Text(mid, "Unknown star", "tip-name", true).style.color = Muted;
                K.Text(mid, "Light the star before it to reveal this one.", "tip-desc");
                KeepFlash();
                return;
            }
            var head = K.Div(mid, "row");
            K.Text(head, n.name, "tip-name", true).style.color = c;
            if (n.max > 1) K.Text(head, $"Level {L} / {n.max}", "tip-level");
            K.Text(mid, n.desc, "tip-desc");
            var right = K.Div(detail, "col detail-right");
            if (n.value != null)
            {
                string v = L < n.max ? $"{n.ValueText(L)}  »  {n.ValueText(L + 1)}" : n.ValueText(L);
                K.Text(right, n.stat, "detail-stat");
                K.Text(right, v, "tip-value");
            }
            if (L >= n.max) K.Text(right, "Maxed", "tip-cost gold");
            else if (!P.NodeAvailable(n))
            {
                var par = GameConfig.NodeById[n.parent];
                K.Text(right, $"Needs {par.name} level {n.parentLevel}", "tip-cost muted");
            }
            else
            {
                double cost = P.NodeCost(n);
                string unit = n.tree == TreeKind.Constellation ? (cost == 1 ? "aurora shard" : "aurora shards") : n.tree == TreeKind.Relic ? (cost == 1 ? "relic point" : "relic points") : "drops";
                var cl = K.Text(right, $"{Fmt.N(cost)} {unit}", "tip-cost");
                cl.style.color = P.CanBuy(n) ? Good : Warn;
                if (G.Input.LastDevice == Device.Touch && armedNode == nv && P.CanBuy(n)) K.Text(right, "Tap again to buy", "detail-stat");
            }
            KeepFlash();
        }

        // ================================================================== constellation
        public void OpenConstellation()
        {
            if (G.State != GameState.Playing) return;
            List<NodeView> views = null;
            LinksElement links = null;
            Label pts = null;
            VisualElement forgeRow = null;
            Button forge = null;
            Label forgeLabel = null;
            var heads = new VisualElement[8];
            int lastVersion = -1, lastPoints = -1;
            OpenPanel("constellation", p =>
            {
                pts = PanelHeader(p, "CONSTELLATION", "", "Spend aurora shards to light stars. Each column powers one kind of ember.",
                    "shard", ShardPink, "aurora shards", out var headRow);
                forgeRow = K.Div(headRow, "forge-row glass row", true);
                forgeLabel = K.Text(forgeRow, "", "forge-label");
                forge = K.Btn(forgeRow, "Forge", () =>
                {
                    if (G.P.BuyForge()) { G.Audio.Play("pickup_shard", 0.8f); Toast("+1 aurora shard (forged)", ShardPink); }
                    else G.Audio.UI("error");
                }, "btn btn-small btn-primary");

                var area = K.Div(p, "tree-area");
                var anchor = K.Div(area, "tree-anchor");
                links = new LinksElement();
                anchor.Add(links);
                for (int b = 0; b < 8; b++)
                {
                    var h = K.Div(anchor, "col-head");
                    string icon = b < GameConfig.EmberTypes ? GameConfig.Embers[b].icon : "sun";
                    K.Icon(h, icon, K.Branch(b), "icon");
                    var lbl = K.Text(h, GameConfig.BranchNames[b].ToUpperInvariant(), "branch-label");
                    lbl.style.color = K.Branch(b);
                    heads[b] = h;
                    links.Links.Add(new LinksElement.Link { color = K.Branch(b), child = -1 });
                }
                views = BuildNodes(anchor, TreeKind.Constellation, n => K.Branch(n.branch));
                MakeDetail(p, "Aurora shards are hidden in the ice.");

                // eight columns, one per branch; stars grow downward from each column's header. Sized to the space available.
                area.RegisterCallback<GeometryChangedEvent>(_ =>
                {
                    float W = area.layout.width, H = area.layout.height;
                    if (float.IsNaN(W) || W < 10 || H < 10) return;
                    float colW = Mathf.Clamp((W - 40f) / 8f, 130f, 215f);
                    float headY = 16f;
                    float node = Compact ? 56f : 66f;
                    float rowGap = Mathf.Clamp((H - headY - 14f - node * 0.5f - 20f) / 3.62f, node + 28f, 150f);
                    float sideW = colW * 0.46f;
                    for (int b = 0; b < 8; b++)
                    {
                        float x = (b - 3.5f) * colW;
                        heads[b].style.left = x;
                        heads[b].style.top = headY;
                        var l = links.Links[b];
                        l.a = new Vector2(x, headY + 16f);
                        l.b = new Vector2(x, headY + rowGap * 0.62f - node * 0.5f - 8f);
                        links.Links[b] = l;
                    }
                    PlaceNodes(views, links, n => new Vector2((n.branch - 3.5f) * colW + n.side * sideW, headY + rowGap * 0.62f + (n.along - 1f) * rowGap), 8);
                    lastVersion = -1;
                });
            });
            panelTick = () =>
            {
                var P = G.P;
                if (P.Version != lastVersion || P.Points != lastPoints)
                {
                    lastVersion = P.Version; lastPoints = P.Points;
                    RefreshNodes(views, links);
                    // header spokes light up with the branch's first star
                    for (int b = 0; b < 8; b++)
                    {
                        bool lit = false;
                        foreach (var nv in views) if (nv.def.branch == b && nv.def.parent == null) { lit = P.Level(nv.def) > 0; break; }
                        var l = links.Links[b]; l.lit = lit; links.Links[b] = l;
                        heads[b].style.opacity = lit ? 1f : 0.55f;
                    }
                    links.MarkDirtyRepaint();
                }
                K.SetText(pts, P.Points.ToString());
                bool forgeOn = P.DropsEarned > 250000 || P.ForgeBought > 0;
                K.Show(forgeRow, forgeOn);
                if (forgeOn)
                {
                    K.SetText(forgeLabel, $"Forge a shard from {Fmt.N(P.ForgePrice)} drops");
                    forge.SetEnabled(P.Drops >= P.ForgePrice);
                }
            };
            panelTick();
        }

        // ================================================================== relics + fusion
        int fuseHost = -1;

        public void OpenRelics()
        {
            if (G.State != GameState.Playing) return;
            List<NodeView> views = null;
            LinksElement links = null;
            Label pts = null;
            VisualElement fusionBox = null, gallery = null;
            int lastVersion = -1;
            fuseHost = -1;
            OpenPanel("relics", p =>
            {
                pts = PanelHeader(p, "RELICS", "gold", $"{G.P.RelicsFound} of {GameConfig.RelicCount} relics uncovered. Each grants a relic point and a Dawnseeker.",
                    "relic", Gold, "relic points", out _);
                var body = K.Div(p, "relic-body row");
                var treeBox = K.Div(body, "relic-tree glass");
                var anchor = K.Div(treeBox, "tree-anchor");
                links = new LinksElement();
                anchor.Add(links);
                views = BuildNodes(anchor, TreeKind.Relic, n => Gold);
                var fusion = K.Div(body, "glass fusion col", true);
                K.Text(fusion, "FUSION", "modal-kicker");
                K.Text(fusion, "Graft one ember's trait onto another. Fused embers cost a little more.", "fusion-desc");
                fusionBox = ScrollBody(fusion, "fusion-scroll");
                gallery = K.Div(p, "relic-gallery");
                MakeDetail(p, "Relics sleep inside the mural's pictures.");
                treeBox.RegisterCallback<GeometryChangedEvent>(_ =>
                {
                    float W = treeBox.layout.width, H = treeBox.layout.height;
                    if (float.IsNaN(W) || W < 10 || H < 10) return;
                    float edge = Compact ? 48f : 56f;
                    float yU = Mathf.Min(112f, (H - 2f * edge) / 3f);
                    float xU = Mathf.Min(118f, (W - 2f * edge) / 3.2f);
                    anchor.style.left = W * 0.5f;
                    anchor.style.top = edge + yU;
                    PlaceNodes(views, links, n => new Vector2(n.along * xU, -n.side * yU), 0);
                    lastVersion = -1;
                });
            });
            panelTick = () =>
            {
                var P = G.P;
                K.SetText(pts, P.RelicPoints.ToString());
                if (P.Version == lastVersion) return;
                lastVersion = P.Version;
                RefreshNodes(views, links);
                BuildFusion(fusionBox);
                BuildGallery(gallery);
            };
            panelTick();
        }

        void BuildFusion(VisualElement box)
        {
            var P = G.P;
            box.Clear();
            string[] roman = { "I", "II", "III" };
            for (int s = 0; s < 3; s++)
            {
                var row = K.Div(box, "fusion-slot", true);
                K.Text(row, roman[s], "fusion-num gold", true);
                if (s >= P.FusionSlots)
                {
                    K.Text(row, $"Locked. Buy Fusion {roman[s]} in the relic tree.", "muted fusion-note");
                    continue;
                }
                if (P.Fusion[s * 2] >= 0)
                {
                    int h = P.Fusion[s * 2], d = P.Fusion[s * 2 + 1];
                    Chip(row, GameConfig.Embers[h].icon, GameConfig.Embers[h].name, K.TypeColor(h));
                    K.Text(row, "gains", "muted fusion-gains");
                    int ti = Traits.ToIndex(GameConfig.Embers[d].trait);
                    Chip(row, GameConfig.Embers[d].icon, Traits.Names[ti], K.TypeColor(d));
                    continue;
                }
                int slot = s;
                var col = K.Div(row, "col grow");
                if (fuseHost < 0)
                {
                    K.Text(col, "Choose an ember to empower:", "fusion-note");
                    var tr = K.Div(col, "row wrap");
                    for (int t = 0; t < GameConfig.EmberTypes; t++)
                    {
                        if (!P.IsUnlocked(t)) continue;
                        int host = t;
                        TypeButton(tr, t, () => { fuseHost = host; BuildFusion(box); FocusSoon(box, null); },
                            "Choose it, then pick the trait it gains from another ember.");
                    }
                }
                else
                {
                    var hr = K.Div(col, "row");
                    Chip(hr, GameConfig.Embers[fuseHost].icon, GameConfig.Embers[fuseHost].name, K.TypeColor(fuseHost));
                    K.Text(hr, "will gain...", "muted fusion-gains");
                    K.Btn(hr, "Back", () => { fuseHost = -1; BuildFusion(box); FocusSoon(box, null); }, "btn btn-small");
                    var tr = K.Div(col, "row wrap");
                    for (int t = 0; t < GameConfig.EmberTypes; t++)
                    {
                        if (!P.CanFuse(slot, fuseHost, t)) continue;
                        int donor = t, host = fuseHost;
                        int ti = Traits.ToIndex(GameConfig.Embers[t].trait);
                        var b = K.Btn(tr, Traits.Names[ti], () =>
                        {
                            Confirm($"Give {GameConfig.Embers[host].name} the {Traits.Names[ti]} trait?",
                                Traits.Blurbs[ti] + " Fusion is permanent.", "Fuse", () =>
                                {
                                    if (P.Fuse(slot, host, donor))
                                    {
                                        G.Audio.Play("unlock", 0.8f);
                                        Toast($"{GameConfig.Embers[host].name} gained {Traits.Names[ti]}!", K.TypeColor(host));
                                        fuseHost = -1;
                                    }
                                });
                        }, "btn btn-small");
                        b.style.color = K.TypeColor(t);
                        var c = K.TypeColor(t);
                        b.RegisterCallback<PointerEnterEvent>(_ => DetailInfo(GameConfig.Embers[donor].icon, c, Traits.Names[ti], Traits.Blurbs[ti], "From the", GameConfig.Embers[donor].name, c));
                        b.RegisterCallback<FocusInEvent>(_ => DetailInfo(GameConfig.Embers[donor].icon, c, Traits.Names[ti], Traits.Blurbs[ti], "From the", GameConfig.Embers[donor].name, c));
                    }
                }
                break; // only the first open slot is interactive
            }
        }

        void Chip(VisualElement parent, string icon, string text, Color c)
        {
            var ch = K.Div(parent, "chip");
            ch.style.borderTopColor = ch.style.borderBottomColor = ch.style.borderLeftColor = ch.style.borderRightColor = c;
            K.Icon(ch, icon, c, "icon");
            K.Text(ch, text, "").style.color = c;
        }

        void TypeButton(VisualElement parent, int t, Action onClick, string desc)
        {
            Action act = () => { GameSounds.Click(); onClick(); };
            var b = new Button(act) { text = "", name = GameConfig.Embers[t].name, userData = act };
            b.AddToClassList("type-btn");
            var c = K.TypeColor(t);
            b.style.borderTopColor = b.style.borderBottomColor = b.style.borderLeftColor = b.style.borderRightColor = c;
            K.Icon(b, GameConfig.Embers[t].icon, c, "icon");
            b.RegisterCallback<PointerEnterEvent>(_ => DetailInfo(GameConfig.Embers[t].icon, c, GameConfig.Embers[t].name, desc));
            b.RegisterCallback<FocusInEvent>(_ => DetailInfo(GameConfig.Embers[t].icon, c, GameConfig.Embers[t].name, desc));
            parent.Add(b);
        }

        void BuildGallery(VisualElement gallery)
        {
            gallery.Clear();
            var P = G.P;
            for (int r = 0; r < GameConfig.RelicCount; r++)
            {
                int ri = r;
                bool got = r < P.RelicTaken.Length && P.RelicTaken[r];
                var tile = new Button(() => ShowRelicInfo(ri)) { text = "", name = "relic" + r };
                tile.AddToClassList("tile");
                if (got) tile.AddToClassList("tile-found");
                K.Icon(tile, got ? "relic" : "lock", got ? Gold : new Color(0.36f, 0.4f, 0.5f), "icon");
                tile.RegisterCallback<PointerEnterEvent>(_ => ShowRelicInfo(ri));
                tile.RegisterCallback<FocusInEvent>(_ => ShowRelicInfo(ri));
                gallery.Add(tile);
            }
        }

        void ShowRelicInfo(int r)
        {
            var P = G.P;
            bool got = r < P.RelicTaken.Length && P.RelicTaken[r];
            string where = r < G.World.RelicNames.Count ? G.World.RelicNames[r] : null;
            int item = G.World.RelicAt(r);
            if (got) DetailInfo("relic", Gold, GameConfig.RelicNames[item], GameConfig.RelicLore[item], where != null ? "Found near" : null, where, Gold);
            else DetailInfo("lock", Muted, $"Relic {r + 1}: still in the ice", "Most are buried in the mural's pictures. A dowser burrows straight toward the nearest one.");
        }

        // ================================================================== dawn
        public void OpenDawn()
        {
            if (G.State != GameState.Playing || !G.P.DawnFound) return;
            List<NodeView> views = null;
            LinksElement links = null;
            Label drops = null;
            int lastVersion = -1;
            double lastDrops = -1;
            OpenPanel("dawn", p =>
            {
                drops = PanelHeader(p, "DAWN", "gold", "The sun returns. Pour your drops into the day.", "drop", new Color(0.62f, 0.89f, 1f), "drops", out _);
                var area = K.Div(p, "tree-area");
                var anchor = K.Div(area, "tree-anchor");
                links = new LinksElement();
                anchor.Add(links);
                views = BuildNodes(anchor, TreeKind.Dawn, n => Gold);
                MakeDetail(p, "Dawn upgrades are paid in drops.");
                area.RegisterCallback<GeometryChangedEvent>(_ =>
                {
                    float W = area.layout.width, H = area.layout.height;
                    if (float.IsNaN(W) || W < 10 || H < 10) return;
                    float xU = Mathf.Min(160f, (W - 160f) / 3.4f);
                    float yU = Mathf.Min(118f, (H - 120f) / 2.9f);
                    anchor.style.top = 60f + yU;
                    PlaceNodes(views, links, n => new Vector2(n.along * xU, -n.side * yU), 0);
                    lastVersion = -1;
                });
            });
            panelTick = () =>
            {
                var P = G.P;
                K.SetText(drops, Fmt.N(P.Drops));
                if (P.Version == lastVersion && Math.Abs(P.Drops - lastDrops) < P.Drops * 0.01) return;
                lastVersion = P.Version; lastDrops = P.Drops;
                RefreshNodes(views, links);
            };
            panelTick();
        }

        // ================================================================== stats
        public void OpenStats(Action back = null)
        {
            if (G.P == null) return;
            OpenPanel("stats", p =>
            {
                var P = G.P;
                K.Text(p, "STATISTICS", "panel-title", true);
                K.Text(p, "Which embers are pulling their weight?", "panel-sub");
                var body = ScrollBody(p);
                var table = K.Div(body, "table glass col", true);
                var head = K.Div(table, "trow thead");
                K.Text(head, "Ember", "tcell-name");
                foreach (var h in new[] { "Owned", "Thrown", "Cells", "Damage", "Drops" }) K.Text(head, h, "tcell");
                K.Text(head, "Share of melting", "tcell tcell-share");
                long totalCells = 0;
                for (int t = 0; t < P.Stats.Length; t++) totalCells += P.Stats[t].cells;
                for (int t = 0; t < GameConfig.EmberTypes + 3; t++)
                {
                    if (t == (int)EK.Spark) continue;
                    var s = P.Stats[t];
                    bool special = t >= GameConfig.EmberTypes;
                    if (!special && !P.IsUnlocked(t)) continue;
                    if (special && s.thrown == 0 && s.cells == 0) continue;
                    var row = K.Div(table, "trow");
                    var nc = K.Div(row, "tcell-name");
                    string icon = special ? (t == (int)EK.Dowser ? "dowser" : "seeker") : GameConfig.Embers[t].icon;
                    string name = special ? GameConfig.SpecialNames[t - GameConfig.EmberTypes] : GameConfig.Embers[t].name;
                    K.Icon(nc, icon, K.TypeColor(t), "icon").style.marginRight = 10;
                    K.Text(nc, name, "").style.color = K.TypeColor(t);
                    K.Text(row, special ? "-" : Fmt.N(P.Owned[t]), "tcell");
                    K.Text(row, Fmt.N(s.thrown), "tcell");
                    K.Text(row, Fmt.N(s.cells), "tcell");
                    K.Text(row, Fmt.N(s.damage), "tcell");
                    K.Text(row, Fmt.N(s.drops), "tcell");
                    var share = K.Div(row, "share");
                    var fill = K.Div(share, "share-fill");
                    fill.style.width = Length.Percent(totalCells > 0 ? 100f * s.cells / totalCells : 0);
                    fill.style.backgroundColor = K.TypeColor(t);
                }
                var totals = K.Div(body, "totals");
                Total(totals, Fmt.Time(P.PlayTime), "Time thawing");
                Total(totals, Fmt.N(G.World.Destroyed), "Cells melted");
                Total(totals, Fmt.N(P.DropsEarned), "Drops earned");
                Total(totals, Fmt.N(P.TotalThrown), "Embers thrown");
                Total(totals, $"{P.ShardsCollected} / {G.World.TotalShards}", "Aurora shards");
                Total(totals, $"{P.RelicsFound} / {GameConfig.RelicCount}", "Relics");
                Total(totals, Fmt.N(P.BestMeltPerSec), "Best cells per second");
                Total(totals, P.DawnFound ? Fmt.Time(P.DawnFoundAt) : "not yet", "Dawnstone found");
            }, back: back);
        }

        void Total(VisualElement parent, string v, string k)
        {
            var t = K.Div(parent, "total");
            K.Text(t, v, "total-v", true);
            K.Text(t, k, "total-k");
        }

        // ================================================================== achievements
        public void OpenAchievements(Action back = null)
        {
            OpenPanel("achievements", p =>
            {
                var P = G.P;
                int got = P != null ? P.AchievedCount : 0;
                K.Text(p, "ACHIEVEMENTS", "panel-title gold", true);
                K.Text(p, $"{got} of {GameConfig.Achievements.Count} unlocked", "panel-sub");
                var body = ScrollBody(p);
                var grid = K.Div(body, "ach-grid");
                foreach (var a in GameConfig.Achievements)
                {
                    bool done = P != null && P.Achieved[a.index];
                    var card = K.Div(grid, done ? "ach-card ach-card-done" : "ach-card", true);
                    card.focusable = true;
                    card.tabIndex = 0;
                    card.name = a.id;
                    K.Icon(card, a.icon, done ? Gold : new Color(0.4f, 0.45f, 0.55f), "icon");
                    var c = K.Div(card, "col grow");
                    K.Text(c, a.hidden && !done ? "Secret" : a.name, "ach-name ach-card-name", true);
                    K.Text(c, a.hidden && !done ? "Keep playing to discover this one." : a.desc, "ach-desc");
                    if (done) K.Text(c, Fmt.Time(P.AchievedAt[a.index]), "ach-title");
                }
            }, back: back);
        }
    }
}
