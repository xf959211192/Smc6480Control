#if false
using System.ComponentModel;
using System.Drawing;
using Smc6480.Core;

namespace Smc6480.App;

public sealed class MainForm : Form
{
    private readonly ApplicationSettingsStore _settingsStore = new();
    private readonly FileLogger _logger;
    private readonly System.Windows.Forms.Timer _pollTimer = new();

    private readonly ComboBox _modeBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly TextBox _ipBox = new() { Width = 135, PlaceholderText = "填写控制器实际IP" };
    private readonly Button _connectButton = new() { Text = "连接", Width = 85, Height = 30 };
    private readonly Button _saveButton = new() { Text = "保存配置", Width = 90, Height = 30 };
    private readonly CheckBox _motionUnlocked = new()
    {
        Text = "允许真机运动和写输出",
        AutoSize = true,
        Enabled = false,
        ForeColor = Color.DarkRed,
    };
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

    private readonly DataGridView _axisGrid = CreateReadOnlyGrid();
    private readonly ComboBox _axisSelector = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly TextBox _axisName = new() { Width = 135, ReadOnly = true };
    private readonly NumericUpDown _unitPulses = CreateNumber(1, 10_000_000, 1000, 0);
    private readonly NumericUpDown _speed = CreateNumber(1, 1_000_000, 10, 0);
    private readonly NumericUpDown _acceleration = CreateNumber(1, 1_000_000, 100, 0);
    private readonly NumericUpDown _deceleration = CreateNumber(1, 1_000_000, 100, 0);
    private readonly NumericUpDown _distance = CreateNumber(-1_000_000, 1_000_000, 10, 3);
    private readonly RadioButton _relativeMode = new() { Text = "相对定位", Checked = true, AutoSize = true };
    private readonly RadioButton _absoluteMode = new() { Text = "绝对定位", AutoSize = true };
    private readonly Button _jogNegativeButton = new() { Text = "按住负向点动", Width = 115, Height = 34 };
    private readonly Button _jogPositiveButton = new() { Text = "按住正向点动", Width = 115, Height = 34 };
    private readonly Button _moveButton = new() { Text = "执行定位", Width = 95, Height = 34 };
    private readonly Button _decelStopButton = new() { Text = "减速停止", Width = 90, Height = 34 };
    private readonly Button _immediateStopButton = new() { Text = "立即停止", Width = 90, Height = 34 };

    private readonly ComboBox _testDirectionBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
    private readonly NumericUpDown _testTravel = CreateNumber(0.001m, 10, 0.1m, 3);
    private readonly NumericUpDown _testSpeed = CreateNumber(1, 100, 1, 0);
    private readonly NumericUpDown _testAcceleration = CreateNumber(1, 1000, 10, 0);
    private readonly NumericUpDown _testDeceleration = CreateNumber(1, 1000, 10, 0);
    private readonly NumericUpDown _testCycles = CreateNumber(1, 10, 1, 0);
    private readonly NumericUpDown _testDwellMilliseconds = CreateNumber(0, 5000, 250, 0);
    private readonly NumericUpDown _testTimeoutSeconds = CreateNumber(1, 30, 5, 0);
    private readonly Button[] _axisTestButtons = Enumerable.Range(0, 3)
        .Select(axis => new Button { Text = $"测试 {axis}轴", Width = 95, Height = 34, Enabled = false })
        .ToArray();
    private readonly Button _cancelAxisTestButton = new()
    {
        Text = "立即停止当前测试",
        Width = 145,
        Height = 34,
        Enabled = false,
        BackColor = Color.OrangeRed,
        ForeColor = Color.White,
    };
    private readonly DataGridView _axisTestGrid = CreateReadOnlyGrid();

    private readonly DataGridView _ioGrid = CreateReadOnlyGrid();
    private readonly NumericUpDown _outputNumber = CreateNumber(1, 24, 1, 0);
    private readonly Button _outputActiveButton = new() { Text = "设置有效", Width = 90 };
    private readonly Button _outputInactiveButton = new() { Text = "设置无效", Width = 90 };

    private readonly TextBox _programPath = new() { ReadOnly = true, Width = 520 };
    private readonly Button _browseProgramButton = new() { Text = "选择程序" };
    private readonly Button _runProgramButton = new() { Text = "下载到RAM并运行", Width = 145 };
    private readonly Button _pauseProgramButton = new() { Text = "暂停", Width = 80 };
    private readonly Button _continueProgramButton = new() { Text = "继续", Width = 80 };
    private readonly Button _stopProgramButton = new() { Text = "停止程序", Width = 90 };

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
    private bool _updatingAxisEditor;
    private bool _allowClose;
    private bool _realConnectionWarningAccepted;
    private CancellationTokenSource? _axisTestCancellation;
    private byte? _runningAxisTest;
    private Task? _activeAxisTestTask;

