# SMC6480 Control / 雷赛 SMC6480 编织机控制软件

[中文说明](#中文说明) · [English](#english)

**Version snapshot / 版本快照:** 2026-09-16 (precision RPM)

# 中文说明

这是一个面向 Windows 的 C# WinForms 控制程序。上位机通过以太网连接控制器，
控制器向驱动器输出 PUL/DIR 脉冲与方向信号。

## 已实现功能

- 仿真模式和控制器真机模式。
- 以太网连接、控制器身份和运行状态读取。
- 三个工作轴固定为：0轴“包缠轴”、1轴“送砂轴”、2轴“卷砂轴”；软件不显示、不操作3轴。
- 每个工作轴可直接输入理论转速（RPM，4位小数），互斥选择正转或反转，再点击该轴“启动”；启动后持续运行，直到点击停止。
- “全部启动”按三个轴各自选择的方向和速度启动三轴；软件先配置全部参数，再连续发送三个启动命令。
- 每个轴都有“参与全部启动”开关；未勾选的轴不会响应“全部启动”，但仍可单独启动。
- “全部停止”会取消定时调试，并向0～2轴逐一发送减速停止命令；单轴失败不会阻止其余轴停止。
- 每轴速度、正反转方向和参与全部启动状态在修改时自动保存，下次启动自动恢复。
- 默认按25,000脉冲/圈换算；调试页可为各轴修改每圈脉冲数。控制器脉冲当量固定为1，速度值直接表示脉冲/秒。
- 25,000脉冲/圈时理论速度设置分辨率为0.0024 RPM；显示精度不等同于无编码器反馈的机械精度。
- 三个工作轴均按无限连续旋转轴处理：启动前强制使用PUL/DIR模式并关闭软件限位。
- 调试页只读显示所选轴的控制器脉冲计数器；该数值不参与运动判断、定位或限位。
- 调试页根据控制器报告的轴数列出0～2号可用工作轴。
- 调试页支持输入正整数脉冲进行正向或反向相对运动，并提供正向/反向1脉冲按钮。
- 调试页支持设置速度、加速度、减速度和运行秒数，执行正转或反转定时运行。
- 界面仅保留轴控制、调试和运行日志，不再提供I/O控制、程序运行和安全说明页面。
- 本地配置和运行日志。

## 安全设计

- 软件每次启动默认沿用用户保存的模式；首次安装默认是仿真模式。
- 真机连接不会自动运动，也不会自动写输出。
- 真机运动默认允许，不再设置额外的运动解锁开关；连接前仍需人工确认。
- 调试页只提供按脉冲的相对运动，不提供绝对运动、回原点、位置清零或位置判断入口。
- 启动轴时应用该轴保存的速度和连续旋转参数；参数只应用到当前控制器，不烧录 FLASH。
- 不包含恢复出厂、烧录参数、修改IP、更新固件或删除程序功能。
- 软件急停不能代替硬接线急停和驱动器使能回路。

## 首次使用

1. 先使用控制器配套工具备份原程序和参数。
2. 保持驱动器禁止使能或让机构脱离负载，确认硬件急停可用。
3. 运行软件，保持“仿真模式”，完成界面和动作逻辑测试。
4. 切换到“真机模式”，填写控制器当前实际IP；不要假定默认IP。
5. 核对急停、伺服报警和PUL/DIR接线。
6. 先用调试页的1脉冲或低脉冲数单轴移动，现场确认转向，再逐步增加脉冲或速度。
7. 可逐步测量电机转动360度所需的实际脉冲数。
8. 异常时立即使用硬件急停；软件停止按钮只作为正常停机辅助。

## 开发与构建

需要 Windows、.NET SDK 9.0.306（参见 `global.json`）或兼容的 Visual Studio，以及用于运行应用的 .NET 8 x86 Desktop Runtime。

```powershell
dotnet build "Smc6480Control.slnx" -c Release
dotnet run --project "tests/Smc6480.SelfTests/Smc6480.SelfTests.csproj" -c Release
```

主程序固定编译为 x86。仿真模式无需厂商 DLL。真机模式需要从雷赛的正规渠道取得兼容控制器固件的 32 位 `smc6x.dll`，放到仓库根目录 `vendor/smc6x.dll`（构建时自动复制），或放到 EXE 同目录。仓库已附带经项目所有者确认可分发的原始 x86 DLL（`vendor/smc6x.dll`），构建时自动复制；其他厂商 SDK 资料、本地配置、日志和旧构建产物不上传。详见 [厂商 DLL 说明](vendor/NOTICE.md)。直接使用英文运行包请到 [Releases](https://github.com/xf959211192/Smc6480Control/releases)。

程序入口：

```text
src/Smc6480.App/bin/Release/net8.0-windows/Smc6480Control.exe
```

## 当前验证边界

- 仿真自动化自检覆盖连接身份、三轴正反转、停止、按脉冲移动、最小1脉冲、非法参数、软件急停、停用轴保护和名称映射。
- 已静态核对厂商手册中的函数原型和DLL导出，并确认DLL采用 StdCall。
- 当前软件只轮询三个工作轴的运行状态和脉冲计数器，不读取原点、软限位或到位信号。
- 用户现场测试确认0轴、1轴和2轴均正常工作；当前未使用的3轴已从软件界面和控制流程中移除。
- 当前资料包来源并非已确认的官方SDK，且缺少头文件和厂商示例；真机测试前建议继续寻找完整官方SDK进行交叉核对。


## English

### Overview

SMC6480 Control is a Windows C# WinForms application for a three-axis textile braiding machine. It communicates with the Leadshine SMC6480 controller over Ethernet; the controller sends pulse/direction (PUL/DIR) signals to the motor drives.

### Features

- Simulation and real-controller modes, Ethernet connection, controller identity and running-state display.
- Three working axes: axis 0 (wrapping), axis 1 (feed), and axis 2 (take-up). Axis 3 is excluded from the working controls.
- Independent continuous forward/reverse operation with direct RPM input (four decimal places).
- Group start uses each enabled axis's own speed and direction; each axis can opt out and still be controlled independently. Group stop sends individual deceleration-stop commands and continues if one axis fails.
- Persistent per-axis speed, direction, group participation, and configurable pulses per revolution.
- Default 25,000 pulses/revolution, yielding a theoretical setting increment of 0.0024 RPM at a one-pulse-per-second frequency step. Display precision does **not** imply measured mechanical accuracy.
- Diagnostics for pulse counts, relative pulse movements (including single pulses), and timed rotation with adjustable speed, acceleration and deceleration.
- Local settings and logs. The current interface focuses on axis control, diagnostics and logging.

### Architecture

| Directory | Purpose |
| --- | --- |
| `src/Smc6480.App` | WinForms UI, settings and logging |
| `src/Smc6480.Core` | Motion-controller interface, simulation, conversions and native interop |
| `tests/Smc6480.SelfTests` | Console-based automated simulation tests |

### Build and test

On Windows, install the .NET SDK 9.0.306 (see `global.json`) or a compatible Visual Studio, plus the .NET 8 x86 Desktop Runtime for the application.

```powershell
dotnet build "Smc6480Control.slnx" -c Release
dotnet run --project "tests/Smc6480.SelfTests/Smc6480.SelfTests.csproj" -c Release
```

Application entry point: `src/Smc6480.App/bin/Release/net8.0-windows/Smc6480Control.exe`.

The application targets x86 to match the controller's 32-bit native library. Simulation does not require the vendor library. For hardware use, obtain a compatible 32-bit `smc6x.dll` from Leadshine through an authorized channel. Place it in `vendor/smc6x.dll` before building, or beside the executable. The original x86 DLL is bundled in `vendor/smc6x.dll` with the owner's confirmation of redistribution rights. See [vendor notice](vendor/NOTICE.md). Other vendor SDK files, personal settings, logs and older build output are excluded. A ready-to-run English ZIP is available from [Releases](https://github.com/xf959211192/Smc6480Control/releases).

### Hardware safety and limitations

**Use the simulator first.** This is a research/prototype application, not a certified industrial safety system. Keep hardware emergency-stop and drive-enable interlocks independent of this software. The application is intended for continuous rotary axes; its normal control logic disables software travel limits, so it must not be used unchanged for bounded travel mechanisms. Connecting to the controller alone should not initiate motion; the saved operating mode is restored on launch, and no additional software motion unlock is enforced. Never rely on software stopping as an emergency-stop substitute.

Before initial hardware testing, back up controller parameters, isolate the equipment from loads and keep drives disabled until a qualified operator has checked the wiring and hardware interlocks. Confirm the controller's actual IP and the compatibility of the SDK/firmware. Review directions, limits and configured pulses per revolution independently before operation. Do not operate a machine remotely or unattended.

The original local README reports that axes 0–2 were tested on the machine. That is not a certification or independent verification of the published snapshot. The automated tests use simulation. Native functions have been checked against available reference material, but the provenance of the original SDK archive was not independently confirmed. Position counters are informational, not a closed-loop position feedback or safety-limit system.

### Licensing and third-party components

This repository publishes project source code; no open-source license has been selected by the owner. Third-party hardware libraries, documentation and trademarks remain subject to their respective rights and terms. Obtain hardware dependencies from their authorized provider.
