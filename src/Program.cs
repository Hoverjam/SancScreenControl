using System;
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
        public static int Target = 45;
        public static bool AutoStart = false;
        static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SancBrightness");
        static readonly string FilePath = Path.Combine(Dir, "config.ini");
        const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValueName = "SancBrightness";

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
                        if (k == "target") { int t; if (int.TryParse(v, out t) && t >= 0 && t <= 100) Target = t; }
                        else if (k == "auto") AutoStart = (v == "1");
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
                File.WriteAllText(FilePath, "target=" + Target + "\r\nauto=" + (AutoStart ? "1" : "0") + "\r\n", Encoding.UTF8);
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

        public event EventHandler StateChanged;

        public bool Connected { get { return connected; } }
        public int Current { get { return current; } }
        public int Max { get { return max; } }
        public string DeviceName { get { return deviceName; } }
        public bool BalloonShown { get { return balloonShown; } set { balloonShown = value; } }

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

            RefreshFromHardwareInternal(false);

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

            openItem = new ToolStripMenuItem("打开亮度调节");
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            openItem.Click += delegate { ShowMain(); };

            applyItem = new ToolStripMenuItem("立即恢复目标亮度");
            applyItem.Click += delegate { ApplyTargetNow(); };

            refreshItem = new ToolStripMenuItem("刷新当前亮度");
            refreshItem.Click += delegate { RefreshFromHardwareInternal(true); };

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
                RefreshFromHardwareInternal(false);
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
            applyItem.Text = string.Format("立即恢复目标亮度（{0}%）", Config.Target);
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

        void RefreshFromHardwareInternal(bool announce)
        {
            int cur, mx; string dev;
            if (RtdDdc.TryRead(out cur, out mx, out dev))
            {
                connected = true;
                current = cur;
                max = mx > 0 ? mx : 100;
                deviceName = dev;
            }
            else
            {
                connected = false;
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
                RefreshFromHardwareInternal(false);
                return;
            }
            connected = true;
            current = value;
            Config.Target = value;
            Config.Save();
            RefreshFromHardwareInternal(false);
        }

        public bool ApplyTargetNow()
        {
            int cur, mx; string dev;
            if (!RtdDdc.TryRead(out cur, out mx, out dev))
            {
                connected = false; current = -1; deviceName = "";
                UpdateUi(); FireStateChanged();
                return false;
            }
            connected = true;
            max = mx > 0 ? mx : 100;
            deviceName = dev;
            if (cur != Config.Target)
            {
                int ok;
                RtdDdc.SetAll(Config.Target, out ok);
            }
            int cur2, mx2; string dev2;
            if (RtdDdc.TryRead(out cur2, out mx2, out dev2))
            {
                connected = true;
                current = cur2;
                max = mx2 > 0 ? mx2 : 100;
                deviceName = dev2;
            }
            UpdateUi();
            FireStateChanged();
            return connected && current == Config.Target;
        }

        public void StepBrightness(int delta)
        {
            int baseValue = current;
            if (!connected || baseValue < 0)
            {
                int cur, mx; string dev;
                if (!RtdDdc.TryRead(out cur, out mx, out dev)) { RefreshFromHardwareInternal(false); return; }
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
            RefreshFromHardwareInternal(true);
        }

        // 睡眠唤醒 / 屏幕重新接入 / 解锁后：恢复目标亮度
        void RestoreAfterEventCore()
        {
            int cur, mx; string dev;
            if (!RtdDdc.TryRead(out cur, out mx, out dev))
            {
                RefreshFromHardwareInternal(false);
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
                tray.ShowBalloonTip(1800, "SANC 亮度调节", "程序已隐藏到托盘，仍在后台保持亮度。右键托盘图标可退出。", ToolTipIcon.Info);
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
            RefreshFromHardwareInternal(false);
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
        readonly TrackBar slider = new TrackBar();
        readonly Label valueLabel = new Label();
        readonly Label statusLabel = new Label();
        readonly Label autoHint = new Label();
        readonly CheckBox autoBox = new CheckBox();
        readonly Button refreshBtn = new Button();
        readonly System.Windows.Forms.Timer applyTimer = new System.Windows.Forms.Timer();

        bool suppress = false;
        readonly float uiScale;
        public bool ForceClose = false;

        int D(int v) { return (int)Math.Round(v * uiScale); }

        public MainForm(TrayContext context)
        {
            ctx = context;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) { uiScale = g.DpiX / 96f; }

            AutoScaleMode = AutoScaleMode.None;
            Text = "SANC 亮度调节";
            Icon = IconLoader.Load(Size.Empty);
            ClientSize = new Size(D(440), D(304));
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.FromArgb(246, 247, 249);
            Font = new Font("Microsoft YaHei UI", 9F);

            Label title = new Label();
            title.Text = "SANC 便携屏亮度";
            title.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(31, 41, 55);
            title.AutoSize = true;
            title.Location = new Point(D(24), D(18));
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "Realtek RTD · USB-C 一线通";
            sub.Font = new Font("Microsoft YaHei UI", 9F);
            sub.ForeColor = Color.FromArgb(107, 114, 128);
            sub.AutoSize = true;
            sub.Location = new Point(D(26), D(52));
            Controls.Add(sub);

            valueLabel.Text = "--";
            valueLabel.Font = new Font("Microsoft YaHei UI", 30F, FontStyle.Bold);
            valueLabel.ForeColor = Color.FromArgb(31, 41, 55);
            valueLabel.TextAlign = ContentAlignment.MiddleRight;
            valueLabel.Location = new Point(D(280), D(12));
            valueLabel.Size = new Size(D(136), D(60));
            Controls.Add(valueLabel);

            slider.Minimum = 0;
            slider.Maximum = 100;
            slider.SmallChange = 1;
            slider.LargeChange = 10;
            slider.TickStyle = TickStyle.None;
            slider.AutoSize = false;
            slider.Location = new Point(D(20), D(86));
            slider.Size = new Size(D(398), D(46));
            slider.ValueChanged += OnSliderChanged;
            Controls.Add(slider);

            Label zero = new Label();
            zero.Text = "0";
            zero.ForeColor = Color.FromArgb(156, 163, 175);
            zero.AutoSize = true;
            zero.Location = new Point(D(24), D(132));
            Controls.Add(zero);

            Label hundred = new Label();
            hundred.Text = "100";
            hundred.ForeColor = Color.FromArgb(156, 163, 175);
            hundred.AutoSize = true;
            hundred.Location = new Point(D(390), D(132));
            Controls.Add(hundred);

            autoBox.Text = "开机自动恢复（登录后在托盘后台运行）";
            autoBox.AutoSize = true;
            autoBox.Location = new Point(D(24), D(168));
            autoBox.ForeColor = Color.FromArgb(31, 41, 55);
            autoBox.CheckedChanged += OnAutoChanged;
            Controls.Add(autoBox);

            autoHint.Text = "";
            autoHint.ForeColor = Color.FromArgb(107, 114, 128);
            autoHint.Font = new Font("Microsoft YaHei UI", 8.5F);
            autoHint.AutoSize = true;
            autoHint.Location = new Point(D(44), D(192));
            Controls.Add(autoHint);

            statusLabel.Text = "";
            statusLabel.AutoSize = true;
            statusLabel.ForeColor = Color.FromArgb(107, 114, 128);
            statusLabel.Location = new Point(D(24), D(228));
            Controls.Add(statusLabel);

            refreshBtn.Text = "刷新当前亮度";
            refreshBtn.Location = new Point(D(24), D(256));
            refreshBtn.Size = new Size(D(116), D(32));
            refreshBtn.FlatStyle = FlatStyle.Flat;
            refreshBtn.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
            refreshBtn.BackColor = Color.White;
            refreshBtn.ForeColor = Color.FromArgb(31, 41, 55);
            refreshBtn.Click += delegate { ctx.RefreshFromHardware(); };
            Controls.Add(refreshBtn);

            applyTimer.Interval = 120;
            applyTimer.Tick += delegate
            {
                applyTimer.Stop();
                ctx.SetBrightness(slider.Value);
            };

            ctx.StateChanged += OnContextStateChanged;
            Load += delegate { SyncFromContext(); };
            FormClosing += OnFormClosing;
            FormClosed += delegate { ctx.StateChanged -= OnContextStateChanged; applyTimer.Stop(); };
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
            slider.Enabled = conn;
            autoBox.Enabled = conn;
            autoBox.Checked = Config.AutoStart;
            if (conn)
            {
                int v = ctx.Current;
                if (v < slider.Minimum) v = slider.Minimum;
                if (v > slider.Maximum) v = slider.Maximum;
                slider.Value = v;
                valueLabel.Text = v + "%";
            }
            else
            {
                valueLabel.Text = "--";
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
                autoHint.Text = string.Format("已开启：登录后台运行，唤醒/接入自动恢复 {0}%（无需管理员）", Config.Target);
                autoHint.ForeColor = Color.FromArgb(22, 101, 52);
            }
            else
            {
                autoHint.Text = "未开启：关闭窗口后仍在托盘后台运行";
                autoHint.ForeColor = Color.FromArgb(107, 114, 128);
            }
        }

        void OnSliderChanged(object sender, EventArgs e)
        {
            valueLabel.Text = slider.Value + "%";
            if (suppress) return;
            applyTimer.Stop();
            applyTimer.Start();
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
                int cur, max; string dev;
                if (RtdDdc.TryRead(out cur, out max, out dev))
                {
                    if (cur == Config.Target) return 0;
                    int n;
                    if (RtdDdc.SetAll(Config.Target, out n))
                    {
                        Thread.Sleep(250);
                        if (RtdDdc.TryRead(out cur, out max, out dev) && cur == Config.Target) return 0;
                    }
                }
                Thread.Sleep(500);
            }
            return 1;
        }
    }
}