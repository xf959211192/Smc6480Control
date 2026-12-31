namespace Smc6480.Core;

public interface IMotionController : IAsyncDisposable
{
    bool IsConnected { get; }

    bool IsSimulation { get; }

    ControllerIdentity? Identity { get; }

    Task ConnectAsync(string endpoint, CancellationToken cancellationToken = default);

    Task DisconnectAsync(CancellationToken cancellationToken = default);

    Task<ControllerSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default);

    Task ConfigureAxisAsync(AxisSettings settings, CancellationToken cancellationToken = default);

    /// <summary>
    /// 启动指定轴的连续运行。调用后轴会持续输出脉冲，直到调用 StopAxisAsync。
    /// </summary>
    Task StartAxisAsync(byte axis, bool positiveDirection, CancellationToken cancellationToken = default);

    /// <summary>
    /// 执行指定轴的相对脉冲运动。正数为正向，负数为反向；脉冲数不能为0。
    /// </summary>
    Task MovePulsesAsync(byte axis, int pulses, CancellationToken cancellationToken = default);

    Task StopAxisAsync(byte axis, bool immediate, CancellationToken cancellationToken = default);

    Task EmergencyStopAsync(CancellationToken cancellationToken = default);

    Task WriteOutputAsync(ushort outputNumber, bool active, CancellationToken cancellationToken = default);

    Task RunProgramFromRamAsync(string localFilePath, CancellationToken cancellationToken = default);

    Task PauseProgramAsync(CancellationToken cancellationToken = default);

    Task ContinueProgramAsync(CancellationToken cancellationToken = default);

    Task StopProgramAsync(CancellationToken cancellationToken = default);
}
