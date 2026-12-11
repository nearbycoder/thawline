using System;
using System.Collections.Generic;
using Thawline.View;
using UnityEngine;
using UnityEngine.UIElements;

namespace Thawline.UI
{
    /// <summary>
    /// Directional focus for keyboard arrows, the D-pad and the left stick. UI Toolkit's default focus ring walks the
    /// tree in order, which feels random in grids like the Constellation; this picks the nearest control in the pressed
    /// direction inside the active menu instead. Sliders and steppers keep left/right for themselves.
    /// </summary>
    public sealed partial class UIRoot
    {
        public enum NavDir { Left, Up, Right, Down }

        readonly List<VisualElement> navList = new List<VisualElement>();
        VisualElement padHover;
        bool keyNav;            // focus last moved with the arrow keys or a gamepad, not by pointing with the mouse
        Vector2 lastPointer;

        void InstallNav()
        {
            var vt = root.panel.visualTree;
            vt.RegisterCallback<NavigationMoveEvent>(OnNavMove, TrickleDown.TrickleDown);
            // a mouse hovering a control also focuses it, so there is only ever one highlighted control
            vt.RegisterCallback<PointerOverEvent>(e =>
            {
                if (e.pointerType != UnityEngine.UIElements.PointerType.mouse) return;
                var scope = NavScope();
                var t = e.target as VisualElement;
                if (scope == null || t == null || !IsIn(t, scope)) return;
                var n = NavAncestor(t);
                if (n != null && n != FocusedElement() && NavOk(n)) n.Focus();
            }, TrickleDown.TrickleDown);
        }

        /// <summary>The menu that currently owns focus: modal, then panel, then the title screen. Null during play.</summary>
        public VisualElement NavScope()
        {
            if (currentModal != null) return currentModal;
            if (currentPanel != null) return currentPanel;
            if (G != null && G.State == GameState.Title && titleLayer.resolvedStyle.display != DisplayStyle.None) return titleLayer;
            return null;
        }

        public VisualElement FocusedElement() => root?.panel?.focusController?.focusedElement as VisualElement;

        static bool IsIn(VisualElement e, VisualElement scope)
        {
            for (var x = e; x != null; x = x.hierarchy.parent) if (x == scope) return true;
            return false;
        }

        static bool IsNavigable(VisualElement e) => e.focusable && e.tabIndex >= 0 && !e.ClassListContains("nav-skip") && !(e is Scroller);

        static VisualElement NavAncestor(VisualElement e)
        {
            for (var x = e; x != null; x = x.hierarchy.parent) if (IsNavigable(x) && !InsideScroller(x)) return x;
            return null;
        }

        static bool InsideScroller(VisualElement e)
        {
            for (var x = e.hierarchy.parent; x != null; x = x.hierarchy.parent) if (x is Scroller) return true;
            return false;
        }

        /// <summary>Visible, enabled and not faded out.</summary>
        public static bool NavOk(VisualElement e)
        {
            if (e == null || e.panel == null || !e.enabledInHierarchy || !e.canGrabFocus) return false;
            float op = 1f;
            for (var x = e; x != null; x = x.hierarchy.parent)
            {
                var rs = x.resolvedStyle;
                if (rs.display == DisplayStyle.None || rs.visibility == Visibility.Hidden) return false;
                op *= rs.opacity;
            }
            var wb = e.worldBound;
            return op > 0.2f && wb.width > 1 && wb.height > 1 && !float.IsNaN(wb.x);
        }

        public static void CollectNav(VisualElement scope, List<VisualElement> into)
        {
            into.Clear();
            Walk(scope, into);
        }

        static void Walk(VisualElement e, List<VisualElement> into)
        {
            if (e.resolvedStyle.display == DisplayStyle.None || e is Scroller || e.ClassListContains("nav-skip")) return;
            if (IsNavigable(e) && NavOk(e)) { into.Add(e); return; }
            for (int i = 0; i < e.hierarchy.childCount; i++) Walk(e.hierarchy[i], into);
        }

