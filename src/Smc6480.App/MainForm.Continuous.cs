using System.Drawing;
using Smc6480.Core;

namespace Smc6480.App;

/// <summary>
/// 编织机三Axis连续旋转控制界面。
/// Axis control只提供速度、Forward、Reverse和Stop，不读取或判断位置。
/// </summary>
public sealed class MainForm : Form
{
    private const byte WorkingAxisCount = 3;

    private readonly ApplicationSettingsStore _settingsStore = new();
    private readonly FileLogger _logger;
    private readonly System.Windows.Forms.Timer _pollTimer = new();
    private readonly SemaphoreSlim _allAxesOperationGate = new(1, 1);

    private readonly ComboBox _modeBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly TextBox _ipBox = new() { Width = 145, PlaceholderText = "Controller IP" };
    private readonly Button _connectButton = new() { Text = "Connect", Width = 85, Height = 30 };
    private readonly Button _saveButton = new() { Text = "Save settings", Width = 110, Height = 30 };
    private readonly Button _emergencyButton = new()
    {
        Text = "Software E-stop (not safety-rated)",
        Width = 248,
        Height = 36,
        BackColor = Color.Firebrick,
        ForeColor = Color.White,
        Font = new Font("Segoe UI", 9F, FontStyle.Bold),
    };
    private readonly Label _connectionLabel = new() { AutoSize = true, Text = "Connection: disconnected" };
    private readonly Label _identityLabel = new() { AutoSize = true, Text = "Device: --" };
    private readonly Label _stateLabel = new() { AutoSize = true, Text = "State: --" };
    private readonly Label _emergencyLabel = new() { AutoSize = true, Text = "E-stop input: --" };

