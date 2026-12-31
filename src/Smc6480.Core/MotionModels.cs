namespace Smc6480.Core;

public enum ControllerOperatingState : byte
{
    Unknown = 0,
    Idle = 1,
    ProgramRunning = 3,
    ManualMoving = 4,
    Paused = 5,
    ProgramEditing = 6,
    Setting = 7,
    Testing = 8,
    ProgramReview = 9,
    UsbOperation = 10,
    Teaching = 11,
    CannotConnect = 50,
}

public sealed record ControllerIdentity(
    byte AxisCount,
    ushort HardwareId,
    ushort SoftwareId,
    uint SoftwareVersion);

/// <summary>
/// 连续旋转轴的运行状态。
/// 脉冲位置仅用于调试显示，不参与运动判断、定位或限位。
/// </summary>
public sealed record AxisSnapshot(
    byte Axis,
    bool IsMoving,
    int PulsePosition);

public sealed record ControllerSnapshot(
    DateTimeOffset Timestamp,
    ControllerOperatingState State,
    bool EmergencyActive,
    uint InputRawMask,
    uint OutputRawMask,
    IReadOnlyList<AxisSnapshot> Axes);

public sealed class AxisSettings
{
    public byte Axis { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>固定为1，使速度值直接表示每秒脉冲数。</summary>
    public uint UnitPulses { get; set; } = 1;

    /// <summary>控制器脉冲频率，单位为脉冲/秒。</summary>
    public uint Speed { get; set; } = 10_000;

    public uint Acceleration { get; set; } = 100_000;

    public uint Deceleration { get; set; } = 100_000;

    public bool PositiveDirection { get; set; } = true;

    public bool EnabledInGroupStart { get; set; } = true;

    /// <summary>用于脉冲频率与理论转速换算，不写入控制器。</summary>
    public uint PulsesPerRevolution { get; set; } = 25_000;

    public AxisSettings Clone() => (AxisSettings)MemberwiseClone();
}

public sealed class ApplicationSettings
{
    public bool SimulationMode { get; set; } = true;

    public string IpAddress { get; set; } = string.Empty;

    public int PollIntervalMilliseconds { get; set; } = 200;

    public List<AxisSettings> Axes { get; set; } = CreateDefaultAxes();

    public static List<AxisSettings> CreateDefaultAxes() =>
    [
        new() { Axis = 0, Name = "Wrapping" },
        new() { Axis = 1, Name = "Feed" },
        new() { Axis = 2, Name = "Take-up" },
    ];
}
