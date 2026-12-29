param(
    [switch]$Probe,
    [string]$Set = "",
    [switch]$Yes
)

# 实验性 VCP 手动测试脚本：输入源 0x60、电源模式 0xD6。
# 警告：切换输入源可能导致当前显示无信号；电源模式可能导致屏幕关闭且 DDC 无法唤醒。
# 默认只读；写入必须同时指定 -Set "0x60:0x01" 和 -Yes。

$ErrorActionPreference = 'Stop'

if (-not ('SancVcpProbe' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class SancVcpProbe
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct PHYSICAL_MONITOR { public IntPtr hPhysicalMonitor; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int left, top, right, bottom; }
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
    public delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, ref RECT lprc, IntPtr data);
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

    static void ForEachTarget(Action<string, IntPtr> action)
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

    public static string[] Probe()
    {
        List<string> rows = new List<string>();
        byte[] codes = new byte[] { 0x10, 0x12, 0x62, 0x14, 0x16, 0x18, 0x1A, 0x6C, 0x6E, 0x70, 0x87, 0x60, 0xD6 };
        ForEachTarget((dev, h) =>
        {
            foreach (byte code in codes)
            {
                uint type, cur, mx, mn;
                bool ok = GetVCPFeatureAndVCPFeatureReply(h, code, out type, out cur, out mx, out mn);
                rows.Add(dev + "\t0x" + code.ToString("X2") + "\t" + (ok ? cur.ToString() : "ERR") + "\t" + (ok ? (mn + "-" + mx) : "-"));
            }
        });
        return rows.ToArray();
    }

    public static string Write(byte code, uint value)
    {
        bool set = false, read = false;
        uint rb = 0;
        string dev = "";
        ForEachTarget((d, h) =>
        {
            if (set) return;
            dev = d;
            set = SetVCPFeature(h, code, value);
            uint type, cur, mx, mn;
            read = GetVCPFeatureAndVCPFeatureReply(h, code, out type, out cur, out mx, out mn);
            rb = cur;
        });
        if (set)
            return dev + " 0x" + code.ToString("X2") + " set=" + value + " readback=" + (read ? rb.ToString() : "ERR");
        return "未找到 SANC 屏幕（SAC1560）或写入失败";
    }
}
'@
}

function Show-Probe {
    [SancVcpProbe]::Probe() | ForEach-Object {
        $p = $_ -split "`t"
        "{0}  VCP {1}  当前 {2}  范围 {3}" -f $p[0], $p[1], $p[2], $p[3]
    }
}

if ($Set) {
    if (-not $Yes) {
        Write-Host "警告：写入 VCP 0x60（输入源）或 0xD6（电源模式）可能导致黑屏/无信号。"
        Write-Host "确认无线缆/显示影响后，请加 -Yes 重新执行：-Set `"0x60:0x01`" -Yes"
        exit 2
    }
    $parts = $Set -split ':'
    if ($parts.Count -ne 2) { throw '格式应为 -Set "0x60:0x01"' }
    $code = [Convert]::ToByte($parts[0].Replace('0x',''), 16)
    $val = [Convert]::ToUInt32($parts[1].Replace('0x',''), 16)
    if ($code -ne 0x60 -and $code -ne 0xD6) { throw '此脚本只用于测试 0x60 或 0xD6' }
    [SancVcpProbe]::Write($code, $val)
    Start-Sleep -Milliseconds 300
    Show-Probe
    exit 0
}

Show-Probe