        /// <summary>Nearest candidate in a direction. Candidates sharing a lane (overlapping rows or columns) win.</summary>
        public static VisualElement FindNav(List<VisualElement> cands, VisualElement from, NavDir d)
        {
            Rect a = from.worldBound;
            Vector2 ac = a.center;
            VisualElement best = null;
            float bestScore = float.MaxValue;
            foreach (var c in cands)
            {
                if (c == from) continue;
                Rect b = c.worldBound;
                Vector2 bc = b.center;
                float primary, secondary, overlap;
                switch (d)
                {
                    case NavDir.Right:
                        if (bc.x <= ac.x + 1f) continue;
                        primary = b.xMin - a.xMax; secondary = Mathf.Abs(bc.y - ac.y);
                        overlap = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
                        break;
                    case NavDir.Left:
                        if (bc.x >= ac.x - 1f) continue;
                        primary = a.xMin - b.xMax; secondary = Mathf.Abs(bc.y - ac.y);
                        overlap = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
                        break;
                    case NavDir.Down:
                        if (bc.y <= ac.y + 1f) continue;
                        primary = b.yMin - a.yMax; secondary = Mathf.Abs(bc.x - ac.x);
                        overlap = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
                        break;
                    default:
                        if (bc.y >= ac.y - 1f) continue;
                        primary = a.yMin - b.yMax; secondary = Mathf.Abs(bc.x - ac.x);
                        overlap = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
                        break;
                }
                primary = Mathf.Max(0f, primary);
                float score = overlap > 0f ? primary + secondary * 0.3f : primary + 60f + secondary * 2f;
                if (score < bestScore) { bestScore = score; best = c; }
            }
            return best;
        }

        static int ReadingOrder(VisualElement a, VisualElement b)
        {
            Rect ra = a.worldBound, rb = b.worldBound;
            if (Mathf.Abs(ra.center.y - rb.center.y) > Mathf.Min(ra.height, rb.height) * 0.5f) return ra.center.y.CompareTo(rb.center.y);
            return ra.center.x.CompareTo(rb.center.x);
        }

        void OnNavMove(NavigationMoveEvent e)
        {
            var scope = NavScope();
            if (scope == null)
            {
                // during play the arrows, WASD and the stick drive the camera and cursor, never UI focus
                IgnoreNav(e);
                FocusedElement()?.Blur();
                return;
            }
            var cur = FocusedElement();
            cur = cur != null && IsIn(cur, scope) ? NavAncestor(cur) : null;
            if (cur == null || !NavOk(cur))
            {
                FocusDefault(scope, null);
                IgnoreNav(e);
                return;
            }
            var dir = e.direction;
            if ((dir == NavigationMoveEvent.Direction.Left || dir == NavigationMoveEvent.Direction.Right) && cur.ClassListContains("nav-lr"))
            {
                int s = dir == NavigationMoveEvent.Direction.Right ? 1 : -1;
                if (cur is ThawSlider ts) ts.Step(s);
                else if (cur is Stepper st) st.Step(s);
                IgnoreNav(e);
                return;
            }
            CollectNav(scope, navList);
            VisualElement next = null;
            if (dir == NavigationMoveEvent.Direction.Next || dir == NavigationMoveEvent.Direction.Previous)
            {
                navList.Sort(ReadingOrder);
                int i = navList.IndexOf(cur);
                if (navList.Count > 0) next = navList[(i + (dir == NavigationMoveEvent.Direction.Next ? 1 : -1) + navList.Count) % navList.Count];
            }
            else
            {
                var nd = dir == NavigationMoveEvent.Direction.Left ? NavDir.Left : dir == NavigationMoveEvent.Direction.Right ? NavDir.Right
                    : dir == NavigationMoveEvent.Direction.Up ? NavDir.Up : NavDir.Down;
                next = FindNav(navList, cur, nd);
                if (next == null && (nd == NavDir.Up || nd == NavDir.Down)) ScrollScope(scope, nd == NavDir.Down ? 0.45f : -0.45f);
            }
            if (next != null && next != cur)
            {
                next.Focus();
                Reveal(next);
                GameSounds.Hover();
            }
            IgnoreNav(e);
        }

        void IgnoreNav(EventBase e)
        {
            e.StopPropagation();
            root.panel?.focusController?.IgnoreEvent(e);
        }

        /// <summary>Scroll the element into view if it sits in a scroll view.</summary>
        static void Reveal(VisualElement e)
        {
            if (e == null) return;
            var sv = e.GetFirstAncestorOfType<ScrollView>();
            sv?.ScrollTo(e);
        }

        /// <summary>Scroll the active menu's main scroll view by a fraction of its height (gamepad right stick, or a D-pad push with nowhere to go).</summary>
        public void ScrollScope(VisualElement scope, float pages)
        {
            var sv = scope?.Q<ScrollView>(className: "panel-scroll") ?? scope?.Q<ScrollView>();
            if (sv == null) return;
            float h = sv.contentViewport.layout.height;
            float max = Mathf.Max(0, sv.contentContainer.layout.height - h);
            if (float.IsNaN(h) || max <= 0) return;
            var o = sv.scrollOffset;
            o.y = Mathf.Clamp(o.y + pages * h, 0, max);
            sv.scrollOffset = o;
        }

        public void ScrollActive(float pages) => ScrollScope(NavScope(), pages);