    private readonly NumericUpDown[] _axisSpeedBoxes = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => CreateRpmNumber())
        .ToArray();
    private readonly RadioButton[] _axisForwardOptions = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => new RadioButton { Text = "Forward", AutoSize = true, Checked = true })
        .ToArray();
    private readonly RadioButton[] _axisReverseOptions = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => new RadioButton { Text = "Reverse", AutoSize = true })
        .ToArray();
    private readonly Button[] _axisStartButtons = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => new Button { Text = "Start", Width = 90, Height = 34 })
        .ToArray();
    private readonly Button[] _axisStopButtons = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => new Button { Text = "Stop", Width = 90, Height = 34 })
        .ToArray();
    private readonly CheckBox[] _axisGroupEnabledOptions = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => new CheckBox { Text = "Enabled", AutoSize = true, Checked = true })
        .ToArray();
    private readonly Label[] _axisStatusLabels = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => new Label
        {
            AutoSize = true,
            Text = "Disconnected",
            ForeColor = Color.Gray,
            Margin = new Padding(8, 9, 3, 3),
        })
        .ToArray();
    private readonly bool?[] _axisDirections = new bool?[WorkingAxisCount];
    private readonly Button _startAllAxesButton = new()
    {
        Text = "Start all",
        Width = 125,
        Height = 36,
        BackColor = Color.SeaGreen,
        ForeColor = Color.White,
        Font = new Font("Segoe UI", 9F, FontStyle.Bold),
    };
    private readonly Button _stopAllAxesButton = new()
    {
        Text = "Stop all",
        Width = 125,
        Height = 36,
        BackColor = Color.DarkOrange,
        ForeColor = Color.White,
        Font = new Font("Segoe UI", 9F, FontStyle.Bold),
    };

    private readonly ComboBox _debugAxisBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 215 };
    private readonly NumericUpDown _debugPulseBox = CreateNumber(1, int.MaxValue, 1, 0);
    private readonly NumericUpDown _debugSpeedBox = CreateRpmNumber();
    private readonly NumericUpDown _debugPulsesPerRevolutionBox = CreateNumber(1, 10_000_000, 25_000, 0);
    private readonly NumericUpDown _debugAccelerationBox = CreateNumber(1, 100_000_000, 100_000, 0);
    private readonly NumericUpDown _debugDecelerationBox = CreateNumber(1, 100_000_000, 100_000, 0);
    private readonly NumericUpDown _debugSecondsBox = CreateNumber(0.1m, 86_400, 1, 1);
    private readonly Button _pulseForwardButton = new() { Text = "Pulse forward", Width = 125, Height = 34 };
    private readonly Button _pulseReverseButton = new() { Text = "Pulse reverse", Width = 125, Height = 34 };
    private readonly Button _onePulseForwardButton = new() { Text = "+1 pulse", Width = 115, Height = 34 };
    private readonly Button _onePulseReverseButton = new() { Text = "-1 pulse", Width = 115, Height = 34 };
    private readonly Button _timedForwardButton = new() { Text = "Timed forward", Width = 125, Height = 34 };
    private readonly Button _timedReverseButton = new() { Text = "Timed reverse", Width = 125, Height = 34 };
    private readonly Button _debugStopButton = new()
    {
        Text = "Stop test axis",
        Width = 125,
        Height = 34,
        BackColor = Color.OrangeRed,
        ForeColor = Color.White,
    };
    private readonly Label _debugStatusLabel = new() { AutoSize = true, Text = "Test status: disconnected" };
    private readonly Label _debugPulsePositionLabel = new()
    {
        AutoSize = true,
        Text = "Pulse counter: --",
        ForeColor = Color.DarkBlue,
        Font = new Font("Segoe UI", 12F, FontStyle.Bold),
    };

    private readonly RichTextBox _logBox = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        BackColor = Color.White,
        Font = new Font("Consolas", 9F),
    };
    private readonly ToolStripStatusLabel _statusText = new() { Text = "Ready" };

    private ApplicationSettings _settings;
    private IMotionController? _controller;
    private ControllerSnapshot? _lastSnapshot;
    private bool _polling;
    private bool _updatingSpeed;
    private bool _updatingDebugSettings;
    private bool _loadingAxisControls;
    private bool _allowClose;
    private bool _realConnectionWarningAccepted;
    private CancellationTokenSource? _timedRunCancellation;
    private byte? _timedRunAxis;
    private bool _startingAllAxes;
    private bool _stoppingAllAxes;

    public MainForm()
    {
        _settings = _settingsStore.Load();
        _logger = new FileLogger(_settingsStore.SettingsDirectory);

        Text = "SMC6480 | Three-axis braiding machine control";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1120, 720);
        Size = new Size(1280, 800);
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildLayout();
        BindEvents();
        LoadSettingsIntoUi();
        InitializeDebugAxes();
        UpdateAxisDisconnectedUi();

        _pollTimer.Interval = _settings.PollIntervalMilliseconds;
        _pollTimer.Tick += PollTimerOnTick;
        LogInfo("Application started. Hardware movement may be enabled after connection; connecting does not start any axis.");
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(10),
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));

        var connectionBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = true,
        };
        _modeBox.Items.AddRange(["Simulation", "Hardware"]);
        connectionBar.Controls.AddRange([
            CreateInlineLabel("Mode"), _modeBox,
            CreateInlineLabel("Controller IP"), _ipBox,
            _connectButton, _saveButton, _emergencyButton,
        ]);

        var statusBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };
        statusBar.Controls.AddRange([
            _connectionLabel,
            CreateSeparatorLabel(),
            _identityLabel,
            CreateSeparatorLabel(),
            _stateLabel,
            CreateSeparatorLabel(),
            _emergencyLabel,
        ]);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(CreateAxisPage());
        tabs.TabPages.Add(CreateDebugPage());
        tabs.TabPages.Add(CreateLogPage());

        var strip = new StatusStrip();
        strip.Items.Add(_statusText);

        root.Controls.Add(connectionBar, 0, 0);
        root.Controls.Add(statusBar, 0, 1);
        root.Controls.Add(tabs, 0, 2);
        root.Controls.Add(strip, 0, 3);
        Controls.Add(root);
    }

    private TabPage CreateAxisPage()
    {
        var page = new TabPage("Axis control");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(8),
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var description = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Padding = new Padding(8),
            ForeColor = Color.DarkBlue,
            Text =
                "All three axes use continuous rotation. Select a direction, set speed, and start the axis. " +
                "Use its Stop button to decelerate. No position feedback, homing, or software travel limits are used for continuous operation.",
        };

        var allAxesBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(4),
        };
        allAxesBar.Controls.Add(_startAllAxesButton);
        allAxesBar.Controls.Add(_stopAllAxesButton);
        allAxesBar.Controls.Add(new Label
        {
            AutoSize = true,
            Text = "Start all uses only enabled axes, each with its own direction and speed.",
            ForeColor = Color.DarkGreen,
            Margin = new Padding(10, 10, 3, 3),
        });

        var axisTable = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 7,
            RowCount = WorkingAxisCount + 1,
            CellBorderStyle = TableLayoutPanelCellBorderStyle.Single,
            Padding = new Padding(1),
        };
        axisTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
        axisTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12));
        axisTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
        axisTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 11));
        axisTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 11));
        axisTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12));
        axisTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 14));

        AddAxisHeader(axisTable, 0, "Axis");
        AddAxisHeader(axisTable, 1, "Speed (RPM)");
        AddAxisHeader(axisTable, 2, "Direction");
        AddAxisHeader(axisTable, 3, "Start");
        AddAxisHeader(axisTable, 4, "Stop");
        AddAxisHeader(axisTable, 5, "Group start");
        AddAxisHeader(axisTable, 6, "Status");

        for (byte axis = 0; axis < WorkingAxisCount; axis++)
        {
            var settings = _settings.Axes[axis];
            var nameLabel = new Label
            {
                AutoSize = true,
                Text = $"Axis {axis} · {settings.Name}",
                Margin = new Padding(8, 10, 3, 3),
            };
            var directionPanel = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(5, 6, 3, 3),
            };
            directionPanel.Controls.Add(_axisForwardOptions[axis]);
            directionPanel.Controls.Add(_axisReverseOptions[axis]);
            axisTable.Controls.Add(nameLabel, 0, axis + 1);
            axisTable.Controls.Add(_axisSpeedBoxes[axis], 1, axis + 1);
            axisTable.Controls.Add(directionPanel, 2, axis + 1);
            axisTable.Controls.Add(_axisStartButtons[axis], 3, axis + 1);
            axisTable.Controls.Add(_axisStopButtons[axis], 4, axis + 1);
            _axisGroupEnabledOptions[axis].Margin = new Padding(8, 9, 3, 3);
            axisTable.Controls.Add(_axisGroupEnabledOptions[axis], 5, axis + 1);
            axisTable.Controls.Add(_axisStatusLabels[axis], 6, axis + 1);
        }

        layout.Controls.Add(description, 0, 0);
        layout.Controls.Add(allAxesBar, 0, 1);
        layout.Controls.Add(axisTable, 0, 2);
        page.Controls.Add(layout);
        return page;
    }

    private static void AddAxisHeader(TableLayoutPanel table, int column, string text)
    {
        table.Controls.Add(new Label
        {
            AutoSize = true,
            Text = text,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Margin = new Padding(8, 7, 3, 3),
        }, column, 0);
    }

    private TabPage CreateDebugPage()
    {
        var page = new TabPage("Diagnostics");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(12),
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var description = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = Color.DarkBlue,
            Padding = new Padding(8),
            Text = "Available axes appear after connection. Test by relative pulses or time; the minimum move is one pulse. No absolute positioning.",
        };

        var parameterGroup = new GroupBox { Text = "Test parameters", Dock = DockStyle.Fill };
        var parameterFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(8),
            WrapContents = true,
        };
        parameterFlow.Controls.AddRange([
            CreateInlineLabel("Axis"), _debugAxisBox,
            CreateInlineLabel("Speed (RPM)"), _debugSpeedBox,
            CreateInlineLabel("Pulses/rev"), _debugPulsesPerRevolutionBox,
            CreateInlineLabel("Accel. (pulse/s²)"), _debugAccelerationBox,
            CreateInlineLabel("Decel. (pulse/s²)"), _debugDecelerationBox,
        ]);
        parameterGroup.Controls.Add(parameterFlow);

        var pulseGroup = new GroupBox { Text = "Relative pulse movement", Dock = DockStyle.Fill };
        var pulseFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), WrapContents = true };
        pulseFlow.Controls.AddRange([
            CreateInlineLabel("Pulse count"), _debugPulseBox,
            _pulseForwardButton, _pulseReverseButton,
            _onePulseForwardButton, _onePulseReverseButton,
        ]);
        pulseGroup.Controls.Add(pulseFlow);

        var timedGroup = new GroupBox { Text = "Timed continuous rotation", Dock = DockStyle.Fill };
        var timedFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), WrapContents = true };
        timedFlow.Controls.AddRange([
            CreateInlineLabel("Duration (s)"), _debugSecondsBox,
            _timedForwardButton, _timedReverseButton, _debugStopButton,
        ]);
        timedGroup.Controls.Add(timedFlow);

        var debugStateFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), WrapContents = true };
        _debugStatusLabel.Margin = new Padding(3, 6, 20, 3);
        _debugPulsePositionLabel.Margin = new Padding(3, 3, 3, 3);
        debugStateFlow.Controls.AddRange([_debugStatusLabel, _debugPulsePositionLabel]);
        layout.Controls.Add(description, 0, 0);
        layout.Controls.Add(parameterGroup, 0, 1);
        layout.Controls.Add(pulseGroup, 0, 2);
        layout.Controls.Add(timedGroup, 0, 3);
        layout.Controls.Add(debugStateFlow, 0, 4);
        page.Controls.Add(layout);
        return page;
    }

    private TabPage CreateLogPage()
    {
        var page = new TabPage("Log");
        page.Controls.Add(_logBox);
        return page;
    }

    private void BindEvents()
    {
        _connectButton.Click += async (_, _) => await ConnectOrDisconnectAsync();
        _saveButton.Click += (_, _) => SaveSettingsFromUi(showMessage: true);
        _modeBox.SelectedIndexChanged += (_, _) => UpdateModeUi();

        for (byte axis = 0; axis < WorkingAxisCount; axis++)
        {
            var capturedAxis = axis;
            _axisSpeedBoxes[axis].ValueChanged += (_, _) => UpdateAxisSpeed(capturedAxis);
            _axisForwardOptions[axis].CheckedChanged += (_, _) => UpdateAxisDirection(capturedAxis);
            _axisReverseOptions[axis].CheckedChanged += (_, _) => UpdateAxisDirection(capturedAxis);
            _axisGroupEnabledOptions[axis].CheckedChanged += (_, _) => UpdateAxisGroupEnabled(capturedAxis);
            _axisStartButtons[axis].Click += async (_, _) => await StartSelectedAxisAsync(capturedAxis);
            _axisStopButtons[axis].Click += async (_, _) => await StopAxisAsync(capturedAxis, immediate: false, silent: false);
        }

        _startAllAxesButton.Click += async (_, _) => await StartAllAxesAsync();
        _stopAllAxesButton.Click += async (_, _) => await StopAllAxesAsync();
        _emergencyButton.Click += async (_, _) => await SoftwareEmergencyStopAsync();
        _debugAxisBox.SelectedIndexChanged += (_, _) => LoadDebugAxisSettings();
        _debugSpeedBox.ValueChanged += (_, _) => UpdateDebugAxisSettings();
        _debugPulsesPerRevolutionBox.ValueChanged += (_, _) => UpdateDebugAxisSettings();
        _debugAccelerationBox.ValueChanged += (_, _) => UpdateDebugAxisSettings();
        _debugDecelerationBox.ValueChanged += (_, _) => UpdateDebugAxisSettings();
        _pulseForwardButton.Click += async (_, _) => await MoveDebugPulsesAsync(positiveDirection: true, singlePulse: false);
        _pulseReverseButton.Click += async (_, _) => await MoveDebugPulsesAsync(positiveDirection: false, singlePulse: false);
        _onePulseForwardButton.Click += async (_, _) => await MoveDebugPulsesAsync(positiveDirection: true, singlePulse: true);
        _onePulseReverseButton.Click += async (_, _) => await MoveDebugPulsesAsync(positiveDirection: false, singlePulse: true);
        _timedForwardButton.Click += async (_, _) => await StartTimedRunAsync(positiveDirection: true);
        _timedReverseButton.Click += async (_, _) => await StartTimedRunAsync(positiveDirection: false);
        _debugStopButton.Click += async (_, _) => await StopDebugAxisAsync();

        FormClosing += MainFormOnFormClosing;
    }

    private void LoadSettingsIntoUi()
    {
        _modeBox.SelectedIndex = _settings.SimulationMode ? 0 : 1;
        _ipBox.Text = _settings.IpAddress;
        _updatingSpeed = true;
        _loadingAxisControls = true;
        try
        {
            for (byte axis = 0; axis < WorkingAxisCount; axis++)
            {
                _axisSpeedBoxes[axis].Value = ClampToControl(
                    _axisSpeedBoxes[axis],
                    PulseFrequencyToRpm(_settings.Axes[axis]));
                _axisForwardOptions[axis].Checked = _settings.Axes[axis].PositiveDirection;
                _axisReverseOptions[axis].Checked = !_settings.Axes[axis].PositiveDirection;
                _axisGroupEnabledOptions[axis].Checked = _settings.Axes[axis].EnabledInGroupStart;
            }
        }
        finally
        {
            _updatingSpeed = false;
            _loadingAxisControls = false;
        }

        UpdateModeUi();
        UpdateMotionUi();
    }

    private void InitializeDebugAxes()
    {
        _debugAxisBox.Items.Clear();
        foreach (var axis in _settings.Axes)
        {
            _debugAxisBox.Items.Add($"Axis {axis.Axis} · {axis.Name}");
        }

        if (_debugAxisBox.Items.Count > 0)
        {
            _debugAxisBox.SelectedIndex = 0;
        }
    }

    private void RefreshDetectedDebugAxes()
    {
        var reportedCount = _controller?.Identity?.AxisCount ?? WorkingAxisCount;
        var availableCount = Math.Min((int)reportedCount, WorkingAxisCount);
        var previous = _debugAxisBox.SelectedIndex;
        _debugAxisBox.Items.Clear();
        for (var axis = 0; axis < availableCount; axis++)
        {
            _debugAxisBox.Items.Add($"Axis {axis} · {_settings.Axes[axis].Name}");
        }

        if (_debugAxisBox.Items.Count > 0)
        {
            _debugAxisBox.SelectedIndex = Math.Clamp(previous, 0, _debugAxisBox.Items.Count - 1);
        }
    }

    private async Task ConnectOrDisconnectAsync()
    {
        if (_controller?.IsConnected == true)
        {
            await TryDisconnectAsync();
            return;
        }

        var simulation = _modeBox.SelectedIndex == 0;
        // Check the vendor library before initiating a hardware connection.
        if (!simulation && !File.Exists(Path.Combine(AppContext.BaseDirectory, "smc6x.dll")))
        {
            MessageBox.Show(this,
                "Hardware mode requires the included 32-bit smc6x.dll beside Smc6480Control.exe. Restore it from the full release ZIP or authorized Leadshine SDK, then try again. Simulation works without this library.",
                "Hardware library missing", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!simulation && !_realConnectionWarningAccepted)
        {
            var result = MessageBox.Show(
                this,
                "Before connecting hardware, confirm:\n\n" +
                "1. Controller programs and parameters are backed up;\n" +
                "2. Drives are disabled or mechanisms are unloaded;\n" +
                "3. The hardware emergency stop works.\n\n" +
                "Connecting only reads status and does not start any axis. Continue?",
                "Confirm hardware connection",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (result != DialogResult.Yes)
            {
                return;
            }

            _realConnectionWarningAccepted = true;
        }

        _connectButton.Enabled = false;
        try
        {
            _controller = simulation ? new SimulatedMotionController() : new Smc6480Controller();
            await _controller.ConnectAsync(simulation ? "simulation" : _ipBox.Text.Trim());

            _connectionLabel.Text = simulation ? "Connection: simulation" : "Connection: hardware";
            _connectionLabel.ForeColor = Color.DarkGreen;
            _connectButton.Text = "Disconnect";
            _modeBox.Enabled = false;
            _ipBox.Enabled = false;
            RefreshDetectedDebugAxes();
            UpdateMotionUi();

            var identity = _controller.Identity;
            _identityLabel.Text = identity is null
                ? "Device: connected"
                : $"Device: {identity.AxisCount} axes, HW 0x{identity.HardwareId:X4}, SW 0x{identity.SoftwareId:X4}";

            _pollTimer.Start();
            LogInfo(simulation ? "Simulator connected." : $"Hardware connected: {_ipBox.Text.Trim()}");
            await PollOnceAsync();
        }
        catch (Exception exception)
        {
            if (_controller is not null)
            {
                await _controller.DisposeAsync();
                _controller = null;
            }

            ShowError("Connection failed", exception);
        }
        finally
        {
            _connectButton.Enabled = true;
        }
    }

    private async Task<bool> TryDisconnectAsync()
    {
        if (_controller?.IsConnected != true)
        {
            return true;
        }

        if (HasActiveMotion())
        {
            var result = MessageBox.Show(
                this,
                "Axes are still moving. Stop them before disconnecting?\n\nSelect No to cancel disconnection.",
                "Motion has not stopped",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (result != DialogResult.Yes)
            {
                return false;
            }

            await StopAllBeforeDisconnectAsync();
        }

        _pollTimer.Stop();
        CancelTimedRun();
        try
        {
            await _controller.DisconnectAsync();
            await _controller.DisposeAsync();
            LogInfo("Controller disconnected.");
        }
        catch (Exception exception)
        {
            ShowError("Disconnect failed", exception);
        }
        finally
        {
            _controller = null;
            _lastSnapshot = null;
            Array.Clear(_axisDirections);
            _connectionLabel.Text = "Connection: disconnected";
            _connectionLabel.ForeColor = SystemColors.ControlText;
            _identityLabel.Text = "Device: --";
            _stateLabel.Text = "State: --";
            _emergencyLabel.Text = "E-stop input: --";
            _connectButton.Text = "Connect";
            _modeBox.Enabled = true;
            _ipBox.Enabled = _modeBox.SelectedIndex == 1;
            UpdateMotionUi();
            UpdateAxisDisconnectedUi();
            _debugStatusLabel.Text = "Test status: disconnected";
            _debugPulsePositionLabel.Text = "Pulse counter: --";
        }

        return true;
    }

    private async Task StopAllBeforeDisconnectAsync()
    {
        if (_controller is null)
        {
            return;
        }

        for (byte axis = 0; axis < WorkingAxisCount; axis++)
        {
            try
            {
                await _controller.StopAxisAsync(axis, immediate: false);
            }
            catch (Exception exception)
            {
                LogWarning($"Stopping axis {axis} returned: {exception.Message}");
            }
        }
    }

    private async void PollTimerOnTick(object? sender, EventArgs e) => await PollOnceAsync();

    private async Task PollOnceAsync()
    {
        if (_polling || _controller?.IsConnected != true)
        {
            return;
        }

        _polling = true;
        try
        {
            _lastSnapshot = await _controller.ReadSnapshotAsync();
            UpdateSnapshotUi(_lastSnapshot);
        }
        catch (Exception exception)
        {
            _pollTimer.Stop();
            LogError($"Status polling stopped: {exception.Message}");
            _statusText.Text = "Status read failed. Check the connection and reconnect.";
            MessageBox.Show(this, exception.Message, "Status read failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _polling = false;
        }
    }

    private void UpdateSnapshotUi(ControllerSnapshot snapshot)
    {
        _stateLabel.Text = $"State: {GetStateText(snapshot.State)}";
        _emergencyLabel.Text = snapshot.EmergencyActive ? "E-stop input: active" : "E-stop input: normal";
        _emergencyLabel.ForeColor = snapshot.EmergencyActive ? Color.Red : Color.DarkGreen;
        _statusText.Text = $"Last refresh: {snapshot.Timestamp:HH:mm:ss.fff}";

        foreach (var axis in snapshot.Axes)
        {
            if (axis.Axis >= WorkingAxisCount)
            {
                continue;
            }

            var direction = _axisDirections[axis.Axis];
            var text = axis.IsMoving
                ? direction is true ? "Running (forward)" : direction is false ? "Running (reverse)" : "Running"
                : "Stopped";
            _axisStatusLabels[axis.Axis].Text = text;
            _axisStatusLabels[axis.Axis].ForeColor = axis.IsMoving ? Color.DarkGreen : Color.DarkGray;
        }

        UpdateDebugPulsePosition();

    }

    private Task StartSelectedAxisAsync(byte axis) =>
        StartAxisAsync(axis, _axisForwardOptions[axis].Checked);

    private async Task StartAxisAsync(byte axis, bool positiveDirection)
    {
        if (!CanExecuteMotion($"Axis {axis} {(positiveDirection ? "forward" : "reverse")}"))
        {
            return;
        }

        var settings = GetAxisSettings(axis);
        var succeeded = await ExecuteMotionAsync(
            $"Axis {axis} {(positiveDirection ? "forward" : "reverse")} started; " +
            $"speed={PulseFrequencyToRpm(settings):0.0000} RPM ({settings.Speed} pulses/s)",
            async controller =>
            {
                await controller.ConfigureAxisAsync(settings);
                await controller.StartAxisAsync(axis, positiveDirection);
            });
        if (succeeded)
        {
            _axisDirections[axis] = positiveDirection;
            UpdateAxisStatusFromCommand(axis, moving: true);
        }
    }

    private async Task StartAllAxesAsync()
    {
        if (!CanExecuteMotion("Start all"))
        {
            return;
        }

        if (_timedRunCancellation is not null)
        {
            MessageBox.Show(this, "A timed test is running. Stop the test axis first.", "Cannot start all", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var controller = _controller;
        if (controller is null)
        {
            return;
        }

        var enabledAxes = Enumerable.Range(0, WorkingAxisCount)
            .Where(axis => _axisGroupEnabledOptions[axis].Checked)
            .Select(axis => (byte)axis)
            .ToArray();
        if (enabledAxes.Length == 0)
        {
            MessageBox.Show(this, "Enable at least one axis for group start.", "No enabled axes", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        await _allAxesOperationGate.WaitAsync();
        _startingAllAxes = true;
        UpdateMotionUi();

        var plans = enabledAxes
            .Select(axis => (
                Axis: axis,
                Settings: GetAxisSettings(axis),
                PositiveDirection: _axisForwardOptions[axis].Checked))
            .ToArray();
        var startedAxes = new List<byte>(WorkingAxisCount);
        try
        {
            // 先配置完所有已EnabledAxis，再连续发送Start命令，尽量缩短各AxisStart间隔。
            foreach (var plan in plans)
            {
                await controller.ConfigureAxisAsync(plan.Settings);
            }

            foreach (var plan in plans)
            {
                await controller.StartAxisAsync(plan.Axis, plan.PositiveDirection);
                startedAxes.Add(plan.Axis);
                _axisDirections[plan.Axis] = plan.PositiveDirection;
                UpdateAxisStatusFromCommand(plan.Axis, moving: true);
            }

            var summary = string.Join("；", plans.Select(plan =>
                $"Axis {plan.Axis} {(plan.PositiveDirection ? "forward" : "reverse")} " +
                $"speed={PulseFrequencyToRpm(plan.Settings):0.0000} RPM ({plan.Settings.Speed} pulses/s)"));
            LogInfo($"Start all: {summary}");
            await PollOnceAsync();
        }
        catch (Exception exception)
        {
            foreach (var axis in startedAxes)
            {
                try
                {
                    await controller.StopAxisAsync(axis, immediate: false, CancellationToken.None);
                }
                catch (Exception stopException)
                {
                    LogWarning($"Group-start rollback could not stop axis {axis}: {stopException.Message}");
                }

                _axisDirections[axis] = null;
                UpdateAxisStatusFromCommand(axis, moving: false);
            }

            ShowError("Group start failed; axes started in this attempt were stopped", exception);
        }
        finally
        {
            _startingAllAxes = false;
            _allAxesOperationGate.Release();
            UpdateMotionUi();
        }
    }

    private async Task StopAllAxesAsync()
    {
        var controller = _controller;
        if (controller?.IsConnected != true)
        {
            MessageBox.Show(this, "Connect to the controller first.", "Stop all", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _stoppingAllAxes = true;
        CancelTimedRun();
        UpdateMotionUi();
        await _allAxesOperationGate.WaitAsync();
        var failures = new List<string>();
        var stoppedAxes = new List<byte>(WorkingAxisCount);

        try
        {
            for (byte axis = 0; axis < WorkingAxisCount; axis++)
            {
                try
                {
                    await controller.StopAxisAsync(axis, immediate: false, CancellationToken.None);
                    stoppedAxes.Add(axis);
                    _axisDirections[axis] = null;
                    UpdateAxisStatusFromCommand(axis, moving: false);
                }
                catch (Exception exception)
                {
                    failures.Add($"Axis {axis}: {exception.Message}");
                    LogError($"Group stop failed for axis {axis}: {exception.Message}");
                }
            }

            if (stoppedAxes.Count > 0)
            {
                LogInfo($"Group stop: deceleration commands sent to {string.Join(", ", stoppedAxes.Select(axis => $"axis {axis}"))}.");
            }

            if (failures.Count > 0)
            {
                MessageBox.Show(
                    this,
                    "The following axes failed to stop. Check equipment status and use the hardware emergency stop if needed:\n\n" + string.Join("\n", failures),
                    "Group stop incomplete",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            await PollOnceAsync();
        }
        finally
        {
            _allAxesOperationGate.Release();
            _stoppingAllAxes = false;
            UpdateMotionUi();
        }
    }

    private async Task StopAxisAsync(byte axis, bool immediate, bool silent)
    {
        if (_controller?.IsConnected != true)
        {
            if (!silent)
            {
                MessageBox.Show(this, "Connect to the controller first.", "Not connected", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }

            return;
        }

        try
        {
            await _controller.StopAxisAsync(axis, immediate);
            _axisDirections[axis] = null;
            UpdateAxisStatusFromCommand(axis, moving: false);
            LogInfo($"Axis {axis}: {(immediate ? "immediate stop" : "stop")}");
            await PollOnceAsync();
        }
        catch (Exception exception)
        {
            if (!silent)
            {
                ShowError("Failed to stop axis", exception);
            }
            else
            {
                LogWarning($"Failed to stop axis {axis}: {exception.Message}");
            }
        }
    }

    private async Task SoftwareEmergencyStopAsync()
    {
        if (_controller?.IsConnected != true)
        {
            MessageBox.Show(this, "Controller is not connected. The hardware emergency stop must remain available.", "Not connected", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try
        {
            await _controller.EmergencyStopAsync();
            Array.Clear(_axisDirections);
            for (byte axis = 0; axis < WorkingAxisCount; axis++)
            {
                UpdateAxisStatusFromCommand(axis, moving: false);
            }

            LogWarning("Software emergency-stop command sent. This does not replace the hardware emergency stop.");
            await PollOnceAsync();
        }
        catch (Exception exception)
        {
            ShowError("Software E-stop failed; use the hardware emergency stop", exception);
        }
    }

    private void LoadDebugAxisSettings()
    {
        var axis = GetSelectedDebugAxis();
        if (axis is null)
        {
            return;
        }

        var settings = _settings.Axes[axis.Value];
        _updatingDebugSettings = true;
        try
        {
            _debugSpeedBox.Value = ClampToControl(_debugSpeedBox, PulseFrequencyToRpm(settings));
            _debugPulsesPerRevolutionBox.Value = ClampToControl(
                _debugPulsesPerRevolutionBox,
                settings.PulsesPerRevolution);
            _debugAccelerationBox.Value = ClampToControl(_debugAccelerationBox, settings.Acceleration);
            _debugDecelerationBox.Value = ClampToControl(_debugDecelerationBox, settings.Deceleration);
        }
        finally
        {
            _updatingDebugSettings = false;
        }

        UpdateDebugPulsePosition();
    }

    private void UpdateDebugPulsePosition()
    {
        var axis = GetSelectedDebugAxis();
        var snapshot = axis is null
            ? null
            : _lastSnapshot?.Axes.FirstOrDefault(item => item.Axis == axis.Value);
        _debugPulsePositionLabel.Text = snapshot is null
            ? "Pulse counter: --"
            : $"Pulse counter: {snapshot.PulsePosition:N0} pulses";
    }

    private void UpdateDebugAxisSettings()
    {
        var axis = GetSelectedDebugAxis();
        if (_updatingDebugSettings || axis is null)
        {
            return;
        }

        var settings = _settings.Axes[axis.Value];
        settings.PulsesPerRevolution = decimal.ToUInt32(_debugPulsesPerRevolutionBox.Value);
        settings.UnitPulses = 1;
        settings.Speed = RpmToPulseFrequency(_debugSpeedBox.Value, settings.PulsesPerRevolution);
        settings.Acceleration = decimal.ToUInt32(_debugAccelerationBox.Value);
        settings.Deceleration = decimal.ToUInt32(_debugDecelerationBox.Value);
        var effectiveRpm = PulseFrequencyToRpm(settings);

        _updatingDebugSettings = true;
        try
        {
            _debugSpeedBox.Value = ClampToControl(_debugSpeedBox, effectiveRpm);
        }
        finally
        {
            _updatingDebugSettings = false;
        }

        _updatingSpeed = true;
        try
        {
            _axisSpeedBoxes[axis.Value].Value = ClampToControl(_axisSpeedBoxes[axis.Value], effectiveRpm);
        }
        finally
        {
            _updatingSpeed = false;
        }

        TryPersistAxisRunSettings();
    }

    private byte? GetSelectedDebugAxis()
    {
        var index = _debugAxisBox.SelectedIndex;
        return index >= 0 && index < WorkingAxisCount ? (byte)index : null;
    }

    private AxisSettings GetDebugAxisSettings(byte axis)
    {
        UpdateDebugAxisSettings();
        return _settings.Axes[axis].Clone();
    }

    private async Task MoveDebugPulsesAsync(bool positiveDirection, bool singlePulse)
    {
        var axis = GetSelectedDebugAxis();
        if (axis is null || !CanExecuteMotion("Pulse test"))
        {
            return;
        }

        if (_timedRunCancellation is not null)
        {
            MessageBox.Show(this, "The timed run is not finished. Stop the test axis first.", "Test in progress", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var magnitude = singlePulse ? 1 : decimal.ToInt32(_debugPulseBox.Value);
        var pulses = positiveDirection ? magnitude : -magnitude;
        var settings = GetDebugAxisSettings(axis.Value);
        _axisDirections[axis.Value] = positiveDirection;
        var succeeded = await ExecuteMotionAsync(
            $"Axis {axis} {(positiveDirection ? "forward" : "reverse")} move of {magnitude} pulses; " +
            $"speed={PulseFrequencyToRpm(settings):0.0000} RPM ({settings.Speed} pulses/s)",
            async controller =>
            {
                await controller.ConfigureAxisAsync(settings);
                await controller.MovePulsesAsync(axis.Value, pulses);
            });

        if (succeeded)
        {
            _debugStatusLabel.Text = $"Test status: sent {pulses} pulses to axis {axis}";
        }
    }

    private async Task StartTimedRunAsync(bool positiveDirection)
    {
        var axis = GetSelectedDebugAxis();
        if (axis is null || !CanExecuteMotion("Timed test"))
        {
            return;
        }

        if (_timedRunCancellation is not null)
        {
            MessageBox.Show(this, "A timed run already exists. Stop it first.", "Test in progress", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var settings = GetDebugAxisSettings(axis.Value);
        var duration = TimeSpan.FromSeconds(decimal.ToDouble(_debugSecondsBox.Value));
        var cancellation = new CancellationTokenSource();
        _timedRunCancellation = cancellation;
        _timedRunAxis = axis;
        _axisDirections[axis.Value] = positiveDirection;
        UpdateDebugUi();

        try
        {
            var started = await ExecuteMotionAsync(
                $"Axis {axis} timed {(positiveDirection ? "forward" : "reverse")} started; " +
                $"speed={PulseFrequencyToRpm(settings):0.0000} RPM ({settings.Speed} pulses/s), " +
                $"duration={duration.TotalSeconds:0.0} s",
                async controller =>
                {
                    await controller.ConfigureAxisAsync(settings);
                    await controller.StartAxisAsync(axis.Value, positiveDirection);
                });
            if (!started)
            {
                return;
            }

            _debugStatusLabel.Text = $"Test status: axis {axis} running {(positiveDirection ? "forward" : "reverse")}; expected stop in {duration.TotalSeconds:0.0} s";
            await Task.Delay(duration, cancellation.Token);
            if (_controller?.IsConnected == true)
            {
                await _controller.StopAxisAsync(axis.Value, immediate: false, CancellationToken.None);
                _axisDirections[axis.Value] = null;
                UpdateAxisStatusFromCommand(axis.Value, moving: false);
                LogInfo($"Axis {axis} timed run finished and stopped.");
                _debugStatusLabel.Text = $"Test status: axis {axis} timed run completed";
                await PollOnceAsync();
            }
        }
        catch (OperationCanceledException)
        {
            _debugStatusLabel.Text = $"Test status: axis {axis} timed run cancelled";
        }
        catch (Exception exception)
        {
            ShowError($"Axis {axis} timed run failed", exception);
        }
        finally
        {
            if (ReferenceEquals(_timedRunCancellation, cancellation))
            {
                _timedRunCancellation = null;
                _timedRunAxis = null;
            }

            cancellation.Dispose();
            UpdateDebugUi();
        }
    }

    private async Task StopDebugAxisAsync()
    {
        var axis = _timedRunAxis ?? GetSelectedDebugAxis();
        if (axis is null)
        {
            return;
        }

        CancelTimedRun();
        await StopAxisAsync(axis.Value, immediate: false, silent: false);
        _debugStatusLabel.Text = $"Test status: axis {axis} stopped";
        UpdateDebugUi();
    }

    private void CancelTimedRun() => _timedRunCancellation?.Cancel();

    private async Task<bool> ExecuteMotionAsync(string description, Func<IMotionController, Task> operation)
    {
        if (_controller?.IsConnected != true)
        {
            return false;
        }

        try
        {
            await operation(_controller);
            LogInfo(description);
            await PollOnceAsync();
            return true;
        }
        catch (Exception exception)
        {
            ShowError(description, exception);
            return false;
        }
    }

    private bool CanExecuteMotion(string operation)
    {
        if (_controller?.IsConnected != true)
        {
            MessageBox.Show(this, "Connect to the controller first.", operation, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        if (_lastSnapshot?.EmergencyActive == true)
        {
            MessageBox.Show(this, "The emergency-stop input is active. Axis start is blocked.", operation, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        return true;
    }

    private void UpdateAxisSpeed(byte axis)
    {
        if (_updatingSpeed || axis >= WorkingAxisCount)
        {
            return;
        }

        var settings = _settings.Axes[axis];
        settings.UnitPulses = 1;
        settings.Speed = RpmToPulseFrequency(_axisSpeedBoxes[axis].Value, settings.PulsesPerRevolution);
        var effectiveRpm = PulseFrequencyToRpm(settings);
        _updatingSpeed = true;
        try
        {
            _axisSpeedBoxes[axis].Value = ClampToControl(_axisSpeedBoxes[axis], effectiveRpm);
        }
        finally
        {
            _updatingSpeed = false;
        }

        if (_debugAxisBox.SelectedIndex == axis)
        {
            _updatingDebugSettings = true;
            try
            {
                _debugSpeedBox.Value = ClampToControl(_debugSpeedBox, effectiveRpm);
            }
            finally
            {
                _updatingDebugSettings = false;
            }
        }

        TryPersistAxisRunSettings();
    }

    private void UpdateAxisDirection(byte axis)
    {
        if (_loadingAxisControls || axis >= WorkingAxisCount)
        {
            return;
        }

        _settings.Axes[axis].PositiveDirection = _axisForwardOptions[axis].Checked;
        TryPersistAxisRunSettings();
    }

    private void UpdateAxisGroupEnabled(byte axis)
    {
        if (_loadingAxisControls || axis >= WorkingAxisCount)
        {
            return;
        }

        _settings.Axes[axis].EnabledInGroupStart = _axisGroupEnabledOptions[axis].Checked;
        TryPersistAxisRunSettings();
    }

    private void TryPersistAxisRunSettings()
    {
        try
        {
            _settings.SimulationMode = _modeBox.SelectedIndex == 0;
            _settings.IpAddress = _ipBox.Text.Trim();
            _settingsStore.Save(_settings);
        }
        catch (Exception exception)
        {
            LogWarning($"Failed to save axis speed, direction and enable state: {exception.Message}");
        }
    }

    private AxisSettings GetAxisSettings(byte axis)
    {
        UpdateAxisSpeed(axis);
        return _settings.Axes[axis].Clone();
    }

    private void SaveSettingsFromUi(bool showMessage)
    {
        for (byte axis = 0; axis < WorkingAxisCount; axis++)
        {
            UpdateAxisSpeed(axis);
        }

        _settings.SimulationMode = _modeBox.SelectedIndex == 0;
        _settings.IpAddress = _ipBox.Text.Trim();
        _settingsStore.Save(_settings);
        LogInfo($"Settings saved: {_settingsStore.SettingsPath}");
        if (showMessage)
        {
            MessageBox.Show(this, "Settings saved on this computer only; nothing was written to controller FLASH.", "Settings saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void UpdateModeUi()
    {
        var simulation = _modeBox.SelectedIndex == 0;
        _ipBox.Enabled = !simulation && _controller?.IsConnected != true;
    }

    private void UpdateMotionUi()
    {
        var connected = _controller?.IsConnected == true;
        for (byte axis = 0; axis < WorkingAxisCount; axis++)
        {
            _axisStartButtons[axis].Enabled = connected;
            _axisStopButtons[axis].Enabled = connected;
            _axisSpeedBoxes[axis].Enabled = true;
        }

        _startAllAxesButton.Enabled = connected;
        _stopAllAxesButton.Enabled = connected;
        UpdateDebugUi();
        UpdateModeUi();
    }

    private void UpdateDebugUi()
    {
        var connected = _controller?.IsConnected == true;
        var timedRunning = _timedRunCancellation is not null;
        var controlsLocked = timedRunning || _startingAllAxes || _stoppingAllAxes;
        for (byte axis = 0; axis < WorkingAxisCount; axis++)
        {
            _axisForwardOptions[axis].Enabled = !controlsLocked;
            _axisReverseOptions[axis].Enabled = !controlsLocked;
            _axisGroupEnabledOptions[axis].Enabled = !controlsLocked;
            _axisStartButtons[axis].Enabled = connected && !controlsLocked;
            _axisStopButtons[axis].Enabled = connected && !_startingAllAxes && !_stoppingAllAxes;
        }

        _startAllAxesButton.Enabled = connected && !controlsLocked;
        _stopAllAxesButton.Enabled = connected && !_stoppingAllAxes;
        _debugAxisBox.Enabled = connected && !controlsLocked;
        _debugPulseBox.Enabled = !controlsLocked;
        _debugSpeedBox.Enabled = !controlsLocked;
        _debugPulsesPerRevolutionBox.Enabled = !controlsLocked;
        _debugAccelerationBox.Enabled = !controlsLocked;
        _debugDecelerationBox.Enabled = !controlsLocked;
        _debugSecondsBox.Enabled = !controlsLocked;
        _pulseForwardButton.Enabled = connected && !controlsLocked;
        _pulseReverseButton.Enabled = connected && !controlsLocked;
        _onePulseForwardButton.Enabled = connected && !controlsLocked;
        _onePulseReverseButton.Enabled = connected && !controlsLocked;
        _timedForwardButton.Enabled = connected && !controlsLocked;
        _timedReverseButton.Enabled = connected && !controlsLocked;
        _debugStopButton.Enabled = connected && !_stoppingAllAxes;
    }

    private void UpdateAxisStatusFromCommand(byte axis, bool moving)
    {
        if (axis >= WorkingAxisCount)
        {
            return;
        }

        var direction = _axisDirections[axis];
        _axisStatusLabels[axis].Text = moving
            ? direction is true ? "Running (forward)" : direction is false ? "Running (reverse)" : "Running"
            : "Stopped";
        _axisStatusLabels[axis].ForeColor = moving ? Color.DarkGreen : Color.DarkGray;
    }

    private void UpdateAxisDisconnectedUi()
    {
        for (byte axis = 0; axis < WorkingAxisCount; axis++)
        {
            _axisDirections[axis] = null;
            _axisStatusLabels[axis].Text = "Disconnected";
            _axisStatusLabels[axis].ForeColor = Color.Gray;
        }

        UpdateMotionUi();
    }

    private bool HasActiveMotion() =>
        _lastSnapshot?.Axes.Any(axis => axis.IsMoving) == true;

    private async void MainFormOnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        SaveSettingsFromUi(showMessage: false);
        if (!await TryDisconnectAsync())
        {
            return;
        }

        _allowClose = true;
        Close();
    }

    private void ShowError(string title, Exception exception)
    {
        LogError($"{title}：{exception.Message}");
        _statusText.Text = $"Error: {exception.Message}";
        MessageBox.Show(this, exception.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private void LogInfo(string message) => AppendLog(_logger.Write("Info", message), Color.Black);

    private void LogWarning(string message) => AppendLog(_logger.Write("Warning", message), Color.DarkOrange);

    private void LogError(string message) => AppendLog(_logger.Write("Error", message), Color.DarkRed);

    private void AppendLog(string line, Color color)
    {
        _logBox.SelectionStart = _logBox.TextLength;
        _logBox.SelectionColor = color;
        _logBox.AppendText(line + Environment.NewLine);
        _logBox.SelectionColor = _logBox.ForeColor;
        _logBox.ScrollToCaret();
    }

    private static NumericUpDown CreateNumber(decimal minimum, decimal maximum, decimal value, int decimalPlaces) =>
        new()
        {
            Minimum = minimum,
            Maximum = maximum,
            Value = value,
            DecimalPlaces = decimalPlaces,
            Width = 100,
            ThousandsSeparator = true,
        };

    private static NumericUpDown CreateRpmNumber() => new()
    {
        Minimum = 0.0001m,
        Maximum = 100_000m,
        Value = 24m,
        DecimalPlaces = 4,
        Increment = 0.0001m,
        Width = 110,
        ThousandsSeparator = true,
    };

    private static Label CreateInlineLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(8, 8, 3, 3),
    };

    private static Label CreateSeparatorLabel() => new()
    {
        Text = "│",
        AutoSize = true,
        ForeColor = Color.Gray,
        Margin = new Padding(8, 0, 8, 0),
    };

    private static decimal ClampToControl(NumericUpDown control, uint value) =>
        Math.Clamp((decimal)value, control.Minimum, control.Maximum);

    private static decimal ClampToControl(NumericUpDown control, decimal value) =>
        Math.Clamp(value, control.Minimum, control.Maximum);

    private static decimal PulseFrequencyToRpm(AxisSettings settings) =>
        MotionConversions.PulseFrequencyToRpm(settings.Speed, settings.PulsesPerRevolution);

    private static uint RpmToPulseFrequency(decimal rpm, uint pulsesPerRevolution) =>
        MotionConversions.RpmToPulseFrequency(rpm, pulsesPerRevolution);

    private static string GetStateText(ControllerOperatingState state) => state switch
    {
        ControllerOperatingState.Idle => "Idle",
        ControllerOperatingState.ProgramRunning => "Program running",
        ControllerOperatingState.ManualMoving => "Manual continuous run",
        ControllerOperatingState.Paused => "Paused",
        ControllerOperatingState.ProgramEditing => "Program editing",
        ControllerOperatingState.Setting => "Settings",
        ControllerOperatingState.Testing => "Testing",
        ControllerOperatingState.ProgramReview => "Program review",
        ControllerOperatingState.UsbOperation => "USB operation",
        ControllerOperatingState.Teaching => "Teaching",
        ControllerOperatingState.CannotConnect => "Cannot connect",
        _ => "Unknown",
    };
}
