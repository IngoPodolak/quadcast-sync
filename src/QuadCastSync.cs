// QuadCastSync – Mute-Sync und Lichtsteuerung für HyperX QuadCast 2 S
// Kompilieren: build.cmd doppelklicken (nutzt den in Windows enthaltenen C#-Compiler)
// Licht-Protokoll nach OpenRGB (HyperXMicrophoneV2Controller, GPL-2.0-or-later)

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace QuadCastSync
{
    // ------------------------------------------------------------------ Log
    static class Log
    {
        static readonly object Sync = new object();
        public static string FilePath;

        public static void Init(string path)
        {
            FilePath = path;
            try { if (File.Exists(path) && new FileInfo(path).Length > 5 * 1024 * 1024) File.Delete(path); }
            catch { }
            // Protokoll trotz Logs nicht zu groß werden lassen: wird in Append rotiert
        }

        public static bool Enabled = false;

        // Ausführliches Protokoll (nur mit Log=1)
        public static void W(string msg)
        {
            if (!Enabled) return;
            Append("   ", msg);
        }

        // Wichtige Ereignisse (Lücken, Fehler, Neuverbindungen) – immer protokolliert
        public static void E(string msg)
        {
            Append(" ! ", msg);
        }

        static void Append(string tag, string msg)
        {
            if (FilePath == null) return;
            lock (Sync)
            {
                try
                {
                    var fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        string old = Path.ChangeExtension(FilePath, ".alt.log");
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(FilePath, old);
                    }
                    File.AppendAllText(FilePath,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + tag + msg + Environment.NewLine,
                        Encoding.UTF8);
                }
                catch { }
            }
        }

        public static string Hex(byte[] b, int max)
        {
            var sb = new StringBuilder();
            int n = Math.Min(b.Length, max);
            for (int i = 0; i < n; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(b[i].ToString("X2"));
            }
            if (b.Length > n) sb.Append(" ...");
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------------ Einstellungen
    class Config
    {
        public string MicName = "QuadCast";
        public int Brightness = 100;
        public int ColorNormal = 0xFF0000;
        public int ColorMute = 0x000000;          // Mikrofon stumm (Standard: aus)
        public int ColorSpeakerMute = 0xFFFFFF;   // Lautsprecher stumm
        public int ColorVolume = 0x00A0FF;
        public string VolumeColorMode = "current";
        public string LedLayout = "col9snakeup";
        public bool TeamsSync = true;
        public int ColorVolumeMuted = 0x303030;
        public int ColorVolumeBg = 0x000000;
        public int VolumeShowMs = 1500;
        public bool VolumeFlipY = false;
        public bool SyncWindowsMute = true;
        public string TelephonyMode = "auto";
        public bool CallEffect = true;
        public string[] CallApps = new string[] { "ms-teams", "teams", "whatsapp" };
        public double RingThreshold = 0.01;
        public int RingMinMs = 1500;
        public int RingGapMs = 2500;
        public bool OffWhenLocked = true;
        public bool OffWhenDisplayOff = true;
        public int KeepAliveMs = 300;
        public bool KeepAliveMigrated;
        public int UiTour;
        public bool NotifyEnabled = true;
        public Dictionary<string, Fx> Fx = DefaultFx();
        public NotifyRule[] Rules = Triggers.DefaultRules();

        static Dictionary<string, Fx> DefaultFx()
        {
            var d = new Dictionary<string, Fx>();
            foreach (var id in Triggers.StateIds) d[id] = Triggers.DefaultFx(id);
            return d;
        }

        public Fx GetFx(string id)
        {
            Fx f;
            if (Fx.TryGetValue(id, out f)) return f;
            if (id.StartsWith("notify"))
            {
                int i;
                if (int.TryParse(id.Substring(6), out i) && i >= 1 && i <= Rules.Length) return Rules[i - 1].Fx;
            }
            return null;
        }
        public bool EnableLog = false;

        public const string DefaultText =
@"# QuadCastSync Einstellungen
# Nach einer Änderung im Tray-Menü 'Einstellungen neu laden' wählen.
# Farben als RRGGBB (hex), z.B. FF0000 = rot

# Teil des Gerätenamens des Mikrofons in Windows
MicName=QuadCast
# Helligkeit 0-100
Brightness=100

# Farbe im Normalbetrieb
ColorNormal=FF0000
# Mikrofon stumm (000000 = aus)
ColorMicMute=000000
# Lautsprecher stumm
ColorSpeakerMute=FFFFFF

# Lautstärke-Anzeige, wenn die Lautsprecher-Lautstärke geändert wird
# Farbe des Balkens: current (aktuelle Farbe) | red | blue | white | custom (= ColorVolume)
# (auch im Tray-Menü umschaltbar)
VolumeColorMode=current
ColorVolume=00A0FF
ColorVolumeMuted=303030
ColorVolumeBg=000000
VolumeShowMs=1500
# 1 = Balken füllt sich von oben statt von unten
VolumeFlipY=0
# Anordnung der LEDs (im Tray unter 'LED-Anordnung' durchprobieren)
LedLayout=col9snakeup

# Teams-Mikrofon im Meeting mit Mikrofon/Windows synchron halten
TeamsSync=1

# Stummschaltung am Mikrofon (Tap-to-Mute) auch in Windows übernehmen
SyncWindowsMute=1
# Auswertung der Mute-Taste über die Telefonie-Schnittstelle: auto | toggle | state | off
TelephonyMode=auto

# Bunt blinken bei eingehendem Anruf
CallEffect=1
# Programme (Teil des Prozessnamens), kommagetrennt
CallApps=ms-teams,teams,whatsapp
# Ab welchem Pegel ein Klingelton als 'klingelt' zählt (0-1)
RingThreshold=0.01
# Wie lange es mindestens klingeln muss (ms), damit es nicht bei Nachrichten-Tönen blinkt
RingMinMs=1500
# Pausen im Klingelton bis zu dieser Länge (ms) werden überbrückt
RingGapMs=2500

# Licht aus bei gesperrtem PC bzw. ausgeschaltetem Bildschirm (Standby ist immer aus)
OffWhenLocked=1
OffWhenDisplayOff=1

# Wie oft die aktuelle Farbe erneut gesendet wird (ms, 150-600).
# Bekommt das Mikrofon zu lange nichts, zeigt es kurz seine bunte Standard-Animation.
KeepAliveMs=300

# Wichtige Ereignisse (Lücken, Fehler, Neuverbindungen) stehen immer in QuadCastSync.log.
# 1 = zusätzlich ausführliches Protokoll zur Fehlersuche
Log=0
";

        public static Config Load(string path)
        {
            var c = new Config();
            try
            {
                if (!File.Exists(path)) File.WriteAllText(path, DefaultText, Encoding.UTF8);
                foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    try
                    {
                        switch (k)
                        {
                            case "micname": c.MicName = v; break;
                            case "brightness": c.Brightness = Math.Max(0, Math.Min(100, int.Parse(v))); break;
                            case "colornormal": c.ColorNormal = Col(v); break;
                            case "colormicmute": c.ColorMute = Col(v); break;
                            case "colorspeakermute": c.ColorSpeakerMute = Col(v); break;
                            case "colorvolume": c.ColorVolume = Col(v); break;
                            case "colorvolumemuted": c.ColorVolumeMuted = Col(v); break;
                            case "colorvolumebg": c.ColorVolumeBg = Col(v); break;
                            case "volumeshowms": c.VolumeShowMs = int.Parse(v); break;
                            case "volumeflipy": c.VolumeFlipY = Bool(v); break;
                            case "volumecolormode": c.VolumeColorMode = v.ToLowerInvariant(); break;
                            case "ledlayout": c.LedLayout = v.ToLowerInvariant(); break;
                            case "teamssync": c.TeamsSync = Bool(v); break;
                            case "syncwindowsmute": c.SyncWindowsMute = Bool(v); break;
                            case "telephonymode": c.TelephonyMode = v.ToLowerInvariant(); break;
                            case "calleffect": c.CallEffect = Bool(v); break;
                            case "callapps":
                                var parts = new List<string>();
                                foreach (var q in v.Split(',')) if (q.Trim().Length > 0) parts.Add(q.Trim().ToLowerInvariant());
                                c.CallApps = parts.ToArray();
                                break;
                            case "ringthreshold": c.RingThreshold = double.Parse(v, CultureInfo.InvariantCulture); break;
                            case "ringminms": c.RingMinMs = int.Parse(v); break;
                            case "ringgapms": c.RingGapMs = int.Parse(v); break;
                            case "offwhenlocked": c.OffWhenLocked = Bool(v); break;
                            case "offwhendisplayoff": c.OffWhenDisplayOff = Bool(v); break;
                            case "log": c.EnableLog = Bool(v); break;
                            case "uitour": c.UiTour = int.Parse(v); break;
                            case "notifyenabled": c.NotifyEnabled = Bool(v); break;
                            default:
                                if (k.StartsWith("fx."))
                                {
                                    string id = k.Substring(3);
                                    if (c.Fx.ContainsKey(id)) c.Fx[id] = QuadCastSync.Fx.Parse(v, c.Fx[id]);
                                }
                                else if (k.StartsWith("notify") && k.Length == 7 && char.IsDigit(k[6]))
                                {
                                    int ri = k[6] - '1';
                                    if (ri >= 0 && ri < c.Rules.Length) c.Rules[ri] = NotifyRule.Parse(v, c.Rules[ri]);
                                }
                                break;
                            case "keepalivems":
                                int ka = int.Parse(v);
                                if (ka >= 1000) { ka = 300; c.KeepAliveMigrated = true; } // alter Standardwert war zu knapp
                                c.KeepAliveMs = Math.Max(150, Math.Min(600, ka));
                                break;
                        }
                    }
                    catch { Log.W("Einstellung ungültig: " + line); }
                }
            }
            catch (Exception ex) { Log.E("Einstellungen konnten nicht gelesen werden: " + ex.Message); }
            // feste Farben sind die erste Farbe der Grund-Effekte
            c.Fx["normal"].C1 = c.ColorNormal;
            c.Fx["micmute"].C1 = c.ColorMute;
            c.Fx["spkmute"].C1 = c.ColorSpeakerMute;
            foreach (var id in new string[] { "normal", "micmute", "spkmute" }) c.Fx[id].Enabled = true;
            c.Fx["call"].Enabled = c.CallEffect;
            if (c.KeepAliveMigrated)
            {
                Set(path, "KeepAliveMs", c.KeepAliveMs.ToString());
                Log.E("KeepAliveMs auf " + c.KeepAliveMs + " ms umgestellt (alter Wert war zu knapp).");
            }
            return c;
        }

        // Einen Wert in der INI-Datei setzen (Zeile ersetzen oder anhängen)
        public static void Set(string path, string key, string value)
        {
            try
            {
                var lines = new List<string>(File.Exists(path) ? File.ReadAllLines(path, Encoding.UTF8) : new string[0]);
                bool done = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = key + "=" + value;
                        done = true;
                        break;
                    }
                }
                if (!done) lines.Add(key + "=" + value);
                File.WriteAllLines(path, lines.ToArray(), Encoding.UTF8);
            }
            catch (Exception ex) { Log.W("Einstellung konnte nicht gespeichert werden: " + ex.Message); }
        }

        static int Col(string v)
        {
            v = v.TrimStart('#');
            return int.Parse(v, NumberStyles.HexNumber) & 0xFFFFFF;
        }

        static bool Bool(string v)
        {
            v = v.ToLowerInvariant();
            return v == "1" || v == "true" || v == "ja" || v == "yes" || v == "on";
        }
    }

    // ------------------------------------------------------------------ Win32
    static class Native
    {
        public const uint GENERIC_READ = 0x80000000;
        public const uint GENERIC_WRITE = 0x40000000;
        public const int HIDP_STATUS_SUCCESS = 0x00110000;

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_BASIC_INFORMATION
        {
            public IntPtr ExitStatus;
            public IntPtr PebBaseAddress;
            public IntPtr AffinityMask;
            public IntPtr BasePriority;
            public IntPtr UniqueProcessId;
            public IntPtr InheritedFromUniqueProcessId;
        }

        [DllImport("hid.dll")] public static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
        [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
        [DllImport("hid.dll")] public static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] public static extern int HidP_GetCaps(IntPtr data, out HIDP_CAPS caps);
        [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] buf, int len);
        [DllImport("hid.dll")]
        public static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection,
            [In, Out] ushort[] usageList, ref int usageLength, IntPtr preparsed, byte[] report, int reportLength);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr enumerator, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid g, int index, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr devInfo);
        [DllImport("setupapi.dll")] public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadFile(SafeFileHandle h, byte[] buf, int len, out int read, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool WriteFile(SafeFileHandle h, byte[] buf, int len, out int written, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CancelIoEx(SafeFileHandle h, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("ntdll.dll")]
        public static extern int NtQueryInformationProcess(IntPtr h, int cls, ref PROCESS_BASIC_INFORMATION pbi, int len, out int ret);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr RegisterPowerSettingNotification(IntPtr hwnd, ref Guid g, int flags);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);
        [DllImport("ole32.dll")] public static extern int PropVariantClear(ref PropVariant pv);
    }

    // ------------------------------------------------------------------ HID
    class HidInfo
    {
        public string Path;
        public int Vid, Pid, UsagePage, Usage, InLen, OutLen, FeatLen;

        public string Short
        {
            get
            {
                return string.Format("PID {0:X4} Page {1:X4} Usage {2:X4} In {3} Out {4} Feat {5}",
                    Pid, UsagePage, Usage, InLen, OutLen, FeatLen);
            }
        }
    }

    static class Hid
    {
        public static SafeFileHandle Open(string path, uint access)
        {
            var h = Native.CreateFile(path, access, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) { h.Dispose(); return null; }
            return h;
        }

        public static List<HidInfo> Enumerate(int vid)
        {
            var list = new List<HidInfo>();
            string vidText = "vid_" + vid.ToString("x4");
            Guid g;
            Native.HidD_GetHidGuid(out g);
            IntPtr set = Native.SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return list;
            try
            {
                for (int i = 0; ; i++)
                {
                    var d = new Native.SP_DEVICE_INTERFACE_DATA();
                    d.cbSize = Marshal.SizeOf(typeof(Native.SP_DEVICE_INTERFACE_DATA));
                    if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) break;
                    int req;
                    Native.SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req <= 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal(req);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (!Native.SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, out req, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
                        if (path == null || path.ToLowerInvariant().IndexOf(vidText) < 0) continue;
                        var info = Query(path);
                        if (info != null && info.Vid == vid) list.Add(info);
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
            return list;
        }

        static HidInfo Query(string path)
        {
            var h = Open(path, 0);
            if (h == null) return null;
            try
            {
                var a = new Native.HIDD_ATTRIBUTES();
                a.Size = Marshal.SizeOf(typeof(Native.HIDD_ATTRIBUTES));
                if (!Native.HidD_GetAttributes(h, ref a)) return null;
                var info = new HidInfo();
                info.Path = path;
                info.Vid = a.VendorID;
                info.Pid = a.ProductID;
                IntPtr pp;
                if (Native.HidD_GetPreparsedData(h, out pp))
                {
                    Native.HIDP_CAPS caps;
                    if (Native.HidP_GetCaps(pp, out caps) == Native.HIDP_STATUS_SUCCESS)
                    {
                        info.UsagePage = caps.UsagePage;
                        info.Usage = caps.Usage;
                        info.InLen = caps.InputReportByteLength;
                        info.OutLen = caps.OutputReportByteLength;
                        info.FeatLen = caps.FeatureReportByteLength;
                    }
                    Native.HidD_FreePreparsedData(pp);
                }
                return info;
            }
            finally { h.Dispose(); }
        }
    }

    class HidReader
    {
        public readonly HidInfo Info;
        public IntPtr Preparsed = IntPtr.Zero;
        public volatile bool Dead;
        SafeFileHandle handle;
        Thread thread;
        volatile bool stopping;
        readonly Action<HidReader, byte[]> onReport;

        public HidReader(HidInfo info, Action<HidReader, byte[]> onReport)
        {
            Info = info;
            this.onReport = onReport;
        }

        public bool Start()
        {
            if (Info.InLen <= 0) return false;
            handle = Hid.Open(Info.Path, Native.GENERIC_READ | Native.GENERIC_WRITE);
            if (handle == null) handle = Hid.Open(Info.Path, Native.GENERIC_READ);
            if (handle == null) return false;
            IntPtr p;
            if (Native.HidD_GetPreparsedData(handle, out p)) Preparsed = p;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Name = "HID " + Info.Short;
            thread.Start();
            return true;
        }

        void Loop()
        {
            var buf = new byte[Info.InLen];
            while (!stopping)
            {
                int n;
                bool ok = Native.ReadFile(handle, buf, buf.Length, out n, IntPtr.Zero);
                if (!ok)
                {
                    if (!stopping) Log.E("HID-Lesefehler " + Marshal.GetLastWin32Error() + " bei " + Info.Short);
                    Dead = true;
                    break;
                }
                if (n <= 0) continue;
                var r = new byte[n];
                Array.Copy(buf, r, n);
                try { onReport(this, r); }
                catch (Exception ex) { Log.W("Fehler bei Report-Verarbeitung: " + ex.Message); }
            }
        }

        public void Stop()
        {
            stopping = true;
            try { if (handle != null) Native.CancelIoEx(handle, IntPtr.Zero); } catch { }
            try { if (thread != null) thread.Join(500); } catch { }
            try { if (handle != null) handle.Dispose(); } catch { }
            if (Preparsed != IntPtr.Zero && (thread == null || !thread.IsAlive))
            {
                Native.HidD_FreePreparsedData(Preparsed);
                Preparsed = IntPtr.Zero;
            }
        }
    }

    // ------------------------------------------------------------------ Mikrofon (Licht + Eingänge)
    class MicDevice
    {
        public const int Vid = 0x03F0;
        static readonly int[] Pids = new int[] { 0x02B5, 0x0D84 };
        public const int LedCount = 108;
        const byte ReportId = 0x44;

        readonly Action<HidReader, byte[]> onReport;
        readonly List<HidReader> readers = new List<HidReader>();
        readonly BlockingCollection<byte[]> acks = new BlockingCollection<byte[]>(new ConcurrentQueue<byte[]>(), 64);
        readonly object sendLock = new object();
        HidInfo lightInfo;
        SafeFileHandle lightHandle;
        HidReader lightReader;
        bool ackMode = true;
        int ackMisses;
        public string DeviceList = "(noch nicht gesucht)";

        public MicDevice(Action<HidReader, byte[]> onReport) { this.onReport = onReport; }

        public bool IsOpen { get { return lightHandle != null; } }
        public bool Healthy { get { return lightReader == null || !lightReader.Dead; } }

        public bool Open()
        {
            Close();
            var all = Hid.Enumerate(Vid);
            var mine = all.FindAll(d => Array.IndexOf(Pids, d.Pid) >= 0);
            var sb = new StringBuilder();
            foreach (var d in mine) sb.AppendLine("   " + d.Short);
            DeviceList = mine.Count == 0 ? "(kein QuadCast gefunden)" : sb.ToString().TrimEnd();
            if (mine.Count == 0) return false;
            Log.W("QuadCast gefunden, HID-Schnittstellen:" + Environment.NewLine + DeviceList);

            var candidates = mine.FindAll(d => d.OutLen >= 64 && d.UsagePage >= 0xFF00);
            candidates.Sort((a, b) => (a.Pid == 0x02B5 ? 0 : 1).CompareTo(b.Pid == 0x02B5 ? 0 : 1));
            HidInfo fallback = null;
            foreach (var c in candidates)
            {
                int r = TryLight(c);
                if (r == 2) break;
                if (r == 1 && fallback == null) fallback = c;
                CloseLight();
            }
            if (!IsOpen && fallback != null)
            {
                TryLight(fallback);
                ackMode = false;
                Log.W("Licht-Schnittstelle antwortet nicht, sende ohne Bestätigung: " + fallback.Short);
            }
            if (!IsOpen)
            {
                Log.E("Keine Licht-Schnittstelle gefunden. Läuft NGENUITY noch?");
                return false;
            }

            foreach (var d in mine)
            {
                if (d.Path == lightInfo.Path) continue;
                if (d.InLen <= 0) continue;
                if (d.UsagePage == 1 && (d.Usage == 2 || d.Usage == 6)) continue;
                var rd = new HidReader(d, onReport);
                if (rd.Start()) { readers.Add(rd); Log.W("Lausche auf " + d.Short); }
            }
            return true;
        }

        // 0 = geht nicht, 1 = schreibbar ohne Antwort, 2 = antwortet
        int TryLight(HidInfo c)
        {
            lightHandle = Hid.Open(c.Path, Native.GENERIC_READ | Native.GENERIC_WRITE);
            if (lightHandle == null) return 0;
            lightInfo = c;
            ackMode = true;
            ackMisses = 0;
            lightReader = new HidReader(c, LightReport);
            if (!lightReader.Start()) lightReader = null;
            Drain();
            if (!Write(new byte[] { ReportId, 0x01, 0x06 })) return 0;
            byte[] r;
            if (acks.TryTake(out r, 500))
            {
                Log.W("Licht-Schnittstelle bestätigt: " + c.Short);
                return 2;
            }
            return 1;
        }

        void LightReport(HidReader rd, byte[] r)
        {
            if (r.Length > 15 && r[14] == ReportId) acks.TryAdd(r);
            else onReport(rd, r);
        }

        void Drain()
        {
            byte[] r;
            while (acks.TryTake(out r)) { }
        }

        // Maximal so lange auf die Bestätigung eines Pakets warten.
        // Früher 250 ms – bei 7 Paketen konnte ein Bild so bis zu 1,75 s brauchen
        // und das Mikrofon fiel in seine bunte Standard-Animation zurück.
        const int AckWaitMs = 60;

        bool Write(byte[] packet)
        {
            var buf = new byte[Math.Max(lightInfo.OutLen, packet.Length)];
            Array.Copy(packet, buf, packet.Length);
            int written;
            if (Native.WriteFile(lightHandle, buf, buf.Length, out written, IntPtr.Zero)) return true;
            int err = Marshal.GetLastWin32Error();
            if (Native.HidD_SetOutputReport(lightHandle, buf, buf.Length)) return true;
            Log.E("Schreiben fehlgeschlagen, Fehler " + err);
            return false;
        }

        bool Xfer(byte[] packet)
        {
            if (!Write(packet)) return false;
            if (!ackMode) { Thread.Sleep(2); return true; }
            var until = DateTime.Now.AddMilliseconds(AckWaitMs);
            while (true)
            {
                int left = (int)(until - DateTime.Now).TotalMilliseconds;
                if (left <= 0) break;
                byte[] r;
                if (!acks.TryTake(out r, left)) break;
                if (r[14] == packet[0] && r[15] == packet[1]) { ackMisses = 0; return true; }
            }
            ackMisses++;
            if (ackMisses > 20)
            {
                ackMode = false;
                Log.E("Mikrofon bestätigt nicht mehr, sende ohne Bestätigung weiter.");
            }
            return true;
        }

        // rgb: 108 LEDs * 3 Byte
        public bool SendFrame(byte[] rgb)
        {
            lock (sendLock)
            {
                if (lightHandle == null) return false;
                Drain();
                if (!Xfer(new byte[] { ReportId, 0x01, 0x06 })) return false;
                for (int p = 0; p < 6; p++)
                {
                    var pk = new byte[64];
                    pk[0] = ReportId;
                    pk[1] = 0x02;
                    pk[2] = (byte)p;
                    for (int c = 0; c < 20; c++)
                    {
                        int led = p * 20 + c;
                        if (led >= LedCount) break;
                        pk[4 + 3 * c] = rgb[led * 3];
                        pk[5 + 3 * c] = rgb[led * 3 + 1];
                        pk[6 + 3 * c] = rgb[led * 3 + 2];
                    }
                    if (!Xfer(pk)) return false;
                }
                return true;
            }
        }

        void CloseLight()
        {
            if (lightReader != null) { lightReader.Stop(); lightReader = null; }
            if (lightHandle != null) { try { lightHandle.Dispose(); } catch { } lightHandle = null; }
        }

        public void Close()
        {
            lock (sendLock)
            {
                foreach (var r in readers) r.Stop();
                readers.Clear();
                CloseLight();
            }
        }
    }

    // ------------------------------------------------------------------ Windows Core Audio (COM)
    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey { public Guid fmtid; public int pid; }

    [StructLayout(LayoutKind.Sequential)]
    struct PropVariant { public ushort vt; public ushort r1, r2, r3; public IntPtr p1; public IntPtr p2; }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId(out IntPtr id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out int count);
        [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(int ch, float db, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(int ch, float level, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(int ch, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(int ch, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr ctl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr vol);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr ctx);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr ctx);
        [PreserveSig] int GetGroupingParam(out Guid g);
        [PreserveSig] int SetGroupingParam(IntPtr g, IntPtr ctx);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int GetSessionIdentifier(out IntPtr s);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr s);
        [PreserveSig] int GetProcessId(out uint pid);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    class Audio
    {
        public const int eRender = 0, eCapture = 1;
        const int eMultimedia = 1, eCommunications = 2, DEVICE_STATE_ACTIVE = 1, CLSCTX_ALL = 23;

        readonly IMMDeviceEnumerator en;
        IAudioEndpointVolume mic, spk;
        public string MicDeviceName = "", SpkDeviceName = "";

        public Audio()
        {
            en = (IMMDeviceEnumerator)Activator.CreateInstance(
                Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
        }

        public void Refresh(string micName)
        {
            IAudioEndpointVolume newMic = null, newSpk = null;
            string newMicName = "", newSpkName = "";
            foreach (var dev in Devices(eCapture))
            {
                string n = Name(dev);
                if (micName.Length > 0 && n.IndexOf(micName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    newMic = Activate(dev, typeof(IAudioEndpointVolume).GUID) as IAudioEndpointVolume;
                    if (newMic != null) { newMicName = n; break; }
                }
            }
            IMMDevice d;
            if (newMic == null && en.GetDefaultAudioEndpoint(eCapture, eCommunications, out d) == 0 && d != null)
            {
                newMic = Activate(d, typeof(IAudioEndpointVolume).GUID) as IAudioEndpointVolume;
                newMicName = Name(d) + " (Windows-Standard)";
            }
            if (en.GetDefaultAudioEndpoint(eRender, eMultimedia, out d) == 0 && d != null)
            {
                newSpk = Activate(d, typeof(IAudioEndpointVolume).GUID) as IAudioEndpointVolume;
                newSpkName = Name(d);
            }
            if (newMicName != MicDeviceName) Log.W("Mikrofon in Windows: " + (newMicName.Length > 0 ? newMicName : "(keins)"));
            if (newSpkName != SpkDeviceName) Log.W("Lautsprecher in Windows: " + (newSpkName.Length > 0 ? newSpkName : "(keine)"));
            mic = newMic; spk = newSpk;
            MicDeviceName = newMicName; SpkDeviceName = newSpkName;
        }

        public List<IMMDevice> Devices(int flow)
        {
            var list = new List<IMMDevice>();
            IMMDeviceCollection col;
            if (en.EnumAudioEndpoints(flow, DEVICE_STATE_ACTIVE, out col) != 0 || col == null) return list;
            int n;
            col.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IMMDevice d;
                if (col.Item(i, out d) == 0 && d != null) list.Add(d);
            }
            return list;
        }

        public static string Name(IMMDevice d)
        {
            IPropertyStore ps;
            if (d.OpenPropertyStore(0, out ps) != 0 || ps == null) return "";
            var key = new PropertyKey();
            key.fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");
            key.pid = 14;
            PropVariant pv;
            if (ps.GetValue(ref key, out pv) != 0) return "";
            string s = "";
            if (pv.vt == 31 && pv.p1 != IntPtr.Zero) s = Marshal.PtrToStringUni(pv.p1);
            Native.PropVariantClear(ref pv);
            return s ?? "";
        }

        public static object Activate(IMMDevice d, Guid iid)
        {
            object o;
            if (d.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o) != 0) return null;
            return o;
        }

        public bool GetMicMute(out bool muted)
        {
            muted = false;
            if (mic == null) return false;
            try { return mic.GetMute(out muted) == 0; } catch { mic = null; return false; }
        }

        public bool SetMicMute(bool muted)
        {
            if (mic == null) return false;
            Guid ctx = Guid.Empty;
            try { return mic.SetMute(muted, ref ctx) >= 0; } catch { mic = null; return false; } // S_FALSE = war schon so
        }

        public bool GetSpeaker(out float level, out bool muted)
        {
            level = 0; muted = false;
            if (spk == null) return false;
            try { return spk.GetMasterVolumeLevelScalar(out level) == 0 && spk.GetMute(out muted) == 0; }
            catch { spk = null; return false; }
        }
    }

    // ------------------------------------------------------------------ Anruf-Erkennung
    // Ein Anruf "klingelt", wenn Teams/WhatsApp länger Ton abspielt, aber noch kein Mikrofon nutzt.
    class CallDetector
    {
        readonly Dictionary<int, string> cache = new Dictionary<int, string>();
        static readonly uint SelfPid = (uint)Process.GetCurrentProcess().Id;
        DateTime cacheTime = DateTime.Now;
        DateTime soundStart = DateTime.MinValue, lastSound = DateTime.MinValue;
        DateTime lastDiag = DateTime.MinValue;

        public volatile bool AnyCapture;
        bool anyCaptureScan;
        // Pegel und Aufnahme je Programm (für Signalton-Erkennung)
        public volatile Dictionary<string, float> Peaks = new Dictionary<string, float>();
        public volatile HashSet<string> Capturing = new HashSet<string>();
        Dictionary<string, float> peaksScan;
        HashSet<string> capScan;
        readonly Dictionary<int, string> names = new Dictionary<int, string>();

        public bool Update(Audio audio, Config cfg, bool diag)
        {
            anyCaptureScan = false;
            peaksScan = new Dictionary<string, float>();
            capScan = new HashSet<string>();
            if (names.Count > 500) names.Clear();
            if ((DateTime.Now - cacheTime).TotalSeconds > 60) { cache.Clear(); cacheTime = DateTime.Now; }
            bool logNow = diag && (DateTime.Now - lastDiag).TotalSeconds >= 5;
            if (logNow) lastDiag = DateTime.Now;

            bool sound = false, capture = false;
            Scan(audio, cfg, Audio.eRender, ref sound, ref capture, logNow);
            Scan(audio, cfg, Audio.eCapture, ref sound, ref capture, logNow);
            AnyCapture = anyCaptureScan;
            Peaks = peaksScan;
            Capturing = capScan;

            var now = DateTime.Now;
            if (capture) { soundStart = DateTime.MinValue; return false; }
            if (sound)
            {
                if (soundStart == DateTime.MinValue || (now - lastSound).TotalMilliseconds > cfg.RingGapMs) soundStart = now;
                lastSound = now;
            }
            if (soundStart != DateTime.MinValue && (now - lastSound).TotalMilliseconds > cfg.RingGapMs)
                soundStart = DateTime.MinValue;
            return soundStart != DateTime.MinValue && (lastSound - soundStart).TotalMilliseconds >= cfg.RingMinMs;
        }

        void Scan(Audio audio, Config cfg, int flow, ref bool sound, ref bool capture, bool logNow)
        {
            Guid iid = typeof(IAudioSessionManager2).GUID;
            foreach (var dev in audio.Devices(flow))
            {
                var mgr = Audio.Activate(dev, iid) as IAudioSessionManager2;
                if (mgr == null) continue;
                IAudioSessionEnumerator e;
                if (mgr.GetSessionEnumerator(out e) != 0 || e == null) continue;
                int n;
                e.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    object so;
                    if (e.GetSession(i, out so) != 0 || so == null) continue;
                    try
                    {
                        var ctl = so as IAudioSessionControl2;
                        if (ctl == null) continue;
                        uint pid;
                        ctl.GetProcessId(out pid);
                        int state;
                        ctl.GetState(out state);
                        if (flow == Audio.eCapture && state == 1 && pid > 4 && pid != SelfPid) anyCaptureScan = true;
                        if (pid > 4 && pid != SelfPid)
                        {
                            string pn;
                            if (!names.TryGetValue((int)pid, out pn)) { pn = ProcName((int)pid); names[(int)pid] = pn; }
                            if (pn.Length > 0)
                            {
                                if (flow == Audio.eCapture) { if (state == 1) capScan.Add(pn); }
                                else
                                {
                                    var m = so as IAudioMeterInformation;
                                    float pk = 0;
                                    if (m != null) m.GetPeakValue(out pk);
                                    float old;
                                    if (!peaksScan.TryGetValue(pn, out old) || pk > old) peaksScan[pn] = pk;
                                }
                            }
                        }
                        string app;
                        if (!Matches((int)pid, cfg, out app)) continue;
                        if (flow == Audio.eRender)
                        {
                            var meter = so as IAudioMeterInformation;
                            float peak = 0;
                            if (meter != null) meter.GetPeakValue(out peak);
                            if (peak > cfg.RingThreshold) sound = true;
                            if (logNow) Log.W("Audio-Sitzung Wiedergabe: " + app + " Pegel " + peak.ToString("0.000", CultureInfo.InvariantCulture) + " Status " + state);
                        }
                        else
                        {
                            if (state == 1) capture = true;
                            if (logNow) Log.W("Audio-Sitzung Aufnahme: " + app + " Status " + state);
                        }
                    }
                    finally { Marshal.ReleaseComObject(so); }
                }
                Marshal.ReleaseComObject(e);
                Marshal.ReleaseComObject(mgr);
            }
        }

        bool Matches(int pid, Config cfg, out string app)
        {
            app = "";
            if (pid <= 4) return false;
            string cached;
            if (cache.TryGetValue(pid, out cached)) { app = cached ?? ""; return cached != null; }
            string found = null;
            int cur = pid;
            for (int depth = 0; depth < 3 && cur > 4 && found == null; depth++)
            {
                string name = ProcName(cur);
                foreach (var a in cfg.CallApps)
                {
                    if (name.Length > 0 && name.Contains(a)) { found = name; break; }
                }
                cur = ParentPid(cur);
            }
            cache[pid] = found;
            app = found ?? "";
            return found != null;
        }

        static string ProcName(int pid)
        {
            try { return Process.GetProcessById(pid).ProcessName.ToLowerInvariant(); }
            catch { return ""; }
        }

        static int ParentPid(int pid)
        {
            IntPtr h = Native.OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return 0;
            try
            {
                var pbi = new Native.PROCESS_BASIC_INFORMATION();
                int ret;
                if (Native.NtQueryInformationProcess(h, 0, ref pbi, Marshal.SizeOf(typeof(Native.PROCESS_BASIC_INFORMATION)), out ret) != 0) return 0;
                return (int)pbi.InheritedFromUniqueProcessId.ToInt64();
            }
            finally { Native.CloseHandle(h); }
        }
    }

    // ------------------------------------------------------------------ Teams (über Windows-Bedienungshilfen)
    // Sucht im Teams-Meeting den Mikrofon-Knopf, liest seinen Zustand und drückt ihn bei Bedarf.
    class TeamsSync
    {
        public volatile bool Found;
        public volatile bool Muted;
        public volatile int Want = -1;      // -1 nichts, 0 = Teams aktiv schalten, 1 = Teams stumm schalten
        public volatile bool Diag;
        DateTime lastSearch = DateTime.MinValue, lastTeamsSearch = DateTime.MinValue;
        string lastName = "";

        static readonly string[] MutedWords = { "stummschaltung aufheben", "unmute", "mikrofon einschalten", "turn on microphone", "unmute microphone" };
        static readonly string[] UnmutedWords = { "stummschalten", "mute", "mikrofon ausschalten", "turn off microphone", "mute microphone" };

        public void Loop(Func<bool> running, Func<bool> enabled)
        {
            while (running())
            {
                Thread.Sleep(Found ? 250 : 1000);
                if (!enabled()) { Found = false; tbButton = null; tmButton = null; continue; }
                try { Step(); }
                catch (Exception ex) { tbButton = null; tmButton = null; Found = false; Log.W("Teams: " + ex.Message); Thread.Sleep(3000); }
            }
        }

        AutomationElement tbButton, tmButton;   // Taskleiste (Zustand), Teams-Knopf (Schalten)
        int verifyTarget = -1, attempt;
        DateTime verifyAt;

        bool Valid(AutomationElement e)
        {
            if (e == null) return false;
            string n = SafeName(e);
            return n != null && State(e, n) >= 0;
        }

        static string OneLine(string n) { return n == null ? "" : n.Replace("\r", " ").Replace("\n", " | "); }

        void Step()
        {
            if (tbButton != null && !Valid(tbButton)) { tbButton = null; Log.W("Taskleisten-Mikrofon weg (Anruf beendet?)"); }
            if (tmButton != null && !Valid(tmButton)) { tmButton = null; Log.W("Teams-Mikrofon-Knopf weg"); }

            if (tbButton == null && (DateTime.Now - lastSearch).TotalSeconds >= 2)
            {
                lastSearch = DateTime.Now;
                tbButton = FindTaskbarButton();
                if (tbButton != null) Log.W("Anruf-Mikrofon in der Taskleiste gefunden: '" + OneLine(SafeName(tbButton)) + "'");
            }
            if (tmButton == null && (DateTime.Now - lastTeamsSearch).TotalSeconds >= 5)
            {
                lastTeamsSearch = DateTime.Now;
                tmButton = FindTeamsButton();
                if (tmButton != null) Log.W("Teams: Mikrofon-Knopf gefunden: '" + OneLine(SafeName(tmButton)) + "'");
            }

            var reader = tbButton ?? tmButton;
            if (reader == null) { Found = false; verifyTarget = -1; return; }
            string n = SafeName(reader);
            int st = State(reader, n);
            if (st < 0) { Found = false; return; }
            string first = OneLine(n);
            int bar = first.IndexOf(" | ");
            if (bar > 0) first = first.Substring(0, bar);
            if (first != lastName) { lastName = first; Log.W("Anruf-Mikrofon: '" + first + "'"); }
            Muted = st == 1;
            Found = true;

            int w = Want;
            if (w >= 0)
            {
                Want = -1;
                if ((w == 1) != Muted)
                {
                    verifyTarget = w;
                    attempt = 0;
                    DoSwitch(w);
                }
            }
            else if (verifyTarget >= 0 && DateTime.Now >= verifyAt)
            {
                if ((verifyTarget == 1) == Muted) verifyTarget = -1;   // hat geklappt
                else if (attempt < 2) { attempt++; Log.W("Anruf-Mikrofon hat nicht reagiert, nächster Versuch"); DoSwitch(verifyTarget); }
                else { Log.W("Anruf-Mikrofon ließ sich nicht schalten"); verifyTarget = -1; }
            }
        }

        // Reihenfolge: Teams-Knopf drücken -> Win+Alt+K -> Taskleisten-Knopf drücken
        void DoSwitch(int w)
        {
            verifyAt = DateTime.Now.AddMilliseconds(1500);
            string how;
            if (attempt == 0 && tmButton != null) { Press(tmButton); how = "Teams-Knopf"; }
            else if (attempt <= 1) { SendWinAltK(); how = "Win+Alt+K"; if (tmButton == null && attempt == 0) attempt = 1; }
            else if (tbButton != null) { Press(tbButton); how = "Taskleisten-Knopf"; }
            else { SendWinAltK(); how = "Win+Alt+K"; }
            Log.W("Anruf-Mikrofon " + (w == 1 ? "stumm" : "aktiv") + " schalten über " + how);
        }

        static void SendWinAltK()
        {
            const int KEYUP = 2;
            Native.keybd_event(0x5B, 0, 0, IntPtr.Zero);      // Win
            Native.keybd_event(0x12, 0, 0, IntPtr.Zero);      // Alt
            Native.keybd_event(0x4B, 0, 0, IntPtr.Zero);      // K
            Native.keybd_event(0x4B, 0, KEYUP, IntPtr.Zero);
            Native.keybd_event(0x12, 0, KEYUP, IntPtr.Zero);
            Native.keybd_event(0x5B, 0, KEYUP, IntPtr.Zero);
        }

        static string SafeName(AutomationElement e)
        {
            try { return e.Current.Name ?? ""; } catch { return null; }
        }

        AutomationElement FindTaskbarButton()
        {
            foreach (var cls in new string[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            {
                var trays = AutomationElement.RootElement.FindAll(TreeScope.Children,
                    new PropertyCondition(AutomationElement.ClassNameProperty, cls));
                foreach (AutomationElement tray in trays)
                {
                    var all = tray.FindAll(TreeScope.Descendants, Condition.TrueCondition);
                    foreach (AutomationElement b in all)
                    {
                        string n = SafeName(b);
                        if (string.IsNullOrEmpty(n)) continue;
                        string l = n.ToLowerInvariant();
                        bool micWord = l.Contains("mikrofon") || l.Contains("microphone");
                        bool muteWord = l.Contains("stumm") || l.Contains("mute");
                        bool hotkey = l.Contains("alt+k");
                        if (Diag && (micWord || muteWord || hotkey))
                        {
                            string ct = "";
                            try { ct = b.Current.ControlType.ProgrammaticName; } catch { }
                            Log.W("Taskleisten-Kandidat: '" + n.Replace("\r", " ").Replace("\n", " | ") + "' (" + ct + ")");
                        }
                        if ((hotkey || (micWord && muteWord)) && State(b, n) >= 0 && CanPress(b)) return b;
                    }
                }
            }
            return null;
        }

        AutomationElement FindTeamsButton()
        {
            var pids = new List<int>();
            foreach (var name in new string[] { "ms-teams", "Teams" })
                foreach (var pr in Process.GetProcessesByName(name)) pids.Add(pr.Id);
            foreach (int pid in pids)
            {
                var wins = AutomationElement.RootElement.FindAll(TreeScope.Children,
                    new PropertyCondition(AutomationElement.ProcessIdProperty, pid));
                foreach (AutomationElement win in wins)
                {
                    var buttons = win.FindAll(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                    foreach (AutomationElement b in buttons)
                    {
                        string n = SafeName(b);
                        if (string.IsNullOrEmpty(n)) continue;
                        string aid = "";
                        try { aid = b.Current.AutomationId ?? ""; } catch { }
                        if (Diag)
                        {
                            string l = n.ToLowerInvariant();
                            if (l.Contains("stumm") || l.Contains("mute") || l.Contains("mikro") || l.Contains("micro"))
                                Log.W("Teams-Kandidat: '" + n + "' (Id '" + aid + "')");
                        }
                        if (aid == "microphone-button" || (LooksLikeMic(n, aid) && State(b, n) >= 0)) return b;
                    }
                }
            }
            return null;
        }

        static bool CanPress(AutomationElement b)
        {
            object p;
            return b.TryGetCurrentPattern(InvokePattern.Pattern, out p) || b.TryGetCurrentPattern(TogglePattern.Pattern, out p);
        }

        static bool LooksLikeMic(string n, string aid)
        {
            string l = n.ToLowerInvariant();
            // Ausschlüsse: Lautsprecher/Kamera/Chat-Knöpfe
            if (l.Contains("kamera") || l.Contains("camera") || l.Contains("lautsprecher") || l.Contains("speaker") || l.Contains("chat")) return false;
            string a = aid.ToLowerInvariant();
            if (a.Contains("switch") || a.Contains("setting") || l.Contains("empfindlich") || l.Contains("sensitiv") || l.Contains("automatisch") || l.Contains("einstellung")) return false;
            // Nur der Meeting-Knopf trägt das Tastenkürzel im Namen
            return l.Contains("umschalt+m") || l.Contains("shift+m");
        }

        // 1 = Teams stumm, 0 = Teams aktiv, -1 = unbekannt
        static int State(AutomationElement b, string n)
        {
            string l = n.ToLowerInvariant();
            int nl = l.IndexOf('\n');
            string first = nl >= 0 ? l.Substring(0, nl) : l;
            // Taskleiste beschreibt den ZUSTAND: "Mikrofon Stummgeschaltet: ..." / "Mikrofon Stummschaltung aufgehoben: ..."
            if (first.Contains("aufgehoben") || first.Contains("unmuted")) return 0;
            if (first.Contains("stummgeschaltet") || first.Contains(" muted")) return 1;
            // Teams beschreibt die AKTION: "Mikrofon wieder aktivieren" = ist stumm, "Mikrofon stummschalten" = ist aktiv
            if (first.Contains("wieder aktivieren") || first.StartsWith("mikrofon aktivieren")) return 1;
            if (first.Contains("deaktivieren")) return 0;
            l = first;
            foreach (var w in MutedWords) if (l.StartsWith(w)) return 1;
            foreach (var w in UnmutedWords) if (l.StartsWith(w)) return 0;
            // Beschriftung nennt die Aktion: "...aufheben"/"Unmute" = ist stumm, "Stummschalten"/"Mute" = ist aktiv
            if (l.Contains("aufheben") || l.Contains("unmute") || l.Contains("einschalten") || l.Contains("turn on")) return 1;
            if (l.Contains("stummschalten") || l.Contains("mute") || l.Contains("ausschalten") || l.Contains("turn off")) return 0;
            object tp;
            if (b.TryGetCurrentPattern(TogglePattern.Pattern, out tp))
            {
                var ts = ((TogglePattern)tp).Current.ToggleState;
                return ts == ToggleState.On ? 0 : 1; // Knopf "Mikrofon" gedrückt = Mikrofon an
            }
            return -1;
        }

        static void Press(AutomationElement b)
        {
            object p;
            if (b.TryGetCurrentPattern(InvokePattern.Pattern, out p)) { ((InvokePattern)p).Invoke(); return; }
            if (b.TryGetCurrentPattern(TogglePattern.Pattern, out p)) { ((TogglePattern)p).Toggle(); return; }
            Log.W("Teams: Knopf lässt sich nicht drücken");
        }
    }

    // ------------------------------------------------------------------ Energie-Ereignisse
    class PowerWindow : NativeWindow
    {
        public event Action DisplayOff, DisplayOn, Suspend, Resume;

        public PowerWindow()
        {
            CreateHandle(new CreateParams());
            Guid g = new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47"); // GUID_CONSOLE_DISPLAY_STATE
            Native.RegisterPowerSettingNotification(Handle, ref g, 0);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x218) // WM_POWERBROADCAST
            {
                long w = m.WParam.ToInt64();
                if (w == 0x8013 && m.LParam != IntPtr.Zero)
                {
                    int state = Marshal.ReadInt32(m.LParam, 20);
                    Fire(state == 0 ? DisplayOff : DisplayOn);
                }
                else if (w == 0x4) Fire(Suspend);
                else if (w == 0x12 || w == 0x7) Fire(Resume);
            }
            base.WndProc(ref m);
        }

        static void Fire(Action a) { if (a != null) a(); }
    }

    // ------------------------------------------------------------------ Hauptprogramm
    class App : ApplicationContext, IHost
    {
        readonly string iniPath;
        Config cfg;
        readonly NotifyIcon tray;
        readonly Control invoker;
        readonly PowerWindow power;
        readonly System.Windows.Forms.Timer timer;
        Audio audio;
        readonly CallDetector calls = new CallDetector();
        readonly MicDevice mic;
        readonly Thread sendThread;
        readonly AutoResetEvent sendEvent = new AutoResetEvent(false);
        readonly object frameSync = new object();
        byte[] pendingFrame;
        volatile bool running = true, forceReopen, diag;
        volatile bool displayOff, locked, suspended;

        bool winMicMuted, hwMuted, ringing;
        readonly TeamsSync teams = new TeamsSync();
        bool prevTeamsFound, prevTeamsMuted, prevLocalMuted;
        DateTime lastPushToTeams = DateTime.MinValue;
        int autoLogged;
        bool telPrev;
        DateTime telRise;
        float lastVol = -1, shownVol;
        bool lastSpkMute, shownSpkMute;
        string lastSpkName = "";
        DateTime volumeUntil = DateTime.MinValue;
        DateTime lastAudioPoll, lastCallPoll, lastRefresh, lastTrayText, lastNgCheck;
        string lastState = "";
        bool ngWarned;
        IntPtr iconHandle = IntPtr.Zero;
        SettingsForm settingsForm;
        Flyout flyout;
        byte[] liveFrame;
        string previewKind;
        Fx previewFx;
        Notifier notifier;
        NotifyRule activeRule;
        DateTime notifyStart, notifyUntil;
        LedMap ledMap;
        string ledMapLayout;
        string fgProc = "";
        DateTime lastFgCheck;
        readonly DateTime t0 = DateTime.Now;
        DateTime previewStart, previewUntil = DateTime.MinValue;

        public App()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            Log.Init(Path.Combine(baseDir, "QuadCastSync.log"));
            iniPath = Path.Combine(baseDir, "QuadCastSync.ini");
            cfg = Config.Load(iniPath);
            Log.Enabled = cfg.EnableLog;
            Log.E("==== QuadCastSync " + Application.ProductVersion + " gestartet (KeepAlive " + cfg.KeepAliveMs + " ms) ====");

            invoker = new Control();
            IntPtr forceHandle = invoker.Handle;

            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) Th.S = g.DpiX / 96f; } catch { }

            tray = new NotifyIcon();
            tray.Text = "QuadCastSync";
            SetTrayIcon(Color.Gray);
            tray.Visible = true;
            // Linksklick = Einstellungen, Rechtsklick = Schnellmenü
            tray.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Right) ShowFlyout();
                else if (e.Button == MouseButtons.Left) OpenSettings();
            };
            if (cfg.UiTour < 1)
            {
                cfg.UiTour = 1;
                Config.Set(iniPath, "UiTour", "1");
                tray.ShowBalloonTip(8000, "QuadCastSync – neue Oberfläche",
                    "Rechtsklick auf das Mikrofon-Symbol öffnet das Schnellmenü, Linksklick die Einstellungen.", ToolTipIcon.Info);
            }

            try { audio = new Audio(); audio.Refresh(cfg.MicName); }
            catch (Exception ex) { Log.W("Windows-Audio nicht verfügbar: " + ex.Message); audio = null; }

            mic = new MicDevice(OnHidReport);

            power = new PowerWindow();
            power.DisplayOff += () => { displayOff = true; Log.W("Bildschirm aus"); };
            power.DisplayOn += () => { displayOff = false; };
            power.Suspend += () => { suspended = true; Log.E("Energiesparmodus"); SendNow(new byte[MicDevice.LedCount * 3]); };
            power.Resume += () => { suspended = false; Log.E("Aufgewacht"); forceReopen = true; sendEvent.Set(); };
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.SessionEnding += OnSessionEnding;

            try
            {
                notifier = new Notifier(invoker);
                notifier.Notification += OnNotification;
                notifier.Command += cmd => RunCommand(cmd);
            }
            catch (Exception ex) { Log.E("Ereignis-Erkennung nicht verfügbar: " + ex.Message); }

            sendThread = new Thread(SendLoop);
            sendThread.IsBackground = true;
            sendThread.Name = "Sender";
            sendThread.Start();

            var teamsThread = new Thread(() => teams.Loop(() => running, () => cfg.TeamsSync));
            teamsThread.IsBackground = true;
            teamsThread.Name = "Teams";
            teamsThread.SetApartmentState(ApartmentState.MTA);
            teamsThread.Start();

            // Anruf-Erkennung im eigenen Thread, damit die Oberfläche nicht ausgebremst wird
            var callThread = new Thread(CallLoop);
            callThread.IsBackground = true;
            callThread.Name = "Anrufe";
            callThread.SetApartmentState(ApartmentState.MTA);
            callThread.Start();

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 40;
            timer.Tick += (s, e) => OnTick();
            timer.Start();
        }

        // ---------------- Hauptschleife (UI-Thread)
        void OnTick()
        {
            var now = DateTime.Now;
            try
            {
                if (audio != null && (now - lastRefresh).TotalMilliseconds > 3000)
                {
                    lastRefresh = now;
                    audio.Refresh(cfg.MicName);
                    if (audio.SpkDeviceName != lastSpkName) { lastSpkName = audio.SpkDeviceName; lastVol = -1; }
                }
                if (audio != null && (now - lastAudioPoll).TotalMilliseconds >= 80)
                {
                    lastAudioPoll = now;
                    PollAudio(now);
                }
                SyncTeams(now);
                UpdateForeground(now);
                UpdateRunning(now);
                CheckAudioCues(now);
                CheckNotification(now);
                bool r = cfg.CallEffect && ringingFlag;
                if (r != ringing) { ringing = r; Log.W(r ? "Eingehender Anruf erkannt" : "Anruf-Klingeln beendet"); }
                if ((now - lastNgCheck).TotalSeconds >= 30) { lastNgCheck = now; CheckNgenuity(); }
            }
            catch (Exception ex) { Log.W("Fehler: " + ex.Message); }

            string state;
            byte[] frame = Render(now, out state);
            liveFrame = ApplyBrightness(frame);
            Submit(frame);

            if (state != lastState)
            {
                lastState = state;
                if (state != "Lautstärke") Log.W("Zustand: " + state);
                SetTrayIcon(StateColor(state));
            }
            if ((now - lastTrayText).TotalMilliseconds >= 1000)
            {
                lastTrayText = now;
                string conn = mic.IsOpen ? "" : " – Mikrofon nicht verbunden";
                string t = "QuadCastSync: " + state + conn;
                tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
            }
        }

        void PollAudio(DateTime now)
        {
            bool m;
            if (audio.GetMicMute(out m) && m != winMicMuted)
            {
                winMicMuted = m;
                Log.W("Windows-Mikrofon " + (m ? "stumm" : "aktiv"));
            }
            float v;
            bool sm;
            if (audio.GetSpeaker(out v, out sm))
            {
                if (lastVol >= 0 && (Math.Abs(v - lastVol) > 0.004f || sm != lastSpkMute))
                    volumeUntil = now.AddMilliseconds(cfg.VolumeShowMs);
                lastVol = v; lastSpkMute = sm;
                shownVol = v; shownSpkMute = sm;
            }
        }

        ToolStripMenuItem VolItem(string text, string mode)
        {
            var it = new ToolStripMenuItem(text, null, (s, e) =>
            {
                cfg.VolumeColorMode = mode;
                Config.Set(iniPath, "VolumeColorMode", mode);
                Log.W("Lautstärke-Farbe: " + mode);
                volumeUntil = DateTime.Now.AddMilliseconds(cfg.VolumeShowMs); // gleich zeigen
            });
            it.Tag = mode;
            return it;
        }

        // ---------------- LED-Test: LEDs gehen der Reihe nach an (12er-Gruppen in verschiedenen Farben)
        DateTime ledTestStart = DateTime.MinValue;
        const int LedTestStepMs = 350;
        static readonly int[] TestColors = new int[] {
            0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0x00FFFF, 0xFF00FF, 0xFFFFFF, 0xFF8000, 0x8000FF };

        void StartLedTest()
        {
            ledTestStart = DateTime.Now;
            Log.W("LED-Test gestartet");
            tray.ShowBalloonTip(5000, "LED-Test",
                "Jetzt filmen: Nach 3 Sekunden Dunkelheit gehen die LEDs einzeln nacheinander an (ca. 40 Sekunden). Jede Farbe = 12 LEDs.",
                ToolTipIcon.Info);
        }

        byte[] LedTestFrame(DateTime now, out bool done)
        {
            var f = new byte[MicDevice.LedCount * 3];
            double ms = (now - ledTestStart).TotalMilliseconds - 3000;
            done = false;
            if (ms < 0) return f;
            int step = (int)(ms / LedTestStepMs);
            if (step >= MicDevice.LedCount + 8) { done = true; return f; }
            for (int i = 0; i <= step && i < MicDevice.LedCount; i++)
            {
                bool newest = i == step;
                int c = TestColors[(i / 12) % TestColors.Length];
                // neueste LED blinkt, damit man sie im Video erkennt
                if (newest && ((int)(ms / 90) % 2 == 1)) c = 0;
                Put(f, i, c);
            }
            return f;
        }

        // Mögliche Anordnungen der 108 LEDs: Name im Menü, Kürzel
        static readonly string[][] Layouts = new string[][] {
            new string[] { "Variante 1 (Spalten à 18, oben beginnend)", "col18top" },
            new string[] { "Variante 2 (Spalten à 18, unten beginnend)", "col18bottom" },
            new string[] { "Variante 3 (Spalten à 18, Schlangenlinie)", "col18snake" },
            new string[] { "Variante 4 (Spalten à 12, oben beginnend)", "col12top" },
            new string[] { "Variante 5 (Spalten à 12, unten beginnend)", "col12bottom" },
            new string[] { "Variante 6 (Spalten à 12, Schlangenlinie)", "col12snake" },
            new string[] { "Variante 7 (Spalten à 9, oben beginnend)", "col9top" },
            new string[] { "Variante 8 (Spalten à 9, unten beginnend)", "col9bottom" },
            new string[] { "Variante 9 (Spalten à 9, Schlangenlinie)", "col9snake" },
            new string[] { "Variante 9b (Spalten à 9, Schlangenlinie, umgedreht) – passt zum QuadCast 2 S", "col9snakeup" },
            new string[] { "Variante 10 (Reihen à 12, oben beginnend)", "row12top" },
            new string[] { "Variante 11 (Reihen à 12, unten beginnend)", "row12bottom" },
            new string[] { "Variante 12 (Reihen à 9, oben beginnend)", "row9top" },
            new string[] { "Variante 13 (Reihen à 9, unten beginnend)", "row9bottom" },
        };

        // Höhe einer LED: 0 = ganz unten, 1 = ganz oben
        double LedHeight(int i)
        {
            string l = cfg.LedLayout;
            int len = l.StartsWith("col18") ? 18 : (l.Contains("12") ? 12 : 9);
            if (l.StartsWith("col"))
            {
                int c = i / len, r = i % len;
                double down = r / (double)(len - 1); // 0 = erste LED der Spalte
                bool fromTop = l.EndsWith("top") || (l.EndsWith("snake") && c % 2 == 0) || (l.EndsWith("snakeup") && c % 2 == 1);
                return fromTop ? 1 - down : down;
            }
            else
            {
                int rows = MicDevice.LedCount / len;
                double r = (i / len) / (double)(rows - 1);
                return l.EndsWith("top") ? 1 - r : r;
            }
        }

        ToolStripMenuItem LayoutItem(string text, string key)
        {
            var it = new ToolStripMenuItem(text, null, (s, e) =>
            {
                cfg.LedLayout = key;
                Config.Set(iniPath, "LedLayout", key);
                Log.W("LED-Anordnung: " + key);
                layoutPreviewStart = DateTime.Now;
            });
            it.Tag = key;
            return it;
        }

        DateTime layoutPreviewStart = DateTime.MinValue;

        // Balken bis zur Höhe level (0..1) in Farbe col
        byte[] Bar(double level, int col)
        {
            var f = Solid(cfg.ColorVolumeBg);
            if (level <= 0.005) return f;
            for (int i = 0; i < MicDevice.LedCount; i++)
            {
                double h = LedHeight(i);
                if (cfg.VolumeFlipY) h = 1 - h;
                if (h <= level + 0.001) Put(f, i, col);
            }
            return f;
        }

        // Grundfarbe ohne Overlay
        int BaseColor()
        {
            if (winMicMuted || hwMuted) return cfg.ColorMute;
            if (lastSpkMute) return cfg.ColorSpeakerMute;
            return cfg.ColorNormal;
        }

        // Farbe für Balken: nie schwarz, sonst sieht man nichts
        int CurrentColor()
        {
            int c = BaseColor();
            return c == 0 ? cfg.ColorNormal : c;
        }

        byte[] Render(DateTime now, out string state)
        {
            if (ledTestStart != DateTime.MinValue)
            {
                bool done;
                var tf = LedTestFrame(now, out done);
                if (!done) { state = "LED-Test"; return tf; }
                ledTestStart = DateTime.MinValue;
                Log.W("LED-Test beendet");
            }
            if (layoutPreviewStart != DateTime.MinValue)
            {
                double ms = (now - layoutPreviewStart).TotalMilliseconds;
                if (ms < 6000)
                {
                    double ph = (ms % 3000) / 1500.0; // 0..2: hoch, dann runter
                    state = "LED-Vorschau";
                    return Bar(ph <= 1 ? ph : 2 - ph, CurrentColor());
                }
                layoutPreviewStart = DateTime.MinValue;
            }
            if (now < previewUntil)
            {
                state = "Vorschau";
                if (previewFx != null) return FxFrame(previewFx, now);
                switch (previewKind)
                {
                    case "micmute": return FxFrame(cfg.Fx["micmute"], now);
                    case "spkmute": return FxFrame(cfg.Fx["spkmute"], now);
                    case "call": return FxFrame(cfg.Fx["call"], now);
                    case "volume":
                        double ms = (now - previewStart).TotalMilliseconds;
                        double ph = (ms % 2000) / 1000.0;
                        return Bar(ph <= 1 ? ph : 2 - ph, VolumeColor());
                    default: return FxFrame(cfg.Fx["normal"], now);
                }
            }
            bool standby = suspended || (cfg.OffWhenDisplayOff && displayOff) || (cfg.OffWhenLocked && locked);
            if (standby) { state = "Standby (aus)"; return Solid(0); }
            if (ringing) { state = "Anruf"; return FxFrame(cfg.Fx["call"], now); }
            if (now < volumeUntil) { state = "Lautstärke"; return VolumeFrame(); }
            if (activeRule != null) { state = "Benachrichtigung: " + activeRule.Name; return FxFrame(activeRule.Fx, now); }
            if (winMicMuted || hwMuted) { state = "Mikrofon stumm"; return FxFrame(cfg.Fx["micmute"], now); }
            if (lastSpkMute) { state = "Lautsprecher stumm"; return FxFrame(cfg.Fx["spkmute"], now); }
            if (avatarTalk && cfg.Fx["avatar"].Enabled)
            {
                if ((now - avatarAt).TotalMinutes > 30) avatarTalk = false; // Sicherheit, falls "aus" nie ankommt
                else { state = "Gespräch mit Avatar"; return FxFrame(cfg.Fx["avatar"], now); }
            }
            if (cfg.NotifyEnabled)
                foreach (var rule in cfg.Rules)
                    if (rule.Fx.Enabled && SolidActive(rule)) { state = rule.Name + " aktiv"; return Solid(rule.Fx.C1); }
            if (cfg.Fx["meeting"].Enabled && cfg.TeamsSync && teams.Found) { state = "Im Meeting"; return FxFrame(cfg.Fx["meeting"], now); }
            if (cfg.Fx["onair"].Enabled && calls.AnyCapture) { state = "Mikrofon in Benutzung"; return FxFrame(cfg.Fx["onair"], now); }
            state = "Aktiv";
            return FxFrame(cfg.Fx["normal"], now);
        }

        byte[] FxFrame(Fx fx, DateTime now)
        {
            if (fx.Type == "solid") return Solid(fx.C1);
            return Effects.Render(fx, (now - t0).TotalMilliseconds, Map);
        }

        public LedMap Map
        {
            get
            {
                if (ledMap == null || ledMapLayout != cfg.LedLayout)
                {
                    var m = new LedMap();
                    m.N = MicDevice.LedCount;
                    m.Col = new int[m.N]; m.Row = new int[m.N]; m.H = new double[m.N];
                    for (int i = 0; i < m.N; i++)
                    {
                        int c, r, cs, rs;
                        LedGrid(i, out c, out r, out cs, out rs);
                        m.Col[i] = c; m.Row[i] = r; m.Cols = cs; m.Rows = rs;
                        m.H[i] = rs > 1 ? 1 - r / (double)(rs - 1) : 0;
                    }
                    ledMap = m;
                    ledMapLayout = cfg.LedLayout;
                }
                return ledMap;
            }
        }

        // ---------------- Benachrichtigungen
        void OnNotification(string source, string proc, string text)
        {
            if (!cfg.NotifyEnabled) return;
            string hay = (proc + " " + text).ToLowerInvariant();
            foreach (var rule in cfg.Rules)
            {
                if (!rule.Fx.Enabled || !rule.Hits(hay)) continue;
                // Programm ist gerade im Vordergrund -> man sieht es ja schon
                if (proc.Length > 0 && rule.Hits(Notifier.ForegroundProcess())) return;
                TriggerRule(rule, source);
                return;
            }
        }

        void TriggerRule(NotifyRule rule, string source)
        {
            activeRule = rule;
            notifyStart = DateTime.Now;
            notifyUntil = notifyStart.AddSeconds(rule.Seconds > 0 ? rule.Seconds : 1800);
            Log.E("Ereignis: " + rule.Name + " (" + source + ")");
        }

        IntPtr lastFgHwnd;
        void UpdateForeground(DateTime now)
        {
            if ((now - lastFgCheck).TotalMilliseconds < 300) return;
            lastFgCheck = now;
            IntPtr h = Notifier.ForegroundWindow();
            if (h != lastFgHwnd) { lastFgHwnd = h; fgProc = Notifier.ProcessOf(h); }
        }

        // Ist das Programm der Regel gerade "aktiv" für die feste Farbe?
        bool SolidActive(NotifyRule rule)
        {
            if (rule.SolidMode <= 0 || rule.Keywords().Length == 0) return false;
            if (fgProc.Length > 0 && rule.Hits(fgProc)) return true;
            if (rule.SolidMode >= 2) foreach (var c in calls.Capturing) if (rule.Hits(c)) return true;
            if (rule.SolidMode >= 3) foreach (var pn in runningProcs) if (rule.Hits(pn)) return true;
            return false;
        }

        HashSet<string> runningProcs = new HashSet<string>();
        DateTime lastProcScan;
        void UpdateRunning(DateTime now)
        {
            bool need = false;
            foreach (var r in cfg.Rules) if (r.Fx.Enabled && r.SolidMode >= 3) need = true;
            if (!need || (now - lastProcScan).TotalSeconds < 3) return;
            lastProcScan = now;
            var set = new HashSet<string>();
            try { foreach (var p in Process.GetProcesses()) { try { set.Add(p.ProcessName.ToLowerInvariant()); } catch { } p.Dispose(); } } catch { }
            runningProcs = set;
        }

        void CheckNotification(DateTime now)
        {
            if (activeRule == null) return;
            if (now > notifyUntil) { activeRule = null; return; }
            if (activeRule.UntilFocus && (now - notifyStart).TotalMilliseconds > 1500 && activeRule.Hits(fgProc))
            {
                Log.W("Ereignis beendet, " + fgProc + " geöffnet");
                activeRule = null;
            }
        }

        // Kurzer Signalton eines Programms im Hintergrund = "fertig" (z. B. Claude-Antwort)
        readonly Dictionary<NotifyRule, DateTime> cueStart = new Dictionary<NotifyRule, DateTime>();
        readonly Dictionary<NotifyRule, DateTime> cueLast = new Dictionary<NotifyRule, DateTime>();
        void CheckAudioCues(DateTime now)
        {
            if (!cfg.NotifyEnabled) return;
            var peaks = calls.Peaks;
            var cap = calls.Capturing;
            foreach (var rule in cfg.Rules)
            {
                if (!rule.Fx.Enabled || !rule.AudioCue) continue;
                bool sound = false, capturing = false;
                foreach (var kv in peaks) if (kv.Value > 0.01f && rule.Hits(kv.Key)) sound = true;
                foreach (var c in cap) if (rule.Hits(c)) capturing = true;
                DateTime st, last;
                bool has = cueStart.TryGetValue(rule, out st);
                cueLast.TryGetValue(rule, out last);
                if (sound)
                {
                    if (!has) { cueStart[rule] = now; st = now; }
                    cueLast[rule] = now;
                    continue;
                }
                if (!has || (now - last).TotalMilliseconds < 900) continue;
                cueStart.Remove(rule);
                double dur = (last - st).TotalMilliseconds;
                // nur kurze Töne (kein Sprachmodus, keine Musik), nicht während das Programm aufnimmt oder im Vordergrund ist
                if (dur > 2500 || capturing || rule.Hits(fgProc)) { Log.W("Ton von " + rule.Name + " ignoriert (" + (int)dur + " ms)"); continue; }
                if (activeRule == rule) continue;
                TriggerRule(rule, "Signalton");
            }
        }

        public void StopEffect() { activeRule = null; previewUntil = DateTime.MinValue; }

        // Gespräch mit dem Avatar (gemeldet von der Avatar-App: "QuadCastSync.exe avatar on|off")
        bool avatarTalk;
        DateTime avatarAt;

        // Befehle von außen, z. B.  QuadCastSync.exe event claude  |  effect breathe FF8800 000000 5 10  |  stop  |  settings
        public void RunCommand(string cmd)
        {
            var p = new List<string>();
            cmd = (cmd ?? "").Replace("\0", " ").Trim();
            foreach (var x in cmd.Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)) p.Add(x.TrimStart('-', '/').Trim('"'));
            if (p.Count == 0) { OpenSettings(); return; }
            string verb = p[0].ToLowerInvariant();
            Log.E("Befehl: " + cmd);
            try
            {
                if (verb == "settings" || verb == "einstellungen") OpenSettings();
                else if (verb == "stop") StopEffect();
                else if (verb == "avatar")
                {
                    string a = p.Count > 1 ? p[1].ToLowerInvariant() : "on";
                    avatarTalk = !(a == "off" || a == "aus" || a == "idle" || a == "0");
                    avatarAt = DateTime.Now;
                }
                else if (verb == "event" || verb == "ereignis")
                {
                    string name = p.Count > 1 ? string.Join(" ", p.GetRange(1, p.Count - 1).ToArray()).ToLowerInvariant() : "";
                    foreach (var r in cfg.Rules)
                        if (r.Name.ToLowerInvariant() == name || r.Hits(name)) { TriggerRule(r, "Befehl"); return; }
                    Log.E("Unbekanntes Ereignis: " + name);
                }
                else if (verb == "effect" || verb == "effekt")
                {
                    var fx = new Fx(p.Count > 1 ? p[1].ToLowerInvariant() : "blink",
                        p.Count > 2 ? Convert.ToInt32(p[2].TrimStart('#'), 16) : 0xFFFFFF,
                        p.Count > 3 ? Convert.ToInt32(p[3].TrimStart('#'), 16) : 0,
                        p.Count > 4 ? int.Parse(p[4]) : 5);
                    int sec = p.Count > 5 ? int.Parse(p[5]) : 5;
                    var rule = NotifyRule.Make(true, "Befehl", "", sec, false, fx);
                    TriggerRule(rule, "Befehl");
                }
            }
            catch (Exception ex) { Log.E("Befehl fehlerhaft: " + ex.Message); }
        }

        static Color StateColor(string state)
        {
            switch (state)
            {
                case "Aktiv": return Color.Red;
                case "Mikrofon stumm": return Color.Black;
                case "Lautsprecher stumm": return Color.White;
                case "Anruf": return Color.Magenta;
                case "Lautstärke": return Color.DeepSkyBlue;
                default: return Color.FromArgb(60, 60, 60);
            }
        }

        static byte[] Solid(int rgb)
        {
            var f = new byte[MicDevice.LedCount * 3];
            for (int i = 0; i < MicDevice.LedCount; i++) Put(f, i, rgb);
            return f;
        }

        static void Put(byte[] f, int led, int rgb)
        {
            f[led * 3] = (byte)(rgb >> 16);
            f[led * 3 + 1] = (byte)(rgb >> 8);
            f[led * 3 + 2] = (byte)rgb;
        }

        byte[] VolumeFrame()
        {
            if (shownSpkMute) return Bar(Math.Max(shownVol, 0.1), cfg.ColorVolumeMuted);
            return Bar(shownVol, VolumeColor());
        }

        int VolumeColor()
        {
            int col;
            switch (cfg.VolumeColorMode)
            {
                case "red": col = 0xFF0000; break;
                case "blue": col = 0x0000FF; break;
                case "white": col = 0xFFFFFF; break;
                case "custom": col = cfg.ColorVolume; break;
                default: col = CurrentColor(); break;
            }
            // Mikrofon stumm mit Farbe "aus": Balken trotzdem sichtbar, in der Normalfarbe
            if ((col & 0xFFFFFF) == 0) col = cfg.ColorNormal != 0 ? cfg.ColorNormal : 0xFFFFFF;
            return col;
        }

        static byte[] Rainbow(DateTime now)
        {
            var f = new byte[MicDevice.LedCount * 3];
            double t = (now - DateTime.Today).TotalMilliseconds;
            if (t % 700 >= 450) return f; // Blink-Pause
            for (int row = 0; row < 9; row++)
                for (int c = 0; c < 12; c++)
                    Put(f, row * 12 + c, Hsv((t * 0.3 + row * 40 + c * 6) % 360));
            return f;
        }

        static int Hsv(double h)
        {
            double x = 1 - Math.Abs((h / 60) % 2 - 1);
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = 1; g = x; }
            else if (h < 120) { r = x; g = 1; }
            else if (h < 180) { g = 1; b = x; }
            else if (h < 240) { g = x; b = 1; }
            else if (h < 300) { r = x; b = 1; }
            else { r = 1; b = x; }
            return ((int)(r * 255) << 16) | ((int)(g * 255) << 8) | (int)(b * 255);
        }

        byte[] ApplyBrightness(byte[] f)
        {
            if (cfg.Brightness >= 100) return f;
            var o = new byte[f.Length];
            for (int i = 0; i < f.Length; i++) o[i] = (byte)(f[i] * cfg.Brightness / 100);
            return o;
        }

        void Submit(byte[] frame)
        {
            frame = ApplyBrightness(frame);
            lock (frameSync) pendingFrame = frame;
            sendEvent.Set();
        }

        void SendNow(byte[] frame)
        {
            Submit(frame);
            try { if (mic.IsOpen) mic.SendFrame(frame); } catch { }
        }

        // ---------------- Teams-Abgleich (UI-Thread)
        DateTime teamsJoinAt;
        bool joinPending;

        void SyncTeams(DateTime now)
        {
            teams.Diag = diag;
            bool local = winMicMuted || hwMuted;
            bool found = cfg.TeamsSync && teams.Found;
            if (!found) { prevTeamsFound = false; prevLocalMuted = local; return; }
            bool tm = teams.Muted;
            if (!prevTeamsFound)
            {
                // Meeting beigetreten: erst warten, bis Teams seinen Status geladen hat
                prevTeamsFound = true;
                teamsJoinAt = now;
                joinPending = true;
                prevTeamsMuted = tm;
                prevLocalMuted = local;
                return;
            }
            if (joinPending)
            {
                if ((now - teamsJoinAt).TotalMilliseconds < 2500) { prevTeamsMuted = tm; prevLocalMuted = local; return; }
                joinPending = false;
                // Beim Beitritt gewinnt "stumm": ist Teams ODER das Mikrofon stumm, bleibt/wird beides stumm
                if (tm && !local)
                {
                    Log.E("Meeting stumm betreten – schalte Mikrofon in Windows ebenfalls stumm");
                    if (audio != null && audio.SetMicMute(true)) winMicMuted = true;
                }
                else if (!tm && local)
                {
                    Log.E("Meeting betreten, Mikrofon ist stumm – schalte Teams ebenfalls stumm");
                    teams.Want = 1;
                    lastPushToTeams = now;
                }
                prevTeamsMuted = tm;
                prevLocalMuted = winMicMuted || hwMuted;
                return;
            }
            if (local != prevLocalMuted)
            {
                // Mikrofon/Windows hat sich geändert -> Teams nachziehen
                prevLocalMuted = local;
                if (tm != local) { teams.Want = local ? 1 : 0; lastPushToTeams = now; }
            }
            else if (tm != prevTeamsMuted && (now - lastPushToTeams).TotalMilliseconds > 2000 && tm != local)
            {
                // In Teams geklickt -> Windows nachziehen
                Log.W("In Teams " + (tm ? "stumm" : "aktiv") + " geschaltet, übernehme für Windows");
                if (audio != null && audio.SetMicMute(tm)) winMicMuted = tm;
                if (!tm && hwMuted) Log.W("Hinweis: Mikrofon selbst ist noch per Tap stumm");
                prevLocalMuted = winMicMuted || hwMuted;
            }
            prevTeamsMuted = tm;
        }

        // ---------------- Anruf-Thread
        volatile bool ringingFlag;

        void CallLoop()
        {
            Audio a = null;
            DateTime lastErr = DateTime.MinValue;
            while (running)
            {
                Thread.Sleep(300);
                bool onair = cfg.Fx["onair"].Enabled;
                bool cue = false;
                if (cfg.NotifyEnabled) foreach (var rr in cfg.Rules) if (rr.Fx.Enabled && (rr.AudioCue || rr.SolidMode == 2)) cue = true;
                if (!cfg.CallEffect && !onair && !cue) { ringingFlag = false; calls.AnyCapture = false; continue; }
                try
                {
                    if (a == null) a = new Audio();
                    bool r = calls.Update(a, cfg, diag);
                    ringingFlag = cfg.CallEffect && r;
                }
                catch (Exception ex)
                {
                    ringingFlag = false;
                    a = null;
                    if ((DateTime.Now - lastErr).TotalSeconds > 60) { lastErr = DateTime.Now; Log.W("Anruf-Erkennung: " + ex.Message); }
                }
            }
        }

        // ---------------- Sende-Thread
        void SendLoop()
        {
            byte[] last = null;
            DateTime lastSent = DateTime.MinValue, lastTry = DateTime.MinValue;
            DateTime lostAt = DateTime.MinValue;   // seit wann das Licht nicht mehr versorgt wird
            int failedTries = 0;
            bool notFoundLogged = false;
            while (running)
            {
                // kurzer Takt, damit die Wiederholung pünktlich kommt
                sendEvent.WaitOne(50);
                if (!running) break;
                try
                {
                    if (forceReopen)
                    {
                        forceReopen = false;
                        mic.Close();
                        last = null;
                        lastTry = DateTime.MinValue;
                        failedTries = 0;
                        if (lostAt == DateTime.MinValue) lostAt = DateTime.Now;
                    }
                    if (!mic.IsOpen || !mic.Healthy)
                    {
                        if (mic.IsOpen)
                        {
                            Log.E("Verbindung zum Mikrofon verloren");
                            mic.Close();
                            failedTries = 0;
                            lastTry = DateTime.MinValue;
                            if (lostAt == DateTime.MinValue) lostAt = DateTime.Now;
                        }
                        // die ersten Versuche schnell hintereinander, danach seltener
                        int wait = failedTries < 10 ? 300 : 2000;
                        if ((DateTime.Now - lastTry).TotalMilliseconds < wait) continue;
                        lastTry = DateTime.Now;
                        if (!mic.Open())
                        {
                            failedTries++;
                            if (!notFoundLogged) { Log.E("Mikrofon nicht gefunden/bereit, versuche es weiter ..."); notFoundLogged = true; }
                            continue;
                        }
                        if (lostAt != DateTime.MinValue)
                            Log.E("Mikrofon wieder verbunden nach " + (int)(DateTime.Now - lostAt).TotalMilliseconds + " ms (" + (failedTries + 1) + " Versuch(e))");
                        else
                            Log.E("Mikrofon verbunden");
                        notFoundLogged = false;
                        failedTries = 0;
                        last = null;
                    }
                    byte[] f;
                    lock (frameSync) f = pendingFrame;
                    if (f == null) continue;
                    if (last != null && Same(f, last) && (DateTime.Now - lastSent).TotalMilliseconds < cfg.KeepAliveMs) continue;

                    var t0 = DateTime.Now;
                    bool ok = mic.SendFrame(f);
                    if (!ok)
                    {
                        // einmal sofort neu verbinden und erneut senden, bevor wir aufgeben
                        Log.E("Senden fehlgeschlagen, verbinde sofort neu");
                        if (lostAt == DateTime.MinValue) lostAt = lastSent != DateTime.MinValue ? lastSent : t0;
                        mic.Close();
                        if (mic.Open()) ok = mic.SendFrame(f);
                        if (!ok)
                        {
                            mic.Close();
                            last = null;
                            lastTry = DateTime.Now;
                            failedTries = 1;
                            continue;
                        }
                        Log.E("Neu verbunden und gesendet nach " + (int)(DateTime.Now - lostAt).TotalMilliseconds + " ms");
                    }
                    var now = DateTime.Now;
                    int took = (int)(now - t0).TotalMilliseconds;
                    if (took > 200) Log.E("Senden eines Bildes dauerte " + took + " ms");
                    if (lostAt != DateTime.MinValue) lostAt = DateTime.MinValue;
                    else if (lastSent != DateTime.MinValue && !suspended)
                    {
                        int gap = (int)(now - lastSent).TotalMilliseconds;
                        if (gap > cfg.KeepAliveMs + 700)
                            Log.E("Lücke beim Senden: " + gap + " ms ohne Lichtbefehl (Mikrofon zeigt dann evtl. kurz bunt)");
                    }
                    last = f;
                    lastSent = now;
                }
                catch (Exception ex)
                {
                    Log.E("Sende-Fehler: " + ex.Message);
                    try { mic.Close(); } catch { }
                    last = null;
                    if (lostAt == DateTime.MinValue) lostAt = DateTime.Now;
                }
            }
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // ---------------- Mute-Erkennung (läuft in HID-Threads)
        void OnHidReport(HidReader rd, byte[] r)
        {
            if (diag) Log.W("HID-Eingang [" + rd.Info.Short + "]: " + Log.Hex(r, 64));
            else if (Interlocked.Increment(ref autoLogged) <= 300)
                Log.W("HID-Eingang (auto) [" + rd.Info.Short + "]: " + Log.Hex(r, 64));

            // Schema wie beim QuadCast 2 (Linux-Treiber hid-hyperx): 77 06 <stumm>
            if (r.Length >= 3 && r[0] == 0x77 && r[1] == 0x06)
            {
                bool m = r[2] != 0;
                Post(() => SetHwMute(m, "Mikrofon-Taste"));
                return;
            }

            // Telefonie-Schnittstelle (Teams-kompatibel): Usage "Phone Mute"
            if (rd.Info.UsagePage == 0x0B && rd.Preparsed != IntPtr.Zero && cfg.TelephonyMode != "off")
            {
                int on = UsageState(rd, 0x0B, 0x2F, r);
                if (on >= 0) Post(() => Telephony(on == 1));
            }
        }

        static int UsageState(HidReader rd, ushort page, ushort usage, byte[] r)
        {
            var list = new ushort[64];
            int len = list.Length;
            int st = Native.HidP_GetUsages(0, page, 0, list, ref len, rd.Preparsed, r, r.Length);
            if (st != Native.HIDP_STATUS_SUCCESS) return -1;
            for (int i = 0; i < len; i++) if (list[i] == usage) return 1;
            return 0;
        }

        void Telephony(bool on)
        {
            string mode = cfg.TelephonyMode;
            if (on && !telPrev)
            {
                telRise = DateTime.Now;
                if (mode == "state") SetHwMute(true, "Telefonie-Taste");
                else SetHwMute(!hwMuted, "Telefonie-Taste");
            }
            else if (!on && telPrev)
            {
                if (mode == "state" || (mode == "auto" && (DateTime.Now - telRise).TotalMilliseconds > 700))
                    SetHwMute(false, "Telefonie-Taste");
            }
            telPrev = on;
        }

        void SetHwMute(bool m, string source)
        {
            Log.W(source + ": Mikrofon " + (m ? "stumm" : "aktiv"));
            hwMuted = m;
            if (cfg.SyncWindowsMute && audio != null)
            {
                if (audio.SetMicMute(m)) winMicMuted = m;
                else Log.W("Windows-Stummschaltung konnte nicht gesetzt werden");
            }
        }

        void Post(Action a)
        {
            try { invoker.BeginInvoke(a); } catch { }
        }

        // ---------------- Sonstiges
        void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock) { locked = true; Log.W("PC gesperrt"); }
            else if (e.Reason == SessionSwitchReason.SessionUnlock) { locked = false; Log.W("PC entsperrt"); }
        }

        void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            suspended = true;
            SendNow(new byte[MicDevice.LedCount * 3]);
        }

        void CheckNgenuity()
        {
            if (ngWarned) return;
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    if (p.ProcessName.ToLowerInvariant().Contains("ngenuity"))
                    {
                        ngWarned = true;
                        Log.W("NGENUITY läuft (" + p.ProcessName + ") – kann das Licht überschreiben.");
                        tray.ShowBalloonTip(8000, "QuadCastSync",
                            "HyperX NGENUITY läuft noch und kann das Licht stören. Bitte NGENUITY beenden und den Autostart deaktivieren.",
                            ToolTipIcon.Warning);
                        return;
                    }
                }
            }
            catch { }
        }

        static void OpenFile(string path)
        {
            try { Process.Start("notepad.exe", "\"" + path + "\""); } catch { }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        static bool IsAutostart()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue("QuadCastSync") != null;
            }
            catch { return false; }
        }

        void ToggleAutostart()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (IsAutostart()) k.DeleteValue("QuadCastSync", false);
                    else k.SetValue("QuadCastSync", "\"" + Application.ExecutablePath + "\"");
                }
            }
            catch (Exception ex) { Log.W("Autostart: " + ex.Message); }
        }

        // ---------------- Schnittstelle für die Oberfläche (Ui.cs)
        public Config Cfg { get { return cfg; } }
        public byte[] LiveFrame { get { return liveFrame; } }
        public string State { get { return lastState ?? ""; } }
        public bool Connected { get { return mic.IsOpen; } }
        public bool MicMuted { get { return winMicMuted || hwMuted; } }
        public string Version { get { return Application.ProductVersion; } }
        public bool Autostart { get { return IsAutostart(); } set { if (value != IsAutostart()) ToggleAutostart(); } }

        public void Save(string key, string value)
        {
            Config.Set(iniPath, key, value);
            Log.W("Einstellung " + key + " = " + value);
            if (key == "Log") Log.Enabled = cfg.EnableLog;
            if (key == "MicName") lastRefresh = DateTime.MinValue;
            string fxId = key == "ColorNormal" ? "normal" : key == "ColorMicMute" ? "micmute" : key == "ColorSpeakerMute" ? "spkmute" : null;
            if (fxId != null)
            {
                var fx = cfg.Fx[fxId];
                fx.C1 = fxId == "normal" ? cfg.ColorNormal : fxId == "micmute" ? cfg.ColorMute : cfg.ColorSpeakerMute;
                Config.Set(iniPath, "Fx." + fxId, fx.Serialize());
            }
            if (key == "CallEffect") cfg.Fx["call"].Enabled = cfg.CallEffect;
        }

        public void PreviewFx(Fx fx, int ms)
        {
            previewFx = fx;
            previewKind = "fx";
            previewStart = DateTime.Now;
            previewUntil = previewStart.AddMilliseconds(ms);
        }

        public void Preview(string what)
        {
            previewFx = null;
            previewKind = what;
            previewStart = DateTime.Now;
            previewUntil = previewStart.AddMilliseconds(what == "call" || what == "volume" ? 4000 : 2000);
        }

        public void ToggleMicMute()
        {
            bool target = !(winMicMuted || hwMuted);
            if (audio != null && audio.SetMicMute(target)) winMicMuted = target;
            if (!target && hwMuted)
                tray.ShowBalloonTip(5000, "QuadCastSync", "Das Mikrofon ist am Gerät stumm geschaltet – oben auf das Mikrofon tippen.", ToolTipIcon.Info);
        }

        public void Reconnect() { Log.E("Neu verbinden (manuell)"); forceReopen = true; sendEvent.Set(); }
        public void OpenLog() { if (!File.Exists(Log.FilePath)) Log.E("Protokoll angelegt"); OpenFile(Log.FilePath); }
        public void OpenIni() { OpenFile(iniPath); }

        public void OpenSettings()
        {
            if (settingsForm == null || settingsForm.IsDisposed)
            {
                settingsForm = new SettingsForm(this);
                settingsForm.FormClosed += (s, e) => settingsForm = null;
                settingsForm.Show();
            }
            else
            {
                if (settingsForm.WindowState == FormWindowState.Minimized) settingsForm.WindowState = FormWindowState.Maximized;
                settingsForm.SyncAll();
                settingsForm.Show();
            }
            settingsForm.Activate();
            try { UiNative.SetForegroundWindow(settingsForm.Handle); } catch { }
        }

        void ShowFlyout()
        {
            if (flyout == null || flyout.IsDisposed) flyout = new Flyout(this);
            if (flyout.Visible) { flyout.Hide(); return; }
            flyout.ShowNearTray();
        }

        // Position einer LED im Raster für die Live-Vorschau
        public void LedGrid(int i, out int col, out int row, out int cols, out int rows)
        {
            string l = cfg.LedLayout ?? "";
            int len = l.StartsWith("col18") ? 18 : (l.Contains("12") ? 12 : 9);
            int n = MicDevice.LedCount;
            if (l.StartsWith("row"))
            {
                cols = len; rows = n / len;
                col = i % len;
                int r = i / len;
                row = l.EndsWith("top") ? r : rows - 1 - r;
            }
            else
            {
                cols = n / len; rows = len;
                col = i / len;
                int r = i % len;
                bool fromTop = l.EndsWith("top") || (l.EndsWith("snake") && col % 2 == 0) || (l.EndsWith("snakeup") && col % 2 == 1);
                row = fromTop ? r : len - 1 - r;
            }
        }

        void SetTrayIcon(Color c)
        {
            int sz = Math.Max(16, SystemInformation.SmallIconSize.Width);
            using (var bmp = new Bitmap(sz, sz))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    float u = sz / 16f;
                    // kleines Mikrofon: Kopf in Zustandsfarbe, Ständer grau
                    var head = new RectangleF(4.5f * u, 0.5f * u, 7f * u, 10.5f * u);
                    using (var p = new GraphicsPath())
                    {
                        float r = head.Width;
                        p.AddArc(head.Left, head.Top, r, r, 180, 180);
                        p.AddArc(head.Left, head.Bottom - r, r, r, 0, 180);
                        p.CloseFigure();
                        bool dark = c.R + c.G + c.B < 90;
                        using (var b = new SolidBrush(dark ? Color.FromArgb(45, 45, 45) : c)) g.FillPath(b, p);
                        using (var pen = new Pen(dark ? Color.FromArgb(150, 150, 150) : Color.FromArgb(40, 40, 40), 1f * u)) g.DrawPath(pen, p);
                        if (dark)
                            using (var pen = new Pen(Color.FromArgb(255, 31, 61), 1.6f * u)) g.DrawLine(pen, 3f * u, 12f * u, 13f * u, 1.5f * u);
                    }
                    using (var pen = new Pen(Color.FromArgb(150, 150, 150), 1.4f * u))
                    {
                        g.DrawLine(pen, 8f * u, 11f * u, 8f * u, 14f * u);
                        g.DrawLine(pen, 5f * u, 15f * u, 11f * u, 15f * u);
                    }
                }
                IntPtr h = bmp.GetHicon();
                tray.Icon = Icon.FromHandle(h);
                if (iconHandle != IntPtr.Zero) Native.DestroyIcon(iconHandle);
                iconHandle = h;
            }
        }

        public void Quit()
        {
            Log.E("Beendet");
            try { if (flyout != null) { flyout.Close(); flyout = null; } } catch { }
            try { if (notifier != null) notifier.Dispose(); } catch { }
            try { if (settingsForm != null) { settingsForm.Close(); settingsForm = null; } } catch { }
            running = false;
            timer.Stop();
            sendEvent.Set();
            try { sendThread.Join(1000); } catch { }
            try { mic.Close(); } catch { }
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.SessionEnding -= OnSessionEnding;
            tray.Visible = false;
            tray.Dispose();
            try { power.DestroyHandle(); } catch { }
            ExitThread();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            string cmd = string.Join(" ", args ?? new string[0]).Trim();
            bool created;
            using (var mtx = new Mutex(true, "QuadCastSync_SingleInstance", out created))
            {
                if (!created)
                {
                    // läuft schon: Befehl weitergeben (ohne Befehl: Einstellungen öffnen)
                    if (!Notifier.Send(cmd.Length > 0 ? cmd : "settings") && cmd.Length == 0)
                        MessageBox.Show("QuadCastSync läuft bereits (Symbol im Infobereich neben der Uhr).", "QuadCastSync");
                    return;
                }
                try { UiNative.SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                // Statusmeldungen der Avatar-App sollen QuadCastSync nicht von selbst starten
                if (cmd.ToLowerInvariant().TrimStart('-', '/').StartsWith("avatar")) return;
                var app = new App();
                if (cmd.Length > 0) app.RunCommand(cmd);
                Application.Run(app);
            }
        }
    }
}
