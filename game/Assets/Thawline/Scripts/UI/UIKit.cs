using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Thawline.UI
{
    /// <summary>Tiny helpers for building UI Toolkit trees in code.</summary>
    public static class K
    {
        public static Font Regular, Bold;
        static readonly Dictionary<string, Texture2D> icons = new Dictionary<string, Texture2D>();

        public static VisualElement Div(VisualElement parent, string cls = null, bool pick = false)
        {
            var e = new VisualElement();
            if (!string.IsNullOrEmpty(cls)) foreach (var c in cls.Split(' ')) e.AddToClassList(c);
            e.pickingMode = pick ? PickingMode.Position : PickingMode.Ignore;
            parent?.Add(e);
            return e;
        }

        public static Label Text(VisualElement parent, string text, string cls = null, bool bold = false)
        {
            var l = new Label(text);
            if (!string.IsNullOrEmpty(cls)) foreach (var c in cls.Split(' ')) l.AddToClassList(c);
            l.pickingMode = PickingMode.Ignore;
            if (bold) SetBold(l);
            parent?.Add(l);
            return l;
        }

        // Buttons keep their action in userData too, so the gamepad cursor can press them (see UIRoot.PadClick).
        public static Button Btn(VisualElement parent, string text, Action onClick, string cls = "btn")
        {
            Action act = () => { GameSounds.Click(); onClick?.Invoke(); };
            var b = new Button(act) { text = text, name = text, userData = act };
            foreach (var c in cls.Split(' ')) b.AddToClassList(c);
            b.RegisterCallback<PointerEnterEvent>(_ => GameSounds.Hover());
            parent?.Add(b);
            return b;
        }

        public static Button IconBtn(VisualElement parent, string icon, Color tint, Action onClick, string cls = "icon-btn")
        {
            Action act = () => { GameSounds.Click(); onClick?.Invoke(); };
            var b = new Button(act) { name = icon, userData = act };
            foreach (var c in cls.Split(' ')) b.AddToClassList(c);
            b.text = "";
            Icon(b, icon, tint, "icon");
            b.RegisterCallback<PointerEnterEvent>(_ => GameSounds.Hover());
            parent?.Add(b);
            return b;
        }

        public static VisualElement Icon(VisualElement parent, string name, Color tint, string cls = "icon")
        {
            var e = Div(parent, cls);
            SetIcon(e, name, tint);
            return e;
        }

        public static void SetIcon(VisualElement e, string name, Color tint)
        {
            var tex = GetIcon(name);
            e.style.backgroundImage = tex != null ? new StyleBackground(tex) : new StyleBackground(StyleKeyword.None);
            e.style.unityBackgroundImageTintColor = tint;
            if (tex == null)
            {
                e.style.backgroundColor = new Color(tint.r, tint.g, tint.b, 0.9f);
                e.style.borderTopLeftRadius = e.style.borderTopRightRadius = e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = 999;
                e.style.scale = new Scale(new Vector3(0.6f, 0.6f, 1));
            }
            else
            {
                e.style.backgroundColor = StyleKeyword.Null;
                e.style.scale = StyleKeyword.Null;
            }
        }

        static readonly Dictionary<string, string> alias = new Dictionary<string, string>
        {
            { "splinter", "shard" }, { "thrift", "drop" }, { "bore", "width" }, { "reach", "radius" }, { "trail", "speed" },
            { "salt", "brine" }, { "drops", "drop" }, { "stream", "autothrow" }, { "autorecall", "magnet" }, { "sight", "eye" },
            { "cursor", "seeker" }, { "gravity", "magnet" }, { "flare", "nova" }, { "forge", "heat" }, { "spectrum", "star" },
            { "points", "shard" }, { "shardpt", "shard" }, { "wayfind", "seeker" },
        };

        public static Texture2D GetIcon(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (icons.TryGetValue(name, out var t)) return t;
            string file = alias.TryGetValue(name, out var a) ? a : name;
            t = Resources.Load<Texture2D>("UI/Icons/" + file);
            if (t == null && file != name) t = Resources.Load<Texture2D>("UI/Icons/" + name);
            icons[name] = t;
            return t;
        }

        static readonly string[] PixelClasses = { "pixel", "panel-title", "caps", "modal-kicker", "ach-title", "branch-label" };

        public static void SetBold(VisualElement e)
        {
            // labels with their own font in the stylesheet keep it
            foreach (var c in PixelClasses) if (e.ClassListContains(c)) return;
            if (Bold != null) e.style.unityFontDefinition = FontDefinition.FromFont(Bold);
        }

        public static void Show(VisualElement e, bool on)
        {
            if (e == null) return;
            var d = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (e.style.display != d) e.style.display = d;
        }

        public static void SetText(Label l, string s)
        {
            if (l != null && l.text != s) l.text = s;
        }

        public static Color Lin(Color32 c) => c;

        public static Color TypeColor(int t)
        {
            var c = (Color)Palette.Ember[Mathf.Clamp(t, 0, Palette.Ember.Length - 1)];
            return c;
        }

        public static Color Branch(int b)
        {
            if (b >= 0 && b < GameConfig.EmberTypes) return TypeColor(b);
            if (b == 7) return new Color(0.75f, 0.92f, 1f);
            return new Color(1f, 0.84f, 0.48f);
        }
    }

    /// <summary>
    /// A 0..1 slider drawn in the game's style. Drag or tap with mouse/touch; left/right (keyboard, D-pad, stick) step it by 10%.
    /// </summary>
    public sealed class ThawSlider : VisualElement
    {
        readonly VisualElement fill, knob;
        public float Value { get; private set; } = -1f;
        public Action<float> Changed;
        int pointer = -1;
        const float Pad = 15f;

        public ThawSlider(float v)
        {
            AddToClassList("tslider");
            AddToClassList("nav-lr");
            focusable = true;
            tabIndex = 0;
            pickingMode = PickingMode.Position;
            var track = K.Div(this, "tslider-track");
            fill = K.Div(track, "tslider-fill");
            knob = K.Div(this, "tslider-knob");
            RegisterCallback<PointerDownEvent>(e =>
            {
                pointer = e.pointerId;
                this.CapturePointer(e.pointerId);
                SetFromX(e.localPosition.x);
                Focus();
                e.StopPropagation();
            });
            RegisterCallback<PointerMoveEvent>(e => { if (e.pointerId == pointer && this.HasPointerCapture(pointer)) SetFromX(e.localPosition.x); });
            RegisterCallback<PointerUpEvent>(e => { if (e.pointerId == pointer) { this.ReleasePointer(pointer); pointer = -1; } });
            RegisterCallback<GeometryChangedEvent>(_ => Sync());
            SetValue(v, false);
        }

        public void SetValue(float v, bool notify)
        {
            v = Mathf.Clamp01(v);
            if (Mathf.Abs(v - Value) < 0.0001f) return;
            Value = v;
            Sync();
            if (notify) Changed?.Invoke(v);
        }

        /// <summary>Keyboard / gamepad step.</summary>
        public void Step(int dir)
        {
            SetValue(Mathf.Round((Value + dir * 0.1f) * 10f) / 10f, true);
            GameSounds.Hover();
        }

        void SetFromX(float x)
        {
            float w = layout.width - 2 * Pad;
            if (w > 1) SetValue((x - Pad) / w, true);
        }

        void Sync()
        {
            fill.style.width = Length.Percent(Value * 100f);
            float w = layout.width;
            if (!float.IsNaN(w) && w > 2 * Pad) knob.style.left = Pad + Value * (w - 2 * Pad);
        }
    }

    /// <summary>‹ value › picker. Left/right on the focused stepper or a tap on either arrow changes it.</summary>
    public sealed class Stepper : VisualElement
    {
        readonly Label value;
        readonly Func<int, string> label;
        readonly int count;
        public int Index { get; private set; }
        public Action<int> Changed;

        public Stepper(int count, int index, Func<int, string> label)
        {
            this.count = count;
            this.label = label;
            AddToClassList("stepper");
            AddToClassList("nav-lr");
            focusable = true;
            tabIndex = 0;
            pickingMode = PickingMode.Position;
            var l = new Button(() => Step(-1)) { text = "‹", focusable = false };
            l.AddToClassList("stepper-arrow");
            Add(l);
            value = K.Text(this, "", "stepper-value");
            var r = new Button(() => Step(1)) { text = "›", focusable = false };
            r.AddToClassList("stepper-arrow");
            Add(r);
            Index = Mathf.Clamp(index, 0, count - 1);
            value.text = label(Index);
        }

        public void Step(int dir)
        {
            int i = Mathf.Clamp(Index + dir, 0, count - 1);
            if (i == Index) { GameSounds.Play?.Invoke("error"); return; }
            Index = i;
            value.text = label(i);
            GameSounds.Click();
            Changed?.Invoke(i);
        }
    }

    public static class Fmt
    {
        static readonly string[] suffix = { "", "K", "M", "B", "T", "Qa", "Qi" };

        public static string N(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "∞";
            double a = Math.Abs(v);
            if (a < 1e6) return Math.Floor(v).ToString("N0");
            int i = 0;
            while (a >= 1000 && i < suffix.Length - 1) { a /= 1000; v /= 1000; i++; }
            // 999.7M would print as "1000M": show it as 1B instead
            if (a >= 999.5 && i < suffix.Length - 1) { a /= 1000; v /= 1000; i++; }
            return (a >= 100 ? v.ToString("0") : a >= 10 ? v.ToString("0.#") : v.ToString("0.##")) + suffix[i];
        }

        public static string Time(double s)
        {
            if (s < 0) return "--";
            int t = (int)s;
            return t >= 3600 ? $"{t / 3600}:{t / 60 % 60:00}:{t % 60:00}" : $"{t / 60}:{t % 60:00}";
        }

        /// <summary>Rounds down, so it never claims 100% while any ice is left.</summary>
        public static string Pct(double f)
        {
            double p = f * 100;
            if (p >= 100) return "100%";
            return p < 10 ? (Math.Floor(p * 100) / 100).ToString("0.00") + "%" : (Math.Floor(p * 10) / 10).ToString("0.0") + "%";
        }
    }

    /// <summary>Static access to UI sounds so helpers do not need a reference.</summary>
    public static class GameSounds
    {
        public static Action<string> Play;
        static float lastHover;
        public static void Click() => Play?.Invoke("click");
        public static void Hover()
        {
            if (Time.unscaledTime - lastHover < 0.06f) return;
            lastHover = Time.unscaledTime;
            Play?.Invoke("hover");
        }
    }
}
