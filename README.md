# SMC6480 Control — English Edition

[Chinese edition / 中文版](https://github.com/xf959211192/Smc6480Control/tree/main) · [Downloads](https://github.com/xf959211192/Smc6480Control/releases)

## Quick start (Windows)

1. Download the English Windows x86 ZIP from Releases and extract the **entire** archive into a folder.
2. Run `Smc6480Control.exe`. The self-contained package includes .NET and starts in Simulation mode; no vendor DLL is needed for simulation.
3. The full release ZIP contains the matching original 32-bit `smc6x.dll` next to the executable. Verify controller/firmware compatibility before selecting Hardware mode.
4. For SDK assistance, see [Leadshine technical support](https://www.leadshine.com/support.html). The original vendor DLL is included unchanged with the repository owner's confirmation of redistribution rights; see [vendor notice](vendor/NOTICE.md). Hardware testing must be performed by qualified operators at the machine.

The English edition keeps settings in a separate local profile from the Chinese edition.

## Overview and features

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

The published ZIP is self-contained; when developing from source, use the SDK above. The application targets x86 to match the controller's 32-bit native library. Simulation does not require the vendor library. For hardware use, obtain a compatible 32-bit `smc6x.dll` from Leadshine through an authorized channel. Place it in `vendor/smc6x.dll` before building, or beside the executable. The original DLL is included in `vendor/smc6x.dll`; other vendor SDK files are excluded. See [vendor notice](vendor/NOTICE.md). Local settings, logs and old build outputs are excluded too.

### Hardware safety and limitations

**Use the simulator first.** This is a research/prototype application, not a certified industrial safety system. Keep hardware emergency-stop and drive-enable interlocks independent of this software. The application is intended for continuous rotary axes; its normal control logic disables software travel limits, so it must not be used unchanged for bounded travel mechanisms. Connecting to the controller alone should not initiate motion; the saved operating mode is restored on launch, and no additional software motion unlock is enforced. Never rely on software stopping as an emergency-stop substitute.

Before initial hardware testing, back up controller parameters, isolate the equipment from loads and keep drives disabled until a qualified operator has checked the wiring and hardware interlocks. Confirm the controller's actual IP and the compatibility of the SDK/firmware. Review directions, limits and configured pulses per revolution independently before operation. Do not operate a machine remotely or unattended.

The original local README reports that axes 0–2 were tested on the machine. That is not a certification or independent verification of the published snapshot. The automated tests use simulation. Native functions have been checked against available reference material, but the provenance of the original SDK archive was not independently confirmed. Position counters are informational, not a closed-loop position feedback or safety-limit system.

### Licensing and third-party components

This repository publishes project source code; no open-source license has been selected by the owner. Third-party hardware libraries, documentation and trademarks remain subject to their respective rights and terms. Obtain hardware dependencies from their authorized provider.

## Build a self-contained Windows x86 package

```powershell
dotnet publish src/Smc6480.App/Smc6480.App.csproj -c Release -r win-x86 --self-contained true -o publish/english-win-x86
```

Keep all published files together; the executable alone is not the ZIP package. The bundled original vendor DLL is copied automatically into the publish directory; its copyright and file checksum are documented in `vendor/NOTICE.md`.
