param(
    [switch]$Status,
    [ValidateRange(0, 100)][int]$Set = -1,
    [ValidateRange(0, 100)][int]$Target = 45,
    [switch]$ApplyIfNeeded,
    [switch]$InstallTask,
    [switch]$UninstallTask
)

$ErrorActionPreference = 'Stop'

if (-not ('SancDdc' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static class SancDdc
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct PHYSICAL_MONITOR { public IntPtr hPhysicalMonitor; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int left, top, right, bottom; }
    public delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, ref RECT lprc, IntPtr data);
    [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);
    [DllImport("dxva2.dll", SetLastError = true)] public static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, ref uint count);
    [DllImport("dxva2.dll", SetLastError = true)] public static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] arr);
    [DllImport("dxva2.dll", SetLastError = true)] public static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMon, byte code, out uint type, out uint cur, out uint max, out uint min);
    [DllImport("dxva2.dll", SetLastError = true)] public static extern bool SetVCPFeature(IntPtr hMon, byte code, uint val);
    [DllImport("dxva2.dll", SetLastError = true)] public static extern bool GetCapabilitiesStringLength(IntPtr hMon, out uint len);
    [DllImport("dxva2.dll", SetLastError = true, CharSet = CharSet.Ansi)] public static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr hMon, System.Text.StringBuilder buf, uint len);
    [DllImport("dxva2.dll")] public static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] arr);

    static string GetCap(IntPtr h)
    {
        uint len;
        if (!GetCapabilitiesStringLength(h, out len) || len == 0) return "";
        var sb = new System.Text.StringBuilder((int)len + 1);
        if (!CapabilitiesRequestAndCapabilitiesReply(h, sb, len + 1)) return "";
        return sb.ToString();
    }

    // 查找 SANC D1（Realtek RTD 方案，能力字符串含 model(RTD)），返回给回调处理
    delegate void MonitorAction(string device, IntPtr h, string cap);

    static void ForEachSanc(MonitorAction act)
    {
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr d) =>
        {
            var mi = new MONITORINFOEX();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
            if (!GetMonitorInfo(hMon, ref mi)) return true;
            uint cnt = 0;
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, ref cnt) || cnt == 0) return true;
            var pm = new PHYSICAL_MONITOR[cnt];
            if (!GetPhysicalMonitorsFromHMONITOR(hMon, cnt, pm)) return true;
            foreach (var p in pm)
            {
                string cap = GetCap(p.hPhysicalMonitor);
                if (cap.IndexOf("model(RTD)", StringComparison.OrdinalIgnoreCase) >= 0)
                    act(mi.szDevice, p.hPhysicalMonitor, cap);
            }
            DestroyPhysicalMonitors(cnt, pm);
            return true;
        }, IntPtr.Zero);
    }

    public static string[] Status()
    {
        var list = new List<string>();
        ForEachSanc((dev, h, cap) =>
        {
            uint type, cur, max, min;
            bool ok = GetVCPFeatureAndVCPFeatureReply(h, 0x10, out type, out cur, out max, out min);
            list.Add(dev + "\t" + (ok ? "1" : "0") + "\t" + cur + "\t" + min + "\t" + max);
        });
        return list.ToArray();
    }

    public static string[] SetBrightness(uint val)
    {
        var list = new List<string>();
        ForEachSanc((dev, h, cap) =>
        {
            bool ok = SetVCPFeature(h, 0x10, val);
            uint type, cur, max, min;
            bool ok2 = GetVCPFeatureAndVCPFeatureReply(h, 0x10, out type, out cur, out max, out min);
            list.Add(dev + "\t" + (ok ? "1" : "0") + "\t" + (ok2 ? "1" : "0") + "\t" + cur);
        });
        return list.ToArray();
    }
}
'@
}

$taskName = 'SANC便携屏自动恢复亮度'

if ($UninstallTask) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    Write-Output "已移除计划任务：$taskName"
    return
}

if ($InstallTask) {
    $scriptPath = $PSCommandPath
    $arg = "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$scriptPath`" -Target $Target -ApplyIfNeeded"
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument $arg
    $atLogon = New-ScheduledTaskTrigger -AtLogOn
    $atLogon.Delay = 'PT5S'
    # 睡眠/休眠恢复（Kernel-Power 107）
    $resumeXml = @'
<QueryList><Query Id="0" Path="System"><Select Path="System">*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=107]]</Select></Query></QueryList>
'@
    $resume = New-CimInstance -ClassName MSFT_TaskEventTrigger -Namespace root/Microsoft/Windows/TaskScheduler -Property @{ Enabled = $true; Subscription = $resumeXml; Delay = 'PT3S' } -ClientOnly
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -Hidden
    Register-ScheduledTask -TaskName $taskName -Action $action -Trigger @($atLogon, $resume) -Settings $settings -Force | Out-Null
    Write-Output "已安装计划任务：$taskName（登录后 5 秒、睡眠唤醒后 3 秒自动把 SANC 亮度设为 $Target）"
    return
}

if ($Status -or ($Set -lt 0 -and -not $PSBoundParameters.ContainsKey('ApplyIfNeeded'))) {
    $rows = [SancDdc]::Status()
    if ($rows.Count -eq 0) { Write-Output '未找到 SANC (RTD) 屏幕'; exit 1 }
    $rows | ForEach-Object { $p = $_ -split "`t"; [pscustomobject]@{ Device = $p[0]; Ok = $p[1]; Brightness = $p[2]; Min = $p[3]; Max = $p[4] } } | Format-Table -AutoSize
    return
}

if ($Set -ge 0) {
    $res = [SancDdc]::SetBrightness([uint32]$Set)
    if (-not $res -or $res.Count -eq 0) { Write-Output '未找到 SANC (RTD) 屏幕'; exit 1 }
    $res | ForEach-Object { $p = $_ -split "`t"; [pscustomobject]@{ Device = $p[0]; SetOk = $p[1]; ReadBackOk = $p[2]; Brightness = $p[3] } } | Format-Table -AutoSize
    return
}

if ($PSBoundParameters.ContainsKey('ApplyIfNeeded')) {
    $rows = [SancDdc]::Status()
    if (-not $rows -or $rows.Count -eq 0) { exit 0 }
    foreach ($line in $rows) {
        $p = $line -split "`t"
        if ($p[1] -eq '1' -and [int]$p[2] -ne $Target) {
            [SancDdc]::SetBrightness([uint32]$Target) | Out-Null
        }
    }
    exit 0
}