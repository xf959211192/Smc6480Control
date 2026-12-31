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
            throw new ArgumentException("请输入控制器当前实际IP地址。", nameof(endpoint));
        }

        if (Environment.Is64BitProcess)
        {
            throw new PlatformNotSupportedException(
                "smc6x.dll是32位组件，请将程序编译并运行在x86平台。");
        }

        await ExecuteExclusiveAsync(() =>
        {
            if (IsConnected)
            {
                throw new InvalidOperationException("控制器已经连接。");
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
                    "找不到smc6x.dll，请确认它与程序EXE位于同一目录。", exception);
            }
            catch (BadImageFormatException exception)
            {
                throw new InvalidOperationException(
                    "smc6x.dll位数不匹配，请使用x86版本程序。", exception);
            }

            EnsureSuccess(result, "连接控制器");
            if (handle == IntPtr.Zero)
            {
                throw new InvalidOperationException("控制器返回了空连接句柄。");
            }

            _handle = handle;
            try
            {
                EnsureSuccess(SmcNativeMethods.SMCSetTimeOut(_handle, 1000), "设置通信超时");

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
            EnsureSuccess(SmcNativeMethods.SMCClose(handle), "断开控制器");
        }, cancellationToken);
    }

    public Task<ControllerSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
        {
            var handle = RequireHandle();
            EnsureSuccess(SmcNativeMethods.SMCGetState(handle, out var state), "读取控制器状态");
            EnsureSuccess(SmcNativeMethods.SMCReadEMGState(handle, out var emergencyState), "读取急停状态");
            EnsureSuccess(SmcNativeMethods.SMCReadInPort(handle, out var inputs), "读取输入口");
            EnsureSuccess(SmcNativeMethods.SMCReadOutPort(handle, out var outputs), "读取输出口");

            var axes = new List<AxisSnapshot>(Math.Min(_axisCount, WorkingAxisCount));
            for (byte axis = 0; axis < Math.Min(_axisCount, WorkingAxisCount); axis++)
            {
                EnsureSuccess(SmcNativeMethods.SMCCheckDown(handle, axis, out var stopped), $"读取{axis}轴运动状态");
                EnsureSuccess(SmcNativeMethods.SMCGetPositionPulses(handle, axis, out var pulsePosition), $"读取{axis}轴脉冲计数器");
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
            EnsureSuccess(SmcNativeMethods.SMCSetUnitPulses(handle, settings.Axis, settings.UnitPulses), "设置脉冲当量");
            EnsureSuccess(SmcNativeMethods.SMCSetLocateSpeed(handle, settings.Axis, settings.Speed), "设置定位速度");
            EnsureSuccess(SmcNativeMethods.SMCSetLocateAcceleration(handle, settings.Axis, settings.Acceleration), "设置加速度");
            EnsureSuccess(SmcNativeMethods.SMCSetLocateDeceleration(handle, settings.Axis, settings.Deceleration), "设置减速度");
        }, cancellationToken);

    public Task StartAxisAsync(byte axis, bool positiveDirection, CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
        {
            ValidateAxis(axis);
            EnsureSuccess(
                SmcNativeMethods.SMCVMove(RequireHandle(), axis, positiveDirection ? (byte)1 : (byte)0),
                $"启动{axis}轴{(positiveDirection ? "正转" : "反转")}");
        }, cancellationToken);

    public Task MovePulsesAsync(byte axis, int pulses, CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
        {
            ValidateAxis(axis);
            if (pulses == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(pulses), "脉冲数不能为0。请至少输入1个脉冲。");
            }

            // bIfAbs=0 表示相对运动，避免依赖控制器中的位置计数。
            EnsureSuccess(
                SmcNativeMethods.SMCPMovePluses(RequireHandle(), axis, pulses, ifAbsolute: 0),
                $"{axis}轴相对脉冲运动{pulses}");
        }, cancellationToken);

    public Task StopAxisAsync(byte axis, bool immediate, CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
        {
            ValidateAxis(axis);
            var handle = RequireHandle();
            var result = immediate
                ? SmcNativeMethods.SMCImdStop(handle, axis)
                : SmcNativeMethods.SMCDecelStop(handle, axis);
            EnsureSuccess(result, immediate ? "立即停止轴" : "减速停止轴");
        }, cancellationToken);

    public Task EmergencyStopAsync(CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
            EnsureSuccess(SmcNativeMethods.SMCEmgStop(RequireHandle()), "软件急停"), cancellationToken);

    public Task WriteOutputAsync(ushort outputNumber, bool active, CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
        {
            if (outputNumber is < 1 or > 24)
            {
                throw new ArgumentOutOfRangeException(nameof(outputNumber), "输出编号必须在1到24之间。");
            }

            // 厂商定义：0为有效，1为无效。
            EnsureSuccess(
                SmcNativeMethods.SMCWriteOutBit(RequireHandle(), outputNumber, active ? (byte)0 : (byte)1),
                $"写输出{outputNumber}");
        }, cancellationToken);

    public Task RunProgramFromRamAsync(string localFilePath, CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
        {
            if (!File.Exists(localFilePath))
            {
                throw new FileNotFoundException("没有找到待运行的程序文件。", localFilePath);
            }

            // 老DLL使用ANSI路径。先复制到纯ASCII临时路径，避免中文路径导致无法打开文件。
            var stagingDirectory = Path.Combine(Path.GetTempPath(), "Smc6480Control", "staging");
            Directory.CreateDirectory(stagingDirectory);
            var stagedFile = Path.Combine(stagingDirectory, "program.nc");
            File.Copy(localFilePath, stagedFile, overwrite: true);

            EnsureSuccess(
                SmcNativeMethods.SMCDownProgramToRamAndRun(RequireHandle(), stagedFile),
                "下载到RAM并运行程序");
        }, cancellationToken);

    public Task PauseProgramAsync(CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
            EnsureSuccess(SmcNativeMethods.SMCPause(RequireHandle()), "暂停程序"), cancellationToken);

    public Task ContinueProgramAsync(CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
            EnsureSuccess(SmcNativeMethods.SMCContinueRun(RequireHandle()), "继续程序"), cancellationToken);

    public Task StopProgramAsync(CancellationToken cancellationToken = default) =>
        ExecuteExclusiveAsync(() =>
            EnsureSuccess(SmcNativeMethods.SMCStop(RequireHandle()), "停止程序"), cancellationToken);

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
            : throw new InvalidOperationException("控制器尚未连接。");
    }

    private void ValidateAxis(byte axis)
    {
        if (axis >= WorkingAxisCount || axis >= _axisCount)
        {
            throw new ArgumentOutOfRangeException(nameof(axis), "软件只开放0到2轴。");
        }
    }

    private static void ValidateSettings(AxisSettings settings)
    {
        if (settings.UnitPulses == 0 || settings.Speed == 0 ||
            settings.Acceleration == 0 || settings.Deceleration == 0)
        {
            throw new ArgumentException("脉冲当量、速度、加速度和减速度必须大于0。", nameof(settings));
        }

    }

    private static bool IsSignalActive(byte rawState) => rawState == 0;

    private static void ConfigureContinuousAxis(IntPtr handle, byte axis)
    {
        var hardwareAxis = axis + 1;
        SetControllerParameter(handle, $"PulseSet{hardwareAxis}", "0", "设置脉冲加方向模式");
        SetControllerParameter(handle, $"IfSoftLimit{hardwareAxis}", "0", "关闭连续旋转轴软件限位");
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
