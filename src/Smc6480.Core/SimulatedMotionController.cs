namespace Smc6480.Core;

public sealed class SimulatedMotionController : IMotionController
{
    public const byte WorkingAxisCount = 3;

    private const uint AllIoInactive = 0x00FF_FFFF;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SimulatedAxis[] _axes = Enumerable.Range(0, WorkingAxisCount)
        .Select(index => new SimulatedAxis((byte)index))
        .ToArray();

    private ControllerOperatingState _programState = ControllerOperatingState.Idle;
    private uint _inputMask = AllIoInactive;
    private uint _outputMask = AllIoInactive;
    private bool _disposed;

    public bool IsConnected { get; private set; }

    public bool IsSimulation => true;

    public ControllerIdentity? Identity { get; private set; }

    public Task ConnectAsync(string endpoint, CancellationToken cancellationToken = default) =>
        ExecuteAsync(() =>
        {
            if (IsConnected)
            {
                throw new InvalidOperationException("The simulator is already connected.");
            }

            IsConnected = true;
            // 仿真身份保留控制器真实的4轴报告，软件实际只开放0到2轴。
            Identity = new ControllerIdentity(4, 0x6480, 0x0001, 0x01000001);
        }, cancellationToken);

    public Task DisconnectAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(() =>
        {
            IsConnected = false;
            Identity = null;
            _programState = ControllerOperatingState.Idle;
            foreach (var axis in _axes)
            {
                axis.Stop();
            }
        }, cancellationToken);

    public Task<ControllerSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(() =>
        {
            EnsureConnected();
            var axes = _axes.Select(axis => axis.CreateSnapshot()).ToArray();
            var state = _programState is ControllerOperatingState.ProgramRunning or ControllerOperatingState.Paused
                ? _programState
                : axes.Any(axis => axis.IsMoving)
                    ? ControllerOperatingState.ManualMoving
                    : ControllerOperatingState.Idle;

            return new ControllerSnapshot(
                DateTimeOffset.Now,
                state,
                EmergencyActive: false,
                _inputMask,
                _outputMask,
                axes);
        }, cancellationToken);

    public Task ConfigureAxisAsync(AxisSettings settings, CancellationToken cancellationToken = default) =>
        ExecuteAsync(() =>
        {
            EnsureConnected();
            ValidateAxis(settings.Axis);
            if (settings.UnitPulses == 0 || settings.Speed == 0 ||
                settings.Acceleration == 0 || settings.Deceleration == 0)
            {
                throw new ArgumentException("Axis parameters must be greater than zero.", nameof(settings));
            }

            _axes[settings.Axis].Settings = settings.Clone();
        }, cancellationToken);

    public Task StartAxisAsync(byte axis, bool positiveDirection, CancellationToken cancellationToken = default) =>
        ExecuteAsync(() =>
        {
            EnsureConnected();
            ValidateAxis(axis);
            _axes[axis].Start(positiveDirection);
        }, cancellationToken);

