using System.Collections.Generic;
using Thawline.View;
using UnityEngine;
using UnityEngine.UIElements;

namespace Thawline.UI
{
    /// <summary>
    /// Automated layout and accessibility checks for whatever menu is on screen (run by -thawUiAudit):
    /// text drawn over other text, icons or buttons; text spilling out of its box or the screen; controls a
    /// keyboard or gamepad cannot reach with the arrows / D-pad.
    /// </summary>
    public sealed partial class UIRoot
    {
        struct Item
        {
            public VisualElement e;
            public Rect r;          // panel space
            public bool text;
            public string label;
        }

        static readonly string[] AuditSkip = { "pad-cursor", "radar", "compass", "backdrop", "vignette", "fps", "speed" };

        public List<string> Audit(out string summary)
        {
            var issues = new List<string>();
            var scopes = new List<VisualElement>();
            var nav = NavScope();
            if (nav != null) scopes.Add(nav);
            else if (loadingLayer.resolvedStyle.display != DisplayStyle.None) scopes.Add(loadingLayer);
            else { scopes.Add(hud); scopes.Add(overlay); }

            // anything drawn above the menu counts too (a layer stacked on top would cover it)
            var top = scopes[0];
            while (top.hierarchy.parent != null && top.hierarchy.parent != root) top = top.hierarchy.parent;
            for (int i = root.hierarchy.IndexOf(top) + 1; i < root.hierarchy.childCount; i++)
            {
                var layer = root.hierarchy[i];
                if (!scopes.Contains(layer) && layer.resolvedStyle.display != DisplayStyle.None && layer.childCount > 0) scopes.Add(layer);
            }
            var texts = new List<Item>();
            var solids = new List<Item>();  // icons and controls
            foreach (var s in scopes) Gather(s, texts, solids, issues);

            Rect screen = root.worldBound;
            Rect safe = new Rect(screen.x + safeInsets.x, screen.y + safeInsets.y, screen.width - safeInsets.x - safeInsets.z, screen.height - safeInsets.y - safeInsets.w);

            // text over text
            for (int i = 0; i < texts.Count; i++)
                for (int j = i + 1; j < texts.Count; j++)
                {
                    if (Related(texts[i].e, texts[j].e)) continue;
                    if (Overlap(texts[i].r, texts[j].r, out var o)) issues.Add($"TEXT OVERLAP {texts[i].label} x {texts[j].label} ({o.width:0}x{o.height:0}px)");
                }
            // text over icons and controls it does not belong to
            foreach (var t in texts)
                foreach (var s in solids)
                {
                    if (Related(t.e, s.e)) continue;
                    if (Overlap(t.r, s.r, out var o)) issues.Add($"TEXT ON {(s.text ? "CONTROL" : "ICON")} {t.label} x {s.label} ({o.width:0}x{o.height:0}px)");
                }
            // controls over controls
            for (int i = 0; i < solids.Count; i++)
                for (int j = i + 1; j < solids.Count; j++)
                {
                    if (!solids[i].text || !solids[j].text || Related(solids[i].e, solids[j].e)) continue;
                    if (Overlap(solids[i].r, solids[j].r, out var o)) issues.Add($"CONTROL OVERLAP {solids[i].label} x {solids[j].label} ({o.width:0}x{o.height:0}px)");
                }
            // a stack of menu buttons should read as one column: no button wider or narrower than its neighbours
            foreach (var s in scopes) CheckButtonColumns(s, issues);

            // off screen / under a notch
            foreach (var t in texts) if (!Inside(safe, t.r)) issues.Add($"OFFSCREEN text {t.label} at {RectStr(t.r)}");
            foreach (var s in solids) if (s.text && !Inside(safe, s.r)) issues.Add($"OFFSCREEN control {s.label} at {RectStr(s.r)}");

            // keyboard / gamepad reachability
            string focusName = "-";
            int navCount = 0;
            if (nav != null)
            {
                var list = new List<VisualElement>();
                CollectNav(nav, list);
                navCount = list.Count;
                var f = FocusedElement();
                var start = f != null && IsIn(f, nav) ? NavAncestor(f) : null;
                focusName = start != null ? Describe(start) : "NONE";
                if (list.Count > 0 && start == null) issues.Add("NO FOCUS: nothing is focused, so a gamepad has nowhere to start");
                if (start != null)
                {
                    var seen = new HashSet<VisualElement> { start };
                    var q = new Queue<VisualElement>();
                    q.Enqueue(start);
                    while (q.Count > 0)
                    {
                        var c = q.Dequeue();
                        for (int d = 0; d < 4; d++)
                        {
                            var n = FindNav(list, c, (NavDir)d);
                            if (n != null && seen.Add(n)) q.Enqueue(n);
                        }
                    }
                    foreach (var c in list) if (!seen.Contains(c)) issues.Add($"UNREACHABLE by arrows/D-pad: {Describe(c)}");
                }
                foreach (var c in list)
                {
                    var wb = c.worldBound;
                    if (wb.width < 40 || wb.height < 40) issues.Add($"SMALL TARGET {Describe(c)} {wb.width:0}x{wb.height:0}");
                }
            }
            summary = $"{texts.Count} texts, {solids.Count} icons/controls, {navCount} focusable, focus={focusName}";
            return issues;
        }

