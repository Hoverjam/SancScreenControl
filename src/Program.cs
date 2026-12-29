using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("SANC 便携屏控制")]
[assembly: AssemblyProduct("SANC 便携屏控制")]
[assembly: AssemblyDescription("SANC 便携屏亮度、音量、对比度、色彩预设控制与后台自动恢复工具")]
[assembly: AssemblyCompany("Hoverjam")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]
[assembly: AssemblyInformationalVersion("v1.3.0")]

namespace SancScreenControl
{
    internal static class Config
    {
        public static int Target = 45;
        public static bool AutoStart = false;
        public static int Contrast = 50;
        public static int Volume = 100;
        public static int Preset = 5;

        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SancScreenControl");
        static readonly string FilePath = Path.Combine(Dir, "config.ini");
        static readonly string LegacyFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SancBrightness", "config.ini");
        const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValueName = "SancScreenControl";
        const string LegacyRunValueName = "SancBrightness";

        public static int GetTarget(byte code)
        {
            switch (code)
            {
                case 0x10: return Target;
                case 0x12: return Contrast;
                case 0x62: return Volume;
                case 0x14: return Preset;
                default: return 0;
            }
        }

        public static void SetTarget(byte code, int value)
        {
            switch (code)
            {
                case 0x10: Target = Clamp(value, 0, 100); break;
                case 0x12: Contrast = Clamp(value, 0, 100); break;
                case 0x62: Volume = Clamp(value, 0, 100); break;
                case 0x14:
                    if (value == 5 || value == 8 || value == 11) Preset = value;
                    break;
                default: return;
            }
            Save();
        }

        static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        static int ReadInt(string v, int current, int min, int max)
        {
            int t;
            if (int.TryParse(v, out t) && t >= min && t <= max) return t;
            return current;
        }

