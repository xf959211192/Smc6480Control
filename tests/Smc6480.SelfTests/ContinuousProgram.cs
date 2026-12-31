using Smc6480.Core;

var tests = new (string Name, Func<Task> Run)[]
{
    ("仿真连接与身份读取", TestConnectAsync),
    ("三轴连续正反转与停止", TestContinuousAxisAsync),
    ("按脉冲移动与自动停止", TestPulseMoveAsync),
    ("最小1脉冲正反向移动", TestSinglePulseAsync),
    ("零脉冲参数保护", TestZeroPulseAsync),
    ("I/O有效电平映射", TestOutputAsync),
    ("软件急停停止全部轴", TestEmergencyStopAsync),
    ("程序暂停继续状态机", TestProgramStateAsync),
    ("非法轴号保护", TestInvalidAxisAsync),
    ("工作轴名称与编号映射", TestAxisNamesAsync),
    ("RPM与脉冲频率精细换算", TestSpeedConversionAsync),
};

var failed = 0;
foreach (var test in tests)
{
    try
    {
        await test.Run();
        Console.WriteLine($"[通过] {test.Name}");
    }
    catch (Exception exception)
    {
        failed++;
        Console.WriteLine($"[失败] {test.Name}: {exception.Message}");
    }
}

Console.WriteLine($"共{tests.Length}项，失败{failed}项。");
return failed == 0 ? 0 : 1;

static async Task TestConnectAsync()
{
    await using var controller = new SimulatedMotionController();
    await controller.ConnectAsync("simulation");
    Assert(controller.IsConnected, "连接状态错误");
    Assert(controller.Identity?.AxisCount == 4, "控制器身份轴数不是4");
    var snapshot = await controller.ReadSnapshotAsync();
    Assert(snapshot.State == ControllerOperatingState.Idle, "初始状态不是空闲");
    Assert(snapshot.Axes.Count == 3, "软件快照不应包含3轴");
}

static async Task TestContinuousAxisAsync()
{
    await using var controller = await CreateControllerAsync();
    for (byte axis = 0; axis < SimulatedMotionController.WorkingAxisCount; axis++)
    {
        var settings = CreateSettings(axis, (uint)(40 + axis));
        await controller.ConfigureAxisAsync(settings);

        await controller.StartAxisAsync(axis, positiveDirection: true);
        var forward = await controller.ReadSnapshotAsync();
        Assert(forward.Axes[axis].IsMoving, $"{axis}轴正转后未显示运行");

        await controller.StopAxisAsync(axis, immediate: false);
        var stopped = await controller.ReadSnapshotAsync();
        Assert(!stopped.Axes[axis].IsMoving, $"{axis}轴停止后仍显示运行");

        await controller.StartAxisAsync(axis, positiveDirection: false);
        var reverse = await controller.ReadSnapshotAsync();
        Assert(reverse.Axes[axis].IsMoving, $"{axis}轴反转后未显示运行");

        await controller.StopAxisAsync(axis, immediate: true);
        stopped = await controller.ReadSnapshotAsync();
        Assert(!stopped.Axes[axis].IsMoving, $"{axis}轴立即停止后仍显示运行");
    }
}

static async Task TestOutputAsync()
{
    await using var controller = await CreateControllerAsync();
    await controller.WriteOutputAsync(3, active: true);
    var active = await controller.ReadSnapshotAsync();
    Assert((active.OutputRawMask & (1u << 2)) == 0, "输出有效时原始位应为0");

    await controller.WriteOutputAsync(3, active: false);
    var inactive = await controller.ReadSnapshotAsync();
    Assert((inactive.OutputRawMask & (1u << 2)) != 0, "输出无效时原始位应为1");
}

static async Task TestPulseMoveAsync()
{
    await using var controller = await CreateControllerAsync();
    await controller.ConfigureAxisAsync(CreateSettings(0, 100));
    await controller.MovePulsesAsync(0, 100);
    Assert((await controller.ReadSnapshotAsync()).Axes[0].IsMoving, "按脉冲移动启动后未显示运行");
    await Task.Delay(100);
    var completed = await controller.ReadSnapshotAsync();
    Assert(!completed.Axes[0].IsMoving, "有限脉冲运动没有自动停止");
    Assert(completed.Axes[0].PulsePosition == 100, "有限脉冲运动完成后的计数器不是100");
}

static async Task TestSinglePulseAsync()
{
    await using var controller = await CreateControllerAsync();
    await controller.ConfigureAxisAsync(CreateSettings(1, 10));
    await controller.MovePulsesAsync(1, 1);
    await Task.Delay(50);
    Assert(!(await controller.ReadSnapshotAsync()).Axes[1].IsMoving, "正向1脉冲没有完成");
    await controller.MovePulsesAsync(1, -1);
    await Task.Delay(50);
    var completed = await controller.ReadSnapshotAsync();
    Assert(!completed.Axes[1].IsMoving, "反向1脉冲没有完成");
    Assert(completed.Axes[1].PulsePosition == 0, "正反各1脉冲后计数器没有回到0");
}