        static void CheckButtonColumns(VisualElement e, List<string> issues)
        {
            if (e.resolvedStyle.display == DisplayStyle.None) return;
            if (e.resolvedStyle.flexDirection == FlexDirection.Column)
            {
                float min = float.MaxValue, max = 0f;
                int n = 0;
                foreach (var c in e.Children())
                {
                    if (c is not Button || !c.ClassListContains("btn-big") || c.resolvedStyle.display == DisplayStyle.None) continue;
                    float w = c.worldBound.width;
                    min = Mathf.Min(min, w);
                    max = Mathf.Max(max, w);
                    n++;
                }
                if (n >= 3 && max - min > 3f) issues.Add($"UNEVEN BUTTONS in {Describe(e)}: widths {min:0} to {max:0}px");
            }
            foreach (var c in e.Children()) CheckButtonColumns(c, issues);
        }

        void Gather(VisualElement e, List<Item> texts, List<Item> solids, List<string> issues)
        {
            var rs = e.resolvedStyle;
            if (rs.display == DisplayStyle.None || rs.visibility == Visibility.Hidden || rs.opacity < 0.05f) return;
            foreach (var c in AuditSkip) if (e.ClassListContains(c)) return;
            if (e is Scroller || e is LinksElement) return;
            if (Visible(e, out var clip))
            {
                if (e is TextElement te && !string.IsNullOrWhiteSpace(te.text))
                {
                    var ink = Ink(te, issues);
                    if (ink.width > 0 && ink.Overlaps(clip))
                    {
                        if (!Inside(clip, ink) && !ClippedByScroll(te)) issues.Add($"CLIPPED text {TxtLabel(te)} at {RectStr(ink)} (visible {RectStr(clip)})");
                        texts.Add(new Item { e = te, r = Intersect(ink, clip), text = true, label = TxtLabel(te) });
                    }
                    if (rs.fontSize < 14f) issues.Add($"SMALL TEXT {TxtLabel(te)} {rs.fontSize:0}px");
                }
                bool control = IsNavigable(e) || e.userData is System.Action;
                var bg = rs.backgroundImage;
                bool icon = !control && (bg.texture != null || bg.sprite != null) && e.worldBound.width > 4;
                if ((control || icon) && e.worldBound.Overlaps(clip))
                    solids.Add(new Item { e = e, r = Intersect(e.worldBound, clip), text = control, label = Describe(e) });
            }
            for (int i = 0; i < e.hierarchy.childCount; i++) Gather(e.hierarchy[i], texts, solids, issues);
        }

        /// <summary>Effective visibility, and the visible rectangle after ancestors that clip (scroll views, overflow: hidden).</summary>
        bool Visible(VisualElement e, out Rect clip)
        {
            clip = root.worldBound;
            float op = 1f;
            for (var x = e; x != null && x != root; x = x.hierarchy.parent)
            {
                var rs = x.resolvedStyle;
                if (rs.display == DisplayStyle.None || rs.visibility == Visibility.Hidden) return false;
                op *= rs.opacity;
                if (x != e && Clips(x)) clip = Intersect(clip, x.worldBound);
            }
            return op > 0.08f && clip.width > 0 && clip.height > 0;
        }