    public MainForm()
    {
        _settings = _settingsStore.Load();
        _logger = new FileLogger(_settingsStore.SettingsDirectory);

        Text = "雷赛 SMC6480G 通用控制与调试软件";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1100, 720);
        Size = new Size(1280, 820);
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildLayout();
        BindEvents();
        LoadSettingsIntoUi();
        InitializeTables();

        _pollTimer.Interval = _settings.PollIntervalMilliseconds;
        _pollTimer.Tick += PollTimerOnTick;
        LogInfo("软件启动。真机动作必须人工解锁。");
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
            _connectButton, _saveButton, _motionUnlocked, _emergencyButton,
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
        tabs.TabPages.Add(CreateAxisTestPage());
        tabs.TabPages.Add(CreateIoPage());
        tabs.TabPages.Add(CreateProgramPage());
        tabs.TabPages.Add(CreateLogPage());
        tabs.TabPages.Add(CreateSafetyPage());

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
            RowCount = 2,
            Padding = new Padding(8),
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 205));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var settingsGroup = new GroupBox { Text = "选中轴参数与手动操作", Dock = DockStyle.Fill };
        var settingsFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(8),
            WrapContents = true,
        };
        settingsFlow.Controls.AddRange([
            CreateInlineLabel("选择轴"), _axisSelector,
            CreateInlineLabel("轴名称"), _axisName,
            CreateInlineLabel("脉冲/单位"), _unitPulses,
            CreateInlineLabel("定位速度"), _speed,
            CreateInlineLabel("加速度"), _acceleration,
            CreateInlineLabel("减速度"), _deceleration,
            CreateInlineLabel("距离/位置"), _distance,
            _relativeMode, _absoluteMode,
            _jogNegativeButton, _jogPositiveButton, _moveButton,
            _decelStopButton, _immediateStopButton,
        ]);
        settingsGroup.Controls.Add(settingsFlow);

        _axisGrid.Dock = DockStyle.Fill;
        _axisGrid.Columns.Add("Axis", "轴");
        _axisGrid.Columns.Add("Name", "名称");
        _axisGrid.Columns.Add("Position", "机械位置");
        _axisGrid.Columns.Add("Pulses", "脉冲位置");
        _axisGrid.Columns.Add("Moving", "运动状态");
        _axisGrid.Columns.Add("Home", "原点");
        _axisGrid.Columns.Add("NegativeLimit", "负限位");
        _axisGrid.Columns.Add("PositiveLimit", "正限位");
        _axisGrid.Columns.Add("InPosition", "到位");
        _axisGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;

        layout.Controls.Add(settingsGroup, 0, 0);
        layout.Controls.Add(_axisGrid, 0, 1);
        page.Controls.Add(layout);
        return page;
    }

    private TabPage CreateIoPage()
    {
        var page = new TabPage("I/O监控");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(8),
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var outputBar = new FlowLayoutPanel { Dock = DockStyle.Fill };
        outputBar.Controls.AddRange([
            CreateInlineLabel("输出编号（1-24）"), _outputNumber,
            _outputActiveButton, _outputInactiveButton,
            new Label
            {
                Text = "注意：厂商原始电平定义为0=有效、1=无效；真机写输出需要先解锁。",
                AutoSize = true,
                ForeColor = Color.DarkRed,
                Margin = new Padding(15, 8, 3, 3),
            },
        ]);

        _ioGrid.Dock = DockStyle.Fill;
        _ioGrid.Columns.Add("Number", "I/O编号");
        _ioGrid.Columns.Add("Input", "输入状态");
        _ioGrid.Columns.Add("Output", "输出状态");
        _ioGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;

        layout.Controls.Add(outputBar, 0, 0);
        layout.Controls.Add(_ioGrid, 0, 1);
        page.Controls.Add(layout);
        return page;
    }

    private TabPage CreateAxisTestPage()
    {
        var page = new TabPage("逐轴安全测试");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(8),
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 155));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _testDirectionBox.Items.AddRange(["正向", "负向"]);
        _testDirectionBox.SelectedIndex = 0;

        var settingsGroup = new GroupBox { Text = "安全测试参数（每次只运行一个轴）", Dock = DockStyle.Fill };
        var settingsFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(8),
            WrapContents = true,
        };
        settingsFlow.Controls.AddRange([
            CreateInlineLabel("测试方向"), _testDirectionBox,
            CreateInlineLabel("单程距离"), _testTravel,
            CreateInlineLabel("测试速度"), _testSpeed,
            CreateInlineLabel("加速度"), _testAcceleration,
            CreateInlineLabel("减速度"), _testDeceleration,
            CreateInlineLabel("往返次数"), _testCycles,
            CreateInlineLabel("端点停顿(ms)"), _testDwellMilliseconds,
            CreateInlineLabel("单程超时(s)"), _testTimeoutSeconds,
        ]);
        foreach (var button in _axisTestButtons)
        {
            settingsFlow.Controls.Add(button);
        }

        settingsFlow.Controls.Add(_cancelAxisTestButton);
        settingsGroup.Controls.Add(settingsFlow);

        var warning = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = Color.DarkRed,
            Padding = new Padding(8),
            Text =
                "真机测试必须先在顶部解锁，并逐次确认。软件会临时修改所选轴的速度和加减速度，" +
                "完成、取消或异常后恢复原值；不修改脉冲当量，不烧录FLASH。" +
                "控制器位置是指令计数，仍需现场观察电机与机构是否真实运动。",
        };

        _axisTestGrid.Dock = DockStyle.Fill;
        _axisTestGrid.Columns.Add("Axis", "轴");
        _axisTestGrid.Columns.Add("Name", "名称");
        _axisTestGrid.Columns.Add("Result", "最近结果");
        _axisTestGrid.Columns.Add("InitialPosition", "起始位置");
        _axisTestGrid.Columns.Add("FinalPosition", "结束位置");
        _axisTestGrid.Columns.Add("PulseDelta", "净脉冲变化");
        _axisTestGrid.Columns.Add("Cycles", "完成往返");
        _axisTestGrid.Columns.Add("Elapsed", "耗时");
        _axisTestGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;

        layout.Controls.Add(settingsGroup, 0, 0);
        layout.Controls.Add(warning, 0, 1);
        layout.Controls.Add(_axisTestGrid, 0, 2);
        page.Controls.Add(layout);
        return page;
    }

    private TabPage CreateProgramPage()
    {
        var page = new TabPage("程序运行");
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(18),
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
        };
        flow.Controls.AddRange([
            CreateInlineLabel("本地G代码文件"), _programPath, _browseProgramButton,
            _runProgramButton, _pauseProgramButton, _continueProgramButton, _stopProgramButton,
            new Label
            {
                Text = "本软件只使用“下载到RAM并运行”，不会写入控制器FLASH，也不会删除二手控制器原有程序。",
                AutoSize = true,
                ForeColor = Color.DarkGreen,
                Margin = new Padding(3, 20, 3, 3),
                MaximumSize = new Size(900, 0),
            },
        ]);
        page.Controls.Add(flow);
        return page;
    }

    private TabPage CreateLogPage()
    {
        var page = new TabPage("运行日志");
        page.Controls.Add(_logBox);
        return page;
    }

    private static TabPage CreateSafetyPage()
    {
        var page = new TabPage("安全说明");
        var text = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = SystemColors.Window,
            Font = new Font("Microsoft YaHei UI", 11F),
            Text =
                "首次真机测试顺序\r\n\r\n" +
                "1. 先用Motion6480上传并备份二手控制器原程序和参数。\r\n" +
                "2. 驱动器禁止使能，机构脱离负载，硬件急停保持可用。\r\n" +
                "3. 先连接并观察位置、急停、原点、限位和I/O，不执行运动。\r\n" +
                "4. 核对脉冲输出电路与驱动器输入电路后，一次只测试一个轴。\r\n" +
                "5. 使用低速度、小距离点动，确认方向和限位逻辑。\r\n\r\n" +
                "软件急停只向控制器发送停止命令，不能代替硬接线急停和驱动器使能回路。",
        };
        page.Controls.Add(text);
        return page;
    }

    private void BindEvents()
    {
        _connectButton.Click += async (_, _) => await ConnectOrDisconnectAsync();
        _saveButton.Click += (_, _) => SaveSettingsFromUi(showMessage: true);
        _modeBox.SelectedIndexChanged += (_, _) => UpdateModeUi();
        _axisSelector.SelectedIndexChanged += (_, _) => LoadSelectedAxisIntoEditor();

        _axisName.TextChanged += (_, _) => UpdateSelectedAxisSettings();
        _unitPulses.ValueChanged += (_, _) => UpdateSelectedAxisSettings();
        _speed.ValueChanged += (_, _) => UpdateSelectedAxisSettings();
        _acceleration.ValueChanged += (_, _) => UpdateSelectedAxisSettings();
        _deceleration.ValueChanged += (_, _) => UpdateSelectedAxisSettings();

        _jogNegativeButton.MouseDown += async (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                await StartJogAsync(positive: false);
            }
        };
        _jogPositiveButton.MouseDown += async (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                await StartJogAsync(positive: true);
            }
        };
        _jogNegativeButton.MouseUp += async (_, _) => await StopSelectedAxisAsync(immediate: false, silent: true);
        _jogPositiveButton.MouseUp += async (_, _) => await StopSelectedAxisAsync(immediate: false, silent: true);
        _jogNegativeButton.MouseLeave += async (_, _) => await StopJogIfMovingAsync();
        _jogPositiveButton.MouseLeave += async (_, _) => await StopJogIfMovingAsync();

        _moveButton.Click += async (_, _) => await MoveSelectedAxisAsync();
        _decelStopButton.Click += async (_, _) => await StopSelectedAxisAsync(immediate: false, silent: false);
        _immediateStopButton.Click += async (_, _) => await StopSelectedAxisAsync(immediate: true, silent: false);
        _emergencyButton.Click += async (_, _) => await SoftwareEmergencyStopAsync();

        for (byte axis = 0; axis < _axisTestButtons.Length; axis++)
        {
            var capturedAxis = axis;
            _axisTestButtons[axis].Click += async (_, _) => await RunAxisTestAsync(capturedAxis);
        }

        _cancelAxisTestButton.Click += async (_, _) => await CancelAxisTestAsync();

        _outputActiveButton.Click += async (_, _) => await WriteOutputAsync(active: true);
        _outputInactiveButton.Click += async (_, _) => await WriteOutputAsync(active: false);

        _browseProgramButton.Click += (_, _) => BrowseProgram();
        _runProgramButton.Click += async (_, _) => await RunProgramAsync();
        _pauseProgramButton.Click += async (_, _) => await ExecuteControllerActionAsync("暂停程序", c => c.PauseProgramAsync());
        _continueProgramButton.Click += async (_, _) => await ExecuteControllerActionAsync("继续程序", c => c.ContinueProgramAsync());
        _stopProgramButton.Click += async (_, _) => await ExecuteControllerActionAsync("停止程序", c => c.StopProgramAsync());

        FormClosing += MainFormOnFormClosing;
    }

    private void LoadSettingsIntoUi()
    {
        _modeBox.SelectedIndex = _settings.SimulationMode ? 0 : 1;
        _ipBox.Text = _settings.IpAddress;
        _axisSelector.Items.Clear();
        foreach (var axis in _settings.Axes.OrderBy(axis => axis.Axis))
        {
            _axisSelector.Items.Add($"{axis.Axis}轴 - {axis.Name}");
        }

        _axisSelector.SelectedIndex = 0;
        UpdateModeUi();
    }

    private void InitializeTables()
    {
        _axisGrid.Rows.Clear();
        foreach (var settings in _settings.Axes)
        {
            _axisGrid.Rows.Add(settings.Axis, settings.Name, "--", "--", "--", "--", "--", "--", "--");
        }

        _axisTestGrid.Rows.Clear();
        foreach (var settings in _settings.Axes)
        {
            _axisTestGrid.Rows.Add(settings.Axis, settings.Name, "未测试", "--", "--", "--", "--", "--");
        }

        _ioGrid.Rows.Clear();
        for (var number = 1; number <= 24; number++)
        {
            _ioGrid.Rows.Add(number, "--", "--");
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
                "1. 已备份二手控制器原程序和参数；\n" +
                "2. 驱动器当前禁止使能或机构已经脱载；\n" +
                "3. 硬件急停可以正常工作。\n\n" +
                "连接本身只读取状态，不会自动执行运动。是否继续？",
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
            _motionUnlocked.Enabled = !simulation;
            _motionUnlocked.Checked = false;
            UpdateAxisTestAvailability();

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
                "检测到轴运动或程序运行。断开连接前是否先停止全部运动？\n\n选择“否”将取消断开。",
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
            _connectionLabel.Text = "连接：未连接";
            _connectionLabel.ForeColor = SystemColors.ControlText;
            _identityLabel.Text = "设备：--";
            _stateLabel.Text = "状态：--";
            _emergencyLabel.Text = "急停输入：--";
            _connectButton.Text = "连接";
            _modeBox.Enabled = true;
            _ipBox.Enabled = _modeBox.SelectedIndex == 1;
            _motionUnlocked.Checked = false;
            _motionUnlocked.Enabled = false;
            UpdateAxisTestAvailability();
            InitializeTables();
        }

        return true;
    }

    private async Task StopAllBeforeDisconnectAsync()
    {
        if (_controller is null)
        {
            return;
        }

        try
        {
            await _controller.StopProgramAsync();
        }
        catch (Exception exception)
        {
            LogWarning($"停止程序时返回：{exception.Message}");
        }

        for (byte axis = 0; axis < _settings.Axes.Count; axis++)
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
            if (axis.Axis >= _axisGrid.Rows.Count)
            {
                continue;
            }

            var row = _axisGrid.Rows[axis.Axis];
            row.Cells[0].Value = axis.Axis;
            row.Cells[1].Value = _settings.Axes[axis.Axis].Name;
            row.Cells[2].Value = axis.Position.ToString("0.###");
            row.Cells[3].Value = axis.PositionPulses;
            row.Cells[4].Value = axis.IsMoving ? "运动中" : "停止";
            SetSignalCell(row.Cells[5], axis.HomeActive);
            SetSignalCell(row.Cells[6], axis.NegativeLimitActive);
            SetSignalCell(row.Cells[7], axis.PositiveLimitActive);
            SetSignalCell(row.Cells[8], axis.InPositionActive);
        }

        for (var number = 1; number <= 24; number++)
        {
            var bit = 1u << (number - 1);
            var inputActive = (snapshot.InputRawMask & bit) == 0;
            var outputActive = (snapshot.OutputRawMask & bit) == 0;
            SetSignalCell(_ioGrid.Rows[number - 1].Cells[1], inputActive);
            SetSignalCell(_ioGrid.Rows[number - 1].Cells[2], outputActive);
        }
    }

    private async Task StartJogAsync(bool positive)
    {
        if (!CanExecuteMotion(positive ? "正向点动" : "负向点动"))
        {
            return;
        }

        var axis = GetSelectedAxis();
        var snapshot = _lastSnapshot?.Axes.FirstOrDefault(item => item.Axis == axis.Axis);
        if (snapshot is not null &&
            ((positive && snapshot.PositiveLimitActive) || (!positive && snapshot.NegativeLimitActive)))
        {
            MessageBox.Show(this, "当前方向限位已经有效，禁止继续向该方向点动。", "限位保护", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        await ExecuteMotionAsync(
            $"{axis.Axis}轴{(positive ? "正向" : "负向")}点动",
            async controller =>
            {
                await controller.ConfigureAxisAsync(axis);
                await controller.JogAsync(axis.Axis, positive);
            });
    }

    private async Task StopJogIfMovingAsync()
    {
        var axis = GetSelectedAxis();
        if (_lastSnapshot?.Axes.FirstOrDefault(item => item.Axis == axis.Axis)?.IsMoving == true)
        {
            await StopSelectedAxisAsync(immediate: false, silent: true);
        }
    }

    private async Task MoveSelectedAxisAsync()
    {
        if (!CanExecuteMotion("定位运动"))
        {
            return;
        }

        var axis = GetSelectedAxis();
        var absolute = _absoluteMode.Checked;
        var distance = decimal.ToDouble(_distance.Value);
        await ExecuteMotionAsync(
            $"{axis.Axis}轴{(absolute ? "绝对" : "相对")}定位 {distance:0.###}",
            async controller =>
            {
                await controller.ConfigureAxisAsync(axis);
                await controller.MoveAsync(axis.Axis, distance, absolute);
            });
    }

    private async Task StopSelectedAxisAsync(bool immediate, bool silent)
    {
        if (_controller?.IsConnected != true)
        {
            if (!silent)
            {
                MessageBox.Show(this, "请先连接控制器。", "尚未连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }

            return;
        }

        var axis = GetSelectedAxis();
        try
        {
            await _controller.StopAxisAsync(axis.Axis, immediate);
            LogInfo($"{axis.Axis}轴{(immediate ? "立即停止" : "减速停止")}");
        }
        catch (Exception exception)
        {
            if (!silent)
            {
                ShowError("停止轴失败", exception);
            }
            else
            {
                LogWarning($"停止轴失败：{exception.Message}");
            }
        }
    }

    private async Task RunAxisTestAsync(byte axis)
    {
        if (_axisTestCancellation is not null || !CanExecuteMotion($"{axis}轴安全测试"))
        {
            return;
        }

        var plan = new AxisTestPlan(
            axis,
            decimal.ToDouble(_testTravel.Value),
            PositiveDirection: _testDirectionBox.SelectedIndex != 1,
            decimal.ToUInt32(_testSpeed.Value),
            decimal.ToUInt32(_testAcceleration.Value),
            decimal.ToUInt32(_testDeceleration.Value),
            decimal.ToInt32(_testCycles.Value),
            TimeSpan.FromMilliseconds(decimal.ToDouble(_testDwellMilliseconds.Value)),
            TimeSpan.FromSeconds(decimal.ToDouble(_testTimeoutSeconds.Value)));

        var axisName = axis < _settings.Axes.Count ? _settings.Axes[axis].Name : $"{axis}轴";
        if (_controller?.IsSimulation == false)
        {
            var directionText = plan.PositiveDirection ? "正向" : "负向";
            var confirmation = MessageBox.Show(
                this,
                $"即将测试 {axis}轴（{axisName}）：\n\n" +
                $"先{directionText}移动 {plan.Travel:0.###} 单位，再返回起点；\n" +
                $"速度 {plan.Speed}，加速度 {plan.Acceleration}，减速度 {plan.Deceleration}；\n" +
                $"共 {plan.Cycles} 次往返，单程超时 {plan.MoveTimeout.TotalSeconds:0.#} 秒。\n\n" +
                "请再次确认：机构行程充足、人员已远离、硬件急停可立即使用。\n" +
                "软件只临时调整运行参数，结束后恢复原值，不烧录FLASH。",
                "真机逐轴测试确认",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirmation != DialogResult.Yes)
            {
                return;
            }
        }

        var controller = _controller;
        if (controller is null)
        {
            return;
        }

        _axisTestCancellation = new CancellationTokenSource();
        _runningAxisTest = axis;
        SetAxisTestRunning(true);
        _pollTimer.Stop();
        SetAxisTestRowStatus(axis, "准备检查", Color.LightYellow);
        LogInfo($"开始{axis}轴逐轴安全测试：方向={(plan.PositiveDirection ? "正向" : "负向")}，" +
            $"距离={plan.Travel:0.###}，速度={plan.Speed}，往返={plan.Cycles}次。");

        var progress = new Progress<AxisTestProgress>(item =>
        {
            SetAxisTestRowStatus(item.Axis, item.Message, Color.LightYellow);
            _statusText.Text = $"{item.Axis}轴测试：{item.Message}";
        });

        try
        {
            var runner = new AxisTestRunner();
            _activeAxisTestTask = runner.RunAsync(
                controller,
                plan,
                progress,
                _axisTestCancellation.Token);
            var result = await (Task<AxisTestResult>)_activeAxisTestTask;

            var row = _axisTestGrid.Rows[result.Axis];
            row.Cells[2].Value = "通过";
            row.Cells[2].Style.BackColor = Color.Honeydew;
            row.Cells[2].Style.ForeColor = Color.DarkGreen;
            row.Cells[3].Value = result.InitialPosition.ToString("0.###");
            row.Cells[4].Value = result.FinalPosition.ToString("0.###");
            row.Cells[5].Value = result.FinalPulses - result.InitialPulses;
            row.Cells[6].Value = result.CompletedCycles;
            row.Cells[7].Value = $"{result.Duration.TotalSeconds:0.00}s";
            LogInfo($"{axis}轴逐轴安全测试通过：完成{result.CompletedCycles}次往返，" +
                $"最终净脉冲变化={result.FinalPulses - result.InitialPulses}。");
        }
        catch (OperationCanceledException)
        {
            SetAxisTestRowStatus(axis, "已取消并停止", Color.MistyRose);
            LogWarning($"{axis}轴逐轴安全测试已由操作人员取消。");
        }
        catch (Exception exception)
        {
            SetAxisTestRowStatus(axis, $"失败：{exception.Message}", Color.MistyRose);
            ShowError($"{axis}轴逐轴安全测试失败", exception);
        }
        finally
        {
            _activeAxisTestTask = null;
            _runningAxisTest = null;
            _axisTestCancellation.Dispose();
            _axisTestCancellation = null;
            SetAxisTestRunning(false);
            if (_controller?.IsConnected == true)
            {
                _pollTimer.Start();
                await PollOnceAsync();
            }
        }
    }

    private async Task CancelAxisTestAsync()
    {
        var cancellation = _axisTestCancellation;
        if (cancellation is null)
        {
            return;
        }

        cancellation.Cancel();
        _cancelAxisTestButton.Enabled = false;
        if (_controller?.IsConnected == true && _runningAxisTest is byte axis)
        {
            try
            {
                await _controller.StopAxisAsync(axis, immediate: true, CancellationToken.None);
                LogWarning($"已向{axis}轴发送立即停止命令，正在恢复原参数。");
            }
            catch (Exception exception)
            {
                LogError($"立即停止命令失败，请使用硬件急停：{exception.Message}");
            }
        }

        if (_activeAxisTestTask is not null)
        {
            try
            {
                await _activeAxisTestTask;
            }
            catch
            {
                // 运行入口负责显示取消或故障结果。
            }
        }
    }

    private void SetAxisTestRunning(bool running)
    {
        var parameterControls = new Control[]
        {
            _testDirectionBox,
            _testTravel,
            _testSpeed,
            _testAcceleration,
            _testDeceleration,
            _testCycles,
            _testDwellMilliseconds,
            _testTimeoutSeconds,
        };
        foreach (var control in parameterControls)
        {
            control.Enabled = !running;
        }

        _connectButton.Enabled = !running;
        _motionUnlocked.Enabled = !running && _modeBox.SelectedIndex == 1 && _controller?.IsConnected == true;
        _jogNegativeButton.Enabled = !running;
        _jogPositiveButton.Enabled = !running;
        _moveButton.Enabled = !running;
        _outputActiveButton.Enabled = !running;
        _outputInactiveButton.Enabled = !running;
        _runProgramButton.Enabled = !running;
        _pauseProgramButton.Enabled = !running;
        _continueProgramButton.Enabled = !running;
        _stopProgramButton.Enabled = !running;
        _cancelAxisTestButton.Enabled = running;
        UpdateAxisTestAvailability();
    }

    private void UpdateAxisTestAvailability()
    {
        var canStart = _controller?.IsConnected == true && _axisTestCancellation is null;
        foreach (var button in _axisTestButtons)
        {
            button.Enabled = canStart;
        }
    }

    private void SetAxisTestRowStatus(byte axis, string status, Color color)
    {
        if (axis >= _axisTestGrid.Rows.Count)
        {
            return;
        }

        var cell = _axisTestGrid.Rows[axis].Cells[2];
        cell.Value = status;
        cell.Style.BackColor = color;
        cell.Style.ForeColor = color == Color.Honeydew ? Color.DarkGreen : Color.DarkRed;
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
            LogWarning("已发送软件急停命令。该命令不能替代硬件急停。");
        }
        catch (Exception exception)
        {
            ShowError("软件急停命令失败，请使用硬件急停", exception);
        }
    }

    private async Task WriteOutputAsync(bool active)
    {
        if (!CanExecuteMotion("写数字输出"))
        {
            return;
        }

        var output = decimal.ToUInt16(_outputNumber.Value);
        await ExecuteMotionAsync(
            $"输出{output}设置为{(active ? "有效" : "无效")}",
            controller => controller.WriteOutputAsync(output, active));
    }

    private void BrowseProgram()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "选择SMC6480G程序文件",
            Filter = "运动程序 (*.nc;*.g;*.txt)|*.nc;*.g;*.txt|所有文件 (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _programPath.Text = dialog.FileName;
        }
    }

    private async Task RunProgramAsync()
    {
        if (!CanExecuteMotion("运行G代码程序"))
        {
            return;
        }

        if (!File.Exists(_programPath.Text))
        {
            MessageBox.Show(this, "请先选择有效的程序文件。", "文件不存在", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        await ExecuteMotionAsync(
            $"下载到RAM并运行：{Path.GetFileName(_programPath.Text)}",
            controller => controller.RunProgramFromRamAsync(_programPath.Text));
    }

    private async Task ExecuteMotionAsync(string description, Func<IMotionController, Task> operation)
    {
        if (_controller is null)
        {
            return;
        }

        try
        {
            await operation(_controller);
            LogInfo(description);
            await PollOnceAsync();
        }
        catch (Exception exception)
        {
            ShowError(description, exception);
        }
    }

    private async Task ExecuteControllerActionAsync(string description, Func<IMotionController, Task> operation)
    {
        if (_controller?.IsConnected != true)
        {
            MessageBox.Show(this, "请先连接控制器。", "尚未连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try
        {
            await operation(_controller);
            LogInfo(description);
            await PollOnceAsync();
        }
        catch (Exception exception)
        {
            ShowError(description, exception);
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
            MessageBox.Show(this, "急停输入当前有效，禁止执行动作。", operation, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        if (!_controller.IsSimulation && !_motionUnlocked.Checked)
        {
            MessageBox.Show(
                this,
                "真机动作已锁定。确认机构脱载、方向和限位逻辑后，勾选顶部“允许真机运动和写输出”。",
                operation,
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return false;
        }

        return true;
    }

    private void LoadSelectedAxisIntoEditor()
    {
        if (_axisSelector.SelectedIndex < 0 || _axisSelector.SelectedIndex >= _settings.Axes.Count)
        {
            return;
        }

        _updatingAxisEditor = true;
        try
        {
            var axis = _settings.Axes[_axisSelector.SelectedIndex];
            _axisName.Text = axis.Name;
            _unitPulses.Value = ClampToControl(_unitPulses, axis.UnitPulses);
            _speed.Value = ClampToControl(_speed, axis.Speed);
            _acceleration.Value = ClampToControl(_acceleration, axis.Acceleration);
            _deceleration.Value = ClampToControl(_deceleration, axis.Deceleration);
        }
        finally
        {
            _updatingAxisEditor = false;
        }
    }

    private void UpdateSelectedAxisSettings()
    {
        if (_updatingAxisEditor || _axisSelector.SelectedIndex < 0)
        {
            return;
        }

        var axis = _settings.Axes[_axisSelector.SelectedIndex];
        axis.Name = string.IsNullOrWhiteSpace(_axisName.Text) ? $"{axis.Axis}轴" : _axisName.Text.Trim();
        axis.UnitPulses = decimal.ToUInt32(_unitPulses.Value);
        axis.Speed = decimal.ToUInt32(_speed.Value);
        axis.Acceleration = decimal.ToUInt32(_acceleration.Value);
        axis.Deceleration = decimal.ToUInt32(_deceleration.Value);

        _axisSelector.Items[_axisSelector.SelectedIndex] = $"{axis.Axis}轴 - {axis.Name}";
        if (axis.Axis < _axisGrid.Rows.Count)
        {
            _axisGrid.Rows[axis.Axis].Cells[1].Value = axis.Name;
        }

        if (axis.Axis < _axisTestGrid.Rows.Count)
        {
            _axisTestGrid.Rows[axis.Axis].Cells[1].Value = axis.Name;
        }
    }

    private AxisSettings GetSelectedAxis()
    {
        UpdateSelectedAxisSettings();
        return _settings.Axes[Math.Max(0, _axisSelector.SelectedIndex)].Clone();
    }

    private void SaveSettingsFromUi(bool showMessage)
    {
        UpdateSelectedAxisSettings();
        _settings.SimulationMode = _modeBox.SelectedIndex == 0;
        _settings.IpAddress = _ipBox.Text.Trim();
        _settingsStore.Save(_settings);
        LogInfo($"配置已保存：{_settingsStore.SettingsPath}");
        if (showMessage)
        {
            MessageBox.Show(this, "配置保存成功。仅保存到电脑，不会烧录控制器FLASH。", "保存成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void UpdateModeUi()
    {
        var simulation = _modeBox.SelectedIndex == 0;
        _ipBox.Enabled = !simulation && _controller?.IsConnected != true;
        _motionUnlocked.Enabled = !simulation && _controller?.IsConnected == true;
        if (simulation)
        {
            _motionUnlocked.Checked = false;
        }
    }

    private bool HasActiveMotion() =>
        _lastSnapshot is not null &&
        (_lastSnapshot.Axes.Any(axis => axis.IsMoving) ||
         _lastSnapshot.State is ControllerOperatingState.ProgramRunning or ControllerOperatingState.Paused);

    private async void MainFormOnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        SaveSettingsFromUi(showMessage: false);
        await CancelAxisTestAsync();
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

    private static DataGridView CreateReadOnlyGrid() => new()
    {
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        ReadOnly = true,
        RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false,
        BackgroundColor = Color.White,
    };

    private static NumericUpDown CreateNumber(decimal minimum, decimal maximum, decimal value, int decimalPlaces) =>
        new()
        {
            Minimum = minimum,
            Maximum = maximum,
            Value = value,
            DecimalPlaces = decimalPlaces,
            Width = 92,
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

    private static void SetSignalCell(DataGridViewCell cell, bool active)
    {
        cell.Value = active ? "有效" : "无效";
        cell.Style.BackColor = active ? Color.MistyRose : Color.Honeydew;
        cell.Style.ForeColor = active ? Color.DarkRed : Color.DarkGreen;
    }

    private static decimal ClampToControl(NumericUpDown control, uint value) =>
        Math.Clamp((decimal)value, control.Minimum, control.Maximum);

    private static string GetStateText(ControllerOperatingState state) => state switch
    {
        ControllerOperatingState.Idle => "空闲",
        ControllerOperatingState.ProgramRunning => "程序运行",
        ControllerOperatingState.ManualMoving => "手动运动",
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
#endif
