using Smc6480.Core;

var tests = new (string Name, Func<Task> Run)[]
{
    ("Simulation connection and identity", TestConnectAsync),
    ("Three-axis continuous forward/reverse and stop", TestContinuousAxisAsync),
    ("Relative pulse move and automatic stop", TestPulseMoveAsync),
    ("Single-pulse forward/reverse movement", TestSinglePulseAsync),
    ("Zero-pulse validation", TestZeroPulseAsync),
    ("I/O active-level mapping", TestOutputAsync),
    ("Software emergency stop", TestEmergencyStopAsync),
    ("Program pause/resume state machine", TestProgramStateAsync),
    ("Invalid axis validation", TestInvalidAxisAsync),
    ("Working axis names and IDs", TestAxisNamesAsync),
    ("RPM and pulse-frequency conversions", TestSpeedConversionAsync),
};

var failed = 0;
foreach (var test in tests)
{
    try
    {
        await test.Run();
        Console.WriteLine($"[PASS] {test.Name}");
    }
    catch (Exception exception)
    {
        failed++;
        Console.WriteLine($"[FAIL] {test.Name}: {exception.Message}");
    }
}

Console.WriteLine($"{tests.Length} tests, {failed} failed.");
return failed == 0 ? 0 : 1;

static async Task TestConnectAsync()
{
    await using var controller = new SimulatedMotionController();
    await controller.ConnectAsync("simulation");
    Assert(controller.IsConnected, "Incorrect connection state");
    Assert(controller.Identity?.AxisCount == 4, "Controller does not report four axes");
    var snapshot = await controller.ReadSnapshotAsync();
    Assert(snapshot.State == ControllerOperatingState.Idle, "Initial state is not idle");
    Assert(snapshot.Axes.Count == 3, "Snapshot should exclude axis 3");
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
        Assert(forward.Axes[axis].IsMoving, $"Axis {axis} not moving forward");

        await controller.StopAxisAsync(axis, immediate: false);
        var stopped = await controller.ReadSnapshotAsync();
        Assert(!stopped.Axes[axis].IsMoving, $"Axis {axis} still moving after stop");

        await controller.StartAxisAsync(axis, positiveDirection: false);
        var reverse = await controller.ReadSnapshotAsync();
        Assert(reverse.Axes[axis].IsMoving, $"Axis {axis} not moving in reverse");

        await controller.StopAxisAsync(axis, immediate: true);
        stopped = await controller.ReadSnapshotAsync();
        Assert(!stopped.Axes[axis].IsMoving, $"Axis {axis} still moving after immediate stop");
    }
}

static async Task TestOutputAsync()
{
    await using var controller = await CreateControllerAsync();
    await controller.WriteOutputAsync(3, active: true);
    var active = await controller.ReadSnapshotAsync();
    Assert((active.OutputRawMask & (1u << 2)) == 0, "Active output raw bit should be zero");

    await controller.WriteOutputAsync(3, active: false);
    var inactive = await controller.ReadSnapshotAsync();
    Assert((inactive.OutputRawMask & (1u << 2)) != 0, "Inactive output raw bit should be one");
}

static async Task TestPulseMoveAsync()
{
    await using var controller = await CreateControllerAsync();
    await controller.ConfigureAxisAsync(CreateSettings(0, 100));
    await controller.MovePulsesAsync(0, 100);
    Assert((await controller.ReadSnapshotAsync()).Axes[0].IsMoving, "Pulse move did not start");
    await Task.Delay(100);
    var completed = await controller.ReadSnapshotAsync();
    Assert(!completed.Axes[0].IsMoving, "Finite pulse move did not stop");
    Assert(completed.Axes[0].PulsePosition == 100, "Pulse counter should be 100");
}

static async Task TestSinglePulseAsync()
{
    await using var controller = await CreateControllerAsync();
    await controller.ConfigureAxisAsync(CreateSettings(1, 10));
    await controller.MovePulsesAsync(1, 1);
    await Task.Delay(50);
    Assert(!(await controller.ReadSnapshotAsync()).Axes[1].IsMoving, "Forward single pulse did not complete");
    await controller.MovePulsesAsync(1, -1);
    await Task.Delay(50);
    var completed = await controller.ReadSnapshotAsync();
    Assert(!completed.Axes[1].IsMoving, "Reverse single pulse did not complete");
    Assert(completed.Axes[1].PulsePosition == 0, "Counter did not return to zero");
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

    Assert(thrown, "Zero pulses were not rejected");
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
    Assert(snapshot.Axes.All(axis => !axis.IsMoving), "Axis still moving after software E-stop");
    Assert(snapshot.State == ControllerOperatingState.Idle, "Controller not idle after software E-stop");
}

static async Task TestProgramStateAsync()
{
    var programPath = Path.Combine(Path.GetTempPath(), "smc6480-selftest.nc");
    await File.WriteAllTextAsync(programPath, "M30");
    try
    {
        await using var controller = await CreateControllerAsync();
        await controller.RunProgramFromRamAsync(programPath);
        Assert((await controller.ReadSnapshotAsync()).State == ControllerOperatingState.ProgramRunning, "Program did not start");

        await controller.PauseProgramAsync();
        Assert((await controller.ReadSnapshotAsync()).State == ControllerOperatingState.Paused, "Program did not pause");

        await controller.ContinueProgramAsync();
        Assert((await controller.ReadSnapshotAsync()).State == ControllerOperatingState.ProgramRunning, "Program did not resume");

        await controller.StopProgramAsync();
        Assert((await controller.ReadSnapshotAsync()).State == ControllerOperatingState.Idle, "Program did not stop");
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

    Assert(thrown, "Disabled axis 3 was not rejected");
}

static Task TestAxisNamesAsync()
{
    var axes = ApplicationSettings.CreateDefaultAxes();
    Assert(axes.Count == 3, "Expected three working axes");
    Assert(axes[0].Axis == 0 && axes[0].Name == "Wrapping", "Axis 0 name or ID incorrect");
    Assert(axes[1].Axis == 1 && axes[1].Name == "Feed", "Axis 1 name or ID incorrect");
    Assert(axes[2].Axis == 2 && axes[2].Name == "Take-up", "Axis 2 name or ID incorrect");
    Assert(axes.All(axis => axis.PositiveDirection), "Default direction should be forward");
    Assert(axes.All(axis => axis.EnabledInGroupStart), "All axes should default to group enabled");
    return Task.CompletedTask;
}

static Task TestSpeedConversionAsync()
{
    const uint pulsesPerRevolution = 25_000;
    Assert(MotionConversions.RpmToPulseFrequency(12.0000m, pulsesPerRevolution) == 5_000,
        "12 RPM did not convert to 5000 pulses/s");
    Assert(MotionConversions.PulseFrequencyToRpm(5_000, pulsesPerRevolution) == 12.0000m,
        "5000 pulses/s did not convert to 12 RPM");
    Assert(MotionConversions.PulseFrequencyToRpm(1, pulsesPerRevolution) == 0.0024m,
        "One pulse/s did not yield 0.0024 RPM");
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
    Name = $"Test axis {axis}",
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