    public Task MovePulsesAsync(byte axis, int pulses, CancellationToken cancellationToken = default) =>
        ExecuteAsync(() =>
        {
            EnsureConnected();
            ValidateAxis(axis);
            if (pulses == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(pulses), "Pulse count cannot be zero. Enter at least one pulse.");
            }

            _axes[axis].MovePulses(pulses);
        }, cancellationToken);

    public Task StopAxisAsync(byte axis, bool immediate, CancellationToken cancellationToken = default) =>
        ExecuteAsync(() =>
        {
            EnsureConnected();
            ValidateAxis(axis);
            _axes[axis].Stop();
        }, cancellationToken);

    public Task EmergencyStopAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(() =>
        {
            EnsureConnected();
            foreach (var axis in _axes)
            {
                axis.Stop();
            }

            _programState = ControllerOperatingState.Idle;
        }, cancellationToken);

    public Task WriteOutputAsync(ushort outputNumber, bool active, CancellationToken cancellationToken = default) =>
        ExecuteAsync(() =>
        {
            EnsureConnected();
            if (outputNumber is < 1 or > 24)
            {
                throw new ArgumentOutOfRangeException(nameof(outputNumber));
            }

            var bit = 1u << (outputNumber - 1);
            _outputMask = active ? _outputMask & ~bit : _outputMask | bit;
        }, cancellationToken);

    public Task RunProgramFromRamAsync(string localFilePath, CancellationToken cancellationToken = default) =>
        ExecuteAsync(() =>
        {
            EnsureConnected();
            if (!File.Exists(localFilePath))
            {
                throw new FileNotFoundException("Program file not found.", localFilePath);
            }

            _programState = ControllerOperatingState.ProgramRunning;
        }, cancellationToken);

    public Task PauseProgramAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(() =>
        {
            EnsureConnected();
            if (_programState != ControllerOperatingState.ProgramRunning)
            {
                throw new InvalidOperationException("No program is running.");
            }

            _programState = ControllerOperatingState.Paused;
        }, cancellationToken);

    public Task ContinueProgramAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(() =>
        {
            EnsureConnected();
            if (_programState != ControllerOperatingState.Paused)
            {
                throw new InvalidOperationException("The program is not paused.");
            }

            _programState = ControllerOperatingState.ProgramRunning;
        }, cancellationToken);

    public Task StopProgramAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(() =>
        {
            EnsureConnected();
            _programState = ControllerOperatingState.Idle;
        }, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        if (IsConnected)
        {
            await DisconnectAsync();
        }

        _disposed = true;
        _gate.Dispose();
    }

    private void EnsureConnected()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!IsConnected)
        {
            throw new InvalidOperationException("The simulator is not connected.");
        }
    }

    private static void ValidateAxis(byte axis)
    {
        if (axis >= WorkingAxisCount)
        {
            throw new ArgumentOutOfRangeException(nameof(axis), "Only axes 0 through 2 are available.");
        }
    }

    private async Task ExecuteAsync(Action action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            action();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<T> ExecuteAsync<T>(Func<T> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return action();
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed class SimulatedAxis(byte axis)
    {
        private readonly object _sync = new();
        private CancellationTokenSource? _pulseMoveCancellation;
        private bool _isMoving;
        private bool _continuousMoving;
        private bool _positiveDirection;
        private int _pulsePosition;
        private double _pulseRemainder;
        private DateTime _lastPositionUpdateUtc = DateTime.UtcNow;

        public byte Axis { get; } = axis;

        public AxisSettings Settings { get; set; } = new() { Axis = axis };

        public bool IsMoving
        {
            get
            {
                lock (_sync)
                {
                    return _isMoving;
                }
            }
        }

        public void Start(bool positiveDirection)
        {
            lock (_sync)
            {
                UpdateContinuousPositionUnsafe();
                CancelPulseMoveUnsafe();
                _positiveDirection = positiveDirection;
                _continuousMoving = true;
                _isMoving = true;
                _lastPositionUpdateUtc = DateTime.UtcNow;
            }
        }

        public void MovePulses(int pulses)
        {
            var absolutePulses = Math.Abs((long)pulses);
            var speed = Math.Max(1u, Settings.Speed);
            var durationMilliseconds = (int)Math.Clamp(
                Math.Ceiling(absolutePulses / (double)speed * 20),
                20,
                3_000);

            CancellationTokenSource cancellation;
            lock (_sync)
            {
                UpdateContinuousPositionUnsafe();
                CancelPulseMoveUnsafe();
                _continuousMoving = false;
                cancellation = new CancellationTokenSource();
                _pulseMoveCancellation = cancellation;
                _isMoving = true;
            }

            _ = CompletePulseMoveAsync(cancellation, durationMilliseconds, pulses);
        }

        private async Task CompletePulseMoveAsync(
            CancellationTokenSource cancellation,
            int durationMilliseconds,
            int pulses)
        {
            try
            {
                await Task.Delay(durationMilliseconds, cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_pulseMoveCancellation, cancellation))
                    {
                        _pulsePosition = unchecked(_pulsePosition + pulses);
                        _pulseMoveCancellation = null;
                        _isMoving = false;
                    }
                }

                cancellation.Dispose();
            }
        }

        public void Stop()
        {
            lock (_sync)
            {
                UpdateContinuousPositionUnsafe();
                CancelPulseMoveUnsafe();
                _continuousMoving = false;
                _isMoving = false;
            }
        }

        private void CancelPulseMoveUnsafe()
        {
            _pulseMoveCancellation?.Cancel();
            _pulseMoveCancellation = null;
        }

        private void UpdateContinuousPositionUnsafe()
        {
            var now = DateTime.UtcNow;
            if (_continuousMoving)
            {
                var elapsedSeconds = (now - _lastPositionUpdateUtc).TotalSeconds;
                var calculatedPulses = elapsedSeconds * Math.Max(1u, Settings.Speed) + _pulseRemainder;
                var wholePulses = (long)Math.Truncate(calculatedPulses);
                _pulseRemainder = calculatedPulses - wholePulses;
                var signedPulses = _positiveDirection ? wholePulses : -wholePulses;
                _pulsePosition = unchecked(_pulsePosition + (int)signedPulses);
            }

            _lastPositionUpdateUtc = now;
        }

        public AxisSnapshot CreateSnapshot()
        {
            lock (_sync)
            {
                UpdateContinuousPositionUnsafe();
                return new AxisSnapshot(Axis, _isMoving, _pulsePosition);
            }
        }
    }
}
