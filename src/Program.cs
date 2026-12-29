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

namespace SancBrightness
{
    internal static class Config
    {
        public const int Unset = -1;
        public static int Target = 45;
        public static bool AutoStart = false;

        // -1 表示该项尚未在程序里设置过，后台恢复时不会主动干预
        public static int Contrast = Unset;
        public static int Volume = Unset;
        public static int Preset = Unset;
        public static int RGain = Unset;
        public static int GGain = Unset;
        public static int BGain = Unset;
        public static int RBlack = Unset;
        public static int GBlack = Unset;
        public static int BBlack = Unset;
        public static int Sharpness = Unset;

        static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SancBrightness");
        static readonly string FilePath = Path.Combine(Dir, "config.ini");
        const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValueName = "SancBrightness";

        public static int GetTarget(byte code)
        {
            switch (code)
            {
                case 0x10: return Target;
                case 0x12: return Contrast;
                case 0x62: return Volume;
                case 0x14: return Preset;
                case 0x16: return RGain;
                case 0x18: return GGain;
                case 0x1A: return BGain;
                case 0x6C: return RBlack;
                case 0x6E: return GBlack;
                case 0x70: return BBlack;
                case 0x87: return Sharpness;
                default: return Unset;
            }
        }

        public static void SetTarget(byte code, int value)
        {
            switch (code)
            {
                case 0x10: Target = Clamp(value, 0, 100); break;
                case 0x12: Contrast = Clamp(value, 0, 100); break;
                case 0x62: Volume = Clamp(value, 0, 100); break;
                case 0x14: Preset = value; break;
                case 0x16: RGain = Clamp(value, 0, 100); break;
                case 0x18: GGain = Clamp(value, 0, 100); break;
                case 0x1A: BGain = Clamp(value, 0, 100); break;
                case 0x6C: RBlack = Clamp(value, 0, 100); break;
                case 0x6E: GBlack = Clamp(value, 0, 100); break;
                case 0x70: BBlack = Clamp(value, 0, 100); break;
                case 0x87: Sharpness = Clamp(value, 0, 100); break;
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

        static int ReadInt(string k, string v, int current, int min, int max)
        {
            int t;
            if (int.TryParse(v, out t) && t >= min && t <= max) return t;
            return current;
        }

        public static void Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (string line in File.ReadAllLines(FilePath))
                    {
                        int idx = line.IndexOf('=');
                        if (idx <= 0) continue;
                        string k = line.Substring(0, idx).Trim();
                        string v = line.Substring(idx + 1).Trim();
                        if (k == "target") Target = ReadInt(k, v, Target, 0, 100);
                        else if (k == "auto") AutoStart = (v == "1");
                        else if (k == "contrast") Contrast = ReadInt(k, v, Contrast, 0, 100);
                        else if (k == "volume") Volume = ReadInt(k, v, Volume, 0, 100);
                        else if (k == "preset") Preset = ReadInt(k, v, Preset, 0, 255);
                        else if (k == "rgain") RGain = ReadInt(k, v, RGain, 0, 100);
                        else if (k == "ggain") GGain = ReadInt(k, v, GGain, 0, 100);
                        else if (k == "bgain") BGain = ReadInt(k, v, BGain, 0, 100);
                        else if (k == "rblack") RBlack = ReadInt(k, v, RBlack, 0, 100);
                        else if (k == "gblack") GBlack = ReadInt(k, v, GBlack, 0, 100);
                        else if (k == "bblack") BBlack = ReadInt(k, v, BBlack, 0, 100);
                        else if (k == "sharp") Sharpness = ReadInt(k, v, Sharpness, 0, 100);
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
                sb.AppendLine("rgain=" + RGain);
                sb.AppendLine("ggain=" + GGain);
                sb.AppendLine("bgain=" + BGain);
                sb.AppendLine("rblack=" + RBlack);
                sb.AppendLine("gblack=" + GBlack);
                sb.AppendLine("bblack=" + BBlack);
                sb.AppendLine("sharp=" + Sharpness);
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
                    if (AutoStart)
                        key.SetValue(RunValueName, "\"" + Application.ExecutablePath + "\" --tray", RegistryValueKind.String);
                    else if (key.GetValue(RunValueName) != null)
                        key.DeleteValue(RunValueName, false);
                }
            }
            catch { }
        }
    }

