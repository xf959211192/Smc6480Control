#if false
using Smc6480.Core;

var tests = new (string Name, Func<Task> Run)[]
{
    ("仿真连接与身份读取", TestConnectAsync),
    ("相对定位与停止", TestRelativeMoveAsync),
    ("按方向点动", TestJogAsync),
    ("I/O有效电平映射", TestOutputAsync),
    ("程序暂停继续状态机", TestProgramStateAsync),
    ("非法轴号保护", TestInvalidAxisAsync),
    ("三个工作轴逐轴往返与参数恢复", TestAllAxesRoundTripAsync),
    ("逐轴测试取消与立即停止", TestAxisTestCancellationAsync),
    ("逐轴测试参数边界", TestAxisTestValidationAsync),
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
    Assert(controller.Identity?.AxisCount == 4, "轴数不是4");
    var snapshot = await controller.ReadSnapshotAsync();
    Assert(snapshot.State == ControllerOperatingState.Idle, "初始状态不是空闲");
    Assert(snapshot.Axes.Count == 4, "快照轴数错误");
}

static async Task TestRelativeMoveAsync()
{
    await using var controller = await CreateControllerAsync();
    var settings = CreateSettings(speed: 200);
    await controller.ConfigureAxisAsync(settings);
    await controller.MoveAsync(0, 10, absolute: false);
    await Task.Delay(120);
    var snapshot = await controller.ReadSnapshotAsync();
    var axis = snapshot.Axes[0];
    Assert(Math.Abs(axis.Position - 10) < 0.01, $"目标位置错误：{axis.Position}");
    Assert(!axis.IsMoving, "到达目标后仍显示运动");
}

static async Task TestJogAsync()
{
    await using var controller = await CreateControllerAsync();
    await controller.ConfigureAxisAsync(CreateSettings(speed: 50));
    await controller.JogAsync(0, positiveDirection: true);
    await Task.Delay(80);
    var moving = await controller.ReadSnapshotAsync();
    Assert(moving.Axes[0].Position > 0, "正向点动位置没有增加");
    Assert(moving.Axes[0].IsMoving, "点动中未显示运动");
    await controller.StopAxisAsync(0, immediate: false);
    var stopped = await controller.ReadSnapshotAsync();
    Assert(!stopped.Axes[0].IsMoving, "停止命令未生效");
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
        await controller.JogAsync(4, positiveDirection: true);
    }
    catch (ArgumentOutOfRangeException)
    {
        thrown = true;
    }

    Assert(thrown, "非法轴号没有被拒绝");
}

static async Task TestAllAxesRoundTripAsync()
{
    await using var controller = await CreateControllerAsync();
    var runner = new AxisTestRunner();

    for (byte axis = 0; axis < 3; axis++)
    {
        var original = CreateSettings(speed: (uint)(40 + axis));
        original.Axis = axis;
        original.Acceleration = (uint)(110 + axis);
        original.Deceleration = (uint)(120 + axis);
        await controller.ConfigureAxisAsync(original);

        var result = await runner.RunAsync(
            controller,
            CreateAxisTestPlan(axis, cycles: 2));

        Assert(result.CompletedCycles == 2, $"{axis}轴完成次数错误");
        Assert(Math.Abs(result.FinalPosition - result.InitialPosition) < 0.001, $"{axis}轴没有返回起点");
        Assert(result.FinalPulses == result.InitialPulses, $"{axis}轴脉冲没有回到起点");

        var restored = await controller.ReadAxisMotionProfileAsync(axis);
        Assert(restored.Speed == original.Speed, $"{axis}轴速度没有恢复");
        Assert(restored.Acceleration == original.Acceleration, $"{axis}轴加速度没有恢复");
        Assert(restored.Deceleration == original.Deceleration, $"{axis}轴减速度没有恢复");
    }
}

static async Task TestAxisTestCancellationAsync()
{
    await using var controller = await CreateControllerAsync();
    var original = CreateSettings(speed: 25);
    original.Acceleration = 120;
    original.Deceleration = 130;
    await controller.ConfigureAxisAsync(original);

    using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(120));
    var cancelled = false;
    try
    {
        await new AxisTestRunner().RunAsync(
            controller,
            CreateAxisTestPlan(0, travel: 10, speed: 1, timeoutSeconds: 20),
            cancellationToken: cancellation.Token);
    }
    catch (OperationCanceledException)
    {
        cancelled = true;
    }

    Assert(cancelled, "取消信号没有结束逐轴测试");
    Assert(!(await controller.ReadSnapshotAsync()).Axes[0].IsMoving, "取消后轴仍在运动");
    var restored = await controller.ReadAxisMotionProfileAsync(0);
    Assert(restored.Speed == original.Speed, "取消后速度没有恢复");
    Assert(restored.Acceleration == original.Acceleration, "取消后加速度没有恢复");
    Assert(restored.Deceleration == original.Deceleration, "取消后减速度没有恢复");
}

static async Task TestAxisTestValidationAsync()
{
    await using var controller = await CreateControllerAsync();
    var distanceRejected = false;
    try
    {
        await new AxisTestRunner().RunAsync(
            controller,
            CreateAxisTestPlan(0, travel: 10.001));
    }
    catch (ArgumentOutOfRangeException)
    {
        distanceRejected = true;
    }

    Assert(distanceRejected, "超出安全距离的测试计划没有被拒绝");

    var timeoutRejected = false;
    try
    {
        await new AxisTestRunner().RunAsync(
            controller,
            CreateAxisTestPlan(0, travel: 10, speed: 1, timeoutSeconds: 10));
    }
    catch (ArgumentOutOfRangeException)
    {
        timeoutRejected = true;
    }

    Assert(timeoutRejected, "运行时间贴近超时值的测试计划没有在运动前被拒绝");
}

static async Task<SimulatedMotionController> CreateControllerAsync()
{
    var controller = new SimulatedMotionController();
    await controller.ConnectAsync("simulation");
    return controller;
}

static AxisSettings CreateSettings(uint speed) => new()
{
    Axis = 0,
    Name = "测试轴",
    UnitPulses = 1000,
    Speed = speed,
    Acceleration = 100,
    Deceleration = 100,
};

static AxisTestPlan CreateAxisTestPlan(
    byte axis,
    double travel = 0.1,
    uint speed = 10,
    int cycles = 1,
    int timeoutSeconds = 2) =>
    new(
        axis,
        travel,
        PositiveDirection: true,
        speed,
        Acceleration: 20,
        Deceleration: 20,
        cycles,
        Dwell: TimeSpan.Zero,
        MoveTimeout: TimeSpan.FromSeconds(timeoutSeconds));

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}
#endif
