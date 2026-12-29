# SANC 便携屏控制

项目名：`SancScreenControl`

一个面向 SANC 便携屏（EDID 硬件 ID 含 `SAC1560`，屏幕名称 `Type_C`）的 Windows 托盘工具：通过 DDC/CI 调节并记住亮度、音量、对比度、色彩预设，在开机登录、睡眠唤醒、系统解锁、屏幕重新接入后自动恢复这四项设置的目标值。

> 适用于单线 USB-C 供电时断电重启后亮度、音量等设置无法保持的便携屏。本工具在 Windows 侧通过 DDC/CI 读写显示器的 VCP 通道，不修改显示器固件。

![界面预览](assets/界面预览.png)

## 功能

- 主界面调节四项设置，所有设置值都会保存为目标值并在开机、唤醒、解锁、屏幕重新接入后自动恢复：
  - 亮度（VCP `0x10`，0–100）
  - 音量（VCP `0x62`，0–100，控制显示器音频输出）
  - 对比度（VCP `0x12`，0–100）
  - 色彩预设（VCP `0x14`，支持 `6500K / 9300K / 用户` 三档）
- 主界面可拖动窗口边缘自由调整大小；窗口缩小时自动出现上下/左右滚动条
- 托盘右键菜单：打开控制面板、当前亮度、当前音量、立即恢复目标设置、刷新当前状态、亮度 ±10%、音量 ±10%、开机自动恢复开关、退出
- 所有界面改动都会实时写入显示器并保存到配置
- 事件驱动常驻后台：响应睡眠唤醒、系统解锁、显示设置变化/屏幕重新接入，防抖后自动恢复全部四项设置
- 开机自动恢复使用当前用户启动项（`HKCU\...\Run\SancScreenControl`），无需管理员权限
- 空闲时接近零 CPU 占用；启动及隐藏界面后主动裁剪工作集，空闲物理内存低于 1 MB
- 只匹配 `SAC1560` 这块屏幕，不会误改其他显示器
- 软件图标已嵌入 exe，并用于主窗口和托盘图标

## 下载与使用

前往 [Releases](https://github.com/Hoverjam/SancScreenControl/releases) 下载最新版 `SancScreenControl.exe`（程序本体），双击运行即可；也可以把它改名为 `SANC便携屏控制.exe` 使用。

基本流程：

1. 打开程序，按亮度、音量、对比度、色彩预设的顺序调节；修改后的值会立即生效并保存。
2. 勾选“开机自动恢复（登录后在托盘后台运行）”。
3. 关闭窗口只是隐藏到托盘；需要完全退出时，右键托盘图标选择“退出”。
4. 右键托盘图标可快速调整音量 ±10% 或亮度 ±10%。
5. 拖动窗口边缘可以缩放界面，窗口小于内容区时会出现滚动条。
6. 如需更新程序：先从托盘退出旧实例，再运行新位置的 exe 并重新勾选开机自动恢复即可。

从旧版本升级时，首次启动会自动迁移原有配置，并把旧名称的启动项更新为当前程序路径，无需手动重新配置。

更详细的说明见 [docs/使用说明.txt](docs/使用说明.txt)。

## 支持的设备与 VCP 项

- 显示器：SANC 便携屏，EDID 硬件 ID 含 `SAC1560`，EDID 名称 `Type_C`（例如通过 USB-C / DisplayPort 连接的型号）
- 系统：Windows 10 / 11（依赖系统自带的 .NET Framework 4.x）
- 已在真机验证可读写并回读的通道：

| 设置 | VCP | 取值范围 |
|---|---|---|
| 亮度 | `0x10` | 0–100 |
| 音量 | `0x62` | 0–100 |
| 对比度 | `0x12` | 0–100 |
| 色彩预设 | `0x14` | 05 / 08 / 0B |

- 若接入后检测不到屏幕，请确认显示器已开启 DDC/CI，并尝试重新插拔或点击“刷新当前状态”
- 输入源 `0x60` 与电源模式 `0xD6` 读写行为不确定、误操作可能导致黑屏，未放入主界面；可在 `tools/高级VCP测试.ps1` 中手动试验

不同型号/固件的 SANC 便携屏未必使用相同的 EDID 标识和 VCP 能力；如果你的屏幕硬件 ID 不是 `SAC1560`，需要自行在 `src/Program.cs` 中调整匹配条件后重新编译。

## 配置与启动项

- 配置文件：`%APPDATA%\SancScreenControl\config.ini`
  - `target=45`：目标亮度
  - `auto=1`：是否启用开机自动恢复
  - `contrast=50`：目标对比度
  - `volume=100`：目标音量
  - `preset=5`：目标色彩预设（5 / 8 / 11 对应三档）
- 启动项：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\SancScreenControl`
  - 值为 `"...\SANC便携屏控制.exe" --tray`
- 命令行参数（一般无需手动使用）：
  - 不带参数：启动主界面
  - `--tray`：隐藏启动并常驻托盘，启动时自动尝试恢复全部目标设置
  - `--apply`：仅执行一次静默恢复后退出

## 编译

需要 Windows 自带的 .NET Framework 4.x（`csc.exe`）。在项目根目录运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

脚本会调用 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`，将 `src\Program.cs` 与 `assets\SANC便携屏控制.ico` 编译为 `SANC便携屏控制\SANC便携屏控制.exe`。也可以指定输出路径：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -OutFile .\out\SancScreenControl.exe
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
│  ├─ SANC便携屏控制.ico        # 多尺寸图标（构建时嵌入 exe）
│  ├─ 图标预览.png              # 图标预览
│  └─ 界面预览.png              # 主界面预览
├─ docs/
│  └─ 使用说明.txt               # 用户使用说明
├─ tools/
│  ├─ SANC便携屏工具.ps1        # 早期 PowerShell 命令行工具（保留备查）
│  └─ 高级VCP测试.ps1            # 输入源/电源模式等实验性 VCP 手动测试脚本
└─ SANC便携屏控制/
   └─ SANC便携屏控制.exe        # 本地编译产物（不入库，随 Release 发布）
```

## 已知限制

- 仅提供 Windows 版本
- 依赖 DDC/CI；部分 USB-C 扩展坞、转接器或显示器省电模式可能屏蔽 DDC 通信
- 显示器实际固件能力决定可调项目；不同批次/型号可能缺少部分 VCP 项，程序会自动禁用不支持的控件
- 个别设备在睡眠/重启后需要等待 1 秒左右才能接受 DDC 写入，程序已做启动重试与事件防抖
- 显示器固件中的默认值无法通过本工具修改，因此断电后屏幕本身仍会回到出厂/上次状态，需要由本程序在系统侧恢复
- 色彩预设名称按 MCCS 标准标注，实际 OSD 显示的名称可能不同；输入源与电源模式可能因固件实现不完整而不可靠

## 协议

本项目采用 [MIT License](LICENSE)。