    internal static class RtdDdc
    {
        public static readonly byte[] AllCodes = new byte[]
        {
            0x10, 0x12, 0x62, 0x14, 0x16, 0x18, 0x1A, 0x6C, 0x6E, 0x70, 0x87
        };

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

        // 用 EDID 硬件 ID 匹配这台 SANC（SAC1560），比查询 DDC 能力字符串快很多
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

        public static bool TryRead(out int brightness, out int max, out string device)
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

        public static bool SetAll(int value, out int okCount)
        {
            int ok = 0;
            ForEachRtd((dev, h) =>
            {
                if (SetVCPFeature(h, 0x10, (uint)value)) ok++;
            });
            okCount = ok;
            return ok > 0;
        }

        public static void BuildManagedBatch(MonitorState st, List<byte> codes, List<int> values)
        {
            foreach (byte code in AllCodes)
            {
                int target = Config.GetTarget(code);
                if (target < 0 || !st.Has[code] || st.Cur[code] == target) continue;
                if (code == 0x14 && target != 5 && target != 8 && target != 11) continue;
                codes.Add(code);
                values.Add(target);
            }
        }

        public static bool AllManagedApplied(MonitorState st)
        {
            foreach (byte code in AllCodes)
            {
                int target = Config.GetTarget(code);
                if (target < 0 || !st.Has[code]) continue;
                if (st.Cur[code] != target) return false;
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
                using (Stream s = asm.GetManifestResourceStream("SancBrightness.app.ico"))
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
        ToolStripMenuItem applyItem;
        ToolStripMenuItem refreshItem;
        ToolStripMenuItem plusItem;
        ToolStripMenuItem minusItem;
        ToolStripMenuItem autoItem;
        ToolStripMenuItem exitItem;

        MainForm form;
        readonly Icon trayIcon;
        int retryLeft = 0;
        bool balloonShown = false;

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
            return code == 0x87 ? 4 : 100;
        }

        public TrayContext(bool startHidden)
        {
            Config.Load();
            Config.SyncAutoStart();

            IntPtr forceHandle = marshal.Handle;
            trayIcon = IconLoader.Load(SystemInformation.SmallIconSize);

            BuildMenu();

            tray.Icon = trayIcon;
            tray.ContextMenuStrip = menu;
            tray.Text = "SANC 亮度调节";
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
                RestoreAfterEventCore();
            };

            retryTimer.Interval = 900;
            retryTimer.Tick += delegate
            {
                retryTimer.Stop();
                if (ApplyTargetNow()) { retryLeft = 0; return; }
                retryLeft--;
                if (retryLeft > 0) retryTimer.Start();
            };

            trimTimer.Interval = 5000;
            trimTimer.Tick += delegate { trimTimer.Stop(); TrimWorkingSet(); };

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;

            RefreshBrightnessInternal(false);

            if (startHidden)
            {
                retryLeft = 25;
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

            autoItem = new ToolStripMenuItem("开机自动恢复（后台托盘）");
            autoItem.Click += delegate { SetAutoStart(!Config.AutoStart); };

            exitItem = new ToolStripMenuItem("退出");
            exitItem.Click += delegate { ExitApplication(); };

            menu.Items.AddRange(new ToolStripItem[]
            {
                openItem, statusItem, applyItem, refreshItem,
                new ToolStripSeparator(), plusItem, minusItem,
                new ToolStripSeparator(), autoItem,
                new ToolStripSeparator(), exitItem
            });
            menu.Opening += delegate
            {
                RefreshBrightnessInternal(false);
                UpdateUi();
            };
        }

        void UpdateUi()
        {
            string tip = connected
                ? string.Format("SANC 亮度 {0}%{1}", current, Config.AutoStart ? " · 自动恢复" : "")
                : "SANC 屏幕未连接";
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            tray.Text = tip;

            statusItem.Text = connected ? string.Format("当前亮度：{0}%", current) : "未检测到 SANC 屏幕";
            applyItem.Text = string.Format("立即恢复目标设置（亮度 {0}%）", Config.Target);
            applyItem.Enabled = connected;
            refreshItem.Enabled = true;
            plusItem.Enabled = connected && current < max;
            minusItem.Enabled = connected && current > 0;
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
            if (RtdDdc.TryRead(out cur, out mx, out dev))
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
            if (value < 0) value = 0;
            if (value > 100) value = 100;
            int ok;
            if (!RtdDdc.SetAll(value, out ok) || ok <= 0)
            {
                RefreshBrightnessInternal(false);
                return;
            }
            connected = true;
            current = value;
            if (fullState != null)
            {
                fullState.Has[0x10] = true;
                fullState.Cur[0x10] = value;
            }
            Config.Target = value;
            Config.Save();
            RefreshBrightnessInternal(false);
        }

        public void SetFeature(byte code, int value)
        {
            if (code == 0x10)
            {
                SetBrightness(value);
                return;
            }
            if (value < 0) value = 0;
            if (fullState != null && fullState.Has[code])
            {
                int mx = fullState.Max[code];
                if (mx > 0 && value > mx) value = mx;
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
            if (fullState != null)
            {
                fullState.Has[code] = true;
                fullState.Cur[code] = actual;
            }
            UpdateUi();
            FireStateChanged();
        }

        public void ResetAdvancedDefaults()
        {
            if (fullState == null) RefreshAllFromHardwareInternal(false);
            if (fullState == null) return;

            byte[] codes = new byte[] { 0x16, 0x18, 0x1A, 0x6C, 0x6E, 0x70, 0x87 };
            int[] defaults = new int[] { 50, 50, 50, 80, 80, 80, 2 };
            List<byte> writeCodes = new List<byte>();
            List<int> writeValues = new List<int>();
            for (int i = 0; i < codes.Length; i++)
            {
                if (!fullState.Has[codes[i]]) continue;
                writeCodes.Add(codes[i]);
                writeValues.Add(defaults[i]);
                Config.SetTarget(codes[i], defaults[i]);
            }
            if (writeCodes.Count > 0) RtdDdc.SetMany(writeCodes, writeValues);
            RefreshAllFromHardwareInternal(false);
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
            RtdDdc.BuildManagedBatch(st, codes, values);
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
            return connected && current == Config.Target && (fullState == null || RtdDdc.AllManagedApplied(fullState));
        }

        public void StepBrightness(int delta)
        {
            int baseValue = current;
            if (!connected || baseValue < 0)
            {
                int cur, mx; string dev;
                if (!RtdDdc.TryRead(out cur, out mx, out dev)) { RefreshBrightnessInternal(false); return; }
                baseValue = cur;
            }
            int next = baseValue + delta;
            if (next < 0) next = 0;
            if (next > 100) next = 100;
            SetBrightness(next);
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

        // 睡眠唤醒 / 屏幕重新接入 / 解锁后：恢复所有已设置的目标值
        void RestoreAfterEventCore()
        {
            int cur, mx; string dev;
            if (!RtdDdc.TryRead(out cur, out mx, out dev))
            {
                RefreshBrightnessInternal(false);
                return;
            }
            ApplyTargetNow();
        }

        void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) PostScheduleRestore();
        }

        void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            PostScheduleRestore();
        }