        static bool Clips(VisualElement x) => x.ClassListContains("unity-scroll-view__content-viewport") || x.ClassListContains("bar") || x.ClassListContains("share")
            || x.ClassListContains("tslider-track") || x.style.overflow == Overflow.Hidden;

        static bool ClippedByScroll(VisualElement e)
        {
            for (var x = e.hierarchy.parent; x != null; x = x.hierarchy.parent)
            {
                if (x.ClassListContains("unity-scroll-view__content-viewport")) return true;
                if (Clips(x)) return false;
            }
            return false;
        }

        /// <summary>Where the glyphs actually land, from the measured text size and the text alignment.</summary>
        static Rect Ink(TextElement te, List<string> issues)
        {
            var cr = te.contentRect;
            if (float.IsNaN(cr.width) || cr.width <= 0 && cr.height <= 0) return default;
            var rs = te.resolvedStyle;
            bool wrap = rs.whiteSpace == WhiteSpace.Normal || rs.whiteSpace == WhiteSpace.PreWrap;
            Vector2 sz = wrap
                ? te.MeasureTextSize(te.text, cr.width + 2f, VisualElement.MeasureMode.AtMost, 0, VisualElement.MeasureMode.Undefined)
                : te.MeasureTextSize(te.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
            if (float.IsNaN(sz.x) || sz.x <= 0) return default;
            int a = (int)rs.unityTextAlign;
            float ax = (a % 3) * 0.5f, ay = (a / 3) * 0.5f;
            var r = new Rect(cr.x + (cr.width - sz.x) * ax, cr.y + (cr.height - sz.y) * ay, sz.x, sz.y);
            if (sz.x > cr.width + 2f) issues.Add($"TEXT TOO WIDE {TxtLabel(te)} needs {sz.x:0}px, has {cr.width:0}px");
            if (sz.y > cr.height + 3f) issues.Add($"TEXT TOO TALL {TxtLabel(te)} needs {sz.y:0}px, has {cr.height:0}px");
            return te.LocalToWorld(r);
        }

        static bool Related(VisualElement a, VisualElement b)
        {
            for (var x = a; x != null; x = x.hierarchy.parent) if (x == b) return true;
            for (var x = b; x != null; x = x.hierarchy.parent) if (x == a) return true;
            return false;
        }

        static bool Overlap(Rect a, Rect b, out Rect o)
        {
            o = Intersect(a, b);
            return o.width > 1.5f && o.height > 1.5f;
        }

        static Rect Intersect(Rect a, Rect b)
        {
            float x0 = Mathf.Max(a.xMin, b.xMin), y0 = Mathf.Max(a.yMin, b.yMin);
            float x1 = Mathf.Min(a.xMax, b.xMax), y1 = Mathf.Min(a.yMax, b.yMax);
            return x1 > x0 && y1 > y0 ? Rect.MinMaxRect(x0, y0, x1, y1) : new Rect(x0, y0, 0, 0);
        }

        static bool Inside(Rect outer, Rect r) => r.xMin >= outer.xMin - 1f && r.yMin >= outer.yMin - 1f && r.xMax <= outer.xMax + 1f && r.yMax <= outer.yMax + 1f;

        static string RectStr(Rect r) => $"({r.xMin:0},{r.yMin:0})-({r.xMax:0},{r.yMax:0})";

        static string TxtLabel(TextElement te)
        {
            string t = te.text.Replace("\n", " ");
            if (t.Length > 36) t = t.Substring(0, 34) + "..";
            return $"\"{t}\"";
        }

        static string Describe(VisualElement e)
        {
            if (e is TextElement te && !string.IsNullOrWhiteSpace(te.text)) return TxtLabel(te) + (string.IsNullOrEmpty(e.name) ? "" : "#" + e.name);
            if (!string.IsNullOrEmpty(e.name)) return "#" + e.name;
            foreach (var c in e.GetClasses()) return "." + c;
            return e.GetType().Name;
        }
    }
}
