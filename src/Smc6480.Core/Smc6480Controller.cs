using System.Net;
using System.Text;

namespace Smc6480.Core;

public sealed class Smc6480Controller : IMotionController
{
    private const byte WorkingAxisCount = 3;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private IntPtr _handle;
    private byte _axisCount = 4;
    private bool _disposed;

    public bool IsConnected => _handle != IntPtr.Zero;

    public bool IsSimulation => false;

    public ControllerIdentity? Identity { get; private set; }

    public async Task ConnectAsync(string endpoint, CancellationToken cancellationToken = default)
    {
        if (!IPAddress.TryParse(endpoint, out _))
        {
            throw new ArgumentException("Enter the controller's actual IP address.", nameof(endpoint));
        }

        if (Environment.Is64BitProcess)
        {
            throw new PlatformNotSupportedException(
                "smc6x.dll is 32-bit. Run the x86 version of this application.");
        }

        await ExecuteExclusiveAsync(() =>
        {
            if (IsConnected)
            {
                throw new InvalidOperationException("The controller is already connected.");
            }

            int result;
            IntPtr handle;
            try
            {
                result = SmcNativeMethods.SMCOpenEth(endpoint, out handle);
            }
            catch (DllNotFoundException exception)
            {
                throw new InvalidOperationException(
                    "Could not load smc6x.dll. Obtain the matching 32-bit Leadshine library and place it next to the EXE. If it is already there, check its native dependencies.", exception);
            }
            catch (BadImageFormatException exception)
            {
                throw new InvalidOperationException(
                    "smc6x.dll architecture mismatch. Use a compatible 32-bit DLL and x86 application.", exception);
            }

            EnsureSuccess(result, "Connect controller");
            if (handle == IntPtr.Zero)
            {
                throw new InvalidOperationException("The controller returned an empty handle.");
            }

            _handle = handle;
            try
            {
                EnsureSuccess(SmcNativeMethods.SMCSetTimeOut(_handle, 1000), "Set communication timeout");

                var reportedAxisCount = SmcNativeMethods.SMCGetAxises(_handle);
                _axisCount = reportedAxisCount is >= 1 and <= 4 ? reportedAxisCount : (byte)4;

                _ = SmcNativeMethods.SMCGetHardwareId(_handle, out var hardwareId);
                _ = SmcNativeMethods.SMCGetSoftwareId(_handle, out var softwareId);
                _ = SmcNativeMethods.SMCGetSoftwareVersion(_handle, out var softwareVersion);
                Identity = new ControllerIdentity(_axisCount, hardwareId, softwareId, softwareVersion);
            }
            catch
            {
                _ = SmcNativeMethods.SMCClose(_handle);
                _handle = IntPtr.Zero;
                Identity = null;
                throw;
            }
        }, cancellationToken);
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteExclusiveAsync(() =>
        {
            if (!IsConnected)
            {
                return;
            }

            var handle = _handle;
            _handle = IntPtr.Zero;
            Identity = null;
            EnsureSuccess(SmcNativeMethods.SMCClose(handle), "Disconnect controller");
        }, cancellationToken);
    }

