// QuadCastSync – Licht-Effekte, Auslöser und Ereignis-Erkennung

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace QuadCastSync
{
    // ------------------------------------------------------------------ Ein Effekt mit Einstellungen
    class Fx
    {
        public bool Enabled = true;
        public string Type = "solid";
        public int C1 = 0xFF0000, C2 = 0x000000;
        public int Speed = 5; // 1..10

        public Fx() { }
        public Fx(string type, int c1, int c2, int speed) { Type = type; C1 = c1; C2 = c2; Speed = speed; }
        public Fx Clone() { var f = new Fx(Type, C1, C2, Speed); f.Enabled = Enabled; return f; }

        public string Serialize()
        {
            return (Enabled ? "1" : "0") + "," + Type + "," + C1.ToString("X6") + "," + C2.ToString("X6") + "," + Speed;
        }

        public static Fx Parse(string s, Fx fallback)
        {
            var f = fallback != null ? fallback.Clone() : new Fx();
            try
            {
                var p = s.Split(',');
                int i = 0;
                if (p.Length >= 5) f.Enabled = p[i++].Trim() == "1";
                if (p.Length > i) { string t = p[i++].Trim().ToLowerInvariant(); if (Effects.Find(t) != null) f.Type = t; }
                if (p.Length > i) f.C1 = Convert.ToInt32(p[i++].Trim().TrimStart('#'), 16) & 0xFFFFFF;
                if (p.Length > i) f.C2 = Convert.ToInt32(p[i++].Trim().TrimStart('#'), 16) & 0xFFFFFF;
                if (p.Length > i) f.Speed = Math.Max(1, Math.Min(10, int.Parse(p[i++].Trim())));
            }
            catch { }
            return f;
        }
    }

    // ------------------------------------------------------------------ Regel für Benachrichtigungen
    class NotifyRule
    {
        public string Name = "", Match = "";
        public int Seconds = 8;          // 0 = bis das Programm geöffnet wird
        public bool UntilFocus = true;
        // feste Farbe 1: 0 = aus, 1 = im Vordergrund, 2 = im Vordergrund oder bei Sprachgespräch, 3 = solange das Programm läuft
        public int SolidMode;
        public bool AudioCue;     // kurzer Signalton des Programms im Hintergrund löst aus
        public Fx Fx = new Fx("blink", 0xFFFFFF, 0, 5);

        public string[] Keywords()
        {
            var l = new List<string>();
            foreach (var k in (Match ?? "").Split(',')) if (k.Trim().Length > 0) l.Add(k.Trim().ToLowerInvariant());
            return l.ToArray();
        }

        public bool Hits(string haystack)
        {
            if (string.IsNullOrEmpty(haystack)) return false;
            foreach (var k in Keywords()) if (haystack.Contains(k)) return true;
            return false;
        }

        public string Serialize()
        {
            return (Fx.Enabled ? "1" : "0") + "|" + Clean(Name) + "|" + Clean(Match) + "|" + Seconds + "|" + (UntilFocus ? "1" : "0") + "|" +
                   Fx.Type + "," + Fx.C1.ToString("X6") + "," + Fx.C2.ToString("X6") + "," + Fx.Speed + "|" +
                   SolidMode + "|" + (AudioCue ? "1" : "0") + "|2";
        }
        static string Clean(string s) { return (s ?? "").Replace("|", " ").Replace("\r", " ").Replace("\n", " ").Trim(); }

        public static NotifyRule Parse(string s, NotifyRule fallback)
        {
            var r = fallback ?? new NotifyRule();
            try
            {
                var p = s.Split('|');
                if (p.Length < 6) return r;
                var n = new NotifyRule();
                n.Name = p[1].Trim();
                n.Match = p[2].Trim();
                n.Seconds = Math.Max(0, Math.Min(600, int.Parse(p[3].Trim())));
                n.UntilFocus = p[4].Trim() == "1";
                n.Fx = Fx.Parse("1," + p[5], r.Fx);
                n.Fx.Enabled = p[0].Trim() == "1";
                int sm;
                n.SolidMode = p.Length > 6 && int.TryParse(p[6].Trim(), out sm) ? Math.Max(0, Math.Min(3, sm)) : r.SolidMode;
                // Claude: bisher "nur Vordergrund" -> jetzt auch bei Sprachgespräch im Hintergrund
                if (n.SolidMode == 1 && n.Name == "Claude" && p.Length < 9) n.SolidMode = 2;
                n.AudioCue = p.Length > 7 ? p[7].Trim() == "1" : r.AudioCue;
                return n;
            }
            catch { return r; }
        }

        public static NotifyRule Make(bool on, string name, string match, int sec, bool focus, Fx fx)
        {
            var r = new NotifyRule { Name = name, Match = match, Seconds = sec, UntilFocus = focus, Fx = fx };
            r.Fx.Enabled = on;
            return r;
        }
    }

    // ------------------------------------------------------------------ Anordnung der LEDs für Effekte
    class LedMap
    {
        public int N, Cols, Rows;
        public int[] Col, Row;
        public double[] H; // 0 = unten, 1 = oben
    }

    class EffectInfo
    {
        public string Key, Label;
        public bool UsesC1, UsesC2, UsesSpeed;
        public EffectInfo(string k, string l, bool c1, bool c2, bool sp) { Key = k; Label = l; UsesC1 = c1; UsesC2 = c2; UsesSpeed = sp; }
    }

    // ------------------------------------------------------------------ Effekt-Berechnung
    static class Effects
    {
        public static readonly EffectInfo[] All = {
            new EffectInfo("solid", "Feste Farbe", true, false, false),
            new EffectInfo("blink", "Blinken", true, true, true),
            new EffectInfo("breathe", "Atmen", true, true, true),
            new EffectInfo("fade", "Farbwechsel", true, true, true),
            new EffectInfo("heartbeat", "Herzschlag", true, true, true),
            new EffectInfo("strobe", "Blitz", true, true, true),
            new EffectInfo("wave", "Welle", true, true, true),
            new EffectInfo("scanner", "Lauflicht", true, true, true),
            new EffectInfo("fill", "Füllen", true, true, true),
            new EffectInfo("sparkle", "Funkeln", true, true, true),
            new EffectInfo("police", "Blaulicht", true, true, true),
            new EffectInfo("fire", "Feuer", true, true, true),
            new EffectInfo("rainbow", "Regenbogen", false, false, true),
            new EffectInfo("rainbowwave", "Regenbogen-Welle", false, false, true),
            new EffectInfo("rainbowblink", "Regenbogen blinkend", false, false, true),
        };

        public static EffectInfo Find(string key)
        {
            foreach (var e in All) if (e.Key == key) return e;
            return null;
        }

        public static string Label(string key) { var e = Find(key); return e != null ? e.Label : key; }

        // Zyklen pro Sekunde je nach Geschwindigkeit (1 = gemächlich, 10 = schnell)
        static double Rate(int speed) { return 0.22 * Math.Pow(1.36, Math.Max(1, Math.Min(10, speed)) - 1); }

        static double Frac(double x) { return x - Math.Floor(x); }
        static double Tri(double x) { double f = Frac(x); return f < 0.5 ? f * 2 : 2 - f * 2; }

        public static int Mix(int a, int b, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            int r = (int)(((a >> 16) & 255) + ((((b >> 16) & 255) - ((a >> 16) & 255)) * t));
            int g = (int)(((a >> 8) & 255) + ((((b >> 8) & 255) - ((a >> 8) & 255)) * t));
            int bl = (int)((a & 255) + (((b & 255) - (a & 255)) * t));
            return (r << 16) | (g << 8) | bl;
        }

        public static int Hsv(double h, double v)
        {
            h = ((h % 360) + 360) % 360;
            double x = 1 - Math.Abs((h / 60) % 2 - 1);
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = 1; g = x; }
            else if (h < 120) { r = x; g = 1; }
            else if (h < 180) { g = 1; b = x; }
            else if (h < 240) { g = x; b = 1; }
            else if (h < 300) { r = x; b = 1; }
            else { r = 1; b = x; }
            return ((int)(r * 255 * v) << 16) | ((int)(g * 255 * v) << 8) | (int)(b * 255 * v);
        }

        static double Hash(int a, long b)
        {
            unchecked
            {
                long h = a * 374761393L + b * 668265263L;
                h = (h ^ (h >> 13)) * 1274126177L;
                h ^= h >> 16;
                return (h & 0xFFFF) / 65535.0;
            }
        }

        // Weiches Rauschen über die Zeit (für Feuer/Funkeln)
        static double Noise(int led, double t)
        {
            long i = (long)Math.Floor(t);
            double f = t - i;
            f = f * f * (3 - 2 * f);
            return Hash(led, i) * (1 - f) + Hash(led, i + 1) * f;
        }

        public static byte[] Render(Fx fx, double ms, LedMap m)
        {
            var f = new byte[m.N * 3];
            double t = ms / 1000.0;
            double cyc = t * Rate(fx.Speed);
            int c1 = fx.C1, c2 = fx.C2;
            for (int i = 0; i < m.N; i++)
            {
                int col;
                double h = m.H[i];
                double x = m.Cols > 1 ? m.Col[i] / (double)(m.Cols - 1) : 0;
                switch (fx.Type)
                {
                    case "blink": col = Frac(cyc) < 0.5 ? c1 : c2; break;
                    case "breathe": col = Mix(c2, c1, Math.Pow((1 - Math.Cos(2 * Math.PI * cyc)) / 2, 1.6)); break;
                    case "fade": col = Mix(c1, c2, (1 - Math.Cos(Math.PI * cyc)) / 2); break;
                    case "strobe": col = Frac(cyc * 1.5) < 0.07 ? c1 : c2; break;
                    case "heartbeat":
                        {
                            double p = Frac(cyc * 0.8);
                            double k = Math.Max(Math.Exp(-p * 28), p > 0.22 ? Math.Exp(-(p - 0.22) * 22) * 0.8 : 0);
                            col = Mix(c2, c1, k);
                            break;
                        }
                    case "wave":
                        {
                            double v = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (h * 1.1 - cyc));
                            col = Mix(c2, c1, v * v);
                            break;
                        }
                    case "scanner":
                        {
                            double pos = Tri(cyc * 0.5);
                            double d = Math.Abs(x - pos) * Math.Max(4, m.Cols) / 2.2;
                            col = Mix(c2, c1, Math.Max(0, 1 - d));
                            break;
                        }
                    case "fill": col = h <= Tri(cyc * 0.5) * 1.02 ? c1 : c2; break;
                    case "sparkle":
                        {
                            double tt = cyc * 6;
                            long slot = (long)Math.Floor(tt);
                            double r = Hash(i, slot);
                            double k = r < 0.12 ? 1 - Frac(tt) : 0;
                            col = Mix(c2, c1, k);
                            break;
                        }
                    case "police":
                        {
                            double p = Frac(cyc * 0.8);
                            bool left = x < 0.5;
                            bool on = left ? (p < 0.1 || (p >= 0.2 && p < 0.3)) : ((p >= 0.5 && p < 0.6) || (p >= 0.7 && p < 0.8));
                            col = on ? (left ? c1 : c2) : 0;
                            break;
                        }
                    case "fire":
                        {
                            double n = Noise(i, t * (2 + fx.Speed * 0.9));
                            double heat = Math.Max(0, Math.Min(1, (1 - h) * 0.9 + n * 0.55 - 0.2));
                            col = Mix(0, Mix(c1, c2, Math.Max(0, heat - 0.45) * 1.8), Math.Min(1, heat * 1.6));
                            break;
                        }
                    case "rainbow": col = Hsv(cyc * 120, 1); break;
                    case "rainbowwave": col = Hsv(cyc * 120 + x * 240 + h * 60, 1); break;
                    case "rainbowblink":
                        col = Frac(cyc * 2.2) < 0.64 ? Hsv(t * 300 + m.Row[i] * 40 + m.Col[i] * 6, 1) : 0;
                        break;
                    default: col = c1; break;
                }
                f[i * 3] = (byte)(col >> 16);
                f[i * 3 + 1] = (byte)(col >> 8);
                f[i * 3 + 2] = (byte)col;
            }
            return f;
        }
    }

    // ------------------------------------------------------------------ Auslöser (Zustände und Ereignisse)
    static class Triggers
    {
        public static readonly string[] StateIds = { "normal", "micmute", "spkmute", "call", "avatar", "meeting", "onair" };
        public static string Label(string id)
        {
            switch (id)
            {
                case "normal": return "Normalbetrieb";
                case "micmute": return "Mikrofon stumm";
                case "spkmute": return "Lautsprecher stumm";
                case "call": return "Eingehender Anruf";
                case "meeting": return "Im Teams-Meeting";
                case "avatar": return "Gespräch mit Avatar";
                case "onair": return "Mikrofon in Benutzung";
                default: return id;
            }
        }
        public static string Sub(string id)
        {
            switch (id)
            {
                case "normal": return "Grundzustand";
                case "micmute": return "Tap-to-Mute oder Windows stumm";
                case "spkmute": return "Lautsprecher in Windows stumm";
                case "call": return "Teams/WhatsApp klingelt";
                case "meeting": return "Teams-Meeting erkannt (Teams-Sync an)";
                case "avatar": return "Avatar-App meldet ein laufendes Gespräch";
                case "onair": return "Ein Programm nimmt gerade auf";
                default: return "";
            }
        }
        public static bool IsBase(string id) { return id == "normal" || id == "micmute" || id == "spkmute"; }

        public static Fx DefaultFx(string id)
        {
            switch (id)
            {
                case "normal": return new Fx("solid", 0xFF0000, 0x200000, 4);
                case "micmute": return new Fx("solid", 0x000000, 0x000000, 4);
                case "spkmute": return new Fx("solid", 0xFFFFFF, 0x000000, 4);
                case "call": return new Fx("rainbowblink", 0xFF00C8, 0x000000, 6);
                case "meeting": { var f = new Fx("breathe", 0xFF0000, 0x300000, 3); f.Enabled = false; return f; }
                case "avatar": return new Fx("solid", 0x0050FF, 0x000A30, 4);
                case "onair": { var f = new Fx("solid", 0xFF0000, 0x000000, 3); f.Enabled = false; return f; }
            }
            return new Fx();
        }

        static NotifyRule Claude()
        {
            var r = NotifyRule.Make(true, "Claude", "claude", 0, true, new Fx("breathe", 0xD97757, 0x1A0904, 4));
            r.SolidMode = 2;
            r.AudioCue = true;
            return r;
        }

        public static NotifyRule[] DefaultRules()
        {
            return new NotifyRule[] {
                Claude(),
                NotifyRule.Make(true, "Teams-Nachricht", "ms-teams,microsoft teams", 10, true, new Fx("blink", 0x6264A7, 0x000000, 4)),
                NotifyRule.Make(true, "WhatsApp", "whatsapp", 10, true, new Fx("fade", 0x25D366, 0x003A14, 5)),
                NotifyRule.Make(false, "Outlook / Mail", "outlook,olk", 10, true, new Fx("breathe", 0x0078D4, 0x000814, 5)),
                NotifyRule.Make(false, "Eigene Regel 1", "", 8, false, new Fx("sparkle", 0xFFFFFF, 0x000000, 6)),
                NotifyRule.Make(false, "Eigene Regel 2", "", 8, false, new Fx("police", 0xFF0000, 0x0000FF, 6)),
            };
        }
    }

    // ------------------------------------------------------------------ Ereignis-Erkennung
    // 1) Programme, deren Taskleisten-Symbol blinkt (Shell-Hook)
    // 2) Windows-Benachrichtigungen (Toast-Fenster, Text über die Bedienungshilfen)
    // 3) Befehle von einem zweiten Programmaufruf (z. B. "QuadCastSync.exe event claude")
    class Notifier : NativeWindow, IDisposable
    {
        public const string IpcTitle = "QuadCastSync.Ipc";
        public event Action<string, string, string> Notification; // Quelle, Programm, Text
        public event Action<string> Command;
        readonly int shellMsg;
        Thread toastThread;
        volatile bool running = true;
        readonly Control invoker;

        public Notifier(Control invoker)
        {
            this.invoker = invoker;
            var cp = new CreateParams();
            cp.Caption = IpcTitle;
            CreateHandle(cp);
            try
            {
                shellMsg = N.RegisterWindowMessage("SHELLHOOK");
                if (!N.RegisterShellHookWindow(Handle)) Log.E("Shell-Hook konnte nicht registriert werden");
            }
            catch (Exception ex) { Log.E("Shell-Hook: " + ex.Message); }

            toastThread = new Thread(ToastLoop);
            toastThread.IsBackground = true;
            toastThread.Name = "Benachrichtigungen";
            toastThread.SetApartmentState(ApartmentState.MTA);
            toastThread.Start();
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_COPYDATA = 0x4A;
            if (shellMsg != 0 && m.Msg == shellMsg)
            {
                int code = (int)m.WParam;
                if (code == 0x8006) // HSHELL_FLASH
                {
                    IntPtr hwnd = m.LParam;
                    string proc = ProcessOf(hwnd), title = Title(hwnd);
                    Log.W("Taskleiste blinkt: " + proc + " – " + title);
                    if (Notification != null) Notification("Taskleiste", proc, title);
                }
            }
            else if (m.Msg == WM_COPYDATA)
            {
                try
                {
                    var cds = (N.COPYDATASTRUCT)Marshal.PtrToStructure(m.LParam, typeof(N.COPYDATASTRUCT));
                    // die Länge enthält das abschließende Nullzeichen – abschneiden, sonst wird z. B. "off" nicht erkannt
                    string s = Marshal.PtrToStringUni(cds.lpData, cds.cbData / 2).TrimEnd('\0').Trim();
                    if (Command != null) Command(s);
                    m.Result = (IntPtr)1;
                    return;
                }
                catch { }
            }
            base.WndProc(ref m);
        }

        // Benachrichtigungs-Fenster von Windows beobachten
        void ToastLoop()
        {
            var visible = new HashSet<IntPtr>();
            while (running)
            {
                Thread.Sleep(500);
                try
                {
                    var now = new List<IntPtr>();
                    N.EnumWindows((h, l) =>
                    {
                        if (!N.IsWindowVisible(h)) return true;
                        var cls = new StringBuilder(128);
                        N.GetClassName(h, cls, cls.Capacity);
                        if (cls.ToString() != "Windows.UI.Core.CoreWindow") return true;
                        string t = Title(h).ToLowerInvariant();
                        if (t.Contains("benachrichtigung") || t.Contains("notification")) now.Add(h);
                        return true;
                    }, IntPtr.Zero);
                    foreach (var h in now)
                    {
                        if (visible.Contains(h)) continue;
                        Thread.Sleep(250); // Inhalt aufbauen lassen
                        string text = ReadText(h);
                        Log.W("Windows-Benachrichtigung: " + text);
                        string captured = text;
                        try { invoker.BeginInvoke((Action)(() => { if (Notification != null) Notification("Benachrichtigung", "", captured); })); } catch { }
                    }
                    visible = new HashSet<IntPtr>(now);
                }
                catch (Exception ex) { Log.W("Benachrichtigungen: " + ex.Message); Thread.Sleep(3000); }
            }
        }

        static string ReadText(IntPtr h)
        {
            try
            {
                var el = AutomationElement.FromHandle(h);
                if (el == null) return "";
                var sb = new StringBuilder();
                var all = el.FindAll(TreeScope.Descendants, Condition.TrueCondition);
                int n = 0;
                foreach (AutomationElement e in all)
                {
                    string name = "";
                    try { name = e.Current.Name ?? ""; } catch { }
                    if (name.Length > 0) { sb.Append(name).Append(" | "); if (++n > 40) break; }
                }
                return sb.ToString();
            }
            catch { return ""; }
        }

        public static string Title(IntPtr h)
        {
            var sb = new StringBuilder(256);
            N.GetWindowText(h, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string ProcessOf(IntPtr h)
        {
            try
            {
                uint pid;
                N.GetWindowThreadProcessId(h, out pid);
                return Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant();
            }
            catch { return ""; }
        }

        public static string ForegroundProcess() { return ProcessOf(N.GetForegroundWindow()); }
        public static IntPtr ForegroundWindow() { return N.GetForegroundWindow(); }

        // Befehl an die laufende Instanz senden
        public static bool Send(string text)
        {
            IntPtr h = N.FindWindow(null, IpcTitle);
            if (h == IntPtr.Zero) return false;
            IntPtr buf = Marshal.StringToHGlobalUni(text);
            try
            {
                var cds = new N.COPYDATASTRUCT { dwData = IntPtr.Zero, cbData = (text.Length + 1) * 2, lpData = buf };
                IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(cds));
                try
                {
                    Marshal.StructureToPtr(cds, p, false);
                    IntPtr res;
                    N.SendMessageTimeout(h, 0x4A, IntPtr.Zero, p, 2, 3000, out res);
                    return true;
                }
                finally { Marshal.FreeHGlobal(p); }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        public void Dispose()
        {
            running = false;
            try { N.DeregisterShellHookWindow(Handle); } catch { }
            try { DestroyHandle(); } catch { }
        }

        static class N
        {
            public delegate bool EnumProc(IntPtr h, IntPtr l);
            [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
            [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
            [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
            [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string s);
            [DllImport("user32.dll")] public static extern bool RegisterShellHookWindow(IntPtr h);
            [DllImport("user32.dll")] public static extern bool DeregisterShellHookWindow(IntPtr h);
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
            [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l, int flags, int timeout, out IntPtr result);
            [StructLayout(LayoutKind.Sequential)]
            public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }
        }
    }
}
