using System.Drawing;
using Smc6480.Core;

namespace Smc6480.App;

/// <summary>
/// 编织机三轴连续旋转控制界面。
/// 轴控制只提供速度、正转、反转和停止，不读取或判断位置。
/// </summary>
public sealed class MainForm : Form
{
    private const byte WorkingAxisCount = 3;

    private readonly ApplicationSettingsStore _settingsStore = new();
    private readonly FileLogger _logger;
    private readonly System.Windows.Forms.Timer _pollTimer = new();
    private readonly SemaphoreSlim _allAxesOperationGate = new(1, 1);

    private readonly ComboBox _modeBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly TextBox _ipBox = new() { Width = 145, PlaceholderText = "填写控制器实际IP" };
    private readonly Button _connectButton = new() { Text = "连接", Width = 85, Height = 30 };
    private readonly Button _saveButton = new() { Text = "保存配置", Width = 90, Height = 30 };
    private readonly Button _emergencyButton = new()
    {
        Text = "软件急停（不替代硬件急停）",
        Width = 210,
        Height = 36,
        BackColor = Color.Firebrick,
        ForeColor = Color.White,
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
    };
    private readonly Label _connectionLabel = new() { AutoSize = true, Text = "连接：未连接" };
    private readonly Label _identityLabel = new() { AutoSize = true, Text = "设备：--" };
    private readonly Label _stateLabel = new() { AutoSize = true, Text = "状态：--" };
    private readonly Label _emergencyLabel = new() { AutoSize = true, Text = "急停输入：--" };