    public Task<ControllerSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
        {
            var handle = RequireHandle();
            EnsureSuccess(SmcNativeMethods.SMCGetState(handle, out var state), "Read controller status");
            EnsureSuccess(SmcNativeMethods.SMCReadEMGState(handle, out var emergencyState), "Read emergency-stop status");
            EnsureSuccess(SmcNativeMethods.SMCReadInPort(handle, out var inputs), "Read input ports");
            EnsureSuccess(SmcNativeMethods.SMCReadOutPort(handle, out var outputs), "Read output ports");

            var axes = new List<AxisSnapshot>(Math.Min(_axisCount, WorkingAxisCount));
            for (byte axis = 0; axis < Math.Min(_axisCount, WorkingAxisCount); axis++)
            {
                EnsureSuccess(SmcNativeMethods.SMCCheckDown(handle, axis, out var stopped), $"Read motion state for axis {axis}");
                EnsureSuccess(SmcNativeMethods.SMCGetPositionPulses(handle, axis, out var pulsePosition), $"Read pulse counter for axis {axis}");
                axes.Add(new AxisSnapshot(axis, stopped == 0, pulsePosition));
            }

            return new ControllerSnapshot(
                DateTimeOffset.Now,
                Enum.IsDefined(typeof(ControllerOperatingState), state)
                    ? (ControllerOperatingState)state
                    : ControllerOperatingState.Unknown,
                IsSignalActive(emergencyState),
                inputs,
                outputs,
                axes);
        }, cancellationToken);

    public Task ConfigureAxisAsync(AxisSettings settings, CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(settings);
            ValidateAxis(settings.Axis);
            ValidateSettings(settings);

            var handle = RequireHandle();
            ConfigureContinuousAxis(handle, settings.Axis);
            EnsureSuccess(SmcNativeMethods.SMCSetUnitPulses(handle, settings.Axis, settings.UnitPulses), "Set pulse equivalent");
            EnsureSuccess(SmcNativeMethods.SMCSetLocateSpeed(handle, settings.Axis, settings.Speed), "Set positioning speed");
            EnsureSuccess(SmcNativeMethods.SMCSetLocateAcceleration(handle, settings.Axis, settings.Acceleration), "Set acceleration");
            EnsureSuccess(SmcNativeMethods.SMCSetLocateDeceleration(handle, settings.Axis, settings.Deceleration), "Set deceleration");
        }, cancellationToken);

    public Task StartAxisAsync(byte axis, bool positiveDirection, CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
        {
            ValidateAxis(axis);
            EnsureSuccess(
                SmcNativeMethods.SMCVMove(RequireHandle(), axis, positiveDirection ? (byte)1 : (byte)0),
                $"Start axis {axis} {(positiveDirection ? "forward" : "reverse")}");
        }, cancellationToken);

    public Task MovePulsesAsync(byte axis, int pulses, CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
        {
            ValidateAxis(axis);
            if (pulses == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(pulses), "Pulse count cannot be zero. Enter at least one pulse.");
            }

            // bIfAbs=0 表示相对运动，避免依赖控制器中的位置计数。
            EnsureSuccess(
                SmcNativeMethods.SMCPMovePluses(RequireHandle(), axis, pulses, ifAbsolute: 0),
                $"Axis {axis} relative movement: {pulses} pulses");
        }, cancellationToken);

    public Task StopAxisAsync(byte axis, bool immediate, CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
        {
            ValidateAxis(axis);
            var handle = RequireHandle();
            var result = immediate
                ? SmcNativeMethods.SMCImdStop(handle, axis)
                : SmcNativeMethods.SMCDecelStop(handle, axis);
            EnsureSuccess(result, immediate ? "Immediate axis stop" : "Decelerated axis stop");
        }, cancellationToken);

    public Task EmergencyStopAsync(CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
            EnsureSuccess(SmcNativeMethods.SMCEmgStop(RequireHandle()), "Software emergency stop"), cancellationToken);

    public Task WriteOutputAsync(ushort outputNumber, bool active, CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
        {
            if (outputNumber is < 1 or > 24)
            {
                throw new ArgumentOutOfRangeException(nameof(outputNumber), "Output number must be between 1 and 24.");
            }

            // 厂商定义：0为有效，1为无效。
            EnsureSuccess(
                SmcNativeMethods.SMCWriteOutBit(RequireHandle(), outputNumber, active ? (byte)0 : (byte)1),
                $"Write output {outputNumber}");
        }, cancellationToken);

    public Task RunProgramFromRamAsync(string localFilePath, CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
        {
            if (!File.Exists(localFilePath))
            {
                throw new FileNotFoundException("Program file not found.", localFilePath);
            }

            // 老DLL使用ANSI路径。先复制到纯ASCII临时路径，避免中文路径导致无法打开文件。
            var stagingDirectory = Path.Combine(Path.GetTempPath(), "Smc6480Control", "staging");
            Directory.CreateDirectory(stagingDirectory);
            var stagedFile = Path.Combine(stagingDirectory, "program.nc");
            File.Copy(localFilePath, stagedFile, overwrite: true);

            EnsureSuccess(
                SmcNativeMethods.SMCDownProgramToRamAndRun(RequireHandle(), stagedFile),
                "Download to RAM and run program");
        }, cancellationToken);

    public Task PauseProgramAsync(CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
            EnsureSuccess(SmcNativeMethods.SMCPause(RequireHandle()), "Pause program"), cancellationToken);

    public Task ContinueProgramAsync(CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
            EnsureSuccess(SmcNativeMethods.SMCContinueRun(RequireHandle()), "Resume program"), cancellationToken);

    public Task StopProgramAsync(CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
            EnsureSuccess(SmcNativeMethods.SMCStop(RequireHandle()), "Stop program"), cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await DisconnectAsync();
        }
        finally
        {
            _disposed = true;
            _gate.Dispose();
        }
    }

    private IntPtr RequireHandle()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _handle != IntPtr.Zero
            ? _handle
            : throw new InvalidOperationException("Controller is not connected.");
    }

    private void ValidateAxis(byte axis)
    {
        if (axis >= WorkingAxisCount || axis >= _axisCount)
        {
            throw new ArgumentOutOfRangeException(nameof(axis), "Only axes 0 through 2 are available.");
        }
    }

    private static void ValidateSettings(AxisSettings settings)
    {
        if (settings.UnitPulses == 0 || settings.Speed == 0 ||
            settings.Acceleration == 0 || settings.Deceleration == 0)
        {
            throw new ArgumentException("Pulse equivalent, speed, acceleration, and deceleration must be greater than zero.", nameof(settings));
        }

    }

    private static bool IsSignalActive(byte rawState) => rawState == 0;

    private static void ConfigureContinuousAxis(IntPtr handle, byte axis)
    {
        var hardwareAxis = axis + 1;
        SetControllerParameter(handle, $"PulseSet{hardwareAxis}", "0", "Set pulse/direction mode");
        SetControllerParameter(handle, $"IfSoftLimit{hardwareAxis}", "0", "Disable software travel limits for continuous rotation");
    }

    private static void SetControllerParameter(IntPtr handle, string name, string value, string operation)
    {
        var response = new StringBuilder(64);
        EnsureSuccess(
            SmcNativeMethods.SMCCommand(handle, $"{name}={value}", response, (uint)response.Capacity),
            operation);
    }

    private static void EnsureSuccess(int returnCode, string operation)
    {
        if (returnCode != 0)
        {
            throw new MotionControllerException(operation, returnCode, SmcErrorCodes.Describe(returnCode));
        }
    }

    private async Task ExecuteExclusiveAsync(Action action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await Task.Run(action, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<T> ExecuteExclusiveAsync<T>(Func<T> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await Task.Run(action, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }
}