        void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock) PostScheduleRestore();
        }

        void PostScheduleRestore()
        {
            try
            {
                if (marshal.IsHandleCreated)
                    marshal.BeginInvoke((Action)delegate { debounceTimer.Stop(); debounceTimer.Start(); });
            }
            catch { }
        }

        public void ShowBalloon()
        {
            try
            {
                tray.ShowBalloonTip(1800, "SANC 亮度调节", "程序已隐藏到托盘，仍在后台保持亮度与显示设置。右键托盘图标可退出。", ToolTipIcon.Info);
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
            debounceTimer.Stop();
            retryTimer.Stop();
            trimTimer.Stop();
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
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
        readonly TrackBar brightnessSlider = new TrackBar();
        readonly Label brightnessValue = new Label();
        readonly Label statusLabel = new Label();
        readonly Label autoHint = new Label();
        readonly CheckBox autoBox = new CheckBox();
        readonly Button refreshBtn = new Button();
        readonly Panel extraPanel = new Panel();
        readonly Button advancedToggle = new Button();
        readonly Panel advancedPanel = new Panel();

        readonly TrackBar contrastSlider = new TrackBar();
        readonly Label contrastValue = new Label();
        readonly TrackBar volumeSlider = new TrackBar();
        readonly Label volumeValue = new Label();
        readonly ComboBox presetCombo = new ComboBox();

        readonly TrackBar rgainSlider = new TrackBar();
        Label rgainValue;
        readonly TrackBar ggainSlider = new TrackBar();
        Label ggainValue;
        readonly TrackBar bgainSlider = new TrackBar();
        Label bgainValue;
        readonly TrackBar rblackSlider = new TrackBar();
        Label rblackValue;
        readonly TrackBar gblackSlider = new TrackBar();
        Label gblackValue;
        readonly TrackBar bblackSlider = new TrackBar();
        Label bblackValue;
        readonly TrackBar sharpSlider = new TrackBar();
        Label sharpValue;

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
        bool advancedExpanded = false;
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
            ClientSize = new Size(D(460), D(438));
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.FromArgb(246, 247, 249);
            Font = new Font("Microsoft YaHei UI", 9F);

            Label title = new Label();
            title.Text = "SANC 便携屏控制";
            title.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(31, 41, 55);
            title.AutoSize = true;
            title.Location = new Point(D(24), D(14));
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "Realtek RTD · USB-C 一线通 · v1.1.0";
            sub.Font = new Font("Microsoft YaHei UI", 9F);
            sub.ForeColor = Color.FromArgb(107, 114, 128);
            sub.AutoSize = true;
            sub.Location = new Point(D(26), D(48));
            Controls.Add(sub);

            brightnessValue.Text = "--";
            brightnessValue.Font = new Font("Microsoft YaHei UI", 30F, FontStyle.Bold);
            brightnessValue.ForeColor = Color.FromArgb(31, 41, 55);
            brightnessValue.TextAlign = ContentAlignment.MiddleRight;
            brightnessValue.Location = new Point(D(290), D(8));
            brightnessValue.Size = new Size(D(146), D(60));
            Controls.Add(brightnessValue);

            StyleSlider(brightnessSlider, D(20), D(80), D(420), D(44));
            brightnessSlider.ValueChanged += delegate
            {
                brightnessValue.Text = brightnessSlider.Value + "%";
                if (suppress) return;
                QueueSetting(0x10, brightnessSlider.Value);
            };
            Controls.Add(brightnessSlider);

            Label zero = new Label();
            zero.Text = "0";
            zero.ForeColor = Color.FromArgb(156, 163, 175);
            zero.AutoSize = true;
            zero.Location = new Point(D(24), D(124));
            Controls.Add(zero);

            Label hundred = new Label();
            hundred.Text = "100";
            hundred.ForeColor = Color.FromArgb(156, 163, 175);
            hundred.AutoSize = true;
            hundred.Location = new Point(D(398), D(124));
            Controls.Add(hundred);

            Panel divider = new Panel();
            divider.BackColor = Color.FromArgb(229, 231, 235);
            divider.Location = new Point(D(24), D(146));
            divider.Size = new Size(D(412), D(1));
            Controls.Add(divider);

            extraPanel.Location = new Point(0, D(154));
            extraPanel.Size = new Size(D(460), D(118));
            extraPanel.BackColor = Color.Transparent;
            Controls.Add(extraPanel);

            Label contrastName = MakeRowName("对比度", 24, 2);
            extraPanel.Controls.Add(contrastName);
            StyleSlider(contrastSlider, D(100), D(-2), D(280), D(36));
            contrastSlider.ValueChanged += delegate
            {
                contrastValue.Text = contrastSlider.Value + "%";
                if (suppress) return;
                QueueSetting(0x12, contrastSlider.Value);
            };
            extraPanel.Controls.Add(contrastSlider);
            contrastValue = MakeRowValue(390, 2);
            extraPanel.Controls.Add(contrastValue);

            Label volumeName = MakeRowName("音量", 24, 40);
            extraPanel.Controls.Add(volumeName);
            StyleSlider(volumeSlider, D(100), D(36), D(280), D(36));
            volumeSlider.ValueChanged += delegate
            {
                volumeValue.Text = volumeSlider.Value + "%";
                if (suppress) return;
                QueueSetting(0x62, volumeSlider.Value);
            };
            extraPanel.Controls.Add(volumeSlider);
            volumeValue = MakeRowValue(390, 40);
            extraPanel.Controls.Add(volumeValue);

            Label presetName = MakeRowName("色彩预设", 24, 79);
            extraPanel.Controls.Add(presetName);
            presetCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            presetCombo.Location = new Point(D(100), D(75));
            presetCombo.Size = new Size(D(220), D(26));
            presetCombo.Items.AddRange(new object[] { PresetNames[0], PresetNames[1], PresetNames[2] });
            presetCombo.SelectedIndexChanged += delegate
            {
                if (suppress) return;
                int idx = presetCombo.SelectedIndex;
                if (idx >= 0 && idx < PresetCodes.Length) QueueSetting(0x14, PresetCodes[idx]);
            };
            extraPanel.Controls.Add(presetCombo);

            Label presetHint = new Label();
            presetHint.Text = "显示器色彩预设";
            presetHint.ForeColor = Color.FromArgb(156, 163, 175);
            presetHint.Font = new Font("Microsoft YaHei UI", 8F);
            presetHint.AutoSize = true;
            presetHint.Location = new Point(D(330), D(80));
            extraPanel.Controls.Add(presetHint);

            advancedToggle.Text = "▸ 高级设置";
            advancedToggle.TextAlign = ContentAlignment.MiddleLeft;
            advancedToggle.Location = new Point(D(20), D(272));
            advancedToggle.Size = new Size(D(132), D(28));
            advancedToggle.FlatStyle = FlatStyle.Flat;
            advancedToggle.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
            advancedToggle.BackColor = Color.White;
            advancedToggle.ForeColor = Color.FromArgb(31, 41, 55);
            advancedToggle.Click += delegate { ToggleAdvanced(); };
            Controls.Add(advancedToggle);

            advancedPanel.Location = new Point(0, D(304));
            advancedPanel.Size = new Size(D(460), D(300));
            advancedPanel.BackColor = Color.Transparent;
            advancedPanel.Visible = false;
            Controls.Add(advancedPanel);

            AddAdvancedSlider(0, "红色增益", 0x16, rgainSlider);
            AddAdvancedSlider(32, "绿色增益", 0x18, ggainSlider);
            AddAdvancedSlider(64, "蓝色增益", 0x1A, bgainSlider);
            AddAdvancedSlider(96, "红色黑位", 0x6C, rblackSlider);
            AddAdvancedSlider(128, "绿色黑位", 0x6E, gblackSlider);
            AddAdvancedSlider(160, "蓝色黑位", 0x70, bblackSlider);
            AddAdvancedSlider(192, "锐度", 0x87, sharpSlider);

            Button resetAdvancedBtn = new Button();
            resetAdvancedBtn.Text = "恢复高级默认（50/50/50 · 80/80/80 · 锐度 2）";
            resetAdvancedBtn.Location = new Point(D(24), D(238));
            resetAdvancedBtn.Size = new Size(D(412), D(30));
            resetAdvancedBtn.FlatStyle = FlatStyle.Flat;
            resetAdvancedBtn.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
            resetAdvancedBtn.BackColor = Color.White;
            resetAdvancedBtn.ForeColor = Color.FromArgb(31, 41, 55);
            resetAdvancedBtn.Click += delegate { ctx.ResetAdvancedDefaults(); };
            advancedPanel.Controls.Add(resetAdvancedBtn);

            Label advHint = new Label();
            advHint.Text = "修改过的项目会保存为目标值，并在开机、唤醒或屏幕重新接入后自动恢复。";
            advHint.ForeColor = Color.FromArgb(107, 114, 128);
            advHint.Font = new Font("Microsoft YaHei UI", 8F);
            advHint.AutoSize = true;
            advHint.Location = new Point(D(26), D(274));
            advancedPanel.Controls.Add(advHint);

            autoBox.Text = "开机自动恢复（登录后在托盘后台运行）";
            autoBox.AutoSize = true;
            autoBox.Location = new Point(D(24), D(306));
            autoBox.ForeColor = Color.FromArgb(31, 41, 55);
            autoBox.CheckedChanged += OnAutoChanged;
            Controls.Add(autoBox);

            autoHint.Text = "";
            autoHint.ForeColor = Color.FromArgb(107, 114, 128);
            autoHint.Font = new Font("Microsoft YaHei UI", 8.5F);
            autoHint.AutoSize = true;
            autoHint.Location = new Point(D(44), D(330));
            Controls.Add(autoHint);

            statusLabel.Text = "";
            statusLabel.AutoSize = true;
            statusLabel.ForeColor = Color.FromArgb(107, 114, 128);
            statusLabel.Location = new Point(D(24), D(358));
            Controls.Add(statusLabel);

            refreshBtn.Text = "刷新当前状态";
            refreshBtn.Location = new Point(D(24), D(386));
            refreshBtn.Size = new Size(D(120), D(32));
            refreshBtn.FlatStyle = FlatStyle.Flat;
            refreshBtn.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
            refreshBtn.BackColor = Color.White;
            refreshBtn.ForeColor = Color.FromArgb(31, 41, 55);
            refreshBtn.Click += delegate { ctx.RefreshFromHardware(); };
            Controls.Add(refreshBtn);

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
            Load += delegate { SyncFromContext(); };
            FormClosing += OnFormClosing;
            FormClosed += delegate { ctx.StateChanged -= OnContextStateChanged; applyTimer.Stop(); };
        }

        void StyleSlider(TrackBar tb, int x, int y, int w, int h)
        {
            tb.Minimum = 0;
            tb.Maximum = 100;
            tb.SmallChange = 1;
            tb.LargeChange = 10;
            tb.TickStyle = TickStyle.None;
            tb.AutoSize = false;
            tb.Location = new Point(x, y);
            tb.Size = new Size(w, h);
        }

        Label MakeRowName(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.ForeColor = Color.FromArgb(31, 41, 55);
            l.Location = new Point(D(x), D(y));
            return l;
        }

        Label MakeRowValue(int x, int y)
        {
            Label l = new Label();
            l.Text = "--";
            l.ForeColor = Color.FromArgb(31, 41, 55);
            l.TextAlign = ContentAlignment.MiddleRight;
            l.AutoSize = false;
            l.Location = new Point(D(x), D(y));
            l.Size = new Size(D(48), D(20));
            return l;
        }

        void AddAdvancedSlider(int y, string name, byte code, TrackBar tb)
        {
            Label n = MakeRowName(name, 24, y + 2);
            advancedPanel.Controls.Add(n);

            Label v = MakeRowValue(390, y + 2);
            advancedPanel.Controls.Add(v);
            if (code == 0x16) rgainValue = v;
            else if (code == 0x18) ggainValue = v;
            else if (code == 0x1A) bgainValue = v;
            else if (code == 0x6C) rblackValue = v;
            else if (code == 0x6E) gblackValue = v;
            else if (code == 0x70) bblackValue = v;
            else if (code == 0x87) sharpValue = v;

            StyleSlider(tb, D(100), D(y - 2), D(280), D(36));
            tb.ValueChanged += delegate
            {
                v.Text = tb.Value + (code == 0x87 ? "/" + tb.Maximum : "%");
                if (suppress) return;
                QueueSetting(code, tb.Value);
            };
            advancedPanel.Controls.Add(tb);
        }

        void ToggleAdvanced()
        {
            advancedExpanded = !advancedExpanded;
            advancedPanel.Visible = advancedExpanded;
            int shift = advancedExpanded ? D(306) : 0;
            autoBox.Top = D(306) + shift;
            autoHint.Top = D(330) + shift;
            statusLabel.Top = D(358) + shift;
            refreshBtn.Top = D(386) + shift;
            ClientSize = new Size(D(460), D(438) + shift);
            advancedToggle.Text = advancedExpanded ? "▾ 高级设置" : "▸ 高级设置";
        }

        void QueueSetting(byte code, int value)
        {
            pendingCode = code;
            pendingValue = value;
            applyTimer.Stop();
            applyTimer.Start();
        }

        void SyncExtra(byte code, TrackBar tb, Label valueLabel, bool percent)
        {
            bool has = ctx.Connected && ctx.HasFeature(code);
            tb.Enabled = has;
            if (!has)
            {
                valueLabel.Text = "--";
                return;
            }
            int mx = ctx.FeatureMax(code);
            if (mx < 1) mx = 1;
            if (tb.Maximum != mx) tb.Maximum = mx;
            int val = ctx.FeatureValue(code);
            if (val < 0) val = 0;
            if (val > mx) val = mx;
            tb.Value = val;
            valueLabel.Text = percent ? (val + "%") : (val + "/" + mx);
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

            SyncExtra(0x12, contrastSlider, contrastValue, true);
            SyncExtra(0x62, volumeSlider, volumeValue, true);
            SyncExtra(0x16, rgainSlider, rgainValue, true);
            SyncExtra(0x18, ggainSlider, ggainValue, true);
            SyncExtra(0x1A, bgainSlider, bgainValue, true);
            SyncExtra(0x6C, rblackSlider, rblackValue, true);
            SyncExtra(0x6E, gblackSlider, gblackValue, true);
            SyncExtra(0x70, bblackSlider, bblackValue, true);
            SyncExtra(0x87, sharpSlider, sharpValue, false);

            bool hasPreset = conn && ctx.HasFeature(0x14);
            presetCombo.Enabled = hasPreset;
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

        void UpdateTexts()
        {
            if (ctx.Connected)
            {
                statusLabel.Text = string.Format("已连接 {0} · 当前亮度 {1}%", ctx.DeviceName, ctx.Current);
                statusLabel.ForeColor = Color.FromArgb(22, 101, 52);
            }
            else
            {
                statusLabel.Text = "未检测到 SANC 屏幕，请确认 USB-C 已连接";
                statusLabel.ForeColor = Color.FromArgb(185, 28, 28);
            }
            if (Config.AutoStart)
            {
                autoHint.Text = string.Format("已开启：登录后后台运行，唤醒/接入自动恢复已设置项目（亮度 {0}%）", Config.Target);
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
            using (Mutex mutex = new Mutex(true, "Local\\SancBrightness_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    SignalExistingShow();
                    return 0;
                }
                try
                {
                    using (EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\SancBrightness_ShowEvent"))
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
                                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SancBrightness");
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
                    EventWaitHandle ev = EventWaitHandle.OpenExisting("Local\\SancBrightness_ShowEvent");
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
                    if (RtdDdc.AllManagedApplied(st)) return 0;
                    List<byte> codes = new List<byte>();
                    List<int> values = new List<int>();
                    RtdDdc.BuildManagedBatch(st, codes, values);
                    if (codes.Count > 0)
                    {
                        RtdDdc.SetMany(codes, values);
                        Thread.Sleep(250);
                        RtdDdc.MonitorState st2 = RtdDdc.ReadAll();
                        if (st2 != null && st2.Has[0x10] && RtdDdc.AllManagedApplied(st2)) return 0;
                    }
                }
                Thread.Sleep(500);
            }
            return 1;
        }
    }
}