static async Task TestZeroPulseAsync()
{
    await using var controller = await CreateControllerAsync();
    await controller.ConfigureAxisAsync(CreateSettings(2, 10));
    var thrown = false;
    try
    {
        await controller.MovePulsesAsync(2, 0);
    }
    catch (ArgumentOutOfRangeException)
    {
        thrown = true;
    }

    Assert(thrown, "零脉冲参数没有被拒绝");
}

static async Task TestEmergencyStopAsync()
{
    await using var controller = await CreateControllerAsync();
    for (byte axis = 0; axis < SimulatedMotionController.WorkingAxisCount; axis++)
    {
        await controller.ConfigureAxisAsync(CreateSettings(axis, 20));
        await controller.StartAxisAsync(axis, positiveDirection: true);
    }

    await controller.EmergencyStopAsync();
    var snapshot = await controller.ReadSnapshotAsync();
    Assert(snapshot.Axes.All(axis => !axis.IsMoving), "软件急停后仍有轴在运行");
    Assert(snapshot.State == ControllerOperatingState.Idle, "软件急停后控制器状态不是空闲");
}

static async Task TestProgramStateAsync()
{
    var programPath = Path.Combine(Path.GetTempPath(), "smc6480-selftest.nc");
    await File.WriteAllTextAsync(programPath, "M30");
    try
    {
        await using var controller = await CreateControllerAsync();
        await controller.RunProgramFromRamAsync(programPath);
        Assert((await controller.ReadSnapshotAsync()).State == ControllerOperatingState.ProgramRunning, "程序未进入运行状态");

        await controller.PauseProgramAsync();
        Assert((await controller.ReadSnapshotAsync()).State == ControllerOperatingState.Paused, "程序未进入暂停状态");

        await controller.ContinueProgramAsync();
        Assert((await controller.ReadSnapshotAsync()).State == ControllerOperatingState.ProgramRunning, "程序未继续运行");

        await controller.StopProgramAsync();
        Assert((await controller.ReadSnapshotAsync()).State == ControllerOperatingState.Idle, "程序未停止");
    }
    finally
    {
        File.Delete(programPath);
    }
}

static async Task TestInvalidAxisAsync()
{
    await using var controller = await CreateControllerAsync();
    var thrown = false;
    try
    {
        await controller.StartAxisAsync(3, positiveDirection: true);
    }
    catch (ArgumentOutOfRangeException)
    {
        thrown = true;
    }

    Assert(thrown, "已停用的3轴没有被拒绝");
}

static Task TestAxisNamesAsync()
{
    var axes = ApplicationSettings.CreateDefaultAxes();
    Assert(axes.Count == 3, "默认工作轴数量不是3");
    Assert(axes[0].Axis == 0 && axes[0].Name == "包缠轴", "0轴名称或编号错误");
    Assert(axes[1].Axis == 1 && axes[1].Name == "送砂轴", "1轴名称或编号错误");
    Assert(axes[2].Axis == 2 && axes[2].Name == "卷砂轴", "2轴名称或编号错误");
    Assert(axes.All(axis => axis.PositiveDirection), "默认运行方向应为正转");
    Assert(axes.All(axis => axis.EnabledInGroupStart), "默认应全部参与全部启动");
    return Task.CompletedTask;
}

static Task TestSpeedConversionAsync()
{
    const uint pulsesPerRevolution = 25_000;
    Assert(MotionConversions.RpmToPulseFrequency(12.0000m, pulsesPerRevolution) == 5_000,
        "12 RPM没有换算成5000脉冲/秒");
    Assert(MotionConversions.PulseFrequencyToRpm(5_000, pulsesPerRevolution) == 12.0000m,
        "5000脉冲/秒没有换算成12 RPM");
    Assert(MotionConversions.PulseFrequencyToRpm(1, pulsesPerRevolution) == 0.0024m,
        "最小1脉冲/秒没有得到0.0024 RPM分辨率");
    return Task.CompletedTask;
}

static async Task<SimulatedMotionController> CreateControllerAsync()
{
    var controller = new SimulatedMotionController();
    await controller.ConnectAsync("simulation");
    return controller;
}

static AxisSettings CreateSettings(byte axis, uint speed) => new()
{
    Axis = axis,
    Name = $"测试{axis}轴",
    UnitPulses = 1000,
    Speed = speed,
    Acceleration = 100,
    Deceleration = 100,
};

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}