        public static void Load()
        {
            try
            {
                string path = File.Exists(FilePath) ? FilePath : (File.Exists(LegacyFilePath) ? LegacyFilePath : null);
                if (path != null)
                {
                    foreach (string line in File.ReadAllLines(path))
                    {
                        int idx = line.IndexOf('=');
                        if (idx <= 0) continue;
                        string k = line.Substring(0, idx).Trim();
                        string v = line.Substring(idx + 1).Trim();
                        if (k == "target") Target = ReadInt(v, Target, 0, 100);
                        else if (k == "auto") AutoStart = (v == "1");
                        else if (k == "contrast") Contrast = ReadInt(v, Contrast, 0, 100);
                        else if (k == "volume") Volume = ReadInt(v, Volume, 0, 100);
                        else if (k == "preset")
                        {
                            int p;
                            if (int.TryParse(v, out p) && (p == 5 || p == 8 || p == 11)) Preset = p;
                        }
                    }
                }
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("target=" + Target);
                sb.AppendLine("auto=" + (AutoStart ? "1" : "0"));
                sb.AppendLine("contrast=" + Contrast);
                sb.AppendLine("volume=" + Volume);
                sb.AppendLine("preset=" + Preset);
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        public static void SyncAutoStart()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null) return;
                    if (key.GetValue(LegacyRunValueName) != null)
                        key.DeleteValue(LegacyRunValueName, false);
                    if (AutoStart)
                        key.SetValue(RunValueName, "\"" + Application.ExecutablePath + "\" --tray", RegistryValueKind.String);
                    else if (key.GetValue(RunValueName) != null)
                        key.DeleteValue(RunValueName, false);
                }
            }
            catch { }
        }
    }

    internal static class AppLog
    {
        static readonly string LogPath = Path.Combine(Config.Dir, "events.log");

        public static void Write(string message)
        {
            try
            {
                Directory.CreateDirectory(Config.Dir);
                FileInfo fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 131072)
                {
                    string oldPath = LogPath + ".old";
                    if (File.Exists(oldPath)) File.Delete(oldPath);
                    File.Move(LogPath, oldPath);
                }
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + "\r\n", Encoding.UTF8);
            }
            catch { }
        }
    }

    internal static class RtdDdc
    {
        public static readonly byte[] AllCodes = new byte[] { 0x10, 0x12, 0x62, 0x14 };

        public sealed class MonitorState
        {
            public string Device = "";
            public bool[] Has = new bool[256];
            public int[] Cur = new int[256];
            public int[] Max = new int[256];
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PHYSICAL_MONITOR { public IntPtr hPhysicalMonitor; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MONITORINFOEX { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }
        delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, ref RECT lprc, IntPtr data);

        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);
        [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, ref uint count);
        [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMon, byte code, out uint type, out uint cur, out uint max, out uint min);
        [DllImport("dxva2.dll", SetLastError = true)] static extern bool SetVCPFeature(IntPtr hMon, byte code, uint val);
        [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] arr);

        static bool IsTargetMonitor(string gdiDevice)
        {
            DISPLAY_DEVICE dd = new DISPLAY_DEVICE();
            dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
            if (!EnumDisplayDevices(gdiDevice, 0, ref dd, 0)) return false;
            return dd.DeviceID != null && dd.DeviceID.IndexOf("SAC1560", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static void ForEachRtd(Action<string, IntPtr> action)
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr d) =>
            {
                MONITORINFOEX mi = new MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
                if (!GetMonitorInfo(hMon, ref mi)) return true;
                if (!IsTargetMonitor(mi.szDevice)) return true;
                uint cnt = 0;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, ref cnt) || cnt == 0) return true;
                PHYSICAL_MONITOR[] pm = new PHYSICAL_MONITOR[cnt];
                if (!GetPhysicalMonitorsFromHMONITOR(hMon, cnt, pm)) return true;
                foreach (PHYSICAL_MONITOR p in pm)
                {
                    action(mi.szDevice, p.hPhysicalMonitor);
                }
                DestroyPhysicalMonitors(cnt, pm);
                return true;
            }, IntPtr.Zero);
        }

        public static bool TryReadBrightness(out int brightness, out int max, out string device)
        {
            int curOut = -1, maxOut = 100;
            string devOut = "";
            ForEachRtd((dev, h) =>
            {
                if (curOut >= 0) return;
                uint type, cur, mx, mn;
                if (GetVCPFeatureAndVCPFeatureReply(h, 0x10, out type, out cur, out mx, out mn))
                {
                    curOut = (int)cur;
                    maxOut = (int)mx;
                    devOut = dev;
                }
            });
            brightness = curOut;
            max = maxOut;
            device = devOut;
            return curOut >= 0;
        }

        public static MonitorState ReadAll()
        {
            MonitorState st = new MonitorState();
            ForEachRtd((dev, h) =>
            {
                if (st.Device.Length > 0) return;
                bool any = false;
                foreach (byte code in AllCodes)
                {
                    uint type, cur, mx, mn;
                    if (GetVCPFeatureAndVCPFeatureReply(h, code, out type, out cur, out mx, out mn))
                    {
                        st.Has[code] = true;
                        st.Cur[code] = (int)cur;
                        st.Max[code] = (int)mx;
                        any = true;
                    }
                }
                if (any) st.Device = dev;
            });
            return st.Device.Length > 0 ? st : null;
        }

        public static bool SetFeature(byte code, int value, out int readBack)
        {
            int rb = -1;
            bool any = false;
            ForEachRtd((dev, h) =>
            {
                if (any) return;
                if (SetVCPFeature(h, code, (uint)value))
                {
                    any = true;
                    uint type, cur, mx, mn;
                    if (GetVCPFeatureAndVCPFeatureReply(h, code, out type, out cur, out mx, out mn))
                        rb = (int)cur;
                }
            });
            readBack = rb;
            return any;
        }

        public static int SetMany(List<byte> codes, List<int> values)
        {
            int ok = 0;
            ForEachRtd((dev, h) =>
            {
                for (int i = 0; i < codes.Count; i++)
                {
                    if (SetVCPFeature(h, codes[i], (uint)values[i])) ok++;
                }
            });
            return ok;
        }

        // 启动快速恢复：直接按配置写入四个目标通道，避免先读取再等待定时器。
        public static bool QuickSetAll()
        {
            bool allOk = false;
            ForEachRtd((dev, h) =>
            {
                if (allOk) return;
                int ok = 0;
                foreach (byte code in AllCodes)
                {
                    if (SetVCPFeature(h, code, (uint)Config.GetTarget(code))) ok++;
                }
                if (ok == AllCodes.Length) allOk = true;
            });
            return allOk;
        }

        public static void BuildRestoreBatch(MonitorState st, List<byte> codes, List<int> values)
        {
            foreach (byte code in AllCodes)
            {
                if (!st.Has[code]) continue;
                int target = Config.GetTarget(code);
                if (st.Cur[code] == target) continue;
                codes.Add(code);
                values.Add(target);
            }
        }

        public static bool AllApplied(MonitorState st)
        {
            foreach (byte code in AllCodes)
            {
                if (!st.Has[code]) continue;
                if (st.Cur[code] != Config.GetTarget(code)) return false;
            }
            return true;
        }
    }

    internal static class IconLoader
    {
        public static Icon Load(Size size)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("SancScreenControl.app.ico"))
                {
                    if (s != null)
                    {
                        if (size.IsEmpty) return new Icon(s);
                        return new Icon(s, size);
                    }
                }
            }
            catch { }
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }
            return SystemIcons.Application;
        }
    }

    internal sealed class TrayContext : ApplicationContext
    {
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly Control marshal = new Control();
        readonly System.Windows.Forms.Timer debounceTimer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer retryTimer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer trimTimer = new System.Windows.Forms.Timer();

        [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr hProcess);

        ToolStripMenuItem openItem;
        ToolStripMenuItem statusItem;
        ToolStripMenuItem volumeStatusItem;
        ToolStripMenuItem applyItem;
        ToolStripMenuItem refreshItem;
        ToolStripMenuItem plusItem;
        ToolStripMenuItem minusItem;
        ToolStripMenuItem volPlusItem;
        ToolStripMenuItem volMinusItem;
        ToolStripMenuItem autoItem;
        ToolStripMenuItem exitItem;

        MainForm form;
        readonly Icon trayIcon;
        int retryIndex = -1;
        volatile bool suspended = false;
        volatile bool shuttingDown = false;
        bool balloonShown = false;

        static readonly int[] StartupRetryDelays = new int[] { 1, 600, 1200, 2500, 5000, 8000 };

        bool connected = false;
        int current = -1;
        int max = 100;
        string deviceName = "";
        RtdDdc.MonitorState fullState;

        public event EventHandler StateChanged;

        public bool Connected { get { return connected; } }
        public int Current { get { return current; } }
        public int Max { get { return max; } }
        public string DeviceName { get { return deviceName; } }
        public bool BalloonShown { get { return balloonShown; } set { balloonShown = value; } }

        public bool HasFeature(byte code)
        {
            return fullState != null && fullState.Has[code];
        }

        public int FeatureValue(byte code)
        {
            return fullState != null && fullState.Has[code] ? fullState.Cur[code] : -1;
        }

        public int FeatureMax(byte code)
        {
            if (fullState != null && fullState.Has[code] && fullState.Max[code] > 0) return fullState.Max[code];
            return 100;
        }

        public TrayContext(bool startHidden)
        {
            long startupTick = Environment.TickCount;
            Config.Load();
            Config.Save();
            Config.SyncAutoStart();

            IntPtr forceHandle = marshal.Handle;
            trayIcon = IconLoader.Load(SystemInformation.SmallIconSize);

            BuildMenu();

            tray.Icon = trayIcon;
            tray.ContextMenuStrip = menu;
            tray.Text = "SANC 便携屏控制";
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowMain();
            };
            tray.DoubleClick += delegate { ShowMain(); };

            debounceTimer.Interval = 1400;
            debounceTimer.Tick += delegate
            {
                debounceTimer.Stop();
                if (suspended || shuttingDown) return;
                RestoreAfterEventCore();
            };

            retryTimer.Tick += delegate
            {
                retryTimer.Stop();
                if (suspended || shuttingDown) return;
                if (ApplyTargetNowFast(startupTick))
                {
                    retryIndex = -1;
                    return;
                }
                retryIndex++;
                if (retryIndex < StartupRetryDelays.Length)
                {
                    if (retryIndex == 1) AppLog.Write("startup: monitor not ready, retry with backoff");
                    retryTimer.Interval = StartupRetryDelays[retryIndex];
                    retryTimer.Start();
                }
                else
                {
                    AppLog.Write("startup: restore gave up after retries");
                    retryIndex = -1;
                }
            };

            trimTimer.Interval = 5000;
            trimTimer.Tick += delegate { trimTimer.Stop(); TrimWorkingSet(); };

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.SessionEnding += OnSessionEnding;

            if (startHidden)
            {
                retryIndex = 0;
                retryTimer.Interval = StartupRetryDelays[0];
                retryTimer.Start();
            }
            else
            {
                ShowMain();
            }
            trimTimer.Start();
        }

        public void ScheduleTrim()
        {
            trimTimer.Stop();
            trimTimer.Start();
        }

        void TrimWorkingSet()
        {
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                EmptyWorkingSet(Process.GetCurrentProcess().Handle);
            }
            catch { }
        }

        void BuildMenu()
        {
            statusItem = new ToolStripMenuItem("当前亮度：--");
            statusItem.Enabled = false;

            volumeStatusItem = new ToolStripMenuItem("当前音量：--");
            volumeStatusItem.Enabled = false;

            openItem = new ToolStripMenuItem("打开控制面板");
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            openItem.Click += delegate { ShowMain(); };

            applyItem = new ToolStripMenuItem("立即恢复目标设置");
            applyItem.Click += delegate { ApplyTargetNow(); };

            refreshItem = new ToolStripMenuItem("刷新当前状态");
            refreshItem.Click += delegate { RefreshFromHardware(); };

            plusItem = new ToolStripMenuItem("亮度 +10%");
            plusItem.Click += delegate { StepBrightness(10); };

            minusItem = new ToolStripMenuItem("亮度 -10%");
            minusItem.Click += delegate { StepBrightness(-10); };

            volPlusItem = new ToolStripMenuItem("音量 +10%");
            volPlusItem.Click += delegate { StepVolume(10); };

            volMinusItem = new ToolStripMenuItem("音量 -10%");
            volMinusItem.Click += delegate { StepVolume(-10); };

            autoItem = new ToolStripMenuItem("开机自动恢复（后台托盘）");
            autoItem.Click += delegate { SetAutoStart(!Config.AutoStart); };

            exitItem = new ToolStripMenuItem("退出");
            exitItem.Click += delegate { ExitApplication(); };

            menu.Items.AddRange(new ToolStripItem[]
            {
                openItem, statusItem, volumeStatusItem, applyItem, refreshItem,
                new ToolStripSeparator(), plusItem, minusItem,
                new ToolStripSeparator(), volPlusItem, volMinusItem,
                new ToolStripSeparator(), autoItem,
                new ToolStripSeparator(), exitItem
            });
            menu.Opening += delegate
            {
                RefreshAllFromHardwareInternal(false);
                UpdateUi();
            };
        }

        void UpdateUi()
        {
            string tip = connected
                ? string.Format("SANC 便携屏控制 · 亮度 {0}%{1}", current, Config.AutoStart ? " · 自动恢复" : "")
                : "SANC 屏幕未连接";
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            tray.Text = tip;

            int vol = FeatureValue(0x62);
            bool hasVol = connected && vol >= 0;

            statusItem.Text = connected ? string.Format("当前亮度：{0}%", current) : "未检测到 SANC 屏幕";
            volumeStatusItem.Text = hasVol ? string.Format("当前音量：{0}%", vol) : "当前音量：--";
            applyItem.Text = string.Format("立即恢复目标设置（亮度 {0}% / 音量 {1}%）", Config.Target, Config.Volume);
            applyItem.Enabled = connected;
            refreshItem.Enabled = true;
            plusItem.Enabled = connected && current < max;
            minusItem.Enabled = connected && current > 0;
            volPlusItem.Enabled = hasVol && vol < 100;
            volMinusItem.Enabled = hasVol && vol > 0;
            autoItem.Checked = Config.AutoStart;
        }

        void FireStateChanged()
        {
            EventHandler h = StateChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        void RefreshBrightnessInternal(bool announce)
        {
            int cur, mx; string dev;
            if (RtdDdc.TryReadBrightness(out cur, out mx, out dev))
            {
                connected = true;
                current = cur;
                max = mx > 0 ? mx : 100;
                deviceName = dev;
                if (fullState != null)
                {
                    fullState.Has[0x10] = true;
                    fullState.Cur[0x10] = cur;
                    fullState.Max[0x10] = max;
                }
            }
            else
            {
                connected = false;
                current = -1;
                deviceName = "";
                fullState = null;
            }
            UpdateUi();
            FireStateChanged();
        }

        void RefreshAllFromHardwareInternal(bool announce)
        {
            RtdDdc.MonitorState st = RtdDdc.ReadAll();
            if (st != null && st.Has[0x10])
            {
                connected = true;
                fullState = st;
                current = st.Cur[0x10];
                max = st.Max[0x10] > 0 ? st.Max[0x10] : 100;
                deviceName = st.Device;
            }
            else
            {
                connected = false;
                fullState = null;
                current = -1;
                deviceName = "";
            }
            UpdateUi();
            FireStateChanged();
        }

        public void SetBrightness(int value)
        {
            SetFeature(0x10, value);
        }

        public void SetFeature(byte code, int value)
        {
            if (code == 0x14)
            {
                if (value != 5 && value != 8 && value != 11) return;
            }
            else
            {
                if (value < 0) value = 0;
                if (value > 100) value = 100;
            }

            int rb;
            if (!RtdDdc.SetFeature(code, value, out rb))
            {
                RefreshAllFromHardwareInternal(false);
                return;
            }
            int actual = rb >= 0 ? rb : value;
            connected = true;
            Config.SetTarget(code, actual);
            if (fullState == null)
            {
                RefreshAllFromHardwareInternal(false);
            }
            else
            {
                fullState.Has[code] = true;
                fullState.Cur[code] = actual;
                if (fullState.Max[code] <= 0) fullState.Max[code] = code == 0x14 ? 11 : 100;
            }
            if (code == 0x10) current = actual;
            UpdateUi();
            FireStateChanged();
        }

        bool ApplyTargetNowFast(long startupTick)
        {
            if (!RtdDdc.QuickSetAll())
            {
                if (connected)
                {
                    connected = false;
                    fullState = null;
                    current = -1;
                    deviceName = "";
                    UpdateUi();
                    FireStateChanged();
                }
                return false;
            }
            RefreshAllFromHardwareInternal(false);
            int elapsed = (int)(Environment.TickCount - startupTick);
            AppLog.Write(string.Format("startup: restored in {0}ms (b={1} vol={2} con={3} pre={4})",
                elapsed, FeatureValue(0x10), FeatureValue(0x62), FeatureValue(0x12), FeatureValue(0x14)));
            return true;
        }

        public bool ApplyTargetNow()
        {
            RtdDdc.MonitorState st = RtdDdc.ReadAll();
            if (st == null || !st.Has[0x10])
            {
                connected = false;
                fullState = null;
                current = -1;
                deviceName = "";
                UpdateUi();
                FireStateChanged();
                return false;
            }
            connected = true;
            fullState = st;
            current = st.Cur[0x10];
            max = st.Max[0x10] > 0 ? st.Max[0x10] : 100;
            deviceName = st.Device;

            List<byte> codes = new List<byte>();
            List<int> values = new List<int>();
            RtdDdc.BuildRestoreBatch(st, codes, values);
            if (codes.Count > 0)
            {
                RtdDdc.SetMany(codes, values);
                RtdDdc.MonitorState st2 = RtdDdc.ReadAll();
                if (st2 != null)
                {
                    fullState = st2;
                    if (st2.Has[0x10])
                    {
                        current = st2.Cur[0x10];
                        max = st2.Max[0x10] > 0 ? st2.Max[0x10] : 100;
                        deviceName = st2.Device;
                    }
                }
            }
            UpdateUi();
            FireStateChanged();
            return connected && current == Config.Target && (fullState == null || RtdDdc.AllApplied(fullState));
        }

        public void StepBrightness(int delta)
        {
            int baseValue = current;
            if (!connected || baseValue < 0)
            {
                int cur, mx; string dev;
                if (!RtdDdc.TryReadBrightness(out cur, out mx, out dev)) { RefreshBrightnessInternal(false); return; }
                baseValue = cur;
            }
            int next = baseValue + delta;
            if (next < 0) next = 0;
            if (next > 100) next = 100;
            SetBrightness(next);
        }

        public void StepVolume(int delta)
        {
            int baseValue = FeatureValue(0x62);
            if (!connected || baseValue < 0)
            {
                RefreshAllFromHardwareInternal(false);
                baseValue = FeatureValue(0x62);
                if (!connected || baseValue < 0) return;
            }
            int next = baseValue + delta;
            if (next < 0) next = 0;
            if (next > 100) next = 100;
            SetFeature(0x62, next);
        }

        public void SetAutoStart(bool on)
        {
            Config.AutoStart = on;
            if (on && connected && current >= 0 && current != Config.Target) Config.Target = current;
            Config.Save();
            Config.SyncAutoStart();
            UpdateUi();
            FireStateChanged();
        }

        public void RefreshFromHardware()
        {
            RefreshAllFromHardwareInternal(true);
        }

        void RestoreAfterEventCore()
        {
            if (suspended || shuttingDown) return;
            int cur, mx; string dev;
            if (!RtdDdc.TryReadBrightness(out cur, out mx, out dev))
            {
                RefreshBrightnessInternal(false);
                return;
            }
            bool ok = ApplyTargetNow();
            AppLog.Write(string.Format("event: restore {0} (b={1} vol={2} con={3} pre={4})",
                ok ? "ok" : "pending", FeatureValue(0x10), FeatureValue(0x62), FeatureValue(0x12), FeatureValue(0x14)));
        }

        void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend)
            {
                suspended = true;
                PostStopRestoreTimers();
                AppLog.Write("power: suspend, restore timers stopped");
            }
            else if (e.Mode == PowerModes.Resume)
            {
                suspended = false;
                PostScheduleRestore(2500);
                AppLog.Write("power: resume, restore scheduled");
            }
        }

        void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (!suspended && !shuttingDown) PostScheduleRestore(1400);
        }

        void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock && !suspended && !shuttingDown) PostScheduleRestore(1600);
        }

        void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            shuttingDown = true;
            suspended = true;
            PostStopRestoreTimers();
            AppLog.Write("session: ending, restore timers stopped");
        }

        void PostStopRestoreTimers()
        {
            try
            {
                if (marshal.IsHandleCreated)
                    marshal.BeginInvoke((Action)delegate { debounceTimer.Stop(); retryTimer.Stop(); });
            }
            catch { }
        }

        void PostScheduleRestore(int delayMs)
        {
            try
            {
                if (marshal.IsHandleCreated)
                    marshal.BeginInvoke((Action)delegate
                    {
                        if (suspended || shuttingDown) return;
                        if (debounceTimer.Enabled && debounceTimer.Interval > delayMs) return;
                        debounceTimer.Stop();
                        debounceTimer.Interval = delayMs;
                        debounceTimer.Start();
                    });
            }
            catch { }
        }

        public void ShowBalloon()
        {
            try
            {
                tray.ShowBalloonTip(1800, "SANC 便携屏控制", "程序已隐藏到托盘，仍在后台保持亮度、音量、对比度与色彩预设。右键托盘图标可退出。", ToolTipIcon.Info);
            }
            catch { }
        }

        public void ShowMain()
        {
            if (form == null || form.IsDisposed)
            {
                form = new MainForm(this);
            }
            if (!form.Visible) form.Show();
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            form.Activate();
            form.BringToFront();
            RefreshAllFromHardwareInternal(false);
        }

        public void PostShowMain()
        {
            try
            {
                if (marshal.IsHandleCreated)
                    marshal.BeginInvoke((Action)ShowMain);
            }
            catch { }
        }

        public void ExitApplication()
        {
            shuttingDown = true;
            suspended = true;
            debounceTimer.Stop();
            retryTimer.Stop();
            trimTimer.Stop();
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.SessionEnding -= OnSessionEnding;
            AppLog.Write("app: exit");
            Config.Save();
            if (form != null)
            {
                form.ForceClose = true;
                try { form.Close(); } catch { }
            }
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
            marshal.Dispose();
            ExitThread();
        }
    }

    internal sealed class MainForm : Form
    {
        readonly TrayContext ctx;
        readonly Panel scrollPanel = new Panel();
        readonly Label titleLabel = new Label();
        readonly Label subLabel = new Label();
        readonly Label brightnessName = new Label();
        readonly Label brightnessValue = new Label();
        readonly Label statusLabel = new Label();
        readonly Label autoHint = new Label();
        readonly CheckBox autoBox = new CheckBox();
        readonly Button refreshBtn = new Button();

        readonly TrackBar brightnessSlider = new TrackBar();
        readonly TrackBar contrastSlider = new TrackBar();
        readonly Label contrastValue = new Label();
        readonly TrackBar volumeSlider = new TrackBar();
        readonly Label volumeValue = new Label();
        readonly Label contrastName = new Label();
        readonly Label volumeName = new Label();
        readonly Label presetName = new Label();
        readonly ComboBox presetCombo = new ComboBox();

        readonly System.Windows.Forms.Timer applyTimer = new System.Windows.Forms.Timer();
        byte pendingCode = 0;
        int pendingValue = 0;

        static readonly int[] PresetCodes = new int[] { 5, 8, 11 };
        static readonly string[] PresetNames = new string[]
        {
            "6500K（预设 05）",
            "9300K（预设 08）",
            "用户（预设 0B）"
        };

        bool suppress = false;
        bool layouting = false;
        readonly float uiScale;
        public bool ForceClose = false;

        int D(int v) { return (int)Math.Round(v * uiScale); }

        public MainForm(TrayContext context)
        {
            ctx = context;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) { uiScale = g.DpiX / 96f; }

            AutoScaleMode = AutoScaleMode.None;
            Text = "SANC 便携屏控制";
            Icon = IconLoader.Load(Size.Empty);
            ClientSize = new Size(D(480), D(420));
            MinimumSize = new Size(D(300), D(240));
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            BackColor = Color.FromArgb(246, 247, 249);
            Font = new Font("Microsoft YaHei UI", 9F);
            DoubleBuffered = true;

            scrollPanel.Dock = DockStyle.Fill;
            scrollPanel.AutoScroll = true;
            scrollPanel.BackColor = Color.FromArgb(246, 247, 249);
            scrollPanel.Resize += delegate { LayoutControls(); };
            Controls.Add(scrollPanel);

            titleLabel.Text = "SANC 便携屏控制";
            titleLabel.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            titleLabel.ForeColor = Color.FromArgb(31, 41, 55);
            titleLabel.AutoSize = true;
            scrollPanel.Controls.Add(titleLabel);

            subLabel.Text = "Realtek RTD · USB-C 一线通 · v1.3.0";
            subLabel.Font = new Font("Microsoft YaHei UI", 9F);
            subLabel.ForeColor = Color.FromArgb(107, 114, 128);
            subLabel.AutoSize = true;
            scrollPanel.Controls.Add(subLabel);

            brightnessName.Text = "亮度";
            StyleRowName(brightnessName);
            scrollPanel.Controls.Add(brightnessName);

            StyleSlider(brightnessSlider);
            brightnessSlider.ValueChanged += delegate
            {
                brightnessValue.Text = brightnessSlider.Value + "%";
                if (suppress) return;
                QueueSetting(0x10, brightnessSlider.Value);
            };
            scrollPanel.Controls.Add(brightnessSlider);

            StyleRowValue(brightnessValue);
            scrollPanel.Controls.Add(brightnessValue);

            volumeName.Text = "音量";
            StyleRowName(volumeName);
            scrollPanel.Controls.Add(volumeName);

            StyleSlider(volumeSlider);
            volumeSlider.ValueChanged += delegate
            {
                volumeValue.Text = volumeSlider.Value + "%";
                if (suppress) return;
                QueueSetting(0x62, volumeSlider.Value);
            };
            scrollPanel.Controls.Add(volumeSlider);

            StyleRowValue(volumeValue);
            scrollPanel.Controls.Add(volumeValue);

            contrastName.Text = "对比度";
            StyleRowName(contrastName);
            scrollPanel.Controls.Add(contrastName);

            StyleSlider(contrastSlider);
            contrastSlider.ValueChanged += delegate
            {
                contrastValue.Text = contrastSlider.Value + "%";
                if (suppress) return;
                QueueSetting(0x12, contrastSlider.Value);
            };
            scrollPanel.Controls.Add(contrastSlider);

            StyleRowValue(contrastValue);
            scrollPanel.Controls.Add(contrastValue);

            presetName.Text = "色彩预设";
            StyleRowName(presetName);
            scrollPanel.Controls.Add(presetName);

            presetCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            presetCombo.Items.AddRange(new object[] { PresetNames[0], PresetNames[1], PresetNames[2] });
            presetCombo.SelectedIndexChanged += delegate
            {
                if (suppress) return;
                int idx = presetCombo.SelectedIndex;
                if (idx >= 0 && idx < PresetCodes.Length) QueueSetting(0x14, PresetCodes[idx]);
            };
            scrollPanel.Controls.Add(presetCombo);

            autoBox.Text = "开机自动恢复（登录后在托盘后台运行）";
            autoBox.AutoSize = true;
            autoBox.ForeColor = Color.FromArgb(31, 41, 55);
            autoBox.CheckedChanged += OnAutoChanged;
            scrollPanel.Controls.Add(autoBox);

            autoHint.Text = "";
            autoHint.ForeColor = Color.FromArgb(107, 114, 128);
            autoHint.Font = new Font("Microsoft YaHei UI", 8.5F);
            autoHint.AutoSize = true;
            scrollPanel.Controls.Add(autoHint);

            statusLabel.Text = "";
            statusLabel.AutoSize = true;
            statusLabel.ForeColor = Color.FromArgb(107, 114, 128);
            scrollPanel.Controls.Add(statusLabel);

            refreshBtn.Text = "刷新当前状态";
            refreshBtn.FlatStyle = FlatStyle.Flat;
            refreshBtn.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
            refreshBtn.BackColor = Color.White;
            refreshBtn.ForeColor = Color.FromArgb(31, 41, 55);
            refreshBtn.Click += delegate { ctx.RefreshFromHardware(); };
            scrollPanel.Controls.Add(refreshBtn);

            applyTimer.Interval = 140;
            applyTimer.Tick += delegate
            {
                applyTimer.Stop();
                byte code = pendingCode;
                int val = pendingValue;
                pendingCode = 0;
                if (code != 0) ctx.SetFeature(code, val);
            };

            ctx.StateChanged += OnContextStateChanged;
            Load += delegate { LayoutControls(); SyncFromContext(); };
            FormClosing += OnFormClosing;
            FormClosed += delegate { ctx.StateChanged -= OnContextStateChanged; applyTimer.Stop(); };
            LayoutControls();
        }

        void StyleSlider(TrackBar tb)
        {
            tb.Minimum = 0;
            tb.Maximum = 100;
            tb.SmallChange = 1;
            tb.LargeChange = 10;
            tb.TickStyle = TickStyle.None;
            tb.AutoSize = false;
        }

        void StyleRowName(Label l)
        {
            l.AutoSize = true;
            l.ForeColor = Color.FromArgb(31, 41, 55);
        }

        void StyleRowValue(Label l)
        {
            l.Text = "--";
            l.ForeColor = Color.FromArgb(31, 41, 55);
            l.TextAlign = ContentAlignment.MiddleRight;
            l.AutoSize = false;
            l.Size = new Size(D(48), D(20));
        }

        void LayoutControls()
        {
            if (layouting) return;
            layouting = true;
            try
            {
                int viewW = scrollPanel.ClientSize.Width;
                int contentW = Math.Max(D(420), viewW);
                int rowSliderX = D(100);
                int valueX = contentW - D(72);
                int rowSliderW = Math.Max(D(140), contentW - rowSliderX - D(24) - D(60));

                titleLabel.Location = new Point(D(24), D(14));
                subLabel.Location = new Point(D(26), D(48));

                int rowY = 86;
                int rowStep = 42;

                brightnessName.Location = new Point(D(24), D(rowY + 6));
                brightnessSlider.Location = new Point(rowSliderX, D(rowY));
                brightnessSlider.Size = new Size(rowSliderW, D(36));
                brightnessValue.Location = new Point(valueX, D(rowY + 6));

                volumeName.Location = new Point(D(24), D(rowY + rowStep + 6));
                volumeSlider.Location = new Point(rowSliderX, D(rowY + rowStep));
                volumeSlider.Size = new Size(rowSliderW, D(36));
                volumeValue.Location = new Point(valueX, D(rowY + rowStep + 6));

                contrastName.Location = new Point(D(24), D(rowY + rowStep * 2 + 6));
                contrastSlider.Location = new Point(rowSliderX, D(rowY + rowStep * 2));
                contrastSlider.Size = new Size(rowSliderW, D(36));
                contrastValue.Location = new Point(valueX, D(rowY + rowStep * 2 + 6));

                presetName.Location = new Point(D(24), D(rowY + rowStep * 3 + 6));
                presetCombo.Location = new Point(rowSliderX, D(rowY + rowStep * 3));
                presetCombo.Size = new Size(Math.Max(D(160), contentW - rowSliderX - D(24)), D(26));

                autoBox.Location = new Point(D(24), D(254));
                autoHint.Location = new Point(D(44), D(278));
                statusLabel.Location = new Point(D(24), D(306));
                refreshBtn.Location = new Point(D(24), D(334));
                refreshBtn.Size = new Size(D(120), D(32));

                brightnessSlider.TabIndex = 0;
                volumeSlider.TabIndex = 1;
                contrastSlider.TabIndex = 2;
                presetCombo.TabIndex = 3;
                autoBox.TabIndex = 4;
                refreshBtn.TabIndex = 5;

                Size min = new Size(contentW, D(388));
                if (scrollPanel.AutoScrollMinSize != min) scrollPanel.AutoScrollMinSize = min;
            }
            finally { layouting = false; }
        }

        void QueueSetting(byte code, int value)
        {
            pendingCode = code;
            pendingValue = value;
            applyTimer.Stop();
            applyTimer.Start();
        }

        int PresetIndex(int code)
        {
            for (int i = 0; i < PresetCodes.Length; i++)
                if (PresetCodes[i] == code) return i;
            return -1;
        }

        void OnContextStateChanged(object sender, EventArgs e)
        {
            try
            {
                if (IsDisposed) return;
                if (InvokeRequired) { BeginInvoke((Action)SyncFromContext); return; }
                SyncFromContext();
            }
            catch { }
        }

        void SyncFromContext()
        {
            suppress = true;
            bool conn = ctx.Connected;
            brightnessSlider.Enabled = conn;
            contrastSlider.Enabled = conn;
            volumeSlider.Enabled = conn;
            presetCombo.Enabled = conn;
            autoBox.Enabled = conn;
            autoBox.Checked = Config.AutoStart;

            if (conn)
            {
                int v = ctx.Current;
                if (v < brightnessSlider.Minimum) v = brightnessSlider.Minimum;
                if (v > brightnessSlider.Maximum) v = brightnessSlider.Maximum;
                brightnessSlider.Value = v;
                brightnessValue.Text = v + "%";
            }
            else
            {
                brightnessValue.Text = "--";
            }

            SyncExtra(0x12, contrastSlider, contrastValue);
            SyncExtra(0x62, volumeSlider, volumeValue);

            bool hasPreset = conn && ctx.HasFeature(0x14);
            if (hasPreset)
            {
                int idx = PresetIndex(ctx.FeatureValue(0x14));
                presetCombo.SelectedIndex = idx;
            }
            else
            {
                presetCombo.SelectedIndex = -1;
            }

            suppress = false;
            UpdateTexts();
        }

        void SyncExtra(byte code, TrackBar tb, Label valueLabel)
        {
            bool has = ctx.Connected && ctx.HasFeature(code);
            tb.Enabled = has;
            if (!has)
            {
                valueLabel.Text = "--";
                return;
            }
            int val = ctx.FeatureValue(code);
            if (val < 0) val = 0;
            if (val > 100) val = 100;
            tb.Value = val;
            valueLabel.Text = val + "%";
        }

        void UpdateTexts()
        {
            if (ctx.Connected)
            {
                int contrast = ctx.FeatureValue(0x12);
                int volume = ctx.FeatureValue(0x62);
                statusLabel.Text = string.Format("已连接 {0} · 亮度 {1}% · 音量 {2}% · 对比度 {3}%",
                    ctx.DeviceName, ctx.Current, volume >= 0 ? volume.ToString() : "--", contrast >= 0 ? contrast.ToString() : "--");
                statusLabel.ForeColor = Color.FromArgb(22, 101, 52);
            }
            else
            {
                statusLabel.Text = "未检测到 SANC 屏幕，请确认 USB-C 已连接";
                statusLabel.ForeColor = Color.FromArgb(185, 28, 28);
            }
            if (Config.AutoStart)
            {
                autoHint.Text = "已开启：登录后后台运行，唤醒/接入自动恢复亮度、音量、对比度、色彩预设";
                autoHint.ForeColor = Color.FromArgb(22, 101, 52);
            }
            else
            {
                autoHint.Text = "未开启：关闭窗口后仍在托盘后台运行";
                autoHint.ForeColor = Color.FromArgb(107, 114, 128);
            }
        }

        void OnAutoChanged(object sender, EventArgs e)
        {
            if (suppress) return;
            ctx.SetAutoStart(autoBox.Checked);
        }

        void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!ForceClose)
            {
                e.Cancel = true;
                Hide();
                ctx.ScheduleTrim();
                if (!ctx.BalloonShown)
                {
                    ctx.BalloonShown = true;
                    ctx.ShowBalloon();
                }
            }
        }
    }

    internal static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        public static TrayContext Context;

        [STAThread]
        static int Main(string[] args)
        {
            bool apply = false, trayOnly = false;
            if (args != null)
            {
                foreach (string a in args)
                {
                    if (string.Equals(a, "--apply", StringComparison.OrdinalIgnoreCase)) apply = true;
                    if (string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase)) trayOnly = true;
                }
            }

            if (apply) return ApplySilently();

            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\SancScreenControl_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    SignalExistingShow();
                    return 0;
                }
                try
                {
                    using (EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\SancScreenControl_ShowEvent"))
                    {
                        Thread listener = new Thread(delegate()
                        {
                            while (true)
                            {
                                showEvent.WaitOne();
                                TrayContext c = Context;
                                if (c != null) c.PostShowMain();
                            }
                        });
                        listener.IsBackground = true;
                        listener.Start();

                        try
                        {
                            Context = new TrayContext(trayOnly);
                            Application.Run(Context);
                        }
                        catch (Exception ex)
                        {
                            try
                            {
                                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SancScreenControl");
                                Directory.CreateDirectory(d);
                                File.AppendAllText(Path.Combine(d, "error.log"), DateTime.Now + "\r\n" + ex.ToString() + "\r\n\r\n");
                            }
                            catch { }
                        }
                    }
                }
                finally
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
            return 0;
        }

        static void SignalExistingShow()
        {
            for (int i = 0; i < 20; i++)
            {
                try
                {
                    EventWaitHandle ev = EventWaitHandle.OpenExisting("Local\\SancScreenControl_ShowEvent");
                    ev.Set();
                    ev.Close();
                    return;
                }
                catch { Thread.Sleep(50); }
            }
        }

        static int ApplySilently()
        {
            Config.Load();
            for (int i = 0; i < 30; i++)
            {
                RtdDdc.MonitorState st = RtdDdc.ReadAll();
                if (st != null && st.Has[0x10])
                {
                    if (RtdDdc.AllApplied(st)) return 0;
                    List<byte> codes = new List<byte>();
                    List<int> values = new List<int>();
                    RtdDdc.BuildRestoreBatch(st, codes, values);
                    if (codes.Count > 0)
                    {
                        RtdDdc.SetMany(codes, values);
                        Thread.Sleep(250);
                        RtdDdc.MonitorState st2 = RtdDdc.ReadAll();
                        if (st2 != null && st2.Has[0x10] && RtdDdc.AllApplied(st2)) return 0;
                    }
                }
                Thread.Sleep(500);
            }
            return 1;
        }
    }
}