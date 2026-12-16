// QuadCastSync – Oberfläche: Einstellungsfenster (rot/schwarz) und Schnellmenü am Tray-Symbol
// Alles selbst gezeichnet mit Windows Forms, damit keine zusätzlichen Bibliotheken nötig sind.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuadCastSync
{
    // Schnittstelle der App für die Oberfläche
    interface IHost
    {
        Config Cfg { get; }
        void Save(string key, string value);
        byte[] LiveFrame { get; }
        string State { get; }
        bool Connected { get; }
        bool MicMuted { get; }
        void ToggleMicMute();
        void Preview(string what);
        void Reconnect();
        void OpenLog();
        void OpenIni();
        bool Autostart { get; set; }
        void Quit();
        void OpenSettings();
        string Version { get; }
        void LedGrid(int i, out int col, out int row, out int cols, out int rows);
        LedMap Map { get; }
        void PreviewFx(Fx fx, int ms);
        void StopEffect();
    }

    interface IFlowHeight { int PreferredH(int width); }

    // ------------------------------------------------------------------ Design
    static class Th
    {
        public static float S = 1f;
        public static int P(float v) { return (int)Math.Round(v * S); }

        public static readonly Color Bg = Color.FromArgb(10, 10, 10);
        public static readonly Color Side = Color.FromArgb(17, 17, 17);
        public static readonly Color Card = Color.FromArgb(21, 21, 21);
        public static readonly Color Field = Color.FromArgb(30, 30, 30);
        public static readonly Color Hover = Color.FromArgb(38, 38, 38);
        public static readonly Color Border = Color.FromArgb(40, 40, 40);
        public static readonly Color Accent = Color.FromArgb(255, 31, 61);
        public static readonly Color AccentDark = Color.FromArgb(150, 14, 34);
        public static readonly Color Text = Color.FromArgb(236, 236, 236);
        public static readonly Color Muted = Color.FromArgb(140, 140, 140);
        public static readonly Color Dim = Color.FromArgb(90, 90, 90);
        public static readonly Color Ok = Color.FromArgb(34, 211, 107);

        public const string FontName = "Segoe UI";
        public const string IconFont = "Segoe MDL2 Assets";

        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        public static Font F(float pt, FontStyle st)
        {
            string k = pt + "|" + (int)st;
            Font f;
            if (!fonts.TryGetValue(k, out f)) { f = new Font(FontName, pt, st); fonts[k] = f; }
            return f;
        }
        public static Font F(float pt) { return F(pt, FontStyle.Regular); }
        public static Font Icon(float pt)
        {
            string k = "i" + pt;
            Font f;
            if (!fonts.TryGetValue(k, out f)) { f = new Font(IconFont, pt); fonts[k] = f; }
            return f;
        }

        // Rechteck mit abgeschrägten Ecken oben rechts und unten links (Markenzeichen des Designs)
        public static GraphicsPath Cut(RectangleF r, float k)
        {
            var p = new GraphicsPath();
            p.AddPolygon(new PointF[] {
                new PointF(r.Left, r.Top), new PointF(r.Right - k, r.Top), new PointF(r.Right, r.Top + k),
                new PointF(r.Right, r.Bottom), new PointF(r.Left + k, r.Bottom), new PointF(r.Left, r.Bottom - k) });
            return p;
        }

        public static Color Rgb(int c) { return Color.FromArgb((c >> 16) & 255, (c >> 8) & 255, c & 255); }
        public static int ToInt(Color c) { return (c.R << 16) | (c.G << 8) | c.B; }
        public static string Hex(int c) { return (c & 0xFFFFFF).ToString("X6"); }
        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static void Txt(Graphics g, string s, Font f, Color c, Rectangle r, TextFormatFlags fl)
        {
            TextRenderer.DrawText(g, s, f, r, c, fl | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        public const TextFormatFlags L = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        public const TextFormatFlags C = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        public const TextFormatFlags R = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;

        public static string StateLabel(string state)
        {
            switch (state)
            {
                case "Aktiv": return "Normal";
                default: return state;
            }
        }
    }

    // ------------------------------------------------------------------ Grundbaustein
    class QControl : Control
    {
        protected bool hover;
        public QControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Th.Card;
            ForeColor = Th.Text;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected Graphics Prep(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            return g;
        }
    }

    // ------------------------------------------------------------------ Schalter
    class Toggle : QControl
    {
        bool on;
        public event EventHandler Changed;
        public Toggle() { Size = new Size(Th.P(48), Th.P(26)); Cursor = Cursors.Hand; }
        public bool On { get { return on; } set { if (on != value) { on = value; Invalidate(); } } }
        protected override void OnClick(EventArgs e)
        {
            On = !On;
            if (Changed != null) Changed(this, EventArgs.Empty);
            base.OnClick(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Th.Cut(r, Th.P(7)))
            {
                if (on)
                    using (var b = new LinearGradientBrush(r, Th.AccentDark, Th.Accent, 0f)) g.FillPath(b, p);
                else
                    using (var b = new SolidBrush(hover ? Th.Hover : Th.Field)) g.FillPath(b, p);
                using (var pen = new Pen(on ? Th.Accent : Th.Border)) g.DrawPath(pen, p);
            }
            float k = Height - Th.P(8);
            float x = on ? Width - k - Th.P(4) : Th.P(4);
            using (var p = Th.Cut(new RectangleF(x, Th.P(4), k, k), Th.P(4)))
            using (var b = new SolidBrush(on ? Color.White : Th.Muted)) g.FillPath(b, p);
        }
    }

    // ------------------------------------------------------------------ Schieberegler
    class Slider : QControl
    {
        public int Min = 0, Max = 100, Step = 1;
        int val;
        public Func<int, string> Format;
        public bool ShowValue = true;
        public event EventHandler Changed, Committed;
        bool drag;

        public Slider() { Height = Th.P(30); Cursor = Cursors.Hand; Format = v => v.ToString(); }
        public int Value { get { return val; } set { int v = Math.Max(Min, Math.Min(Max, value)); if (v != val) { val = v; Invalidate(); } } }

        int ValueW { get { return ShowValue ? Th.P(64) : 0; } }
        Rectangle Track { get { int k = Th.P(9); return new Rectangle(k, Height / 2 - Th.P(2), Width - ValueW - 2 * k, Th.P(4)); } }

        void SetFromX(int x)
        {
            var t = Track;
            double f = Math.Max(0, Math.Min(1, (x - t.Left) / (double)Math.Max(1, t.Width)));
            int v = Min + (int)Math.Round(f * (Max - Min) / Step) * Step;
            if (v != Value) { Value = v; if (Changed != null) Changed(this, EventArgs.Empty); }
        }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { drag = true; Capture = true; SetFromX(e.X); } base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (drag) SetFromX(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (drag) { drag = false; Capture = false; if (Committed != null) Committed(this, EventArgs.Empty); }
            base.OnMouseUp(e);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int nv = Value + (e.Delta > 0 ? Step : -Step) * Math.Max(1, (Max - Min) / Step / 20);
            Value = nv;
            if (Changed != null) Changed(this, EventArgs.Empty);
            if (Committed != null) Committed(this, EventArgs.Empty);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var t = Track;
            float f = (Value - Min) / (float)Math.Max(1, Max - Min);
            using (var b = new SolidBrush(Th.Field)) g.FillRectangle(b, t);
            int fx = t.Left + (int)(t.Width * f);
            if (fx > t.Left)
                using (var b = new LinearGradientBrush(new Rectangle(t.Left - 1, t.Top, fx - t.Left + 2, t.Height), Th.AccentDark, Th.Accent, 0f))
                    g.FillRectangle(b, t.Left, t.Top, fx - t.Left, t.Height);
            // rautenförmiger Griff
            float k = Th.P(drag || hover ? 9 : 8);
            float cy = t.Top + t.Height / 2f;
            var pts = new PointF[] { new PointF(fx, cy - k), new PointF(fx + k, cy), new PointF(fx, cy + k), new PointF(fx - k, cy) };
            if (drag || hover)
                using (var b = new SolidBrush(Color.FromArgb(70, Th.Accent)))
                    g.FillEllipse(b, fx - k * 1.7f, cy - k * 1.7f, k * 3.4f, k * 3.4f);
            using (var b = new SolidBrush(Color.White)) g.FillPolygon(b, pts);
            if (ShowValue)
                Th.Txt(g, Format(Value), Th.F(10f, FontStyle.Bold), Th.Text, new Rectangle(Width - ValueW, 0, ValueW, Height), Th.R);
        }
    }

    // ------------------------------------------------------------------ Farbauswahl
    class ColorPicker : QControl, IFlowHeight
    {
        public static readonly int[] Presets = { 0xFF0000, 0xFF5A00, 0xFFC400, 0x00E05A, 0x00D5FF, 0x0050FF, 0x8A2BFF, 0xFF00C8, 0xFFFFFF };
        public bool AllowOff = true;
        public int[] Colors = Presets;
        int val;
        public event EventHandler Changed;
        int hoverIdx = -1;

        public ColorPicker() { Height = Th.P(30); Cursor = Cursors.Hand; }
        public int Value { get { return val; } set { if (val != value) { val = value; Invalidate(); } } }

        // -2 = eigene Farbe, -1 = aus
        List<int> Items()
        {
            var l = new List<int>(Colors);
            if (AllowOff) l.Add(-1);
            l.Add(-2);
            return l;
        }
        int Sz { get { return Th.P(26); } }
        int Gap { get { return Th.P(8); } }
        public int PreferredH(int width)
        {
            int per = Math.Max(1, (width + Gap) / (Sz + Gap));
            int rows = (Items().Count + per - 1) / per;
            return rows * Sz + (rows - 1) * Gap + Th.P(4);
        }
        Rectangle ItemRect(int i)
        {
            int per = Math.Max(1, (Width + Gap) / (Sz + Gap));
            return new Rectangle((i % per) * (Sz + Gap) + Th.P(2), (i / per) * (Sz + Gap) + Th.P(2), Sz, Sz);
        }
        int Hit(Point p)
        {
            var it = Items();
            for (int i = 0; i < it.Count; i++) if (ItemRect(i).Contains(p)) return i;
            return -1;
        }
        protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.Location); if (h != hoverIdx) { hoverIdx = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hoverIdx = -1; base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            var it = Items();
            int h = Hit(e.Location);
            if (h < 0) return;
            int c = it[h];
            if (c == -1) c = 0;
            else if (c == -2)
            {
                using (var d = new ColorDialog())
                {
                    d.FullOpen = true;
                    d.Color = Th.Rgb(val);
                    if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                    c = Th.ToInt(d.Color);
                }
            }
            Value = c;
            if (Changed != null) Changed(this, EventArgs.Empty);
            base.OnMouseClick(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var it = Items();
            bool custom = Array.IndexOf(Colors, val) < 0 && !(val == 0 && AllowOff);
            for (int i = 0; i < it.Count; i++)
            {
                var r = ItemRect(i);
                int c = it[i];
                bool sel = (c == val && c >= 0) || (c == -1 && val == 0) || (c == -2 && custom);
                float k = Th.P(6);
                var rf = new RectangleF(r.X, r.Y, r.Width, r.Height);
                if (sel)
                    using (var p = Th.Cut(RectangleF.Inflate(rf, Th.P(2), Th.P(2)), k + 1))
                    using (var pen = new Pen(Color.White, Th.P(2))) g.DrawPath(pen, p);
                var inner = RectangleF.Inflate(rf, sel ? -Th.P(2) : 0, sel ? -Th.P(2) : 0);
                using (var p = Th.Cut(inner, k))
                {
                    if (c >= 0)
                        using (var b = new SolidBrush(Th.Rgb(c))) g.FillPath(b, p);
                    else if (c == -1)
                    {
                        using (var b = new SolidBrush(Color.Black)) g.FillPath(b, p);
                        using (var pen = new Pen(Th.Accent, Th.P(2))) g.DrawLine(pen, inner.Left + Th.P(4), inner.Bottom - Th.P(4), inner.Right - Th.P(4), inner.Top + Th.P(4));
                    }
                    else
                    {
                        if (custom)
                            using (var b = new SolidBrush(Th.Rgb(val))) g.FillPath(b, p);
                        else
                        {
                            var blend = new ColorBlend();
                            blend.Colors = new Color[] { Color.Red, Color.Yellow, Color.Lime, Color.Cyan, Color.Blue, Color.Magenta };
                            blend.Positions = new float[] { 0f, .2f, .4f, .6f, .8f, 1f };
                            using (var b = new LinearGradientBrush(inner, Color.Red, Color.Blue, 45f)) { b.InterpolationColors = blend; g.FillPath(b, p); }
                        }
                        Th.Txt(g, "+", Th.F(11f, FontStyle.Bold), custom && Bright(val) ? Color.Black : Color.White, Rectangle.Round(inner), Th.C);
                    }
                    using (var pen = new Pen(i == hoverIdx ? Th.Text : Color.FromArgb(60, 255, 255, 255))) g.DrawPath(pen, p);
                }
            }
        }
        static bool Bright(int c) { return ((c >> 16) & 255) * 0.3 + ((c >> 8) & 255) * 0.59 + (c & 255) * 0.11 > 150; }
    }

    // ------------------------------------------------------------------ Auswahl in Segmenten
    class Segmented : QControl
    {
        public string[] Keys = new string[0], Labels = new string[0];
        string val;
        public bool Highlight = true;
        public event EventHandler Changed;
        public event Action<string> Picked;
        int hoverIdx = -1;
        public Segmented() { Height = Th.P(34); Cursor = Cursors.Hand; }
        public string Value { get { return val; } set { if (val != value) { val = value; Invalidate(); } } }
        Rectangle Seg(int i)
        {
            int n = Math.Max(1, Keys.Length), g = Th.P(4);
            int w = (Width - (n - 1) * g) / n;
            return new Rectangle(i * (w + g), 0, w, Height - 1);
        }
        int Hit(Point p) { for (int i = 0; i < Keys.Length; i++) if (Seg(i).Contains(p)) return i; return -1; }
        protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.Location); if (h != hoverIdx) { hoverIdx = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hoverIdx = -1; base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h < 0) return;
            if (Picked != null) Picked(Keys[h]);
            if (Highlight)
            {
                Value = Keys[h];
                if (Changed != null) Changed(this, EventArgs.Empty);
            }
            base.OnMouseClick(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            for (int i = 0; i < Keys.Length; i++)
            {
                var r = Seg(i);
                bool sel = Keys[i] == val;
                using (var p = Th.Cut(new RectangleF(r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1), Th.P(7)))
                {
                    using (var b = new SolidBrush(sel ? Th.Accent : (i == hoverIdx ? Th.Hover : Th.Field))) g.FillPath(b, p);
                    if (!sel) using (var pen = new Pen(Th.Border)) g.DrawPath(pen, p);
                }
                Th.Txt(g, Labels[i], Th.F(9f, sel ? FontStyle.Bold : FontStyle.Regular), sel ? Color.White : Th.Muted, r, Th.C);
            }
        }
    }

    // ------------------------------------------------------------------ Knopf
    class QButton : QControl
    {
        public string Glyph;
        public int Kind; // 0 = normal, 1 = Hauptknopf (rot), 2 = Gefahr (rot umrandet)
        public QButton(string text, int kind) { Text = text; Kind = kind; Height = Th.P(38); Cursor = Cursors.Hand; }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f);
            using (var p = Th.Cut(r, Th.P(9)))
            {
                Color fill = Kind == 1 ? (hover ? Color.FromArgb(255, 70, 95) : Th.Accent) : (hover ? Th.Hover : Th.Field);
                if (Kind == 2 && hover) fill = Color.FromArgb(60, 10, 16);
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                using (var pen = new Pen(Kind == 1 ? fill : (Kind == 2 ? Th.Accent : Th.Border))) g.DrawPath(pen, p);
            }
            Color tc = Kind == 1 ? Color.White : (Kind == 2 ? Th.Accent : Th.Text);
            string t = (Text ?? "").ToUpperInvariant();
            var rr = new Rectangle(0, 0, Width, Height);
            if (!string.IsNullOrEmpty(Glyph))
            {
                if (t.Length == 0) { Th.Txt(g, Glyph, Th.Icon(11f), tc, rr, Th.C); return; }
                var tw = TextRenderer.MeasureText(t, Th.F(9f, FontStyle.Bold));
                int total = Th.P(22) + tw.Width;
                int x = (Width - total) / 2;
                Th.Txt(g, Glyph, Th.Icon(10f), tc, new Rectangle(x, 0, Th.P(18), Height), Th.C);
                Th.Txt(g, t, Th.F(9f, FontStyle.Bold), tc, new Rectangle(x + Th.P(22), 0, tw.Width + 2, Height), Th.L);
            }
            else Th.Txt(g, t, Th.F(9f, FontStyle.Bold), tc, rr, Th.C);
        }
    }

    // ------------------------------------------------------------------ Textfeld
    class QTextBox : QControl
    {
        public readonly TextBox Box = new TextBox();
        public event EventHandler Committed;
        string committed = "";
        public QTextBox()
        {
            Height = Th.P(36);
            Box.BorderStyle = BorderStyle.None;
            Box.BackColor = Th.Field;
            Box.ForeColor = Th.Text;
            Box.Font = Th.F(10f);
            Controls.Add(Box);
            Box.Leave += (s, e) => Commit();
            Box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Commit(); } };
            Box.GotFocus += (s, e) => Invalidate();
            Box.LostFocus += (s, e) => Invalidate();
        }
        public string Value { get { return Box.Text; } set { committed = value; if (!Box.Focused) Box.Text = value; } }
        void Commit()
        {
            if (Box.Text == committed) return;
            committed = Box.Text;
            if (Committed != null) Committed(this, EventArgs.Empty);
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Box.SetBounds(Th.P(12), (Height - Box.PreferredHeight) / 2, Width - Th.P(24), Box.PreferredHeight);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            using (var p = Th.Cut(new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f), Th.P(8)))
            {
                using (var b = new SolidBrush(Th.Field)) g.FillPath(b, p);
                using (var pen = new Pen(Box.Focused ? Th.Accent : Th.Border)) g.DrawPath(pen, p);
            }
        }
    }

    // ------------------------------------------------------------------ Statusanzeige
    class StatusPill : QControl
    {
        public Func<bool> IsOk;
        public Func<string> GetText;
        public StatusPill() { Size = new Size(Th.P(200), Th.P(28)); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            bool ok = IsOk != null && IsOk();
            string t = GetText != null ? GetText() : "";
            var f = Th.F(9.5f, FontStyle.Bold);
            int tw = TextRenderer.MeasureText(t, f).Width;
            int w = tw + Th.P(34);
            var r = new RectangleF(Width - w + .5f, .5f, w - 1.5f, Height - 1.5f);
            Color c = ok ? Th.Ok : Th.Accent;
            using (var p = Th.Cut(r, Th.P(7)))
            {
                using (var b = new SolidBrush(Color.FromArgb(30, c))) g.FillPath(b, p);
                using (var pen = new Pen(Color.FromArgb(120, c))) g.DrawPath(pen, p);
            }
            int d = Th.P(8);
            using (var b = new SolidBrush(c)) g.FillEllipse(b, r.Left + Th.P(12), Height / 2f - d / 2f, d, d);
            Th.Txt(g, t, f, c, new Rectangle((int)r.Left + Th.P(26), 0, tw + 4, Height), Th.L);
        }
    }

    // ------------------------------------------------------------------ Live-Mikrofon
    class MicView : QControl
    {
        readonly IHost host;
        public Func<byte[]> Source;
        public MicView(IHost host) { this.host = host; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            Draw(g, new RectangleF(0, 0, Width, Height), host, Source != null ? Source() : host.LiveFrame);
        }

        public static void Draw(Graphics g, RectangleF area, IHost host) { Draw(g, area, host, host.LiveFrame); }

        public static void Draw(Graphics g, RectangleF area, IHost host, byte[] f)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int cols, rows, c0, r0;
            host.LedGrid(0, out c0, out r0, out cols, out rows);
            float Width = area.Width, Height = area.Height;

            float headW = Math.Min(Width * 0.72f, Height / 1.32f * 0.62f);
            float headH = headW / 0.62f;
            float x0 = area.Left + (Width - headW) / 2f, y0 = area.Top + (Height - headH * 1.32f) / 2f + headH * 0.02f;
            float midX = area.Left + Width / 2f;
            var head = new RectangleF(x0, y0, headW, headH);

            // Leuchten um das Mikrofon in der Durchschnittsfarbe
            int ar = 0, ag = 0, ab = 0, n = 0;
            if (f != null)
                for (int i = 0; i + 2 < f.Length; i += 3) { ar += f[i]; ag += f[i + 1]; ab += f[i + 2]; n++; }
            if (n > 0)
            {
                Color avg = Color.FromArgb(Math.Min(255, ar / n), Math.Min(255, ag / n), Math.Min(255, ab / n));
                float lum = (avg.R + avg.G + avg.B) / 765f;
                if (lum > 0.02f)
                {
                    // Leuchten nur innerhalb der Fläche, sonst entstehen sichtbare Kanten
                    var gr = new RectangleF(area.Left + 1, area.Top + 1, Width - 2, Height - 2);
                    using (var gp = new GraphicsPath())
                    {
                        gp.AddEllipse(gr);
                        using (var pb = new PathGradientBrush(gp))
                        {
                            pb.CenterColor = Color.FromArgb((int)(90 + 60 * Math.Min(1f, lum * 2)), avg);
                            pb.SurroundColors = new Color[] { Color.FromArgb(0, avg) };
                            g.FillPath(pb, gp);
                        }
                    }
                }
            }

            // Ständer
            float neckW = headW * 0.16f;
            using (var b = new LinearGradientBrush(new RectangleF(0, head.Bottom - 2, 10, headH * 0.22f + 4), Color.FromArgb(60, 60, 60), Color.FromArgb(25, 25, 25), 90f))
                g.FillRectangle(b, midX - neckW / 2f, head.Bottom - 2, neckW, headH * 0.2f);
            var baseR = new RectangleF(midX - headW * 0.48f, head.Bottom + headH * 0.17f, headW * 0.96f, headH * 0.08f);
            using (var b = new SolidBrush(Color.FromArgb(32, 32, 32))) g.FillEllipse(b, baseR);
            using (var pen = new Pen(Color.FromArgb(55, 55, 55))) g.DrawEllipse(pen, baseR);

            // Kopf
            using (var p = Capsule(head))
            {
                using (var b = new LinearGradientBrush(head, Color.FromArgb(26, 26, 26), Color.FromArgb(10, 10, 10), 0f)) g.FillPath(b, p);
                using (var pen = new Pen(Color.FromArgb(60, 60, 60), Math.Max(1.5f, headW * 0.025f))) g.DrawPath(pen, p);
            }
            // LEDs
            var grid = RectangleF.Inflate(head, -headW * 0.13f, -headH * 0.13f);
            float cw = grid.Width / cols, ch = grid.Height / rows;
            float d = Math.Min(cw, ch) * 0.74f;
            int count = MicDevice.LedCount;
            for (int i = 0; i < count; i++)
            {
                int c, r, cc, rr;
                host.LedGrid(i, out c, out r, out cc, out rr);
                Color col = Color.FromArgb(28, 28, 28);
                if (f != null && i * 3 + 2 < f.Length)
                {
                    int R = f[i * 3], G = f[i * 3 + 1], B = f[i * 3 + 2];
                    if (R + G + B > 12) col = Color.FromArgb(R, G, B);
                }
                float cx = grid.Left + (c + 0.5f) * cw, cy = grid.Top + (r + 0.5f) * ch;
                if (col.R + col.G + col.B > 60)
                    using (var b = new SolidBrush(Color.FromArgb(70, col))) g.FillEllipse(b, cx - d * 0.85f, cy - d * 0.85f, d * 1.7f, d * 1.7f);
                using (var b = new SolidBrush(col)) g.FillEllipse(b, cx - d / 2, cy - d / 2, d, d);
            }
        }
        static GraphicsPath Capsule(RectangleF r)
        {
            float rad = r.Width / 2f;
            var p = new GraphicsPath();
            p.AddArc(r.Left, r.Top, r.Width, rad * 2, 180, 180);
            p.AddLine(r.Right, r.Top + rad, r.Right, r.Bottom - rad * 0.8f);
            p.AddArc(r.Left, r.Bottom - rad * 1.6f, r.Width, rad * 1.6f, 0, 180);
            p.CloseFigure();
            return p;
        }
    }

    // ------------------------------------------------------------------ Karte mit Zeilen
    class Card : QControl
    {
        class Row { public string Label, Sub; public Control Ctrl; public bool Full, Hidden; public Rectangle LabelRect; }
        public string Title;
        public bool Hidden;

        public void ShowRow(Control c, bool show)
        {
            foreach (var r in rows) if (r.Ctrl == c) { r.Hidden = !show; c.Visible = show; }
            LayoutRows();
        }
        public void SetLabel(Control c, string label, string sub)
        {
            foreach (var r in rows) if (r.Ctrl == c) { r.Label = label; r.Sub = sub; }
            LayoutRows();
        }
        readonly List<Row> rows = new List<Row>();
        public Card(string title) { Title = title; BackColor = Th.Bg; }

        public Card Add(string label, Control c) { return Add(label, c, false, null); }
        public Card Add(string label, Control c, bool full, string sub)
        {
            c.BackColor = Th.Card;
            rows.Add(new Row { Label = label, Sub = sub, Ctrl = c, Full = full });
            Controls.Add(c);
            LayoutRows();
            return this;
        }

        int Pad { get { return Th.P(22); } }
        public int PreferredH(int width) { return Place(width, false); }
        void LayoutRows() { Place(Width, true); Invalidate(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutRows(); }

        int Place(int width, bool apply)
        {
            int pad = Pad, y = Th.P(58);
            int inner = width - 2 * pad;
            foreach (var r in rows)
            {
                if (r.Hidden) continue;
                int subH = string.IsNullOrEmpty(r.Sub) ? 0 : Th.P(18);
                if (r.Full)
                {
                    int labelH = string.IsNullOrEmpty(r.Label) ? 0 : Th.P(22) + subH;
                    int ch = r.Ctrl.Height;
                    var cp = r.Ctrl as IFlowHeight;
                    if (cp != null) ch = cp.PreferredH(inner);
                    if (apply)
                    {
                        r.LabelRect = new Rectangle(pad, y, inner, labelH);
                        r.Ctrl.SetBounds(pad, y + labelH + (labelH > 0 ? Th.P(6) : 0), inner, ch);
                    }
                    y += labelH + (labelH > 0 ? Th.P(6) : 0) + ch + Th.P(16);
                }
                else
                {
                    int rh = Math.Max(Th.P(36) + subH, r.Ctrl.Height);
                    if (apply)
                    {
                        r.LabelRect = new Rectangle(pad, y, inner - r.Ctrl.Width - Th.P(12), rh);
                        r.Ctrl.SetBounds(pad + inner - r.Ctrl.Width, y + (rh - r.Ctrl.Height) / 2, r.Ctrl.Width, r.Ctrl.Height);
                    }
                    y += rh + Th.P(10);
                }
            }
            return y + Th.P(8);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f);
            using (var p = Th.Cut(r, Th.P(16)))
            {
                using (var b = new SolidBrush(Th.Card)) g.FillPath(b, p);
                using (var pen = new Pen(Th.Border)) g.DrawPath(pen, p);
            }
            using (var b = new SolidBrush(Th.Accent)) g.FillRectangle(b, Pad, Th.P(24), Th.P(3), Th.P(14));
            Th.Txt(g, (Title ?? "").ToUpperInvariant(), Th.F(9f, FontStyle.Bold), Th.Muted, new Rectangle(Pad + Th.P(12), Th.P(20), Width - Pad * 2, Th.P(22)), Th.L);
            foreach (var row in rows)
            {
                if (row.Hidden || string.IsNullOrEmpty(row.Label)) continue;
                var lr = row.LabelRect;
                if (string.IsNullOrEmpty(row.Sub))
                    Th.Txt(g, row.Label, Th.F(10.5f), Th.Text, row.Full ? new Rectangle(lr.X, lr.Y, lr.Width, Th.P(22)) : lr, Th.L);
                else
                {
                    int top = row.Full ? lr.Y : lr.Y + (lr.Height - Th.P(40)) / 2;
                    Th.Txt(g, row.Label, Th.F(10.5f), Th.Text, new Rectangle(lr.X, top, lr.Width, Th.P(22)), Th.L);
                    Th.Txt(g, row.Sub, Th.F(8.5f), Th.Muted, new Rectangle(lr.X, top + Th.P(21), lr.Width, Th.P(18)), Th.L);
                }
            }
        }
    }

    // ------------------------------------------------------------------ Seitenkopf
    class Header : QControl
    {
        public string Title, Sub;
        public Header(string title, string sub) { Title = title; Sub = sub; BackColor = Th.Bg; Height = Th.P(84); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            Th.Txt(g, Title.ToUpperInvariant(), Th.F(24f, FontStyle.Bold | FontStyle.Italic), Th.Text, new Rectangle(0, 0, Width, Th.P(50)), Th.L);
            Th.Txt(g, Sub, Th.F(10f), Th.Muted, new Rectangle(Th.P(2), Th.P(48), Width, Th.P(24)), Th.L);
        }
    }

    // ------------------------------------------------------------------ Bühne mit Live-Mikrofon
    class Hero : QControl
    {
        readonly IHost host;
        public readonly Segmented Chips = new Segmented();
        Rectangle MicRect { get { return new Rectangle(Th.P(20), Th.P(8), Th.P(270), Height - Th.P(16)); } }
        public Hero(IHost host)
        {
            this.host = host;
            BackColor = Th.Bg;
            Height = Th.P(320);
            Chips.Keys = new string[] { "normal", "micmute", "spkmute", "volume", "call" };
            Chips.Labels = new string[] { "Normal", "Mikro stumm", "Lautspr. stumm", "Lautstärke", "Anruf" };
            Chips.Highlight = false;
            Chips.BackColor = Th.Card;
            Chips.Picked += k => host.Preview(k);
            Controls.Add(Chips);
        }
        public void Tick()
        {
            string s = host.State;
            string k = s == "Aktiv" ? "normal" : s == "Mikrofon stumm" ? "micmute" : s == "Lautsprecher stumm" ? "spkmute" :
                       s == "Lautstärke" ? "volume" : s == "Anruf" ? "call" : null;
            if (!s.StartsWith("Vorschau")) Chips.Value = k;
            Invalidate(MicRect);
            Invalidate(new Rectangle(Th.P(300), 0, Width, Th.P(150)));
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Chips == null) return;
            int x = Th.P(310);
            Chips.SetBounds(x, Th.P(190), Math.Min(Th.P(620), Width - x - Th.P(40)), Th.P(36));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f);
            using (var p = Th.Cut(r, Th.P(22)))
            {
                using (var b = new SolidBrush(Th.Card)) g.FillPath(b, p);
                g.SetClip(p);
                var gr = new RectangleF(0, 0, Width * 0.55f, Height);
                using (var b = new LinearGradientBrush(gr, Color.FromArgb(55, Th.Accent), Color.FromArgb(0, Th.Accent), 0f))
                    g.FillRectangle(b, 0, 0, gr.Width - 1, Height);
                using (var b = new HatchBrush(HatchStyle.WideUpwardDiagonal, Color.FromArgb(7, 255, 255, 255), Color.Transparent))
                    g.FillRectangle(b, 0, 0, Width, Height);
                g.ResetClip();
                using (var pen = new Pen(Th.Border)) g.DrawPath(pen, p);
            }
            MicView.Draw(g, MicRect, host);
            int x = Th.P(310);
            Th.Txt(g, "MIC CONTROL", Th.F(30f, FontStyle.Bold | FontStyle.Italic), Th.Text, new Rectangle(x, Th.P(54), Width - x, Th.P(56)), Th.L);
            string st = Th.StateLabel(host.State);
            string conn = host.Connected ? "verbunden" : "nicht verbunden";
            Th.Txt(g, "Zustand: " + st + "  ·  Mikrofon " + conn, Th.F(11f), Th.Muted, new Rectangle(x + Th.P(3), Th.P(112), Width - x, Th.P(26)), Th.L);
            Th.Txt(g, "Zum Ausprobieren antippen – das Mikrofon zeigt den Zustand kurz an:", Th.F(9f), Th.Dim, new Rectangle(x + Th.P(3), Th.P(160), Width - x, Th.P(22)), Th.L);
        }
    }

    // ------------------------------------------------------------------ Seite mit Karten
    class Page : Panel
    {
        public readonly List<Control> Items = new List<Control>();
        public Page()
        {
            BackColor = Th.Bg;
            AutoScroll = true;
            DoubleBuffered = true;
        }
        public void AddItem(Control c) { Items.Add(c); Controls.Add(c); }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            Arrange();
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }

        bool arranging;
        public void Arrange()
        {
            if (arranging) return;
            arranging = true;
            try
            {
                int pad = Th.P(36), gap = Th.P(18);
                int w = ClientSize.Width - 2 * pad;
                if (w < Th.P(200)) return;
                int sy = AutoScrollPosition.Y;
                int y = pad;
                var cards = new List<Card>();
                foreach (var c in Items)
                {
                    var cd = c as Card;
                    if (cd != null) { cd.Visible = !cd.Hidden; if (!cd.Hidden) cards.Add(cd); continue; }
                    c.SetBounds(pad, y + sy, w, c.Height);
                    y += c.Height + gap;
                }
                int cols = Math.Max(1, Math.Min(3, (w + gap) / (Th.P(360) + gap)));
                if (cards.Count > 0) cols = Math.Min(cols, cards.Count);
                int colW = (w - (cols - 1) * gap) / cols;
                var hs = new int[cols];
                foreach (var cd in cards)
                {
                    int best = 0;
                    for (int i = 1; i < cols; i++) if (hs[i] < hs[best]) best = i;
                    int h = cd.PreferredH(colW);
                    cd.SetBounds(pad + best * (colW + gap), y + hs[best] + sy, colW, h);
                    hs[best] += h + gap;
                }
                int max = 0;
                foreach (int h in hs) max = Math.Max(max, h);
                AutoScrollMinSize = new Size(0, y + max + pad);
            }
            finally { arranging = false; }
        }
    }

    // ------------------------------------------------------------------ Seitenleiste
    class Sidebar : QControl
    {
        readonly IHost host;
        public string[] Items = new string[0], Glyphs = new string[0];
        public int Selected;
        public event Action<int> SelectedChanged;
        int hoverIdx = -1;
        public Sidebar(IHost host) { this.host = host; BackColor = Th.Side; Cursor = Cursors.Default; }
        Rectangle ItemRect(int i) { return new Rectangle(Th.P(14), Th.P(120) + i * Th.P(50), Width - Th.P(28), Th.P(44)); }
        int Hit(Point p) { for (int i = 0; i < Items.Length; i++) if (ItemRect(i).Contains(p)) return i; return -1; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            if (h != hoverIdx) { hoverIdx = h; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { hoverIdx = -1; base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h >= 0 && h != Selected) { Selected = h; Invalidate(); if (SelectedChanged != null) SelectedChanged(h); }
            base.OnMouseClick(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            using (var pen = new Pen(Th.Border)) g.DrawLine(pen, Width - 1, 0, Width - 1, Height);
            // Logo: rote Raute
            float lx = Th.P(26), ly = Th.P(30), ls = Th.P(36);
            var pts = new PointF[] { new PointF(lx + ls / 2, ly), new PointF(lx + ls, ly + ls / 2), new PointF(lx + ls / 2, ly + ls), new PointF(lx, ly + ls / 2) };
            using (var b = new LinearGradientBrush(new RectangleF(lx, ly, ls, ls), Th.Accent, Th.AccentDark, 45f)) g.FillPolygon(b, pts);
            using (var b = new SolidBrush(Color.White)) g.FillPolygon(b, new PointF[] { new PointF(lx + ls / 2, ly + ls * 0.3f), new PointF(lx + ls * 0.7f, ly + ls / 2), new PointF(lx + ls / 2, ly + ls * 0.7f), new PointF(lx + ls * 0.3f, ly + ls / 2) });
            Th.Txt(g, "QuadCast", Th.F(14f, FontStyle.Bold), Th.Text, new Rectangle(Th.P(74), Th.P(26), Width, Th.P(26)), Th.L);
            Th.Txt(g, "S  Y  N  C", Th.F(8f, FontStyle.Bold), Th.Accent, new Rectangle(Th.P(75), Th.P(50), Width, Th.P(18)), Th.L);

            for (int i = 0; i < Items.Length; i++)
            {
                var r = ItemRect(i);
                bool sel = i == Selected;
                if (sel || i == hoverIdx)
                {
                    using (var p = Th.Cut(new RectangleF(r.X, r.Y, r.Width, r.Height), Th.P(10)))
                    {
                        if (sel)
                            using (var b = new LinearGradientBrush(r, Color.FromArgb(70, Th.Accent), Color.FromArgb(0, Th.Accent), 0f)) g.FillPath(b, p);
                        else
                            using (var b = new SolidBrush(Color.FromArgb(22, 22, 22))) g.FillPath(b, p);
                    }
                    if (sel) using (var b = new SolidBrush(Th.Accent)) g.FillRectangle(b, r.X, r.Y + Th.P(8), Th.P(3), r.Height - Th.P(16));
                }
                Color c = sel ? Color.White : Th.Muted;
                Th.Txt(g, Glyphs[i], Th.Icon(12f), sel ? Th.Accent : c, new Rectangle(r.X + Th.P(16), r.Y, Th.P(24), r.Height), Th.C);
                Th.Txt(g, Items[i], Th.F(10.5f, sel ? FontStyle.Bold : FontStyle.Regular), c, new Rectangle(r.X + Th.P(52), r.Y, r.Width - Th.P(56), r.Height), Th.L);
            }

            // Gerätestatus unten
            var dr = new RectangleF(Th.P(14), Height - Th.P(104), Width - Th.P(28), Th.P(66));
            using (var p = Th.Cut(dr, Th.P(10)))
            using (var b = new SolidBrush(Color.FromArgb(24, 24, 24))) g.FillPath(b, p);
            bool ok = host.Connected;
            int d = Th.P(9);
            using (var b = new SolidBrush(ok ? Th.Ok : Th.Accent)) g.FillEllipse(b, dr.X + Th.P(14), dr.Y + Th.P(17), d, d);
            Th.Txt(g, "QuadCast 2 S", Th.F(10f, FontStyle.Bold), Th.Text, new Rectangle((int)dr.X + Th.P(32), (int)dr.Y + Th.P(10), (int)dr.Width, Th.P(22)), Th.L);
            Th.Txt(g, ok ? "verbunden · " + host.Cfg.KeepAliveMs + " ms" : "nicht verbunden", Th.F(8.5f), Th.Muted, new Rectangle((int)dr.X + Th.P(32), (int)dr.Y + Th.P(34), (int)dr.Width, Th.P(20)), Th.L);
            Th.Txt(g, "Version " + host.Version, Th.F(8f), Th.Dim, new Rectangle(Th.P(28), Height - Th.P(30), Width, Th.P(20)), Th.L);
        }
    }

    // ------------------------------------------------------------------ Titelleiste
    class TitleBar : QControl
    {
        readonly Form form;
        public string Caption = "";
        int hoverBtn = -1;
        public TitleBar(Form form) { this.form = form; BackColor = Th.Bg; Height = Th.P(44); }
        int BtnW { get { return Th.P(48); } }
        int HitBtn(Point p)
        {
            if (p.Y < 0 || p.Y > Height) return -1;
            int i = (Width - p.X) / BtnW;
            return p.X > Width - 3 * BtnW ? 2 - i : -1; // 0 min, 1 max, 2 close
        }
        protected override void OnMouseMove(MouseEventArgs e) { int h = HitBtn(e.Location); if (h != hoverBtn) { hoverBtn = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hoverBtn = -1; base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && HitBtn(e.Location) < 0)
            {
                if (e.Clicks == 2) { ToggleMax(); return; }
                UiNative.ReleaseCapture();
                UiNative.SendMessage(form.Handle, 0xA1, (IntPtr)2, IntPtr.Zero); // Fenster ziehen
            }
            base.OnMouseDown(e);
        }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            int h = HitBtn(e.Location);
            if (h == 0) form.WindowState = FormWindowState.Minimized;
            else if (h == 1) ToggleMax();
            else if (h == 2) form.Close();
            base.OnMouseClick(e);
        }
        void ToggleMax() { form.WindowState = form.WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            Th.Txt(g, Caption, Th.F(9f), Th.Dim, new Rectangle(Th.P(36), 0, Width / 2, Height), Th.L);
            string[] gl = { "", form.WindowState == FormWindowState.Maximized ? "" : "", "" };
            for (int i = 0; i < 3; i++)
            {
                var r = new Rectangle(Width - (3 - i) * BtnW, 0, BtnW, Height);
                if (i == hoverBtn) using (var b = new SolidBrush(i == 2 ? Th.Accent : Th.Hover)) g.FillRectangle(b, r);
                Th.Txt(g, gl[i], Th.Icon(8f), i == hoverBtn ? Color.White : Th.Muted, r, Th.C);
            }
        }
    }

    static class UiNative
    {
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] public static extern bool GetMonitorInfo(IntPtr mon, MONITORINFO mi);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MINMAXINFO { public POINT Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public class MONITORINFO
        {
            public int cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            public RECT rcMonitor = new RECT();
            public RECT rcWork = new RECT();
            public int dwFlags = 0;
        }
    }

    // ------------------------------------------------------------------ Einstellungsfenster
    class SettingsForm : Form
    {
        readonly IHost host;
        readonly Sidebar side;
        readonly TitleBar title;
        readonly List<Page> pages = new List<Page>();
        readonly List<Action> syncers = new List<Action>();
        readonly Timer timer = new Timer();
        Hero hero;
        MicView fxPreview;
        StatusPill status;
        int tick;
        Config C { get { return host.Cfg; } }

        static readonly string[] PageNames = { "Beleuchtung", "Effekte & Ereignisse", "Lautstärke-Anzeige", "Teams & Anrufe", "Energie & Start", "Gerät & Protokoll" };
        static readonly string[] PageGlyphs = { "\uE706", "\uE945", "\uE767", "\uE717", "\uE7E8", "\uE9D9" };

        public SettingsForm(IHost host)
        {
            this.host = host;
            Text = "QuadCastSync";
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Th.Bg;
            DoubleBuffered = true;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(Th.P(1280), Th.P(820));
            MinimumSize = new Size(Th.P(900), Th.P(600));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

            side = new Sidebar(host);
            side.Items = PageNames;
            side.Glyphs = PageGlyphs;
            side.SelectedChanged += i => ShowPage(i);
            title = new TitleBar(this);
            Controls.Add(side);
            Controls.Add(title);

            BuildLight();
            BuildEffects();
            BuildVolume();
            BuildCalls();
            BuildPower();
            BuildDevice();
            foreach (var p in pages) Controls.Add(p);
            ShowPage(0);
            SyncAll();

            timer.Interval = 50;
            timer.Tick += (s, e) => OnTick();
            Activated += (s, e) => { SyncAll(); timer.Start(); };
            Load += (s, e) => { WindowState = FormWindowState.Maximized; timer.Start(); };
            FormClosed += (s, e) => timer.Dispose();
        }

        void OnTick()
        {
            if (WindowState == FormWindowState.Minimized) return;
            if (hero != null && hero.Visible) hero.Tick();
            if (fxPreview != null && fxPreview.Visible) fxPreview.Invalidate();
            if (++tick % 10 == 0) { side.Invalidate(); if (status != null) status.Invalidate(); }
        }

        public void SyncAll() { foreach (var a in syncers) a(); }

        void ShowPage(int i)
        {
            side.Selected = i;
            side.Invalidate();
            title.Caption = "EINSTELLUNGEN  /  " + PageNames[i].ToUpperInvariant();
            title.Invalidate();
            for (int k = 0; k < pages.Count; k++) pages[k].Visible = k == i;
            pages[i].Arrange();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (side == null || title == null) return;
            int sw = Th.P(260), b = WindowState == FormWindowState.Maximized ? 0 : 1;
            side.SetBounds(b, b, sw, ClientSize.Height - 2 * b);
            title.SetBounds(sw + b, b, ClientSize.Width - sw - 2 * b, title.Height);
            foreach (var p in pages) p.SetBounds(sw + b, b + title.Height, ClientSize.Width - sw - 2 * b, ClientSize.Height - title.Height - 2 * b);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (WindowState != FormWindowState.Maximized)
                using (var pen = new Pen(Th.AccentDark)) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); if (title != null) title.Invalidate(); }

        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84, WM_GETMINMAXINFO = 0x24;
            if (m.Msg == WM_GETMINMAXINFO)
            {
                // Maximieren auf den Arbeitsbereich (Taskleiste bleibt sichtbar), auch auf dem zweiten Monitor
                var mmi = (UiNative.MINMAXINFO)Marshal.PtrToStructure(m.LParam, typeof(UiNative.MINMAXINFO));
                IntPtr mon = UiNative.MonitorFromWindow(Handle, 2);
                var mi = new UiNative.MONITORINFO();
                if (mon != IntPtr.Zero && UiNative.GetMonitorInfo(mon, mi))
                {
                    mmi.MaxPosition.X = mi.rcWork.Left - mi.rcMonitor.Left;
                    mmi.MaxPosition.Y = mi.rcWork.Top - mi.rcMonitor.Top;
                    mmi.MaxSize.X = mi.rcWork.Right - mi.rcWork.Left;
                    mmi.MaxSize.Y = mi.rcWork.Bottom - mi.rcWork.Top;
                    mmi.MinTrackSize.X = MinimumSize.Width;
                    mmi.MinTrackSize.Y = MinimumSize.Height;
                    Marshal.StructureToPtr(mmi, m.LParam, true);
                }
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
            if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal && (int)m.Result == 1)
            {
                var p = PointToClient(new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF)));
                int g = Th.P(6);
                bool l = p.X < g, r = p.X >= ClientSize.Width - g, t = p.Y < g, bo = p.Y >= ClientSize.Height - g;
                int hit = t && l ? 13 : t && r ? 14 : bo && l ? 16 : bo && r ? 17 : l ? 10 : r ? 11 : t ? 12 : bo ? 15 : 1;
                m.Result = (IntPtr)hit;
            }
        }

        // ---- Bausteine mit Bindung an die Einstellungen
        Toggle Tog(Func<bool> get, Action<bool> set)
        {
            var t = new Toggle();
            t.Changed += (s, e) => set(t.On);
            syncers.Add(() => t.On = get());
            return t;
        }
        Toggle TogCfg(string key, Func<Config, bool> get, Action<Config, bool> set)
        {
            return Tog(() => get(C), v => { set(C, v); host.Save(key, v ? "1" : "0"); });
        }
        ColorPicker Col(string key, Func<Config, int> get, Action<Config, int> set, bool allowOff, string preview)
        {
            var cp = new ColorPicker();
            cp.AllowOff = allowOff;
            cp.Changed += (s, e) => { set(C, cp.Value); host.Save(key, Th.Hex(cp.Value)); if (preview != null) host.Preview(preview); };
            syncers.Add(() => cp.Value = get(C));
            return cp;
        }
        Slider Sld(string key, int min, int max, int step, Func<int, string> fmt, Func<Config, int> get, Action<Config, int> set)
        {
            var s = new Slider();
            s.Min = min; s.Max = max; s.Step = step; s.Format = fmt;
            s.Changed += (o, e) => set(C, s.Value);
            s.Committed += (o, e) => host.Save(key, s.Value.ToString());
            syncers.Add(() => s.Value = get(C));
            return s;
        }
        Segmented Seg(string key, string[] keys, string[] labels, Func<Config, string> get, Action<Config, string> set)
        {
            var sg = new Segmented();
            sg.Keys = keys; sg.Labels = labels;
            sg.Changed += (o, e) => { set(C, sg.Value); host.Save(key, sg.Value); };
            syncers.Add(() => sg.Value = get(C));
            return sg;
        }
        QButton Btn(string text, int kind, string glyph, int width, Action click)
        {
            var b = new QButton(text, kind);
            b.Glyph = glyph;
            b.Width = Th.P(width);
            b.Click += (s, e) => click();
            return b;
        }
        Page NewPage() { var p = new Page(); pages.Add(p); return p; }

        // ---- Seiten
        void BuildLight()
        {
            var p = NewPage();
            hero = new Hero(host);
            p.AddItem(hero);
            p.AddItem(new Card("Farben")
                .Add("Normalbetrieb", Col("ColorNormal", c => c.ColorNormal, (c, v) => c.ColorNormal = v, false, "normal"), true, null)
                .Add("Mikrofon stumm", Col("ColorMicMute", c => c.ColorMute, (c, v) => c.ColorMute = v, true, "micmute"), true, null)
                .Add("Lautsprecher stumm", Col("ColorSpeakerMute", c => c.ColorSpeakerMute, (c, v) => c.ColorSpeakerMute = v, true, "spkmute"), true, null));
            p.AddItem(new Card("Helligkeit")
                .Add("Helligkeit der LEDs", Sld("Brightness", 5, 100, 5, v => v + " %", c => c.Brightness, (c, v) => c.Brightness = v), true, null));
            p.AddItem(new Card("Standby")
                .Add("Aus bei gesperrtem PC", TogCfg("OffWhenLocked", c => c.OffWhenLocked, (c, v) => c.OffWhenLocked = v))
                .Add("Aus bei Bildschirm aus", TogCfg("OffWhenDisplayOff", c => c.OffWhenDisplayOff, (c, v) => c.OffWhenDisplayOff = v), false, "Im Energiesparmodus ist das Licht immer aus"));
        }

        // ---- Effekte & Ereignisse
        string fxSel = "normal";
        Fx CurFx() { return C.GetFx(fxSel) ?? C.Fx["normal"]; }
        NotifyRule CurRule()
        {
            if (!fxSel.StartsWith("notify")) return null;
            return C.Rules[int.Parse(fxSel.Substring(6)) - 1];
        }

        void SaveFx()
        {
            var fx = CurFx();
            var rule = CurRule();
            if (rule != null) { host.Save("Notify" + fxSel.Substring(6), rule.Serialize()); return; }
            if (fxSel == "normal") { C.ColorNormal = fx.C1; host.Save("ColorNormal", Th.Hex(fx.C1)); }
            if (fxSel == "micmute") { C.ColorMute = fx.C1; host.Save("ColorMicMute", Th.Hex(fx.C1)); }
            if (fxSel == "spkmute") { C.ColorSpeakerMute = fx.C1; host.Save("ColorSpeakerMute", Th.Hex(fx.C1)); }
            if (fxSel == "call") { C.CallEffect = fx.Enabled; host.Save("CallEffect", fx.Enabled ? "1" : "0"); }
            host.Save("Fx." + fxSel, fx.Serialize());
        }

        void BuildEffects()
        {
            var p = NewPage();
            p.AddItem(new Header("Effekte & Ereignisse", "Jedem Zustand und Ereignis eine Farbe oder einen Effekt zuordnen."));

            var list = new TriggerList(host);
            var enabled = new Toggle();
            var pick = new EffectPicker();
            var c1 = new ColorPicker();
            var c2 = new ColorPicker();
            var speed = new Slider();
            speed.Min = 1; speed.Max = 10; speed.Step = 1;
            speed.Format = v => v <= 3 ? "Langsam" : v <= 7 ? "Mittel" : "Schnell";
            speed.ShowValue = true;
            var test = Btn("Am Mikrofon zeigen", 1, "", 230, () => host.PreviewFx(CurFx().Clone(), 6000));

            fxPreview = new MicView(host);
            fxPreview.Height = Th.P(300);
            var started = DateTime.Now;
            fxPreview.Source = () =>
            {
                var fx = CurFx();
                var f = fx.Type == "solid" ? SolidFrame(fx.C1, host.Map.N) : Effects.Render(fx, (DateTime.Now - started).TotalMilliseconds, host.Map);
                int b = Math.Max(25, C.Brightness);
                if (b < 100) for (int i = 0; i < f.Length; i++) f[i] = (byte)(f[i] * b / 100);
                return f;
            };

            var name = new QTextBox();
            var match = new QTextBox();
            var dur = new Slider();
            dur.Min = 0; dur.Max = 120; dur.Step = 2;
            dur.Format = v => v == 0 ? "bis geöffnet" : v + " s";
            var focus = new Toggle();
            var solid = new Segmented();
            solid.Keys = new string[] { "0", "1", "2", "3" };
            solid.Labels = new string[] { "Aus", "Im Vordergrund", "+ Sprachchat", "Immer wenn offen" };
            var cue = new Toggle();
            var master = TogCfg("NotifyEnabled", c => c.NotifyEnabled, (c, v) => c.NotifyEnabled = v);

            var cardList = new Card("Auslöser").Add("", list, true, null);
            var cardFx = new Card("Effekt")
                .Add("Aktiv", enabled)
                .Add("Effekt", pick, true, null)
                .Add("Farbe 1", c1, true, null)
                .Add("Farbe 2", c2, true, null)
                .Add("Geschwindigkeit", speed, true, null)
                .Add("", test);
            var cardPrev = new Card("Vorschau").Add("", fxPreview, true, null);
            var cardRule = new Card("Benachrichtigung")
                .Add("Name", name, true, null)
                .Add("Erkennen an", match, true, "Programmname oder Text der Meldung, durch Komma getrennt")
                .Add("Dauer", dur, true, null)
                .Add("Stoppen, sobald das Programm geöffnet wird", focus)
                .Add("Einfarbig in Farbe 1 leuchten", solid, true, "z. B. während du mit Claude chattest – auch im Hintergrund per Sprachchat oder immer, wenn das Programm läuft")
                .Add("Auf kurzen Signalton reagieren", cue, false, "Erkennt „fertig“ am Ton des Programms im Hintergrund")
                .Add("Ereignisse überhaupt erkennen", master, false, "Taskleisten-Blinken und Windows-Benachrichtigungen");
            var cardHelp = new Card("Von außen auslösen")
                .Add("", new InfoBlock("Andere Programme (z. B. Claude-Code-Hooks, Skripte, Aufgabenplanung) können Effekte starten:\n\n" +
                    "QuadCastSync.exe event claude\n" +
                    "QuadCastSync.exe effect breathe FF8800 000000 5 10\n" +
                    "QuadCastSync.exe stop"), true, null);

            p.AddItem(cardList);
            p.AddItem(cardFx);
            p.AddItem(cardPrev);
            p.AddItem(cardRule);
            p.AddItem(cardHelp);

            bool loading = false;
            Action load = () =>
            {
                loading = true;
                var fx = CurFx();
                var info = Effects.Find(fx.Type) ?? Effects.All[0];
                bool baseState = Triggers.IsBase(fxSel);
                enabled.On = baseState || fx.Enabled;
                enabled.Enabled = !baseState;
                cardFx.SetLabel(enabled, "Aktiv", baseState ? "Grundzustand – immer aktiv" : (fxSel == "meeting" || fxSel == "onair" ? Triggers.Sub(fxSel) : null));
                pick.Value = fx.Type;
                c1.Value = fx.C1; c2.Value = fx.C2; speed.Value = fx.Speed;
                cardFx.ShowRow(c1, info.UsesC1);
                cardFx.ShowRow(c2, info.UsesC2);
                cardFx.ShowRow(speed, info.UsesSpeed);
                cardFx.SetLabel(c2, "Farbe 2", fx.Type == "breathe" || fx.Type == "heartbeat" ? "Grundton zwischen den Pulsen" :
                    fx.Type == "fire" ? "Farbe im heißen Kern" : fx.Type == "police" ? "rechte Seite" : null);
                var rule = CurRule();
                cardRule.Hidden = rule == null;
                if (rule != null)
                {
                    name.Value = rule.Name; match.Value = rule.Match; dur.Value = rule.Seconds; focus.On = rule.UntilFocus;
                    solid.Value = rule.SolidMode.ToString(); cue.On = rule.AudioCue;
                }
                cardFx.Title = "Effekt – " + list.LabelOf(fxSel);
                cardFx.Invalidate();
                list.Selected = fxSel;
                list.Invalidate();
                p.Arrange();
                loading = false;
            };
            Action changed = () =>
            {
                if (loading) return;
                SaveFx();
                list.Invalidate();
                load();
            };
            list.SelectedChanged += id => { fxSel = id; load(); };
            enabled.Changed += (s, e) => { CurFx().Enabled = enabled.On; changed(); };
            pick.Changed += (s, e) =>
            {
                var fx = CurFx();
                fx.Type = pick.Value;
                var info = Effects.Find(fx.Type);
                // sinnvolle zweite Farbe vorschlagen, wenn beide gleich sind
                if (info != null && info.UsesC2 && fx.C2 == fx.C1) fx.C2 = fx.Type == "breathe" || fx.Type == "heartbeat" ? Effects.Mix(fx.C1, 0, 0.88) : 0;
                changed();
            };
            c1.Changed += (s, e) => { CurFx().C1 = c1.Value; changed(); };
            c2.Changed += (s, e) => { CurFx().C2 = c2.Value; changed(); };
            speed.Changed += (s, e) => { if (!loading) CurFx().Speed = speed.Value; };
            speed.Committed += (s, e) => changed();
            name.Committed += (s, e) => { var r = CurRule(); if (r != null && name.Value.Trim().Length > 0) { r.Name = name.Value.Trim(); changed(); } };
            match.Committed += (s, e) => { var r = CurRule(); if (r != null) { r.Match = match.Value.Trim(); changed(); } };
            dur.Changed += (s, e) => { var r = CurRule(); if (r != null && !loading) r.Seconds = dur.Value; };
            dur.Committed += (s, e) => changed();
            focus.Changed += (s, e) => { var r = CurRule(); if (r != null) { r.UntilFocus = focus.On; changed(); } };
            solid.Changed += (s, e) => { var r = CurRule(); if (r != null) { r.SolidMode = int.Parse(solid.Value); changed(); } };
            cue.Changed += (s, e) => { var r = CurRule(); if (r != null) { r.AudioCue = cue.On; changed(); } };
            syncers.Add(load);
        }

        static byte[] SolidFrame(int c, int n)
        {
            var f = new byte[n * 3];
            for (int i = 0; i < n; i++) { f[i * 3] = (byte)(c >> 16); f[i * 3 + 1] = (byte)(c >> 8); f[i * 3 + 2] = (byte)c; }
            return f;
        }

        void BuildVolume()
        {
            var p = NewPage();
            p.AddItem(new Header("Lautstärke-Anzeige", "Ändert sich die Lautsprecher-Lautstärke, zeigt das Mikrofon kurz einen Balken."));
            p.AddItem(new Card("Balkenfarbe")
                .Add("Farbe", Seg("VolumeColorMode", new string[] { "current", "red", "blue", "white", "custom" },
                    new string[] { "Aktuell", "Rot", "Blau", "Weiß", "Eigene" }, c => c.VolumeColorMode, (c, v) => c.VolumeColorMode = v), true, "„Aktuell“ = Farbe des momentanen Zustands")
                .Add("Eigene Farbe", Col("ColorVolume", c => c.ColorVolume, (c, v) => c.ColorVolume = v, false, "volume"), true, null)
                .Add("Hintergrund", Col("ColorVolumeBg", c => c.ColorVolumeBg, (c, v) => c.ColorVolumeBg = v, true, "volume"), true, null));
            p.AddItem(new Card("Anzeige")
                .Add("Anzeigedauer", Sld("VolumeShowMs", 500, 5000, 100, v => (v / 1000.0).ToString("0.0") + " s", c => c.VolumeShowMs, (c, v) => c.VolumeShowMs = v), true, null)
                .Add("Balken von oben füllen", TogCfg("VolumeFlipY", c => c.VolumeFlipY, (c, v) => c.VolumeFlipY = v))
                .Add("", Btn("Jetzt testen", 1, "", 180, () => host.Preview("volume"))));
        }

        void BuildCalls()
        {
            var p = NewPage();
            p.AddItem(new Header("Teams & Anrufe", "Stummschaltung abgleichen und bei Anrufen bunt blinken."));
            p.AddItem(new Card("Synchronisierung")
                .Add("Tap-to-Mute in Windows übernehmen", TogCfg("SyncWindowsMute", c => c.SyncWindowsMute, (c, v) => c.SyncWindowsMute = v))
                .Add("Teams-Mikrofon mitschalten", TogCfg("TeamsSync", c => c.TeamsSync, (c, v) => c.TeamsSync = v), false, "Im Meeting synchron mit Mikrofon und Windows")
                .Add("Mute-Taste auswerten", Seg("TelephonyMode", new string[] { "auto", "toggle", "state", "off" },
                    new string[] { "Auto", "Umschalten", "Zustand", "Aus" }, c => c.TelephonyMode, (c, v) => c.TelephonyMode = v), true, "Nur ändern, wenn Tap-to-Mute nicht richtig erkannt wird"));
            var apps = new QTextBox();
            apps.Committed += (s, e) =>
            {
                var parts = new List<string>();
                foreach (var q in apps.Value.Split(',')) if (q.Trim().Length > 0) parts.Add(q.Trim().ToLowerInvariant());
                C.CallApps = parts.ToArray();
                host.Save("CallApps", string.Join(",", C.CallApps));
            };
            syncers.Add(() => apps.Value = string.Join(", ", C.CallApps));
            p.AddItem(new Card("Anrufe")
                .Add("Bunt blinken bei Anruf", TogCfg("CallEffect", c => c.CallEffect, (c, v) => c.CallEffect = v))
                .Add("Programme", apps, true, "Teil des Prozessnamens, durch Komma getrennt")
                .Add("", Btn("Effekt testen", 1, "", 180, () => host.Preview("call"))));
        }

        void BuildPower()
        {
            var p = NewPage();
            p.AddItem(new Header("Energie & Start", "Wann das Licht ausgeht und ob QuadCastSync mit Windows startet."));
            p.AddItem(new Card("Start")
                .Add("Mit Windows starten", Tog(() => host.Autostart, v => host.Autostart = v)));
            p.AddItem(new Card("Licht aus")
                .Add("Bei gesperrtem PC", TogCfg("OffWhenLocked", c => c.OffWhenLocked, (c, v) => c.OffWhenLocked = v))
                .Add("Bei ausgeschaltetem Bildschirm", TogCfg("OffWhenDisplayOff", c => c.OffWhenDisplayOff, (c, v) => c.OffWhenDisplayOff = v))
                .Add("Energiesparmodus, Herunterfahren", new InfoText("immer aus")));
        }

        void BuildDevice()
        {
            var p = NewPage();
            p.AddItem(new Header("Gerät & Protokoll", "Verbindung zum Mikrofon und Fehlersuche."));
            status = new StatusPill();
            status.IsOk = () => host.Connected;
            status.GetText = () => host.Connected ? "Verbunden" : "Nicht verbunden";
            var mic = new QTextBox();
            mic.Committed += (s, e) => { C.MicName = mic.Value.Trim(); host.Save("MicName", C.MicName); };
            syncers.Add(() => mic.Value = C.MicName);
            p.AddItem(new Card("Gerät")
                .Add("Status", status)
                .Add("Name des Mikrofons in Windows", mic, true, "Teil des Gerätenamens, Standard: QuadCast")
                .Add("Licht auffrischen alle", Sld("KeepAliveMs", 150, 600, 50, v => v + " ms", c => c.KeepAliveMs, (c, v) => c.KeepAliveMs = v), true,
                     "Kürzer = kein kurzes Bunt zwischendurch (Standard 300 ms)")
                .Add("", Btn("Neu verbinden", 0, "", 200, () => host.Reconnect())));
            p.AddItem(new Card("Protokoll")
                .Add("Ausführliches Protokoll", TogCfg("Log", c => c.EnableLog, (c, v) => c.EnableLog = v), false, "Wichtige Ereignisse werden immer protokolliert")
                .Add("", Btn("Protokoll öffnen", 0, "", 220, () => host.OpenLog()))
                .Add("", Btn("Einstellungsdatei öffnen", 0, "", 260, () => host.OpenIni())));
            p.AddItem(new Card("Über")
                .Add("QuadCastSync", new InfoText("Version " + host.Version))
                .Add("", Btn("QuadCastSync beenden", 2, "", 260, () => host.Quit())));
        }
    }

    // ------------------------------------------------------------------ Liste der Auslöser
    class TriggerList : QControl, IFlowHeight
    {
        readonly IHost host;
        public string Selected = "normal";
        public event Action<string> SelectedChanged;
        int hoverIdx = -1;
        public TriggerList(IHost host) { this.host = host; Cursor = Cursors.Hand; Height = Th.P(500); }

        List<string> Ids()
        {
            var l = new List<string>(Triggers.StateIds);
            for (int i = 1; i <= host.Cfg.Rules.Length; i++) l.Add("notify" + i);
            return l;
        }
        public string LabelOf(string id)
        {
            if (id.StartsWith("notify")) { int i = int.Parse(id.Substring(6)) - 1; return host.Cfg.Rules[i].Name; }
            return Triggers.Label(id);
        }
        string SubOf(string id)
        {
            if (id.StartsWith("notify"))
            {
                var r = host.Cfg.Rules[int.Parse(id.Substring(6)) - 1];
                return r.Match.Length > 0 ? r.Match : "noch nicht eingerichtet";
            }
            return Triggers.Sub(id);
        }
        int RowH { get { return Th.P(52); } }
        int HeaderH { get { return Th.P(30); } }
        int Y(int i) { return i * RowH + (i >= Triggers.StateIds.Length ? HeaderH * 2 : HeaderH); }
        public int PreferredH(int width) { return Y(Ids().Count); }
        int Hit(Point p) { var ids = Ids(); for (int i = 0; i < ids.Count; i++) if (p.Y >= Y(i) && p.Y < Y(i) + RowH - Th.P(4)) return i; return -1; }
        protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.Location); if (h != hoverIdx) { hoverIdx = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hoverIdx = -1; base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h >= 0) { Selected = Ids()[h]; Invalidate(); if (SelectedChanged != null) SelectedChanged(Selected); }
            base.OnMouseClick(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var ids = Ids();
            Th.Txt(g, "ZUSTÄNDE", Th.F(8f, FontStyle.Bold), Th.Dim, new Rectangle(0, 0, Width, HeaderH - Th.P(6)), Th.L);
            Th.Txt(g, "EREIGNISSE", Th.F(8f, FontStyle.Bold), Th.Dim, new Rectangle(0, Y(Triggers.StateIds.Length) - HeaderH, Width, HeaderH - Th.P(6)), Th.L);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                var fx = host.Cfg.GetFx(id);
                var r = new Rectangle(0, Y(i), Width - 1, RowH - Th.P(6));
                bool sel = id == Selected;
                using (var p = Th.Cut(new RectangleF(r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1), Th.P(9)))
                {
                    using (var b = new SolidBrush(sel ? Color.FromArgb(48, Th.Accent) : (i == hoverIdx ? Th.Hover : Th.Field))) g.FillPath(b, p);
                    using (var pen = new Pen(sel ? Th.Accent : Th.Border)) g.DrawPath(pen, p);
                }
                // Farbfeld des Effekts
                var sw = new RectangleF(r.X + Th.P(12), r.Y + r.Height / 2f - Th.P(11), Th.P(22), Th.P(22));
                using (var p = Th.Cut(sw, Th.P(5)))
                {
                    var info = fx != null ? Effects.Find(fx.Type) : null;
                    if (info != null && !info.UsesC1)
                    {
                        var blend = new ColorBlend();
                        blend.Colors = new Color[] { Color.Red, Color.Yellow, Color.Lime, Color.Cyan, Color.Blue, Color.Magenta };
                        blend.Positions = new float[] { 0f, .2f, .4f, .6f, .8f, 1f };
                        using (var b = new LinearGradientBrush(sw, Color.Red, Color.Blue, 45f)) { b.InterpolationColors = blend; g.FillPath(b, p); }
                    }
                    else if (fx != null && info != null && info.UsesC2)
                        using (var b = new LinearGradientBrush(sw, Th.Rgb(fx.C1), Th.Rgb(fx.C2), 45f)) g.FillPath(b, p);
                    else
                        using (var b = new SolidBrush(fx != null ? Th.Rgb(fx.C1) : Color.Black)) g.FillPath(b, p);
                    using (var pen = new Pen(Color.FromArgb(70, 255, 255, 255))) g.DrawPath(pen, p);
                }
                bool on = Triggers.IsBase(id) || (fx != null && fx.Enabled);
                int tx = r.X + Th.P(46);
                Th.Txt(g, LabelOf(id), Th.F(10f, sel ? FontStyle.Bold : FontStyle.Regular), on ? Th.Text : Th.Muted, new Rectangle(tx, r.Y + Th.P(5), r.Width - tx - Th.P(56), Th.P(22)), Th.L);
                Th.Txt(g, (fx != null ? Effects.Label(fx.Type) : "") + "  ·  " + SubOf(id), Th.F(8f), Th.Dim, new Rectangle(tx, r.Y + Th.P(25), r.Width - tx - Th.P(56), Th.P(18)), Th.L);
                Th.Txt(g, on ? "AN" : "AUS", Th.F(8f, FontStyle.Bold), on ? Th.Accent : Th.Dim, new Rectangle(r.Right - Th.P(56), r.Y, Th.P(44), r.Height), Th.R);
            }
        }
    }

    // ------------------------------------------------------------------ Effekt-Auswahl
    class EffectPicker : QControl, IFlowHeight
    {
        string val = "solid";
        public event EventHandler Changed;
        int hoverIdx = -1;
        public EffectPicker() { Cursor = Cursors.Hand; Height = Th.P(120); }
        public string Value { get { return val; } set { if (val != value) { val = value; Invalidate(); } } }
        int ChipH { get { return Th.P(34); } }
        int Gap { get { return Th.P(6); } }
        int Per(int w) { return Math.Max(2, (w + Gap) / (Th.P(118) + Gap)); }
        public int PreferredH(int width) { int per = Per(width); int rows = (Effects.All.Length + per - 1) / per; return rows * ChipH + (rows - 1) * Gap; }
        Rectangle Chip(int i)
        {
            int per = Per(Width);
            int w = (Width - (per - 1) * Gap) / per;
            return new Rectangle((i % per) * (w + Gap), (i / per) * (ChipH + Gap), w, ChipH);
        }
        int Hit(Point p) { for (int i = 0; i < Effects.All.Length; i++) if (Chip(i).Contains(p)) return i; return -1; }
        protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.Location); if (h != hoverIdx) { hoverIdx = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hoverIdx = -1; base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h >= 0 && Effects.All[h].Key != val) { Value = Effects.All[h].Key; if (Changed != null) Changed(this, EventArgs.Empty); }
            base.OnMouseClick(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            for (int i = 0; i < Effects.All.Length; i++)
            {
                var r = Chip(i);
                bool sel = Effects.All[i].Key == val;
                using (var p = Th.Cut(new RectangleF(r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1), Th.P(7)))
                {
                    using (var b = new SolidBrush(sel ? Th.Accent : (i == hoverIdx ? Th.Hover : Th.Field))) g.FillPath(b, p);
                    if (!sel) using (var pen = new Pen(Th.Border)) g.DrawPath(pen, p);
                }
                Th.Txt(g, Effects.All[i].Label, Th.F(8.5f, sel ? FontStyle.Bold : FontStyle.Regular), sel ? Color.White : Th.Text, r, Th.C);
            }
        }
    }

    class InfoBlock : QControl, IFlowHeight
    {
        public InfoBlock(string text) { Text = text; Height = Th.P(90); }
        public int PreferredH(int width)
        {
            var sz = TextRenderer.MeasureText(Text, Th.F(9f), new Size(width, 1000), TextFormatFlags.WordBreak);
            return sz.Height + Th.P(6);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            TextRenderer.DrawText(g, Text, Th.F(9f), ClientRectangle, Th.Muted, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }
    }

    class InfoText : QControl
    {
        public InfoText(string text) { Text = text; Size = new Size(Th.P(130), Th.P(28)); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            Th.Txt(g, Text, Th.F(10f), Th.Muted, ClientRectangle, Th.R);
        }
    }

    // ------------------------------------------------------------------ Schnellmenü-Kachel
    class Tile : QControl
    {
        public string Glyph;
        public Func<bool> IsOn;
        public Func<string> Label;
        public Tile(string glyph, Func<string> label, Func<bool> isOn) { Glyph = glyph; Label = label; IsOn = isOn; Cursor = Cursors.Hand; BackColor = Th.Card; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            bool on = IsOn != null && IsOn();
            var r = new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f);
            using (var p = Th.Cut(r, Th.P(10)))
            {
                if (on)
                    using (var b = new LinearGradientBrush(r, hover ? Color.FromArgb(255, 70, 95) : Th.Accent, Th.AccentDark, 60f)) g.FillPath(b, p);
                else
                    using (var b = new SolidBrush(hover ? Th.Hover : Color.FromArgb(31, 31, 31))) g.FillPath(b, p);
                if (!on) using (var pen = new Pen(Th.Border)) g.DrawPath(pen, p);
            }
            Color c = on ? Color.White : Th.Text;
            Th.Txt(g, Glyph, Th.Icon(13f), c, new Rectangle(Th.P(12), Th.P(10), Th.P(24), Th.P(24)), Th.L);
            Th.Txt(g, Label(), Th.F(9f, FontStyle.Bold), c, new Rectangle(Th.P(12), Height - Th.P(30), Width - Th.P(16), Th.P(22)), Th.L);
        }
    }

    // ------------------------------------------------------------------ Schnellmenü
    class Flyout : Form
    {
        readonly IHost host;
        readonly MicView mic;
        readonly List<Tile> tiles = new List<Tile>();
        readonly Slider bright;
        readonly ColorPicker color;
        readonly Timer timer = new Timer();
        DateTime shownAt;
        Config C { get { return host.Cfg; } }
        const int W = 392;

        public Flyout(IHost host)
        {
            this.host = host;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Th.Card;
            DoubleBuffered = true;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Hide(); };

            int pad = Th.P(18), w = Th.P(W);
            mic = new MicView(host);
            mic.BackColor = Th.Card;
            mic.SetBounds(pad - Th.P(6), pad - Th.P(4), Th.P(64), Th.P(92));
            Controls.Add(mic);

            var gear = new QButton("", 0);
            gear.Glyph = "";
            gear.SetBounds(w - pad - Th.P(40), pad, Th.P(40), Th.P(40));
            gear.Click += (s, e) => { Hide(); host.OpenSettings(); };
            Controls.Add(gear);

            int y = pad + Th.P(98);
            int gap = Th.P(10), tw = (w - 2 * pad - 2 * gap) / 3, th = Th.P(76);
            AddTile("", () => host.MicMuted ? "Mikro stumm" : "Mikro an", () => !host.MicMuted, () => host.ToggleMicMute());
            AddTile("", () => "Teams-Sync", () => C.TeamsSync, () => Flip("TeamsSync", v => C.TeamsSync = v, C.TeamsSync));
            AddTile("", () => "Anruf-Effekt", () => C.CallEffect, () => Flip("CallEffect", v => C.CallEffect = v, C.CallEffect));
            AddTile("", () => "Aus bei Sperre", () => C.OffWhenLocked, () => Flip("OffWhenLocked", v => C.OffWhenLocked = v, C.OffWhenLocked));
            AddTile("", () => "Autostart", () => host.Autostart, () => host.Autostart = !host.Autostart);
            AddTile("\uEA8F", () => "Ereignisse", () => C.NotifyEnabled, () => { Flip("NotifyEnabled", v => C.NotifyEnabled = v, C.NotifyEnabled); if (!C.NotifyEnabled) host.StopEffect(); });
            for (int i = 0; i < tiles.Count; i++)
                tiles[i].SetBounds(pad + (i % 3) * (tw + gap), y + (i / 3) * (th + gap), tw, th);
            y += 2 * th + gap + Th.P(20);

            var sun = new InfoGlyph("");
            sun.SetBounds(pad, y, Th.P(26), Th.P(30));
            Controls.Add(sun);
            bright = new Slider();
            bright.Min = 5; bright.Max = 100; bright.Step = 5;
            bright.Format = v => v + " %";
            bright.SetBounds(pad + Th.P(32), y, w - 2 * pad - Th.P(32), Th.P(30));
            bright.Changed += (s, e) => C.Brightness = bright.Value;
            bright.Committed += (s, e) => host.Save("Brightness", bright.Value.ToString());
            Controls.Add(bright);
            y += Th.P(44);

            color = new ColorPicker();
            color.AllowOff = false;
            color.Colors = new int[] { 0xFF0000, 0xFF5A00, 0x00E05A, 0x00D5FF, 0x0050FF, 0x8A2BFF, 0xFFFFFF };
            color.SetBounds(pad, y, w - 2 * pad, Th.P(30));
            color.Changed += (s, e) => { C.ColorNormal = color.Value; host.Save("ColorNormal", Th.Hex(color.Value)); host.Preview("normal"); };
            Controls.Add(color);
            y += Th.P(30) + Th.P(22);

            var settings = new QButton("Einstellungen", 1);
            settings.Glyph = "";
            var reconnect = new QButton("", 0);
            reconnect.Glyph = "";
            var quit = new QButton("", 2);
            quit.Glyph = "";
            int bw = Th.P(44);
            settings.SetBounds(pad, y, w - 2 * pad - 2 * (bw + gap), Th.P(40));
            reconnect.SetBounds(w - pad - 2 * bw - gap, y, bw, Th.P(40));
            quit.SetBounds(w - pad - bw, y, bw, Th.P(40));
            settings.Click += (s, e) => { Hide(); host.OpenSettings(); };
            reconnect.Click += (s, e) => host.Reconnect();
            quit.Click += (s, e) => { Hide(); host.Quit(); };
            Controls.Add(settings); Controls.Add(reconnect); Controls.Add(quit);
            y += Th.P(40) + pad;

            ClientSize = new Size(w, y);
            using (var p = Th.Cut(new RectangleF(0, 0, w, y), Th.P(18))) Region = new Region(p);

            timer.Interval = 50;
            timer.Tick += (s, e) => { mic.Invalidate(); Invalidate(new Rectangle(Th.P(80), 0, Th.P(240), Th.P(90))); foreach (var t in tiles) t.Invalidate(); };
            Deactivate += (s, e) => { if ((DateTime.Now - shownAt).TotalMilliseconds > 200) Hide(); };
            VisibleChanged += (s, e) => { if (Visible) timer.Start(); else timer.Stop(); };
        }

        void AddTile(string glyph, Func<string> label, Func<bool> on, Action click)
        {
            var t = new Tile(glyph, label, on);
            t.Click += (s, e) => { click(); t.Invalidate(); };
            tiles.Add(t);
            Controls.Add(t);
        }

        void Flip(string key, Action<bool> set, bool current)
        {
            set(!current);
            host.Save(key, !current ? "1" : "0");
        }

        public void ShowNearTray()
        {
            bright.Value = C.Brightness;
            color.Value = C.ColorNormal;
            var scr = Screen.FromPoint(Cursor.Position);
            var wa = scr.WorkingArea;
            int x = wa.Right - Width - Th.P(12), y = wa.Bottom - Height - Th.P(12);
            // Taskleiste oben oder seitlich: in die Nähe des Mauszeigers
            if (wa.Top > scr.Bounds.Top) y = wa.Top + Th.P(12);
            if (wa.Left > scr.Bounds.Left) x = wa.Left + Th.P(12);
            Location = new Point(x, y);
            shownAt = DateTime.Now;
            Show();
            Activate();
            try { UiNative.SetForegroundWindow(Handle); } catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Th.Card);
            int w = ClientSize.Width, h = ClientSize.Height;
            using (var b = new LinearGradientBrush(new Rectangle(0, 0, w, 4), Th.Accent, Color.FromArgb(0, Th.Accent), 0f))
                g.FillRectangle(b, 0, 0, w, Th.P(3));
            using (var p = Th.Cut(new RectangleF(.5f, .5f, w - 1.5f, h - 1.5f), Th.P(18)))
            using (var pen = new Pen(Th.Border)) g.DrawPath(pen, p);
            int x = Th.P(84);
            Th.Txt(g, "QuadCast 2 S", Th.F(13f, FontStyle.Bold), Th.Text, new Rectangle(x, Th.P(22), w - x - Th.P(70), Th.P(26)), Th.L);
            bool ok = host.Connected;
            int d = Th.P(8);
            using (var b = new SolidBrush(ok ? Th.Ok : Th.Accent)) g.FillEllipse(b, x + Th.P(1), Th.P(56), d, d);
            Th.Txt(g, (ok ? "Verbunden" : "Nicht verbunden") + "  ·  " + Th.StateLabel(host.State), Th.F(9f), Th.Muted, new Rectangle(x + Th.P(14), Th.P(49), w - x - Th.P(80), Th.P(22)), Th.L);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80; // WS_EX_TOOLWINDOW: nicht in Alt+Tab
                return cp;
            }
        }
    }

    class InfoGlyph : QControl
    {
        readonly string glyph;
        public InfoGlyph(string g) { glyph = g; }
        protected override void OnPaint(PaintEventArgs e) { var g = Prep(e); Th.Txt(g, glyph, Th.Icon(12f), Th.Muted, ClientRectangle, Th.C); }
    }
}