    private readonly NumericUpDown[] _axisSpeedBoxes = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => CreateRpmNumber())
        .ToArray();
    private readonly RadioButton[] _axisForwardOptions = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => new RadioButton { Text = "正转", AutoSize = true, Checked = true })
        .ToArray();
    private readonly RadioButton[] _axisReverseOptions = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => new RadioButton { Text = "反转", AutoSize = true })
        .ToArray();
    private readonly Button[] _axisStartButtons = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => new Button { Text = "启动", Width = 90, Height = 34 })
        .ToArray();
    private readonly Button[] _axisStopButtons = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => new Button { Text = "停止", Width = 90, Height = 34 })
        .ToArray();
    private readonly CheckBox[] _axisGroupEnabledOptions = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => new CheckBox { Text = "启用", AutoSize = true, Checked = true })
        .ToArray();
    private readonly Label[] _axisStatusLabels = Enumerable.Range(0, WorkingAxisCount)
        .Select(_ => new Label
        {
            AutoSize = true,
            Text = "未连接",
            ForeColor = Color.Gray,
            Margin = new Padding(8, 9, 3, 3),
        })
        .ToArray();
    private readonly bool?[] _axisDirections = new bool?[WorkingAxisCount];
    private readonly Button _startAllAxesButton = new()
    {
        Text = "全部启动",
        Width = 125,
        Height = 36,
        BackColor = Color.SeaGreen,
        ForeColor = Color.White,
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
    };
    private readonly Button _stopAllAxesButton = new()
    {
        Text = "全部停止",
        Width = 125,
        Height = 36,
        BackColor = Color.DarkOrange,
        ForeColor = Color.White,
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
    };

    private readonly ComboBox _debugAxisBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly NumericUpDown _debugPulseBox = CreateNumber(1, int.MaxValue, 1, 0);
    private readonly NumericUpDown _debugSpeedBox = CreateRpmNumber();
    private readonly NumericUpDown _debugPulsesPerRevolutionBox = CreateNumber(1, 10_000_000, 25_000, 0);
    private readonly NumericUpDown _debugAccelerationBox = CreateNumber(1, 100_000_000, 100_000, 0);
    private readonly NumericUpDown _debugDecelerationBox = CreateNumber(1, 100_000_000, 100_000, 0);
    private readonly NumericUpDown _debugSecondsBox = CreateNumber(0.1m, 86_400, 1, 1);
    private readonly Button _pulseForwardButton = new() { Text = "正向指定脉冲", Width = 125, Height = 34 };
    private readonly Button _pulseReverseButton = new() { Text = "反向指定脉冲", Width = 125, Height = 34 };
    private readonly Button _onePulseForwardButton = new() { Text = "正向 1 脉冲", Width = 115, Height = 34 };
    private readonly Button _onePulseReverseButton = new() { Text = "反向 1 脉冲", Width = 115, Height = 34 };
    private readonly Button _timedForwardButton = new() { Text = "正转指定秒数", Width = 125, Height = 34 };
    private readonly Button _timedReverseButton = new() { Text = "反转指定秒数", Width = 125, Height = 34 };
    private readonly Button _debugStopButton = new()
    {
        Text = "停止调试轴",
        Width = 125,
        Height = 34,
        BackColor = Color.OrangeRed,
        ForeColor = Color.White,
    };
    private readonly Label _debugStatusLabel = new() { AutoSize = true, Text = "调试状态：未连接" };
    private readonly Label _debugPulsePositionLabel = new()
    {
        AutoSize = true,
        Text = "控制器脉冲计数器：--",
        ForeColor = Color.DarkBlue,
        Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold),
    };

    private readonly RichTextBox _logBox = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        BackColor = Color.White,
        Font = new Font("Consolas", 9F),
    };
    private readonly ToolStripStatusLabel _statusText = new() { Text = "就绪" };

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

        Text = "编织机三轴连续运行控制";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1000, 680);
        Size = new Size(1220, 780);
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildLayout();
        BindEvents();
        LoadSettingsIntoUi();
        InitializeDebugAxes();
        UpdateAxisDisconnectedUi();

        _pollTimer.Interval = _settings.PollIntervalMilliseconds;
        _pollTimer.Tick += PollTimerOnTick;
        LogInfo("软件启动。真机动作默认允许，但连接不会自动启动任何轴。");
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
        _modeBox.Items.AddRange(["仿真模式", "真机模式"]);
        connectionBar.Controls.AddRange([
            CreateInlineLabel("运行模式"), _modeBox,
            CreateInlineLabel("控制器IP"), _ipBox,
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
        var page = new TabPage("轴控制");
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
                "三轴均按无限连续旋转控制：每轴勾选正转或反转、设置速度后点击启动，轴会持续运行，" +
                "点击对应停止按钮后减速停止。软件不使用位置、回原点、软限位、相对定位或绝对定位。",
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
            Text = "仅启动已勾选“参与全部启动”的轴，并采用各自的方向和速度",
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

        AddAxisHeader(axisTable, 0, "轴");
        AddAxisHeader(axisTable, 1, "速度（RPM）");
        AddAxisHeader(axisTable, 2, "运行方向（单选）");
        AddAxisHeader(axisTable, 3, "启动");
        AddAxisHeader(axisTable, 4, "停止");
        AddAxisHeader(axisTable, 5, "参与全部启动");
        AddAxisHeader(axisTable, 6, "运行状态");

        for (byte axis = 0; axis < WorkingAxisCount; axis++)
        {
            var settings = _settings.Axes[axis];
            var nameLabel = new Label
            {
                AutoSize = true,
                Text = $"{axis}轴 · {settings.Name}",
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
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
            Margin = new Padding(8, 7, 3, 3),
        }, column, 0);
    }

    private TabPage CreateDebugPage()
    {
        var page = new TabPage("调试");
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
            Text = "连接后自动列出可用工作轴。这里按相对脉冲或时间调试，不读取、不显示、也不设置位置；最小可移动1脉冲。",
        };

        var parameterGroup = new GroupBox { Text = "调试参数", Dock = DockStyle.Fill };
        var parameterFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(8),
            WrapContents = true,
        };
        parameterFlow.Controls.AddRange([
            CreateInlineLabel("选择轴"), _debugAxisBox,
            CreateInlineLabel("速度（RPM）"), _debugSpeedBox,
            CreateInlineLabel("每圈脉冲数"), _debugPulsesPerRevolutionBox,
            CreateInlineLabel("加速度（脉冲/秒²）"), _debugAccelerationBox,
            CreateInlineLabel("减速度（脉冲/秒²）"), _debugDecelerationBox,
        ]);
        parameterGroup.Controls.Add(parameterFlow);

        var pulseGroup = new GroupBox { Text = "按脉冲移动（相对运动）", Dock = DockStyle.Fill };
        var pulseFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), WrapContents = true };
        pulseFlow.Controls.AddRange([
            CreateInlineLabel("脉冲数"), _debugPulseBox,
            _pulseForwardButton, _pulseReverseButton,
            _onePulseForwardButton, _onePulseReverseButton,
        ]);
        pulseGroup.Controls.Add(pulseFlow);

        var timedGroup = new GroupBox { Text = "定时定速连续运行", Dock = DockStyle.Fill };
        var timedFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), WrapContents = true };
        timedFlow.Controls.AddRange([
            CreateInlineLabel("运行秒数"), _debugSecondsBox,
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
        var page = new TabPage("运行日志");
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
            _debugAxisBox.Items.Add($"{axis.Axis}轴 · {axis.Name}");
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
            _debugAxisBox.Items.Add($"{axis}轴 · {_settings.Axes[axis].Name}");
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
        if (!simulation && !_realConnectionWarningAccepted)
        {
            var result = MessageBox.Show(
                this,
                "连接真机前请确认：\n\n" +
                "1. 已备份控制器原程序和参数；\n" +
                "2. 驱动器当前禁止使能或机构已经脱载；\n" +
                "3. 硬件急停可以正常工作。\n\n" +
                "连接本身只读取状态，不会自动启动轴。是否继续？",
                "真机连接确认",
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

            _connectionLabel.Text = simulation ? "连接：仿真已连接" : "连接：真机已连接";
            _connectionLabel.ForeColor = Color.DarkGreen;
            _connectButton.Text = "断开";
            _modeBox.Enabled = false;
            _ipBox.Enabled = false;
            RefreshDetectedDebugAxes();
            UpdateMotionUi();

            var identity = _controller.Identity;
            _identityLabel.Text = identity is null
                ? "设备：已连接"
                : $"设备：{identity.AxisCount}轴，硬件0x{identity.HardwareId:X4}，软件0x{identity.SoftwareId:X4}";

            _pollTimer.Start();
            LogInfo(simulation ? "仿真控制器连接成功。" : $"真机连接成功：{_ipBox.Text.Trim()}");
            await PollOnceAsync();
        }
        catch (Exception exception)
        {
            if (_controller is not null)
            {
                await _controller.DisposeAsync();
                _controller = null;
            }

            ShowError("连接失败", exception);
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
                "检测到轴正在运行。断开连接前是否先停止？\n\n选择“否”将取消断开。",
                "运动尚未停止",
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
            LogInfo("控制器连接已断开。");
        }
        catch (Exception exception)
        {
            ShowError("断开失败", exception);
        }
        finally
        {
            _controller = null;
            _lastSnapshot = null;
            Array.Clear(_axisDirections);
            _connectionLabel.Text = "连接：未连接";
            _connectionLabel.ForeColor = SystemColors.ControlText;
            _identityLabel.Text = "设备：--";
            _stateLabel.Text = "状态：--";
            _emergencyLabel.Text = "急停输入：--";
            _connectButton.Text = "连接";
            _modeBox.Enabled = true;
            _ipBox.Enabled = _modeBox.SelectedIndex == 1;
            UpdateMotionUi();
            UpdateAxisDisconnectedUi();
            _debugStatusLabel.Text = "调试状态：未连接";
            _debugPulsePositionLabel.Text = "控制器脉冲计数器：--";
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
                LogWarning($"停止{axis}轴时返回：{exception.Message}");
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
            LogError($"状态轮询停止：{exception.Message}");
            _statusText.Text = "状态读取失败，请检查连接后重新连接";
            MessageBox.Show(this, exception.Message, "状态读取失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _polling = false;
        }
    }

    private void UpdateSnapshotUi(ControllerSnapshot snapshot)
    {
        _stateLabel.Text = $"状态：{GetStateText(snapshot.State)}";
        _emergencyLabel.Text = snapshot.EmergencyActive ? "急停输入：有效" : "急停输入：正常";
        _emergencyLabel.ForeColor = snapshot.EmergencyActive ? Color.Red : Color.DarkGreen;
        _statusText.Text = $"最后刷新：{snapshot.Timestamp:HH:mm:ss.fff}";

        foreach (var axis in snapshot.Axes)
        {
            if (axis.Axis >= WorkingAxisCount)
            {
                continue;
            }

            var direction = _axisDirections[axis.Axis];
            var text = axis.IsMoving
                ? direction is true ? "运行中（正转）" : direction is false ? "运行中（反转）" : "运行中"
                : "已停止";
            _axisStatusLabels[axis.Axis].Text = text;
            _axisStatusLabels[axis.Axis].ForeColor = axis.IsMoving ? Color.DarkGreen : Color.DarkGray;
        }

        UpdateDebugPulsePosition();

    }

    private Task StartSelectedAxisAsync(byte axis) =>
        StartAxisAsync(axis, _axisForwardOptions[axis].Checked);

    private async Task StartAxisAsync(byte axis, bool positiveDirection)
    {
        if (!CanExecuteMotion($"{axis}轴{(positiveDirection ? "正转" : "反转")}"))
        {
            return;
        }

        var settings = GetAxisSettings(axis);
        var succeeded = await ExecuteMotionAsync(
            $"{axis}轴{(positiveDirection ? "正转" : "反转")}启动，" +
            $"速度={PulseFrequencyToRpm(settings):0.0000} RPM（{settings.Speed}脉冲/秒）",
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
        if (!CanExecuteMotion("全部启动"))
        {
            return;
        }

        if (_timedRunCancellation is not null)
        {
            MessageBox.Show(this, "定时调试正在运行，请先停止调试轴。", "无法全部启动", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            MessageBox.Show(this, "请至少勾选一个“参与全部启动”的轴。", "没有启用的轴", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            // 先配置完所有已启用轴，再连续发送启动命令，尽量缩短各轴启动间隔。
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
                $"{plan.Axis}轴{(plan.PositiveDirection ? "正转" : "反转")}" +
                $"速度={PulseFrequencyToRpm(plan.Settings):0.0000} RPM（{plan.Settings.Speed}脉冲/秒）"));
            LogInfo($"全部启动：{summary}");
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
                    LogWarning($"全部启动回退时停止{axis}轴失败：{stopException.Message}");
                }

                _axisDirections[axis] = null;
                UpdateAxisStatusFromCommand(axis, moving: false);
            }

            ShowError("全部启动失败，已停止本次成功启动的轴", exception);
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
            MessageBox.Show(this, "请先连接控制器。", "全部停止", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
                    failures.Add($"{axis}轴：{exception.Message}");
                    LogError($"全部停止时{axis}轴停止失败：{exception.Message}");
                }
            }

            if (stoppedAxes.Count > 0)
            {
                LogInfo($"全部停止完成：已向{string.Join("、", stoppedAxes.Select(axis => $"{axis}轴"))}发送减速停止命令。");
            }

            if (failures.Count > 0)
            {
                MessageBox.Show(
                    this,
                    "以下轴停止失败，请检查设备状态，必要时使用硬件急停：\n\n" + string.Join("\n", failures),
                    "全部停止未完全成功",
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
                MessageBox.Show(this, "请先连接控制器。", "尚未连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }

            return;
        }

        try
        {
            await _controller.StopAxisAsync(axis, immediate);
            _axisDirections[axis] = null;
            UpdateAxisStatusFromCommand(axis, moving: false);
            LogInfo($"{axis}轴{(immediate ? "立即停止" : "停止")}");
            await PollOnceAsync();
        }
        catch (Exception exception)
        {
            if (!silent)
            {
                ShowError("停止轴失败", exception);
            }
            else
            {
                LogWarning($"停止{axis}轴失败：{exception.Message}");
            }
        }
    }

    private async Task SoftwareEmergencyStopAsync()
    {
        if (_controller?.IsConnected != true)
        {
            MessageBox.Show(this, "控制器尚未连接。硬件急停仍应保持可用。", "尚未连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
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

            LogWarning("已发送软件急停命令。该命令不能替代硬件急停。");
            await PollOnceAsync();
        }
        catch (Exception exception)
        {
            ShowError("软件急停命令失败，请使用硬件急停", exception);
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
            ? "控制器脉冲计数器：--"
            : $"控制器脉冲计数器：{snapshot.PulsePosition:N0} 脉冲";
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
        if (axis is null || !CanExecuteMotion("按脉冲调试"))
        {
            return;
        }

        if (_timedRunCancellation is not null)
        {
            MessageBox.Show(this, "定时运行尚未结束，请先停止调试轴。", "调试运行中", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var magnitude = singlePulse ? 1 : decimal.ToInt32(_debugPulseBox.Value);
        var pulses = positiveDirection ? magnitude : -magnitude;
        var settings = GetDebugAxisSettings(axis.Value);
        _axisDirections[axis.Value] = positiveDirection;
        var succeeded = await ExecuteMotionAsync(
            $"{axis}轴{(positiveDirection ? "正向" : "反向")}移动{magnitude}脉冲，" +
            $"速度={PulseFrequencyToRpm(settings):0.0000} RPM（{settings.Speed}脉冲/秒）",
            async controller =>
            {
                await controller.ConfigureAxisAsync(settings);
                await controller.MovePulsesAsync(axis.Value, pulses);
            });

        if (succeeded)
        {
            _debugStatusLabel.Text = $"调试状态：已向{axis}轴发送{pulses}脉冲";
        }
    }

    private async Task StartTimedRunAsync(bool positiveDirection)
    {
        var axis = GetSelectedDebugAxis();
        if (axis is null || !CanExecuteMotion("定时定速调试"))
        {
            return;
        }

        if (_timedRunCancellation is not null)
        {
            MessageBox.Show(this, "已有定时运行任务，请先停止。", "调试运行中", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
                $"{axis}轴{(positiveDirection ? "正转" : "反转")}定时启动，" +
                $"速度={PulseFrequencyToRpm(settings):0.0000} RPM（{settings.Speed}脉冲/秒），" +
                $"时间={duration.TotalSeconds:0.0}秒",
                async controller =>
                {
                    await controller.ConfigureAxisAsync(settings);
                    await controller.StartAxisAsync(axis.Value, positiveDirection);
                });
            if (!started)
            {
                return;
            }

            _debugStatusLabel.Text = $"调试状态：{axis}轴正在{(positiveDirection ? "正转" : "反转")}，预计{duration.TotalSeconds:0.0}秒后停止";
            await Task.Delay(duration, cancellation.Token);
            if (_controller?.IsConnected == true)
            {
                await _controller.StopAxisAsync(axis.Value, immediate: false, CancellationToken.None);
                _axisDirections[axis.Value] = null;
                UpdateAxisStatusFromCommand(axis.Value, moving: false);
                LogInfo($"{axis}轴定时运行完成并停止。");
                _debugStatusLabel.Text = $"调试状态：{axis}轴定时运行完成";
                await PollOnceAsync();
            }
        }
        catch (OperationCanceledException)
        {
            _debugStatusLabel.Text = $"调试状态：{axis}轴定时运行已取消";
        }
        catch (Exception exception)
        {
            ShowError($"{axis}轴定时运行失败", exception);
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
        _debugStatusLabel.Text = $"调试状态：{axis}轴已停止";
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
            MessageBox.Show(this, "请先连接控制器。", operation, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        if (_lastSnapshot?.EmergencyActive == true)
        {
            MessageBox.Show(this, "急停输入当前有效，禁止启动轴。", operation, MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
            LogWarning($"自动保存轴速度、方向和启用状态失败：{exception.Message}");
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
        LogInfo($"配置已保存：{_settingsStore.SettingsPath}");
        if (showMessage)
        {
            MessageBox.Show(this, "配置保存成功。仅保存到电脑，不会写入控制器FLASH。", "保存成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            ? direction is true ? "运行中（正转）" : direction is false ? "运行中（反转）" : "运行中"
            : "已停止";
        _axisStatusLabels[axis].ForeColor = moving ? Color.DarkGreen : Color.DarkGray;
    }

    private void UpdateAxisDisconnectedUi()
    {
        for (byte axis = 0; axis < WorkingAxisCount; axis++)
        {
            _axisDirections[axis] = null;
            _axisStatusLabels[axis].Text = "未连接";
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
        _statusText.Text = $"错误：{exception.Message}";
        MessageBox.Show(this, exception.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private void LogInfo(string message) => AppendLog(_logger.Write("信息", message), Color.Black);

    private void LogWarning(string message) => AppendLog(_logger.Write("警告", message), Color.DarkOrange);

    private void LogError(string message) => AppendLog(_logger.Write("错误", message), Color.DarkRed);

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
        ControllerOperatingState.Idle => "空闲",
        ControllerOperatingState.ProgramRunning => "程序运行",
        ControllerOperatingState.ManualMoving => "手动连续运行",
        ControllerOperatingState.Paused => "暂停",
        ControllerOperatingState.ProgramEditing => "程序编辑",
        ControllerOperatingState.Setting => "参数设置",
        ControllerOperatingState.Testing => "测试",
        ControllerOperatingState.ProgramReview => "程序检查",
        ControllerOperatingState.UsbOperation => "U盘操作",
        ControllerOperatingState.Teaching => "示教",
        ControllerOperatingState.CannotConnect => "无法连接",
        _ => "未知",
    };
}