        /// <summary>Focus the menu's preferred control: a named one, then .nav-default, then the first in reading order.</summary>
        void FocusDefault(VisualElement scope, string name)
        {
            if (scope == null || scope.panel == null) return;
            VisualElement f = null;
            if (name != null) f = NavAncestor(scope.Q<VisualElement>(name));
            if (f == null || !NavOk(f)) f = scope.Q<VisualElement>(className: "nav-default");
            if (f == null || !NavOk(f)) f = scope.Q<VisualElement>(className: "node-ready");
            if (f == null || !NavOk(f)) f = scope.Query<VisualElement>(className: "node").Where(NavOk).First();
            if (f == null || !NavOk(f))
            {
                CollectNav(scope, navList);
                f = null;
                foreach (var c in navList) if (!c.ClassListContains("close-btn")) { if (f == null || ReadingOrder(c, f) < 0) f = c; }
                if (f == null && navList.Count > 0) f = navList[0];
            }
            if (f != null) { f.Focus(); Reveal(f); }
        }

        void FocusSoon(VisualElement scope, string name)
        {
            scope.schedule.Execute(() => FocusDefault(scope, name)).StartingIn(40);
        }

        void RestoreFocus(VisualElement target, VisualElement fallbackScope)
        {
            var f = FocusedElement();
            if (target != null && target.panel != null)
            {
                target.schedule.Execute(() => { if (NavOk(target)) target.Focus(); else if (fallbackScope != null) FocusDefault(fallbackScope, null); }).StartingIn(30);
                return;
            }
            if (fallbackScope != null) { FocusSoon(fallbackScope, null); return; }
            f?.Blur();
        }

        /// <summary>Keep a gamepad or keyboard user from getting stranded with nothing focused inside a menu.</summary>
        void TickNav(Intent it)
        {
            if (it.navKey || it.device == Device.Gamepad) keyNav = true;
            else if ((it.pointer - lastPointer).sqrMagnitude > 4f) keyNav = false;
            lastPointer = it.pointer;
            var scope = NavScope();
            if (scope == null)
            {
                var f = FocusedElement();
                if (f != null && G.State == GameState.Playing) f.Blur();
                return;
            }
            bool wantsFocus = it.device == Device.Gamepad || it.navKey;
            if (!wantsFocus) return;
            var cur = FocusedElement();
            if (cur == null || !IsIn(cur, scope) || !NavOk(cur)) FocusDefault(scope, null);
        }

        // ------------------------------------------------------------------ gamepad cursor over the HUD
        static VisualElement ActionAncestor(VisualElement e)
        {
            for (var x = e; x != null; x = x.hierarchy.parent)
            {
                if (x.userData is Action && x.enabledInHierarchy && x.resolvedStyle.display != DisplayStyle.None) return x;
            }
            return null;
        }

        VisualElement PickAt(Vector2 screen)
        {
            if (root?.panel == null) return null;
            var p = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(screen.x, Screen.height - screen.y));
            return root.panel.Pick(p);
        }

        public string PickName(Vector2 screen)
        {
            var e = PickAt(screen);
            return e == null ? "nothing" : Describe(e);
        }

        /// <summary>(A) with the gamepad cursor over a HUD button presses it.</summary>
        public bool PadClick(Vector2 screen)
        {
            var a = ActionAncestor(PickAt(screen));
            if (a == null) return false;
            (a.userData as Action)?.Invoke();
            return true;
        }

        /// <summary>
        /// Space presses whatever the mouse cursor is on: a control in the open menu or, during play, a HUD button.
        /// Someone moving through a menu with the arrow keys gets the focused control instead, like Enter.
        /// Returns false when there was nothing to press, so Space can throw an ember instead.
        /// </summary>
        public bool SpacePress(Vector2 screen)
        {
            var scope = NavScope();
            if (scope == null) return PadClick(screen);
            var under = PickAt(screen);
            var target = under != null && IsIn(under, scope) ? NavAncestor(under) : null;
            if (target == null || !NavOk(target))
            {
                if (!keyNav) return false;
                var f = FocusedElement();
                target = f != null && IsIn(f, scope) ? NavAncestor(f) : null;
                if (target == null || !NavOk(target)) return false;
            }
            if (target != FocusedElement()) target.Focus();
            // the same event Enter sends, so every control reacts to Space exactly as it does to Enter
            using (var e = NavigationSubmitEvent.GetPooled())
            {
                e.target = target;
                target.SendEvent(e);
            }
            return true;
        }

        void TickPadHover(bool show, Vector2 screen)
        {
            var h = show ? ActionAncestor(PickAt(screen)) : null;
            if (h == padHover) return;
            padHover?.RemoveFromClassList("pad-hover");
            padHover = h;
            if (h != null) { h.AddToClassList("pad-hover"); GameSounds.Hover(); }
        }
    }
}
