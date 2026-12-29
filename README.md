# SANC 亮度调节

一个面向 SANC 便携屏（EDID 硬件 ID 含 `SAC1560`，屏幕名称 `Type_C`）的 Windows 托盘小工具：通过 DDC/CI 调节并记住亮度，在开机登录、睡眠唤醒、系统解锁、屏幕重新接入后自动把亮度恢复到设定的目标值。

> 适用于单线 USB-C 供电时断电重启后亮度无法保持的便携屏。本工具在 Windows 侧通过 DDC/CI 读写 VCP `0x10` 亮度通道，不修改显示器固件。

![图标预览](assets/图标预览.png)

## 功能

- 主界面滑块实时调节亮度（0–100），关闭窗口后隐藏到系统托盘
- 托盘右键菜单：打开主界面、显示当前亮度、立即恢复目标亮度、刷新当前亮度、亮度 ±10%、开机自动恢复开关、退出
- 事件驱动常驻后台：响应睡眠唤醒、系统解锁、显示设置变化/屏幕重新接入，防抖后自动恢复目标亮度
- 开机自动恢复使用当前用户启动项（`HKCU\...\Run\SancBrightness`），无需管理员权限
- 空闲时接近零 CPU 占用；启动及隐藏界面后主动裁剪工作集，空闲物理内存低于 1 MB
- 只匹配 `SAC1560` 这块屏幕，不会误改其他显示器
- 软件图标已嵌入 exe，并用于主窗口和托盘图标

## 下载与使用

前往 [Releases](https://github.com/Hoverjam/SancBrightness/releases) 下载最新版 `SancBrightness.exe`（即程序本体，可自行改名为 `SANC亮度调节.exe` 使用），双击运行即可。

基本流程：

1. 打开程序，拖动滑块调整到需要的亮度，程序会记录该亮度为目标值。
2. 勾选“开机自动恢复（登录后在托盘后台运行）”。
3. 关闭窗口只是隐藏到托盘；需要完全退出时，右键托盘图标选择“退出”。
4. 如需更新程序：先从托盘退出旧实例，再运行新位置的 exe 并重新勾选开机自动恢复即可。

更详细的说明见 [docs/使用说明.txt](docs/使用说明.txt)。

## 支持的设备

- 显示器：SANC 便携屏，EDID 硬件 ID 含 `SAC1560`，EDID 名称 `Type_C`（例如通过 USB-C / DisplayPort 连接的型号）
- 显示通道：DDC/CI VCP `0x10`（亮度），范围 0–100
- 系统：Windows 10 / 11（依赖系统自带的 .NET Framework 4.x）
- 若接入后检测不到屏幕，请确认显示器已开启 DDC/CI，并尝试重新插拔或点击托盘菜单的“刷新当前亮度”

不同型号/固件的 SANC 便携屏未必使用相同的 EDID 标识；如果你的屏幕硬件 ID 不是 `SAC1560`，需要自行在 `src/Program.cs` 中调整匹配条件后重新编译。

## 配置与启动项

- 配置文件：`%APPDATA%\SancBrightness\config.ini`
  - `target=45`：目标亮度
  - `auto=1`：是否启用开机自动恢复
- 启动项：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\SancBrightness`
  - 值为 `"...\SANC亮度调节.exe" --tray`
- 命令行参数（一般无需手动使用）：
  - 不带参数：启动主界面
  - `--tray`：隐藏启动并常驻托盘，启动时自动尝试恢复目标亮度
  - `--apply`：仅执行一次静默恢复后退出

## 编译

需要 Windows 自带的 .NET Framework 4.x（`csc.exe`）。在项目根目录运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

脚本会调用 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`，将 `src\Program.cs` 与 `assets\SANC亮度调节.ico` 编译为 `SANC亮度调节\SANC亮度调节.exe`。也可以指定输出路径：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -OutFile .\out\SANC亮度调节.exe
```

> 编译时请先退出正在运行的托盘程序，否则目标 exe 会被占用。

## 目录结构

```
.
├─ README.md
├─ LICENSE
├─ build.ps1                    # 一键编译脚本
├─ src/
│  └─ Program.cs                # 全部源码（WinForms + DDC/CI）
├─ assets/
│  ├─ SANC亮度调节.ico          # 多尺寸图标（构建时嵌入 exe）
│  └─ 图标预览.png               # 图标预览
├─ docs/
│  └─ 使用说明.txt               # 用户使用说明
├─ tools/
│  └─ SANC亮度工具.ps1           # 早期 PowerShell 命令行工具（保留备查）
└─ SANC亮度调节/
   └─ SANC亮度调节.exe          # 本地编译产物（不入库，随 Release 发布）
```

## 已知限制

- 仅提供 Windows 版本
- 依赖 DDC/CI；部分 USB-C 扩展坞、转接器或显示器省电模式可能屏蔽 DDC 通信
- 个别设备在睡眠/重启后需要等待 1 秒左右才能接受 DDC 写入，程序已做启动重试与事件防抖
- 显示器固件中的默认亮度无法通过本工具修改，因此断电后屏幕本身仍会回到出厂/上次状态，需要由本程序在系统侧恢复

## 协议

本项目采用 [MIT License](LICENSE)。
