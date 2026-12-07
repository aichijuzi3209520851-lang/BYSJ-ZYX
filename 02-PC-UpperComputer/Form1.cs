using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using MQTTnet;
using MQTTnet.Client;

namespace DHT11
{
    public partial class Form1 : Form
    {
        // EM_SETCUEBANNER(0x1501): 在 TextBox 里显示灰色提示文字(获得焦点/输入后自动消失),
        // 不占真实值 —— 用来替代原先写死的旧 IP 默认值。
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
        private SerialPort _serialPort;
        private readonly List<FrameData> _history = new List<FrameData>();
        private const int MaxHistoryPoints = 100;
        private const int MaxLogTextLength = 60000;   // 日志框最大字符数, 超过后砍掉前一半, 防止长时间运行后无限膨胀
        private int _logCharCount = 0;                // 已写入日志的字符数(记账用, 避免每帧读 logTextBox.TextLength 的 O(n))
        private StringBuilder _receivedBuffer = new StringBuilder();

        // 图标缓存: 同一路径只从磁盘解码一次, 避免每帧 Image.FromFile 造成 GDI+ 句柄泄漏与 png 文件长期被锁
        private readonly Dictionary<string, Image> _iconCache = new Dictionary<string, Image>();

        // UI控件
        private ComboBox comPortComboBox;
        private ComboBox baudRateComboBox;
        private RoundedButton openButton;
        private RoundedButton closeButton;
        private RoundedButton refreshButton;
        private RoundedButton clearButton;
        private RoundedButton exportButton;
        private Label tempLabel;
        private Label humLabel;
        private Label tempWarningLabel;
        private Label humWarningLabel;
        private Label soilWarningLabel;
        private Panel chartPanel;
        private Label portLabel;
        private Label baudRateLabel;
        private Label lblStatus;
        private Label reportStatusLabel;
        private Label modeFeedbackLabel;
        private TextBox logTextBox;
        private Label logLabel;
        private Label chartLabel;
        private CheckBox autoScrollCheckBox;

        // 新增UI控件
        private Label waterLabel;
        private Label servoLabel;
        private Label motorLabel;
        private Label airQualityLabel;
        private Label lightLabel;
        private PictureBox waterIconPictureBox;
        private PictureBox lightIconPictureBox;
        private PictureBox airQualityIconPictureBox;
        private PictureBox windowIconPictureBox;  // 窗户图标
        private PictureBox fanIconPictureBox;     // 风扇图标
        private PictureBox buzzerIconPictureBox;  // 蜂鸣器图标
        private RoundedButton servoOnButton;
        private RoundedButton servoOffButton;
        private RoundedButton motorOnButton;
        private RoundedButton motorOffButton;
        private SegmentedControl modeSegment;   // 自动/手动模式分段控件(取代两颗独立按钮)
        private Label modeStatusLabel;
        private Label buzzerLabel;   // 蜂鸣器卡片数值(原为 InitializeCustomComponents 内局部变量, 卡片化后提为字段)

        // MQTT相关控件
        private TextBox mqttBrokerTextBox;
        private TextBox mqttTopicTextBox;
        private TextBox mqttSubscribeTopicTextBox;
        private RoundedButton mqttConnectButton;
        private RoundedButton mqttDisconnectButton;
        private Label mqttBrokerLabel;
        private Label mqttTopicLabel;
        private Label mqttSubscribeTopicLabel;
        private Label mqttStatusLabel;
        private CheckBox mqttAutoPublishCheckBox;

        // 图标显示控件
        private PictureBox tempIconPictureBox;
        private PictureBox humIconPictureBox;
        private PictureBox avatarPictureBox;
        private Label avatarLabel;

        // 布局容器控件(由 InitializeCustomComponents 创建, ApplyResponsiveLayout 统一摆放)
        private Panel headerPanel;
        private CardPanel connectPanel;
        private Panel cardsPanel;
        private CardPanel devicePanel;
        private RoundedButton logoutButton;
        private readonly List<CardPanel> _cards = new List<CardPanel>();

        // 配色方案: 统一走 AppTheme 设计令牌(温室绿+暖木+奶油白, Organic Biophilic)
        private Color primaryColor = AppTheme.Primary;
        private Color successColor = AppTheme.Success;
        private Color dangerColor = AppTheme.Danger;
        private Color warningColor = AppTheme.Warning;
        private Color darkColor = AppTheme.TextPrimary;
        private Color lightColor = Color.FromArgb(236, 240, 241);
        private Color chartBgColor = Color.White;
        private Color pageBgColor = AppTheme.PageBg;
        private Color textSecondaryColor = AppTheme.TextSecondary;

        // 数据格式解析配置：固件固定使用 STM32 格式 (Temp:XXC Humi:XX%RH ...), 无需运行时切换

        private static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(10);
        private readonly System.Windows.Forms.Timer _reportTimer = new System.Windows.Forms.Timer { Interval = 500 };
        private DateTime? _lastReportAt;
        private bool _awaitingFrame;
        private int _serialSession;
        private string _modeStatus;
        private string _pendingCommand;
        private bool _commandSent;
        private bool _mqttConnecting;
        private DateTime _commandRequestedAt;
        private string _modeFeedback;

        // MQTT客户端和配置
        private IMqttClient _mqttClient;
        private string _mqttPublishTopic = "green/data";   // 发布主题：传感器JSON数据发送到这里(与小程序订阅主题一致)
        private string _mqttSubscribeTopic = "green/control";  // 订阅主题：接收控制命令(原文转发串口)
        private bool _mqttAutoPublish = true;               // 是否自动发布数据到MQTT
        private bool _mqttHandlerAttached = false;          // 消息处理器是否已挂载(防止重连后重复挂载)

        // 注: 视频监控模块已整体移除(相关字段/方法/面板/HTTP 客户端全部删除)

        public Form1()
        {
            InitializeComponent();  // 必须首先调用，初始化设计器生成的组件

            // 主界面窗体图标（标题栏 + 任务栏 + Alt+Tab）。放在 InitializeComponent 之后，
            // 因为此时 Handle 尚未创建，AppIcon 会等 Shown 事件里再精修图标帧；
            // 与 LoginForm 共用同一个解析器，保证两个窗口显示的是同一张图。
            AppIcon.Apply(this);

            InitializeSerialPort();
            InitializeCustomComponents();
            InitializeMqttClient();
            LoadAvailablePorts();
            LoadSavedSettings();
            _reportTimer.Tick += (s, e) => RefreshReportStatus();
            _reportTimer.Start();
        }

        // ==================== 布局度量 ====================
        // 单一真源: 所有坐标只在 ApplyResponsiveLayout() 里计算。
        // 原实现"构造时写一套坐标、Resize 时再改另一套", 两套数值不一致就错位, 这里彻底改掉。
        private const int PadOuter = 12;            // 窗体四周留白
        private const int GapBlock = 12;            // 区块间距
        private const int HeaderHeight = 92;        // 顶部温室横幅高度
        private const int ConnectHeight = 136;      // 连接配置卡片高度(两行)
        private const int CardHeight = 96;          // 传感器/执行器卡片高度
        private const int DeviceHeight = 64;        // 设备控制条高度
        private const int SectionLabelHeight = 24;  // 图表/日志小标题占用高度

        private void InitializeCustomComponents()
        {
            this.SuspendLayout();

            // ========== 窗体基础设置 ==========
            // 标题带版本号: 排查"双击后好像没更新"时, 一眼就能看出跑的到底是哪个版本
            this.Text = "智能温室监测系统 v" + Application.ProductVersion;

            // 初始尺寸按屏幕工作区收敛: 高分屏缩放到 150% 时, DPI 未感知的 WinForms 程序拿到的是缩放后的逻辑像素,
            // 写死 1380x840 会比实际可用区域还大, 窗口右/下边界直接跑出屏幕。这里以工作区为准做一次钳制。
            Rectangle workArea = Screen.PrimaryScreen != null
                ? Screen.PrimaryScreen.WorkingArea
                : new Rectangle(0, 0, 1280, 800);
            int targetWidth = Math.Min(1380, workArea.Width - 24);
            int targetHeight = Math.Min(840, workArea.Height - 48);
            if (targetWidth < 900) targetWidth = Math.Max(320, workArea.Width - 24);
            if (targetHeight < 620) targetHeight = Math.Max(240, workArea.Height - 48);

            // MinimumSize 是含边框的整窗尺寸, 必须同时受工作区约束, 否则一设下去就会被系统撑回屏幕外。
            this.MinimumSize = new Size(
                Math.Min(960, workArea.Width - 24),
                Math.Min(680, workArea.Height - 24));
            this.ClientSize = new Size(targetWidth, targetHeight);
            this.FormBorderStyle = FormBorderStyle.Sizable;
            this.MaximizeBox = true;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = pageBgColor;
            this.DoubleBuffered = true;
            this.FormClosing += Form1_FormClosing;
            this.Resize += Form1_Resize;

            // 自上而下: 标题栏 → 连接配置 → 传感器卡片 → 设备控制 → (图表 | 日志)
            BuildHeader();
            BuildConnectPanel();
            BuildSensorCards();
            BuildDevicePanel();
            BuildChartAndLog();

            this.ResumeLayout(false);
            this.PerformLayout();

            ApplyResponsiveLayout();
        }

        // ========== 顶部温室横幅: 实拍照片 + 渐变纱罩 + 产品名 + 用户区 ==========
        private void BuildHeader()
        {
            headerPanel = new Panel
            {
                Location = new Point(0, 0),
                Size = new Size(this.ClientSize.Width, HeaderHeight),
                BackColor = AppTheme.Primary
            };
            headerPanel.Paint += HeaderPanel_Paint;
            headerPanel.Resize += (sender, args) => headerPanel.Invalidate();

            Label appTitle = new Label
            {
                Location = new Point(PadOuter + 8, 14),
                AutoSize = true,
                Text = "智能温室大棚监测系统",
                Font = new Font("微软雅黑", 15F, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.Transparent
            };

            Label appSubTitle = new Label
            {
                Location = new Point(PadOuter + 10, 48),
                AutoSize = true,
                Text = "STM32 环境采集 · 设备联动 · MQTT 远程监测",
                Font = new Font("微软雅黑", 8.5F),
                ForeColor = Color.FromArgb(205, 255, 255, 255),
                BackColor = Color.Transparent
            };

            avatarPictureBox = new PictureBox
            {
                Location = new Point(0, 0),
                Size = new Size(36, 36),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.Transparent
            };

            avatarLabel = new Label
            {
                Location = new Point(0, 0),
                AutoSize = true,
                Text = "周颖暄",
                Font = new Font("微软雅黑", 9F),
                ForeColor = Color.White,
                BackColor = Color.Transparent
            };

            logoutButton = new RoundedButton
            {
                Text = "注销",
                Size = new Size(64, 28),
                FillColor = Color.FromArgb(60, 255, 255, 255),
                TextColor = Color.White,
                Outline = true
            };
            // 描边颜色跟随 FillColor: 白色描边空心按钮
            logoutButton.FillColor = Color.White;
            logoutButton.Click += LogoutButton_Click;

            headerPanel.Controls.AddRange(new Control[] {
                appTitle, appSubTitle, avatarPictureBox, avatarLabel, logoutButton
            });

            this.Controls.Add(headerPanel);

            LoadCircularAvatar();   // 头像按 60px 生成, 这里缩放到 36px 显示
        }

        // ========== 连接配置卡片: 第一行串口 + 数据操作, 第二行 MQTT ==========
        private void BuildConnectPanel()
        {
            connectPanel = new CardPanel
            {
                Location = new Point(PadOuter, HeaderHeight + GapBlock),
                Size = new Size(this.ClientSize.Width - PadOuter * 2, ConnectHeight),
                Radius = 12
            };
            connectPanel.Paint += ConnectPanel_Paint;

            Font fieldFont = new Font("微软雅黑", 9F);
            Font textBoxFont = new Font("微软雅黑", 9.5F);

            // ---------- 第一行: 串口 ----------
            portLabel = new Label
            {
                Location = new Point(16, 12),
                AutoSize = true,
                Text = "串口选择",
                Font = fieldFont,
                ForeColor = textSecondaryColor,
                BackColor = Color.Transparent
            };

            comPortComboBox = new ComboBox
            {
                Location = new Point(16, 35),
                Width = 110,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = fieldFont
            };

            refreshButton = CreateStyledButton("刷新", new Point(134, 34), new Size(56, 26), primaryColor);
            refreshButton.Click += RefreshButton_Click;

            baudRateLabel = new Label
            {
                Location = new Point(204, 12),
                AutoSize = true,
                Text = "波特率",
                Font = fieldFont,
                ForeColor = textSecondaryColor,
                BackColor = Color.Transparent
            };

            baudRateComboBox = new ComboBox
            {
                Location = new Point(204, 35),
                Width = 88,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = fieldFont
            };
            baudRateComboBox.Items.AddRange(new object[] { "9600", "19200", "38400", "57600", "115200" });
            baudRateComboBox.SelectedIndex = 0;
            baudRateComboBox.SelectedIndexChanged += BaudRateComboBox_SelectedIndexChanged;

            openButton = CreateStyledButton("连接串口", new Point(306, 34), new Size(92, 26), successColor);
            openButton.Click += OpenButton_Click;

            closeButton = CreateStyledButton("断开连接", new Point(406, 34), new Size(92, 26), dangerColor);
            closeButton.Click += CloseButton_Click;
            closeButton.Enabled = false;

            lblStatus = new Label
            {
                Location = new Point(508, 40),
                AutoSize = true,
                Text = "● 未连接",
                Font = new Font("微软雅黑", 9F, FontStyle.Bold),
                ForeColor = Color.Gray,
                BackColor = Color.Transparent
            };

            // 清空/导出 在 ApplyResponsiveLayout 里按卡片宽度右对齐
            clearButton = CreateStyledButton("清空数据", new Point(0, 34), new Size(92, 26), warningColor);
            clearButton.Click += ClearButton_Click;
            alarmSettingsButton = CreateStyledButton("报警设置", new Point(0, 34), new Size(92, 26), primaryColor);
            alarmSettingsButton.Click += ShowAlarmSettings;

            exportButton = CreateStyledButton("导出CSV", new Point(0, 34), new Size(92, 26), primaryColor);
            exportButton.Click += ExportButton_Click;

            // ---------- 第二行: MQTT ----------
            mqttBrokerLabel = new Label
            {
                Location = new Point(16, 76),
                AutoSize = true,
                Text = "MQTT 服务器",
                Font = fieldFont,
                ForeColor = textSecondaryColor,
                BackColor = Color.Transparent
            };

            mqttBrokerTextBox = new TextBox
            {
                Location = new Point(16, 99),
                Width = 180,
                // 不预填任何 IP: 此前写死的 192.168.184.221 本机根本不存在,
                // 用户一启动就照着旧地址连, 报错却看不出地址是死的。
                // 留空 + placeholder 提示, 让用户按 MQTT 启动器打印的「★ 物理
                // 网卡」地址填写(手机/上位机要用能被访问到的那块网卡)。
                Font = textBoxFont
            };
            SendMessage(mqttBrokerTextBox.Handle, 0x1501, (IntPtr)1, "例如 192.168.46.46:1883");

            mqttTopicLabel = new Label
            {
                Location = new Point(212, 76),
                AutoSize = true,
                Text = "发布主题",
                Font = fieldFont,
                ForeColor = textSecondaryColor,
                BackColor = Color.Transparent
            };

            mqttTopicTextBox = new TextBox
            {
                Location = new Point(212, 99),
                Width = 140,
                Text = "green/data",
                Font = textBoxFont
            };

            mqttSubscribeTopicLabel = new Label
            {
                Location = new Point(368, 76),
                AutoSize = true,
                Text = "订阅主题",
                Font = fieldFont,
                ForeColor = textSecondaryColor,
                BackColor = Color.Transparent
            };

            mqttSubscribeTopicTextBox = new TextBox
            {
                Location = new Point(368, 99),
                Width = 140,
                Text = "green/control",
                Font = textBoxFont
            };

            mqttConnectButton = CreateStyledButton("连接MQTT", new Point(526, 98), new Size(92, 26), successColor);
            mqttConnectButton.Click += MqttConnectButton_Click;

            mqttDisconnectButton = CreateStyledButton("断开MQTT", new Point(626, 98), new Size(92, 26), dangerColor);
            mqttDisconnectButton.Click += MqttDisconnectButton_Click;
            mqttDisconnectButton.Enabled = false;

            mqttStatusLabel = new Label
            {
                Location = new Point(728, 104),
                AutoSize = true,
                Text = "● 未连接",
                Font = new Font("微软雅黑", 9F, FontStyle.Bold),
                ForeColor = Color.Gray,
                BackColor = Color.Transparent
            };

            mqttAutoPublishCheckBox = new CheckBox
            {
                Location = new Point(0, 102),   // 右对齐, 具体位置在 ApplyResponsiveLayout 里算
                AutoSize = true,
                Text = "自动发布数据到MQTT",
                Font = fieldFont,
                Checked = true,
                BackColor = Color.Transparent
            };
            mqttAutoPublishCheckBox.CheckedChanged += MqttAutoPublishCheckBox_CheckedChanged;

            reportStatusLabel = new Label
            {
                AutoSize = true, Text = "等待设备上报", Font = fieldFont,
                ForeColor = textSecondaryColor, BackColor = Color.Transparent
            };

            connectPanel.Controls.AddRange(new Control[] {
                portLabel, comPortComboBox, refreshButton,
                baudRateLabel, baudRateComboBox,
                openButton, closeButton, lblStatus,
                alarmSettingsButton, clearButton, exportButton,
                mqttBrokerLabel, mqttBrokerTextBox,
                mqttTopicLabel, mqttTopicTextBox,
                mqttSubscribeTopicLabel, mqttSubscribeTopicTextBox,
                mqttConnectButton, mqttDisconnectButton, mqttStatusLabel, mqttAutoPublishCheckBox
            });

            this.Controls.Add(connectPanel);
        }

        // ========== 传感器/执行器卡片行 (8 张, 等分容器宽度) ==========
        private void BuildSensorCards()
        {
            cardsPanel = new Panel
            {
                Location = new Point(PadOuter, HeaderHeight + GapBlock + ConnectHeight + GapBlock),
                Size = new Size(this.ClientSize.Width - PadOuter * 2, CardHeight),
                BackColor = pageBgColor
            };

            _cards.Clear();

            _cards.Add(CreateSensorCard("温度", "°C", "--.-", "ICON\\温度.png",
                out tempLabel, out tempIconPictureBox));
            _cards.Add(CreateSensorCard("湿度", "%RH", "--.-", "ICON\\湿度.png",
                out humLabel, out humIconPictureBox));
            _cards.Add(CreateSensorCard("土壤湿度", "%", "--", "ICON\\水位.png",
                out waterLabel, out waterIconPictureBox));
            _cards.Add(CreateSensorCard("光照强度", "%", "--", "ICON\\光照.png",
                out lightLabel, out lightIconPictureBox));
            _cards.Add(CreateSensorCard("空气质量", "", "待上报", "ICON\\空气质量优状态.png",
                out airQualityLabel, out airQualityIconPictureBox));
            _cards.Add(CreateSensorCard("窗户", "", "待上报", "ICON\\窗户-关状态.png",
                out servoLabel, out windowIconPictureBox));
            _cards.Add(CreateSensorCard("风扇", "", "待上报", "ICON\\风扇-关状态.png",
                out motorLabel, out fanIconPictureBox));
            _cards.Add(CreateSensorCard("蜂鸣器", "", "待上报", "ICON\\蜂鸣器-关状态.png",
                out buzzerLabel, out buzzerIconPictureBox));

            tempWarningLabel = AddSensorWarning(tempLabel.Parent);
            humWarningLabel = AddSensorWarning(humLabel.Parent);
            soilWarningLabel = AddSensorWarning(waterLabel.Parent);
            this.Controls.Add(cardsPanel);
        }

        private CardPanel CreateSensorCard(string title, string unit, string initialValue, string iconFile,
                                           out Label valueLabel, out PictureBox iconBox)
        {
            var card = new CardPanel { Size = new Size(160, CardHeight), Radius = AppTheme.RadiusCard };
            bool hasUnit = unit.Length > 0;
            iconBox = new PictureBox
            {
                Location = new Point(12, 12),
                Size = new Size(24, 24),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.Transparent,
                Image = LoadIconSafely(iconFile)
            };
            var titleLabel = new Label
            {
                Location = new Point(40, 16),
                AutoSize = true,
                Text = title,
                Font = AppTheme.FontUi(9F),
                ForeColor = textSecondaryColor,
                BackColor = Color.Transparent
            };
            var reading = new Label
            {
                Location = new Point(12, 42),
                AutoSize = true,
                Text = initialValue,
                Font = hasUnit ? AppTheme.FontNumeric(16F) : AppTheme.FontUi(14F, bold: true),
                ForeColor = hasUnit ? darkColor : textSecondaryColor,
                AccessibleName = hasUnit ? $"{title}（{unit}）" : title,
                BackColor = Color.Transparent
            };
            valueLabel = reading;
            card.Controls.AddRange(new Control[] { iconBox, titleLabel, reading });

            if (hasUnit)
            {
                var unitLabel = new Label
                {
                    Location = new Point(12, 72),
                    AutoSize = true,
                    Text = unit,
                    Font = AppTheme.FontUi(8F),
                    ForeColor = textSecondaryColor,
                    BackColor = Color.Transparent
                };
                card.Controls.Add(unitLabel);
            }

            cardsPanel.Controls.Add(card);
            return card;
        }

        private Label AddSensorWarning(Control card)
        {
            var label = new Label
            {
                Location = new Point(53, 71), AutoSize = true,
                Font = AppTheme.FontUi(8.5F, bold: true), ForeColor = dangerColor,
                BackColor = Color.Transparent
            };
            card.Controls.Add(label);
            return label;
        }

        private void ShowSensorWarning(Label reading, Label warning, string text)
        {
            warning.Text = text;
            reading.ForeColor = text.Length > 0 ? dangerColor : darkColor;
        }

        // ========== 设备控制条: 模式分段控件 + 窗户/风扇手动控制(8px 网格排布) ==========
        private void BuildDevicePanel()
        {
            devicePanel = new CardPanel
            {
                Location = new Point(PadOuter, 0),
                Size = new Size(this.ClientSize.Width - PadOuter * 2, DeviceHeight),
                Radius = AppTheme.RadiusCard
            };

            Label deviceTitle = new Label
            {
                Location = new Point(20, 22),
                AutoSize = true,
                Text = "设备控制",
                Font = new Font("微软雅黑", 10F, FontStyle.Bold),
                ForeColor = darkColor,
                BackColor = Color.Transparent
            };

            modeStatusLabel = new Label
            {
                Location = new Point(96, 14),
                AutoSize = true,
                Text = "● 待上报",
                Font = new Font("微软雅黑", 9F),
                ForeColor = successColor,
                BackColor = Color.Transparent
            };

            // 模式分段控件(自动=0 / 手动=1), 取代原来两颗独立按钮
            modeSegment = new SegmentedControl
            {
                Location = new Point(196, 16),
                Size = new Size(192, 32),
                Items = new[] { "自动模式", "手动模式" },
                SelectedIndex = -1,
                Enabled = false
            };
            modeSegment.SelectionRequested += RequestMode;
            modeFeedbackLabel = new Label
            {
                Location = new Point(96, 36), AutoSize = true,
                Font = new Font("微软雅黑", 9F), ForeColor = warningColor,
                BackColor = Color.Transparent
            };

            // 天窗组: 开=实心 / 关=空心, 两键等宽并排(间距 8px)
            servoOnButton = CreateStyledButton("窗户开", new Point(440, 16), new Size(84, 32), AppTheme.Primary);
            servoOnButton.Click += ServoOnButton_Click;
            servoOnButton.Enabled = false;

            servoOffButton = CreateStyledButton("窗户关", new Point(532, 16), new Size(84, 32), AppTheme.Primary);
            servoOffButton.Click += ServoOffButton_Click;
            servoOffButton.Enabled = false;
            servoOffButton.Outline = true;
            servoOffButton.TextColor = AppTheme.Primary;   // 空心按钮文字用主题色, 白字在白卡上不可见

            // 风扇组: 与天窗组留 16px 组间距
            motorOnButton = CreateStyledButton("风扇开", new Point(632, 16), new Size(84, 32), AppTheme.Primary);
            motorOnButton.Click += MotorOnButton_Click;
            motorOnButton.Enabled = false;

            motorOffButton = CreateStyledButton("风扇关", new Point(724, 16), new Size(84, 32), AppTheme.Primary);
            motorOffButton.Click += MotorOffButton_Click;
            motorOffButton.Enabled = false;
            motorOffButton.Outline = true;
            motorOffButton.TextColor = AppTheme.Primary;

            devicePanel.Controls.AddRange(new Control[] {
                deviceTitle, modeStatusLabel, modeFeedbackLabel, modeSegment,
                servoOnButton, servoOffButton,
                motorOnButton, motorOffButton
            });

            this.Controls.Add(devicePanel);
        }

        // ========== 图表 + 日志 (并排, 宽度按 58 : 42 分配) ==========
        private void BuildChartAndLog()
        {
            chartLabel = new Label
            {
                Location = new Point(PadOuter + 4, 0),
                AutoSize = true,
                Text = "历史数据趋势 (最近 100 组)",
                Font = new Font("微软雅黑", 10F, FontStyle.Bold),
                ForeColor = darkColor,
                BackColor = Color.Transparent
            };

            logLabel = new Label
            {
                Location = new Point(0, 0),
                AutoSize = true,
                Text = "运行日志",
                Font = new Font("微软雅黑", 10F, FontStyle.Bold),
                ForeColor = darkColor,
                BackColor = Color.Transparent
            };

            autoScrollCheckBox = new CheckBox
            {
                Location = new Point(0, 2),
                AutoSize = true,
                Text = "自动滚动",
                Font = new Font("微软雅黑", 9F),
                Checked = true,
                BackColor = Color.Transparent
            };

            chartPanel = new Panel
            {
                Location = new Point(PadOuter, 0),
                Size = new Size(700, 380),
                BackColor = chartBgColor,
                BorderStyle = BorderStyle.None
            };
            chartPanel.Paint += ChartPanel_Paint;

            logTextBox = new TextBox
            {
                Location = new Point(0, 0),
                Size = new Size(520, 380),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.White,
                Font = new Font("Consolas", 9F),
                BorderStyle = BorderStyle.FixedSingle
            };

            this.Controls.AddRange(new Control[] {
                chartLabel, reportStatusLabel, chartPanel, logLabel, autoScrollCheckBox, logTextBox
            });
        }

        /// <summary>
        /// 按当前客户区尺寸重算所有区块的位置。构造完成后调用一次, 之后每次 Resize 调用。
        /// </summary>
        private void ApplyResponsiveLayout()
        {
            if (headerPanel == null || connectPanel == null || cardsPanel == null || devicePanel == null) return;

            int windowWidth = this.ClientSize.Width;
            int windowHeight = this.ClientSize.Height;
            int innerWidth = windowWidth - PadOuter * 2;

            // ---------- 1. 标题栏 (右对齐: 头像 + 昵称 + 注销) ----------
            headerPanel.SetBounds(0, 0, windowWidth, HeaderHeight);

            if (logoutButton != null)
            {
                logoutButton.Location = new Point(windowWidth - PadOuter - logoutButton.Width,
                                                  (HeaderHeight - logoutButton.Height) / 2);
            }
            if (avatarPictureBox != null && logoutButton != null)
            {
                avatarPictureBox.Location = new Point(logoutButton.Left - 10 - avatarPictureBox.Width,
                                                      (HeaderHeight - avatarPictureBox.Height) / 2);
            }
            if (avatarLabel != null && avatarPictureBox != null)
            {
                avatarLabel.Location = new Point(avatarPictureBox.Left - 8 - avatarLabel.Width,
                                                 (HeaderHeight - avatarLabel.Height) / 2);
            }

            // ---------- 2. 连接配置卡片 ----------
            int connectTop = HeaderHeight + GapBlock;
            int cardWidth = innerWidth;
            exportButton.Location = new Point(cardWidth - 16 - exportButton.Width, 34);
            clearButton.Location = new Point(exportButton.Left - 8 - clearButton.Width, 34);
            alarmSettingsButton.Location = new Point(clearButton.Left - 8 - alarmSettingsButton.Width, 34);

            int checkLeft = cardWidth - 16 - mqttAutoPublishCheckBox.Width;
            int statusWidth = TextRenderer.MeasureText("● 连接失败", mqttStatusLabel.Font).Width;
            int shrink = Math.Min(120, Math.Max(0, 728 + statusWidth + 12 - checkLeft));
            int fieldReduction = shrink / 3;
            mqttBrokerTextBox.Width = 180 - fieldReduction;
            mqttTopicLabel.Left = mqttTopicTextBox.Left = 212 - fieldReduction;
            mqttTopicTextBox.Width = 140 - fieldReduction;
            mqttSubscribeTopicLabel.Left = mqttSubscribeTopicTextBox.Left = 368 - 2 * fieldReduction;
            mqttSubscribeTopicTextBox.Width = 140 - (shrink - 2 * fieldReduction);
            mqttConnectButton.Left = 526 - shrink;
            mqttDisconnectButton.Left = 626 - shrink;
            mqttStatusLabel.Left = 728 - shrink;
            bool wrapMqtt = mqttStatusLabel.Left + statusWidth + 12 > checkLeft;
            mqttAutoPublishCheckBox.Location = new Point(checkLeft, wrapMqtt ? 132 : 102);

            int connectHeight = ConnectHeight + (wrapMqtt ? 26 : 0);
            connectPanel.SetBounds(PadOuter, connectTop, innerWidth, connectHeight);

            // ---------- 3. 卡片行 (等分) ----------
            int cardsTop = connectTop + connectHeight + GapBlock;
            cardsPanel.SetBounds(PadOuter, cardsTop, innerWidth, CardHeight);

            const int cardGap = 8;
            int cardCount = _cards.Count;
            if (cardCount > 0)
            {
                int eachWidth = (innerWidth - cardGap * (cardCount - 1)) / cardCount;
                for (int i = 0; i < cardCount; i++)
                    _cards[i].SetBounds(i * (eachWidth + cardGap), 0, eachWidth, CardHeight);
            }

            // ---------- 4. 设备控制条(分段控件与四颗按钮右对齐, 组间距 16px) ----------
            int deviceTop = cardsTop + CardHeight + GapBlock;
            devicePanel.SetBounds(PadOuter, deviceTop, innerWidth, DeviceHeight);

            if (modeSegment != null && motorOffButton != null)
            {
                int rightEdge = devicePanel.Width - 20;
                motorOffButton.Location = new Point(rightEdge - motorOffButton.Width, 16);
                motorOnButton.Location = new Point(motorOffButton.Left - 8 - motorOnButton.Width, 16);
                servoOffButton.Location = new Point(motorOnButton.Left - 16 - servoOffButton.Width, 16);
                servoOnButton.Location = new Point(servoOffButton.Left - 8 - servoOnButton.Width, 16);
                modeSegment.Location = new Point(servoOnButton.Left - 20 - modeSegment.Width, 16);
            }

            // ---------- 5. 图表 | 日志 ----------
            int contentTop = deviceTop + DeviceHeight + GapBlock;
            int labelTop = contentTop;
            int panelTop = contentTop + SectionLabelHeight;
            int panelHeight = windowHeight - panelTop - PadOuter;
            panelHeight = Math.Max(1, panelHeight);

            int available = innerWidth - GapBlock;
            int chartWidth = (int)(available * 0.58);
            int logLeft = PadOuter + chartWidth + GapBlock;
            int logWidth = available - chartWidth;

            if (chartLabel != null) chartLabel.Location = new Point(PadOuter + 4, labelTop + 2);
            int reportWidth = TextRenderer.MeasureText("上次数据 00:00:00", reportStatusLabel.Font).Width;
            reportStatusLabel.Location = new Point(PadOuter + chartWidth - reportWidth - 4, labelTop + 3);
            if (logLabel != null) logLabel.Location = new Point(logLeft + 4, labelTop + 2);
            if (autoScrollCheckBox != null)
            {
                autoScrollCheckBox.Location = new Point(logLeft + logWidth - autoScrollCheckBox.Width - 4, labelTop + 2);
            }
            if (chartPanel != null) chartPanel.SetBounds(PadOuter, panelTop, chartWidth, panelHeight);
            if (logTextBox != null) logTextBox.SetBounds(logLeft, panelTop, logWidth, panelHeight);

            if (chartPanel != null) chartPanel.Invalidate();
        }

        // 顶部横幅绘制: 温室实拍(cover 裁剪) + 深绿纱罩, 白字可读
        private void HeaderPanel_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle full = headerPanel.ClientRectangle;
            if (full.Width == 0 || full.Height == 0) return;

            Image banner = LoadIconSafely("ICON\\banner-greenhouse.jpg");
            if (banner != null)
            {
                float scale = Math.Max((float)full.Width / banner.Width, (float)full.Height / banner.Height);
                float sourceWidth = full.Width / scale;
                float sourceHeight = full.Height / scale;
                var srcWin = new RectangleF((banner.Width - sourceWidth) / 2f,
                    (banner.Height - sourceHeight) / 2f, sourceWidth, sourceHeight);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(banner, full, srcWin.X, srcWin.Y, srcWin.Width, srcWin.Height, GraphicsUnit.Pixel);
            }

            using (LinearGradientBrush scrim = new LinearGradientBrush(full,
                Color.FromArgb(196, 8, 27, 19), Color.FromArgb(176, 8, 27, 19), 0f))
            {
                scrim.InterpolationColors = new ColorBlend
                {
                    Positions = new[] { 0f, 0.30f, 0.54f, 0.73f, 1f },
                    Colors = new[]
                    {
                        Color.FromArgb(196, 8, 27, 19),
                        Color.FromArgb(158, 8, 27, 19),
                        Color.FromArgb(20, 8, 27, 19),
                        Color.FromArgb(30, 8, 27, 19),
                        Color.FromArgb(176, 8, 27, 19)
                    }
                };
                g.FillRectangle(scrim, full);
            }

            // 底缘 1px 高光线, 与下方内容区分层
            using (Pen pen = new Pen(Color.FromArgb(40, 255, 255, 255), 1))
            {
                g.DrawLine(pen, 0, full.Height - 1, full.Width, full.Height - 1);
            }
        }

        // 连接卡片里两行之间的分隔线
        private void ConnectPanel_Paint(object sender, PaintEventArgs e)
        {
            using (Pen pen = new Pen(AppTheme.Divider, 1))
            {
                e.Graphics.DrawLine(pen, 16, 69, connectPanel.Width - 16, 69);
            }
        }

        /// <summary>圆角矩形路径 (卡片绘制用)。</summary>
        private static GraphicsPath CreateRoundedPath(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int diameter = Math.Max(1, radius * 2);
            if (diameter > rect.Width) diameter = rect.Width;
            if (diameter > rect.Height) diameter = rect.Height;

            path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
            path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
            path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseAllFigures();
            return path;
        }

        /// <summary>
        /// 统一卡片外观: 白底 + 圆角 + 1px 描边。
        /// 做成 Panel 子类(而不是给每个 Panel 挂 Paint 事件)是为了打开双缓冲, 消除频繁刷新时的闪烁。
        /// </summary>
        private sealed class CardPanel : Panel
        {
            private static readonly Color StrokeColor = AppTheme.CardStroke;

            public int Radius { get; set; } = AppTheme.RadiusCard;

            public CardPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint
                       | ControlStyles.OptimizedDoubleBuffer
                       | ControlStyles.UserPaint
                       | ControlStyles.ResizeRedraw, true);
                BackColor = Color.White;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                // 圆角以外的区域先填父容器底色, 否则四角会留下白色直角
                g.Clear(Parent != null ? Parent.BackColor : Color.White);

                Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath path = CreateRoundedPath(rect, Radius))
                using (SolidBrush fill = new SolidBrush(Color.White))
                using (Pen border = new Pen(StrokeColor, 1))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(border, path);
                }

                base.OnPaint(e);   // 必须调用, 否则外层挂的 Paint 事件(如 ConnectPanel_Paint)不会触发
            }
        }

        // 创建样式化按钮(统一圆角/悬停/按压态, 见 RoundedButton)
        private RoundedButton CreateStyledButton(string text, Point location, Size size, Color backColor)
        {
            return new RoundedButton
            {
                Text = text,
                Location = location,
                Size = size,
                FillColor = backColor,
                TextColor = Color.White
            };
        }

        // 安全加载图标
        // 修复: 原实现每次都 Image.FromFile 返回全新 Image 且从不释放, 固件 1.5s 一帧、每帧最多换 10 个图标,
        //       约 2.4 万张/小时, 会耗尽 GDI+ 句柄并长期锁定 png 文件。改为进程内缓存, 同一路径只解码一次。
        //       返回的对象由缓存持有, 调用方不得 Dispose。
        private Image LoadIconSafely(string relativePath)
        {
            try
            {
                string iconPath = Path.Combine(Application.StartupPath, relativePath);

                Image cached;
                if (_iconCache.TryGetValue(iconPath, out cached))
                {
                    return cached;
                }

                if (!File.Exists(iconPath))
                {
                    LogMessage($"警告: 图标文件不存在: {iconPath}");
                    _iconCache[iconPath] = null;   // 记住"不存在", 避免每帧重复查盘与刷日志
                    return null;
                }

                // 先用 FileStream 读进内存再解码, 解码后立即关闭文件句柄, 这样 png 不会被进程长期占用
                using (var fs = new FileStream(iconPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var ms = new MemoryStream())
                {
                    fs.CopyTo(ms);
                    ms.Position = 0;
                    cached = Image.FromStream(ms);
                }

                _iconCache[iconPath] = cached;
                return cached;
            }
            catch (Exception ex)
            {
                LogMessage($"错误: 加载图标失败 - {ex.Message}");
                return null;
            }
        }

        // 释放图标缓存(关闭窗体时调用)
        private void DisposeIconCache()
        {
            foreach (var kv in _iconCache)
            {
                if (kv.Value != null)
                {
                    kv.Value.Dispose();
                }
            }
            _iconCache.Clear();
        }

        // 设置图标; 取不到(文件缺失/已释放)时保持原样, 避免把 PictureBox 刷成空白
        private void TrySetIcon(PictureBox box, string relativePath)
        {
            if (box == null) return;
            Image icon = LoadIconSafely(relativePath);
            if (icon != null)
            {
                box.Image = icon;
            }
        }

        // 加载圆形头像
        private void LoadCircularAvatar()
        {
            try
            {
                string avatarPath = Path.Combine(Application.StartupPath, "ICON\\周颖暄.jpg");
                if (File.Exists(avatarPath))
                {
                    // 修复: 原实现 Image.FromFile 后既不解码副本也不释放, 头像文件被进程长期锁定。
                    // 改为读进内存解码, 解码完成即关闭文件, 并 Dispose 掉源图。
                    using (var fs = new FileStream(avatarPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (var ms = new MemoryStream())
                    {
                        fs.CopyTo(ms);
                        ms.Position = 0;
                        using (Image originalImage = Image.FromStream(ms))
                        {
                            Image circularImage = CreateCircularImage(originalImage, 60);
                            var oldImage = avatarPictureBox.Image;
                            avatarPictureBox.Image = circularImage;
                            oldImage?.Dispose();
                        }
                    }
                }
                else
                {
                    LogMessage($"警告: 头像文件不存在: {avatarPath}");
                }
            }
            catch (Exception ex)
            {
                LogMessage($"错误: 加载头像失败 - {ex.Message}");
            }
        }

        // 创建圆形图片
        private Image CreateCircularImage(Image sourceImage, int size)
        {
            Bitmap bitmap = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;

                // 创建圆形路径
                using (GraphicsPath path = new GraphicsPath())
                {
                    path.AddEllipse(0, 0, size, size);
                    g.SetClip(path);

                    // 绘制图片
                    g.DrawImage(sourceImage, 0, 0, size, size);
                }

                // 绘制圆形边框
                using (Pen pen = new Pen(Color.FromArgb(220, 220, 220), 2))
                {
                    g.ResetClip();
                    g.DrawEllipse(pen, 1, 1, size - 2, size - 2);
                }
            }
            return bitmap;
        }

        // 更新报警状态
        private void InitializeSerialPort()
        {
            _serialPort = new SerialPort
            {
                Parity = Parity.None,
                StopBits = StopBits.One,
                DataBits = 8,
                Handshake = Handshake.None,
                RtsEnable = true,      // 启用RTS信号
                DtrEnable = true,      // 启用DTR信号
                ReadTimeout = 500,
                WriteTimeout = 500,
                Encoding = Encoding.UTF8,  // 使用UTF8编码
                NewLine = "\r\n"  // 设置换行符为\r\n
            };
            _serialPort.DataReceived += SerialPort_DataReceived;
        }

        private void LoadAvailablePorts()
        {
            try
            {
                comPortComboBox.Items.Clear();
                var ports = SerialPort.GetPortNames();
                if (ports.Length > 0)
                {
                    comPortComboBox.Items.AddRange(ports);
                    comPortComboBox.SelectedIndex = 0;
                    LogMessage($"检测到 {ports.Length} 个串口: {string.Join(", ", ports)}");
                }
                else
                {
                    comPortComboBox.Items.Add("无可用串口");
                    comPortComboBox.SelectedIndex = 0;
                    LogMessage("警告: 未检测到可用串口！");
                }
            }
            catch (Exception ex)
            {
                comPortComboBox.Items.Add("无可用串口");
                comPortComboBox.SelectedIndex = 0;
                LogMessage($"错误: 枚举串口失败 - {ex.Message}");
            }
        }

        private void RefreshButton_Click(object sender, EventArgs e)
        {
            LoadAvailablePorts();
        }

        private void BaudRateComboBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (baudRateComboBox.SelectedItem != null && _serialPort != null && !_serialPort.IsOpen)
            {
                if (int.TryParse(baudRateComboBox.SelectedItem.ToString(), out int br))
                {
                    _serialPort.BaudRate = br;
                    LogMessage($"波特率设置为: {br}");
                }
            }
        }

        private void OpenButton_Click(object sender, EventArgs e)
        {
            if (_serialPort == null) InitializeSerialPort();

            if (_serialPort.IsOpen) return;

            if (comPortComboBox.SelectedIndex == -1 || comPortComboBox.SelectedItem.ToString() == "无可用串口")
            {
                MessageBox.Show("请选择有效的串口！", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                _serialPort.PortName = comPortComboBox.SelectedItem.ToString();
                if (int.TryParse(baudRateComboBox.SelectedItem.ToString(), out int br))
                    _serialPort.BaudRate = br;

                _receivedBuffer.Clear();
                _awaitingFrame = true;
                Interlocked.Increment(ref _serialSession);
                _serialPort.Open();
                RefreshReportStatus();

                openButton.Enabled = false;
                closeButton.Enabled = true;
                comPortComboBox.Enabled = false;
                baudRateComboBox.Enabled = false;
                refreshButton.Enabled = false;

                lblStatus.Text = "● 已连接";
                lblStatus.ForeColor = successColor;

                LogMessage($"成功连接到 {_serialPort.PortName}，波特率: {_serialPort.BaudRate}");
                LogMessage("等待接收数据...");
            }
            catch (UnauthorizedAccessException)
            {
                string port = comPortComboBox.SelectedItem.ToString();
                lblStatus.Text = "● 串口打开失败";
                lblStatus.ForeColor = dangerColor;
                LogMessage($"串口 {port} 被占用或访问受限。请关闭占用程序；用调试台联调时，两端须选择虚拟串口对的不同端口。", Color.Red);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"串口打开失败:\n{ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                LogMessage($"错误: 打开串口失败 - {ex.Message}");
            }
        }

        private void CloseButton_Click(object sender, EventArgs e)
        {
            CloseSerialPort();
        }

        private void CloseSerialPort()
        {
            Interlocked.Increment(ref _serialSession);
            _modeFeedback = _pendingCommand == null ? null : "串口已断开，未收到确认";
            _pendingCommand = null;
            try
            {
                if (_serialPort != null && _serialPort.IsOpen)
                {
                    _serialPort.Close();
                    LogMessage($"已断开串口 {_serialPort.PortName}");
                }
            }
            catch (Exception ex)
            {
                LogMessage($"错误: 关闭串口失败 - {ex.Message}");
            }

            openButton.Enabled = true;
            closeButton.Enabled = false;
            comPortComboBox.Enabled = true;
            baudRateComboBox.Enabled = true;
            refreshButton.Enabled = true;

            lblStatus.Text = "● 未连接";
            lblStatus.ForeColor = Color.Gray;
            RefreshReportStatus();
        }

        private void ClearButton_Click(object sender, EventArgs e)
        {
            _history.Clear();
            _lastReportAt = null;
            _modeStatus = _pendingCommand = _modeFeedback = null;
            logTextBox.Clear();
            _logCharCount = 0;

            tempLabel.Text = humLabel.Text = "--.-";
            waterLabel.Text = lightLabel.Text = "--";
            airQualityLabel.Text = servoLabel.Text = motorLabel.Text = buzzerLabel.Text = "待上报";
            airQualityLabel.ForeColor = servoLabel.ForeColor = motorLabel.ForeColor = buzzerLabel.ForeColor = textSecondaryColor;
            ShowSensorWarning(tempLabel, tempWarningLabel, "");
            ShowSensorWarning(humLabel, humWarningLabel, "");
            ShowSensorWarning(waterLabel, soilWarningLabel, "");
            _latestFrame = null;
            _displayedAlarm = null;
            TrySetIcon(tempIconPictureBox, "ICON\\温度.png");
            TrySetIcon(humIconPictureBox, "ICON\\湿度.png");
            TrySetIcon(waterIconPictureBox, "ICON\\水位.png");
            TrySetIcon(airQualityIconPictureBox, "ICON\\空气质量优状态.png");
            TrySetIcon(windowIconPictureBox, "ICON\\窗户-关状态.png");
            TrySetIcon(fanIconPictureBox, "ICON\\风扇-关状态.png");
            TrySetIcon(buzzerIconPictureBox, "ICON\\蜂鸣器-关状态.png");

            RefreshReportStatus();
            chartPanel.Invalidate();
            LogMessage("已清空历史数据");
        }

        private void ExportButton_Click(object sender, EventArgs e)
        {
            if (_history.Count == 0)
            {
                MessageBox.Show("没有数据可导出！", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Filter = "CSV文件|*.csv|所有文件|*.*";
                sfd.FileName = $"DHT11数据_{DateTime.Now:yyyyMMdd_HHmmss}.csv";

                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    try
                    {
                        using (StreamWriter sw = new StreamWriter(sfd.FileName, false, Encoding.UTF8))
                            WriteCsv(sw);
                        LogMessage($"数据已导出到: {sfd.FileName}");
                        MessageBox.Show("数据导出成功！", "成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"导出失败:\n{ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        LogMessage($"错误: 导出数据失败 - {ex.Message}");
                    }
                }
            }
        }

        private void WriteCsv(TextWriter writer)
        {
            writer.WriteLine("序号,温度(°C),湿度(%),土壤湿度(%),光照(%),空气质量,窗户状态,风扇状态,报警类型,时间戳");
            for (int i = 0; i < _history.Count; i++)
            {
                FrameData frame = _history[i];
                writer.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "{0},{1:F1},{2:F1},{3},{4},{5},{6},{7},{8},{9:yyyy-MM-dd HH:mm:ss.fff}",
                    i + 1, frame.Temp, frame.Hum, frame.Soil, frame.Light,
                    frame.Air, frame.Servo, frame.Motor, frame.Alarm, frame.ReceivedAt));
            }
        }

        // 关键修复：改进的串口数据接收处理
        private void SerialPort_DataReceived(object sender, SerialDataReceivedEventArgs e)
        {
            try
            {
                int session = Volatile.Read(ref _serialSession);
                // 读取所有可用数据到缓冲区
                int bytesToRead = _serialPort.BytesToRead;
                byte[] buffer = new byte[bytesToRead];
                int count = _serialPort.Read(buffer, 0, bytesToRead);
                string data = Encoding.UTF8.GetString(buffer, 0, count);

                _receivedBuffer.Append(data);

                // 处理缓冲区中的完整行（支持多种换行符）
                string bufferContent = _receivedBuffer.ToString();
                string[] lines = bufferContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

                // 处理除最后一个元素外的所有行（最后一个可能不完整）
                for (int i = 0; i < lines.Length - 1; i++)
                {
                    string line = lines[i].Trim();
                    if (!string.IsNullOrEmpty(line))
                    {
                        var receivedAt = DateTime.UtcNow;
                        BeginInvoke((MethodInvoker)(() =>
                        {
                            if (_serialPort.IsOpen && session == _serialSession)
                                ProcessReceivedLine(line, receivedAt);
                        }));
                    }
                }

                // 保留最后一个不完整的部分
                _receivedBuffer.Clear();
                _receivedBuffer.Append(lines[lines.Length - 1]);

                // 防止缓冲区无限增长
                if (_receivedBuffer.Length > 1000)
                {
                    _receivedBuffer.Clear();
                }
            }
            catch (Exception ex)
            {
                if (IsHandleCreated && !IsDisposed)
                {
                    try { BeginInvoke((MethodInvoker)(() => LogMessage($"数据接收错误: {ex.Message}"))); }
                    catch (InvalidOperationException) { }
                }
            }
        }

        private void ProcessReceivedLine(string line, DateTime receivedAt)
        {
            LogMessage($"接收: {line}");
            var parsed = ParseData(line);
            if (!parsed.HasValue)
            {
                LogMessage("解析失败: 数据格式不正确", Color.Red);
                return;
            }

            FrameData frame = parsed.Value;
            frame.ReceivedAt = receivedAt.ToLocalTime();
            EvaluateAlarm(ref frame);
            bool protocolChanged = _awaitingFrame || _latestFrame?.Protocol2 != frame.Protocol2;
            _latestFrame = frame;
            if (protocolChanged && !frame.Protocol2)
                LogMessage("设备使用旧版协议。上位机可判断环境报警，设备仍使用固件内置联动。", warningColor);

            _lastReportAt = receivedAt;
            _awaitingFrame = false;
            _modeStatus = frame.Mode;
            if (_pendingCommand != null && _commandSent && receivedAt >= _commandRequestedAt
                && receivedAt - _commandRequestedAt < ReportTimeout && CommandMatched(frame, _pendingCommand))
            {
                LogMessage("设备已确认：" + _pendingCommand, successColor);
                _pendingCommand = null;
                _modeFeedback = "设备已确认";
            }
            bool current = IsReportCurrent(DateTime.UtcNow);
            if (frame.Protocol2 && current)
            {
                if (_pendingCommand != null && !_commandSent) WritePendingCommand();
                else SendAlarmPolicy(frame);
            }

            tempLabel.Text = frame.Temp?.ToString("F1", CultureInfo.InvariantCulture) ?? "--.-";
            humLabel.Text = frame.Hum?.ToString("F1", CultureInfo.InvariantCulture) ?? "--.-";
            waterLabel.Text = frame.Soil?.ToString(CultureInfo.InvariantCulture) ?? "--";
            lightLabel.Text = frame.Light?.ToString(CultureInfo.InvariantCulture) ?? "--";
            airQualityLabel.Text = frame.Air == "bad" ? "污染" : frame.Air == "nice" ? "良好" : "待上报";
            servoLabel.Text = DeviceStateText(frame.Servo);
            motorLabel.Text = DeviceStateText(frame.Motor);
            servoLabel.ForeColor = frame.Servo == null ? textSecondaryColor : frame.Servo == "ON" ? successColor : darkColor;
            motorLabel.ForeColor = frame.Motor == null ? textSecondaryColor : frame.Motor == "ON" ? successColor : darkColor;

            TrySetIcon(windowIconPictureBox, frame.Servo == "ON" ? "ICON\\窗户-开状态.png" : "ICON\\窗户-关状态.png");
            TrySetIcon(fanIconPictureBox, frame.Motor == "ON" ? "ICON\\风扇-开状态.png" : "ICON\\风扇-关状态.png");

            RenderAlarm(frame);

            _history.Add(frame);
            if (_history.Count > MaxHistoryPoints) _history.RemoveAt(0);
            chartPanel.Invalidate();
            RefreshReportStatus();
            LogMessage($"解析成功: 温度={tempLabel.Text}°C, 湿度={humLabel.Text}%, 土壤湿度={waterLabel.Text}%, 光照={lightLabel.Text}%, 报警={frame.Alarm}");
            PublishDataToMqtt(frame);
        }

        private static string DeviceStateText(string state)
        {
            return state == "ON" ? "开启" : state == "OFF" ? "关闭" : "待上报";
        }

        private struct FrameData
        {
            public double? Temp;
            public double? Hum;
            public int? Soil;
            public int? Light;
            public string Servo;
            public string Motor;
            public string Air;
            public string Mode;
            public bool Warning;
            public bool Protocol2;
            public int? AppliedMask;
            public int DesiredMask;
            public string TempAlarm, HumAlarm, SoilAlarm, SmokeAlarm, ConfigVersion;
            public string Alarm;
            public DateTime ReceivedAt;
        }

        private static FrameData? ParseData(string line)
        {
            var frame = new FrameData
            {
                Temp = ReadMeasurement(line, @"(?:^|\s)Temp:(-?\d+(?:\.\d+)?)C(?=\s|$)", -50),
                Hum = ReadMeasurement(line, @"(?:^|\s)Humi:(\d+(?:\.\d+)?)%RH(?=\s|$)", 0),
                Soil = (int?)ReadMeasurement(line, @"(?:^|\s)Soil:(\d+)%(?:\(raw=\d+\))?(?=\s|$)", 0),
                Light = (int?)ReadMeasurement(line, @"(?:^|\s)Light:(\d+)%(?=\s|$)", 0),
                Servo = ReadState(line, @"(?:^|\s)Servo:(ON|OFF)(?=\s|$)"),
                Motor = ReadState(line, @"(?:^|\s)Motor:(ON|OFF)(?=\s|$)"),
                Air = ReadState(line, @"(?:^|\s)Air:(nice|bad)(?=\s|$)"),
                Mode = ReadState(line, @"(?:^|\s)Mode:(AUTO|MAN)(?=\s|$)"),
                Protocol2 = Regex.IsMatch(line, @"(?:^|\s)Protocol:2(?=\s|$)"),
                AppliedMask = int.TryParse(ReadState(line, @"(?:^|\s)AlarmMask:([0-9A-F])(?=\s|$)"),
                    NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int mask) ? (int?)mask : null,
                Warning = Regex.IsMatch(line, @"(?:^|\s)Warning$")
            };
            if (frame.Temp == null && frame.Hum == null && frame.Soil == null && frame.Light == null
                && frame.Servo == null && frame.Motor == null && frame.Air == null && frame.Mode == null
                && !line.StartsWith("DHT11 Read Failed!", StringComparison.Ordinal))
                return null;
            return frame;
        }

        private static string ReadState(string line, string pattern)
        {
            Match match = Regex.Match(line, pattern);
            return match.Success ? match.Groups[1].Value : null;
        }

        private static double? ReadMeasurement(string line, string pattern, double minimum)
        {
            string value = ReadState(line, pattern);
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                && number >= minimum && number <= 100)
                return number;
            return null;
        }

        private bool IsReportCurrent(DateTime now)
        {
            return _serialPort.IsOpen && !_awaitingFrame && _lastReportAt.HasValue
                && now - _lastReportAt.Value < ReportTimeout;
        }

        private void RefreshReportStatus()
        {
            DateTime now = DateTime.UtcNow;
            bool connected = _serialPort.IsOpen;
            bool current = IsReportCurrent(now);
            if (_pendingCommand != null && now - _commandRequestedAt >= ReportTimeout)
            {
                _pendingCommand = null;
                _modeFeedback = "未收到设备确认";
                LogMessage(_modeFeedback);
            }

            reportStatusLabel.Text = !_lastReportAt.HasValue ? "等待设备上报"
                : $"{(current ? "最近接收" : "上次数据")} {_lastReportAt.Value.ToLocalTime():HH:mm:ss}";
            reportStatusLabel.ForeColor = current ? successColor : _lastReportAt.HasValue ? warningColor : textSecondaryColor;
            modeStatusLabel.Text = !current ? "● 待上报"
                : _modeStatus == "MAN" ? "● 手动模式" : _modeStatus == "AUTO" ? "● 自动模式" : "● 模式未知";
            modeStatusLabel.ForeColor = !current || _modeStatus == null ? textSecondaryColor
                : _modeStatus == "MAN" ? warningColor : successColor;
            modeFeedbackLabel.Text = _modeFeedback ?? "";
            modeStatusLabel.Top = _modeFeedback == null ? 26 : 14;
            int selection = !current ? -1 : _modeStatus == "MAN" ? 1 : _modeStatus == "AUTO" ? 0 : -1;
            modeSegment.SelectedIndex = selection;
            modeSegment.Enabled = connected && _pendingCommand == null && (_latestFrame?.Protocol2 != true || current);
            bool manual = selection == 1 && _pendingCommand == null;
            servoOnButton.Enabled = servoOffButton.Enabled = motorOnButton.Enabled = motorOffButton.Enabled = manual;
        }

        /// <summary>
        /// 安全地把动作投递到 UI 线程。
        /// 修复: 原代码在后台线程里裸调 this.Invoke, 关窗瞬间句柄已销毁会抛 ObjectDisposedException,
        ///       而 catch 块里再 Invoke 一次会二次抛出, 异常逃出 SerialPort.DataReceived 落到线程池 →
        ///       .NET Framework 直接终止进程。所有跨线程 UI 更新统一走这里。
        /// </summary>
        private bool SafeInvoke(Action action)
        {
            try
            {
                if (IsDisposed || Disposing || !IsHandleCreated) return false;
                if (InvokeRequired)
                {
                    Invoke((MethodInvoker)delegate { action(); });
                }
                else
                {
                    action();
                }
                return true;
            }
            catch (ObjectDisposedException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        private void LogMessage(string message, Color? color = null)
        {
            try
            {
                string timestamp = DateTime.Now.ToString("HH:mm:ss.fff");
                string logEntry = $"[{timestamp}] {message}\r\n";

                SafeInvoke(() => UpdateLogTextBox(logEntry));
            }
            catch { }
        }

        private void UpdateLogTextBox(string logEntry)
        {
            logTextBox.AppendText(logEntry);
            _logCharCount += logEntry.Length;

            // 修复: 原实现只追加不回收, 4 行/秒 → 每小时 1MB+, AppendText/ScrollToCaret 都是 O(n), 跑半天界面明显卡。
            //       超过上限时砍掉前半部分, 只保留最近的 MaxLogTextLength/2 个字符。
            //       用 _logCharCount 记账而不是每帧读 logTextBox.TextLength (后者要跨进程取长度, 且日志长了会拖慢整体刷新)。
            if (_logCharCount > MaxLogTextLength)
            {
                int keepLength = MaxLogTextLength / 2;
                string current = logTextBox.Text;
                int cut = current.Length > keepLength ? current.Length - keepLength : 0;
                logTextBox.Text = current.Substring(cut);
                _logCharCount = logTextBox.TextLength;
                logTextBox.SelectionStart = logTextBox.TextLength;
                logTextBox.SelectionLength = 0;
            }

            if (autoScrollCheckBox.Checked)
            {
                logTextBox.SelectionStart = logTextBox.TextLength;
                logTextBox.ScrollToCaret();
            }
        }

        private void ChartPanel_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(chartBgColor);

            var rect = chartPanel.ClientRectangle;
            int leftMargin = 60;
            int rightMargin = 150;
            int topMargin = 30;
            int bottomMargin = 50;

            int left = rect.Left + leftMargin;
            int top = rect.Top + topMargin;
            int right = rect.Right - rightMargin;
            int bottom = rect.Bottom - bottomMargin;

            if (right <= left || bottom <= top) return;

            // 绘制背景网格
            DrawGrid(g, left, top, right, bottom);

            // 绘制坐标轴
            using (var axisPen = new Pen(darkColor, 2))
            {
                g.DrawLine(axisPen, left, top, left, bottom);           // Y轴
                g.DrawLine(axisPen, left, bottom, right, bottom);       // X轴
            }

            // 绘制Y轴刻度 (左侧：温度 0-40°C)
            DrawTemperatureYAxis(g, left, top, bottom);

            // 绘制Y轴刻度 (右侧：湿度 0-100%)
            DrawHumidityYAxis(g, right, top, bottom);

            // 绘制X轴刻度
            DrawXAxis(g, left, right, bottom);

            DrawSeries(g, f => f.Temp, dangerColor, 40, left, top, right, bottom);
            DrawSeries(g, f => f.Hum, primaryColor, 100, left, top, right, bottom);
            DrawSeries(g, f => f.Soil, Color.FromArgb(255, 193, 7), 100, left, top, right, bottom);
            DrawSeries(g, f => f.Light, Color.FromArgb(255, 152, 0), 100, left, top, right, bottom);

            DrawLegend(g, right + 44, top);

            // 点数显示在图例上方。
            using (var titleFont = new Font("微软雅黑", 9F, FontStyle.Bold))
            using (var titleBrush = new SolidBrush(textSecondaryColor))
            {
                string title = $"数据点数: {_history.Count}/{MaxHistoryPoints}";
                g.DrawString(title, titleFont, titleBrush, right + 38, top - 27);
            }
        }

        // 水平网格分段数。温度轴与湿度轴都用这个值, 保证三者的刻度线重合。
        private static int ChartHorizontalSteps(int height)
        {
            return height >= 150 ? 10 : height >= 75 ? 5 : 2;
        }
        // 垂直网格分段数
        private const int ChartVSteps = 10;

        private void DrawGrid(Graphics g, int left, int top, int right, int bottom)
        {
            using (var gridPen = new Pen(Color.FromArgb(230, 230, 230), 1))
            {
                gridPen.DashStyle = DashStyle.Dot;

                // 水平网格线
                // 修复: 原来 hSteps=8, 而 DrawHumidityYAxis 用 steps=10 → 右侧 0/10/…/100 的刻度全落在网格线之间。
                //       统一为 ChartHSteps=10: 温度 0/4/…/40、湿度 0/10/…/100 都正好落在网格线上。
                int hSteps = ChartHorizontalSteps(bottom - top);
                for (int i = 0; i <= hSteps; i++)
                {
                    int y = top + (bottom - top) * i / hSteps;
                    g.DrawLine(gridPen, left, y, right, y);
                }

                // 垂直网格线
                int vSteps = ChartVSteps;
                for (int i = 0; i <= vSteps; i++)
                {
                    int x = left + (right - left) * i / vSteps;
                    g.DrawLine(gridPen, x, top, x, bottom);
                }
            }
        }

        private void DrawTemperatureYAxis(Graphics g, int x, int top, int bottom)
        {
            using (var font = new Font("Arial", 9F))
            using (var brush = new SolidBrush(dangerColor))
            using (var tickPen = new Pen(darkColor, 1))   // 修复: 原来在循环里 9 次 new Pen 且从不释放
            {
                int steps = ChartHorizontalSteps(bottom - top);
                for (int i = 0; i <= steps; i++)
                {
                    int y = bottom - (bottom - top) * i / steps;
                    double value = 40.0 * i / steps;  // 0-40度

                    // 刻度线
                    g.DrawLine(tickPen, x - 5, y, x, y);

                    // 刻度值
                    string label = value.ToString("F0", CultureInfo.InvariantCulture);
                    SizeF size = g.MeasureString(label, font);
                    g.DrawString(label, font, brush, x - size.Width - 10, y - size.Height / 2);
                }

                // Y轴标签
                using (var labelFont = new Font("微软雅黑", 10F, FontStyle.Bold))
                {
                    string axisLabel = "温度(°C)";
                    SizeF labelSize = g.MeasureString(axisLabel, labelFont);
                    g.DrawString(axisLabel, labelFont, brush, x - labelSize.Width + 2, top - 25);
                }
            }
        }

        private void DrawHumidityYAxis(Graphics g, int x, int top, int bottom)
        {
            using (var font = new Font("Arial", 9F))
            using (var brush = new SolidBrush(primaryColor))
            using (var tickPen = new Pen(darkColor, 1))   // 修复: 原来在循环里 11 次 new Pen 且从不释放
            {
                int steps = ChartHorizontalSteps(bottom - top);
                for (int i = 0; i <= steps; i++)
                {
                    int y = bottom - (bottom - top) * i / steps;
                    double value = 100.0 * i / steps;  // 0-100%

                    // 刻度线
                    g.DrawLine(tickPen, x, y, x + 5, y);

                    // 刻度值
                    string label = value.ToString("F0", CultureInfo.InvariantCulture);
                    g.DrawString(label, font, brush, x + 10, y - font.Height / 2);
                }

                // Y轴标签
                using (var labelFont = new Font("微软雅黑", 10F, FontStyle.Bold))
                {
                    string axisLabel = "湿度(%)";
                    g.DrawString(axisLabel, labelFont, brush, x - 62, top - 25);
                }
            }
        }

        private void DrawXAxis(Graphics g, int left, int right, int bottom)
        {
            using (var font = new Font("Arial", 9F))
            using (var brush = new SolidBrush(darkColor))
            {
                // X轴标签
                string label = "数据序号 →";
                SizeF size = g.MeasureString(label, font);
                g.DrawString(label, font, brush, (left + right) / 2 - size.Width / 2, bottom + 25);
            }
        }

        private void DrawSeries(Graphics g, Func<FrameData, double?> select, Color color, double maximum,
                                int left, int top, int right, int bottom)
        {
            if (_history.Count == 0) return;
            float xStep = (float)(right - left) / Math.Max(1, _history.Count - 1);

            using (var pen = new Pen(color, 3))
            using (var shadowPen = new Pen(Color.FromArgb(50, color), 5))
            using (var pointBrush = new SolidBrush(color))
            {
                pen.LineJoin = LineJoin.Round;
                PointF? previous = null;
                for (int i = 0; i < _history.Count; i++)
                {
                    double? value = select(_history[i]);
                    if (!value.HasValue)
                    {
                        previous = null;
                        continue;
                    }

                    float x = left + i * xStep;
                    double ratio = Math.Max(0, Math.Min(1, value.Value / maximum));
                    float y = bottom - (float)(ratio * (bottom - top));
                    var current = new PointF(x, y);
                    if (previous.HasValue)
                    {
                        g.DrawLine(shadowPen, previous.Value, current);
                        g.DrawLine(pen, previous.Value, current);
                    }
                    g.FillEllipse(pointBrush, x - 3, y - 3, 6, 6);
                    previous = current;
                }
            }
        }

        private void DrawLegend(Graphics g, int x, int y)
        {
            // 修复: 原来 4 组图例各自 new Pen + new SolidBrush 且全部不释放(每次重绘漏 8 个 GDI 句柄),
            //       改成按颜色复用 4 个 Pen + 4 个 Brush, 统一 using 释放。
            Color waterColor = Color.FromArgb(255, 193, 7);
            Color lightColor = Color.FromArgb(255, 152, 0);

            using (var font = new Font("微软雅黑", 9F))
            using (var tempPen = new Pen(dangerColor, 3))
            using (var humPen = new Pen(primaryColor, 3))
            using (var waterPen = new Pen(waterColor, 3))
            using (var lightPen = new Pen(lightColor, 3))
            using (var tempBrush = new SolidBrush(dangerColor))
            using (var humBrush = new SolidBrush(primaryColor))
            using (var waterBrush = new SolidBrush(waterColor))
            using (var lightBrush = new SolidBrush(lightColor))
            {
                // 温度图例
                g.DrawLine(tempPen, x, y + 5, x + 30, y + 5);
                g.FillEllipse(tempBrush, x + 12, y + 2, 6, 6);
                g.DrawString("温度", font, tempBrush, x + 35, y);

                // 湿度图例
                g.DrawLine(humPen, x, y + 25, x + 30, y + 25);
                g.FillEllipse(humBrush, x + 12, y + 22, 6, 6);
                g.DrawString("湿度", font, humBrush, x + 35, y + 20);

                // 土壤湿度图例
                g.DrawLine(waterPen, x, y + 45, x + 30, y + 45);
                g.FillEllipse(waterBrush, x + 12, y + 42, 6, 6);
                g.DrawString("土壤湿度", font, waterBrush, x + 35, y + 40);

                // 光照图例
                g.DrawLine(lightPen, x, y + 65, x + 30, y + 65);
                g.FillEllipse(lightBrush, x + 12, y + 62, 6, 6);
                g.DrawString("光照", font, lightBrush, x + 35, y + 60);
            }
        }

        private void Form1_FormClosing(object sender, FormClosingEventArgs e)
        {
            _reportTimer.Dispose();
            try
            {
                // 断开串口
                if (_serialPort != null && _serialPort.IsOpen)
                {
                    _serialPort.DataReceived -= SerialPort_DataReceived;
                    _serialPort.Close();
                    _serialPort.Dispose();
                }

                // 断开MQTT
                // 修复: 原来在 UI 线程上 _mqttClient.DisconnectAsync().Wait(1000) 同步等异步,
                //       最轻是每次关窗固定僵 1 秒, 最重是 SynchronizationContext 捕获导致死锁。
                //       改为把断开动作丢到线程池执行, UI 线程只用 Task.WhenAny 做有超时的等待,
                //       超时后照样继续关窗(不再无限期阻塞), 最后无论成功与否都释放客户端。
                if (_mqttClient != null)
                {
                    try
                    {
                        var disconnectTask = Task.Run(async () =>
                        {
                            if (_mqttClient.IsConnected)
                            {
                                await _mqttClient.DisconnectAsync();
                            }
                        });

                        if (!disconnectTask.Wait(1500))
                        {
                            System.Diagnostics.Debug.WriteLine("MQTT 断开超时, 继续关闭窗口");
                        }
                    }
                    catch { }
                    finally
                    {
                        try { _mqttClient.Dispose(); } catch { }
                    }
                }


                // 释放图标缓存(必须在窗体销毁前, 且此时不再有后台线程取用)
                DisposeIconCache();
            }
            catch { }
        }

        // 窗口尺寸变化: 统一交给 ApplyResponsiveLayout 重算全部坐标,
        // 不再像原实现那样「构造写一套、Resize 改另一套」, 两套数值不一致就会错位。
        private void Form1_Resize(object sender, EventArgs e)
        {
            if (this.WindowState == FormWindowState.Minimized) return;

            try
            {
                ApplyResponsiveLayout();
            }
            catch { }
        }

        /// <summary>用户点了顶栏「注销」: 置位后关闭本窗体, Program.cs 会据此回到登录页。</summary>
        public bool LogoutRequested { get; private set; }

        private void LogoutButton_Click(object sender, EventArgs e)
        {
            if (MessageBox.Show("确定要注销当前账号并返回登录页吗?", "注销",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            LogoutRequested = true;
            this.Close();
        }

#region MQTT相关方法

        // 初始化MQTT客户端
        private void InitializeMqttClient()
        {
            try
            {
                var factory = new MqttFactory();
                _mqttClient = factory.CreateMqttClient();

                // 修复: 处理器在这里挂载一次即可, 客户端对象全生命周期只有这一个,
                //       不能放在 SubscribeToTopic 里(每重连一次就多挂一份, 命令会被重复转发到串口)。
                AttachMqttMessageHandler();

                LogMessage("MQTT客户端已初始化");
            }
            catch (Exception ex)
            {
                LogMessage($"MQTT客户端初始化失败: {ex.Message}", Color.Red);
            }
        }

        /// <summary>
        /// 解析 MQTT Broker 地址。支持 host / host:port / mqtt://host:port 三种写法, 端口非法时返回 false。
        /// </summary>
        private static bool TryParseBrokerAddress(string text, out string server, out int port)
        {
            server = null;
            port = 1883;

            if (string.IsNullOrWhiteSpace(text)) return false;

            string s = text.Trim();

            // 容忍带 scheme 的写法 (mqtt:// / tcp://)
            int schemeIndex = s.IndexOf("://", StringComparison.Ordinal);
            if (schemeIndex >= 0)
            {
                s = s.Substring(schemeIndex + 3);
            }

            // 去掉可能存在的路径部分
            int slashIndex = s.IndexOf('/');
            if (slashIndex >= 0)
            {
                s = s.Substring(0, slashIndex);
            }

            if (s.Length == 0) return false;

            string[] parts = s.Split(':');
            if (parts.Length > 2) return false;   // IPv6 未做支持, 明确拒绝而不是静默截断

            server = parts[0].Trim();
            if (server.Length == 0) return false;

            if (parts.Length == 2)
            {
                if (!int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port)) return false;
                if (port <= 0 || port > 65535) return false;
            }

            return true;
        }

        // MQTT连接按钮点击事件
        private async void MqttConnectButton_Click(object sender, EventArgs e)
        {
            await ConnectMqttAsync(true);
        }

        private async Task ConnectMqttAsync(bool showErrors)
        {
            if (_mqttConnecting || _mqttClient.IsConnected) return;
            _mqttConnecting = true;
            mqttConnectButton.Enabled = false;
            try
            {
                if (string.IsNullOrWhiteSpace(mqttBrokerTextBox.Text))
                {
                    if (showErrors) MessageBox.Show("请输入MQTT服务器地址!", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (string.IsNullOrWhiteSpace(mqttTopicTextBox.Text))
                {
                    if (showErrors) MessageBox.Show("请输入MQTT发布主题!", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // 解析服务器地址和端口
                // 修复: 原来裸用 int.Parse, 填 "192.168.1.5:abc" 会抛 FormatException;
                //       且 Split(':') 不支持 mqtt://host:1883 这类带 scheme 的写法。改用 TryParse 给出明确提示。
                string brokerText = mqttBrokerTextBox.Text.Trim();
                string server;
                int port;

                if (!TryParseBrokerAddress(brokerText, out server, out port))
                {
                    if (showErrors) MessageBox.Show("MQTT服务器地址格式不正确, 正确示例: 192.168.1.5:1883", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // 读取发布主题和订阅主题
                _mqttPublishTopic = mqttTopicTextBox.Text.Trim();
                _mqttSubscribeTopic = mqttSubscribeTopicTextBox.Text.Trim();

                if (_mqttPublishTopic.IndexOfAny(new[] { '#', '+', '\0' }) >= 0
                    || _mqttSubscribeTopic.IndexOfAny(new[] { '#', '+', '\0' }) >= 0
                    || _mqttSubscribeTopic == _mqttPublishTopic || _mqttSubscribeTopic == _mqttPublishTopic + "/config")
                {
                    LogMessage("MQTT 主题必须是不同的具体主题，且控制主题不能占用配置主题。", warningColor);
                    if (showErrors) MessageBox.Show("请填写不同的具体主题，控制主题不能与报警配置主题重合。", "MQTT 设置");
                    return;
                }

                UpdateMqttStatus("连接中...", Color.Orange);
                LogMessage($"正在连接MQTT服务器: {mqttBrokerTextBox.Text}");

                // 创建连接选项
                var options = new MqttClientOptionsBuilder()
                    .WithTcpServer(server, port)
                    .WithClientId("DHT11_Client_" + Guid.NewGuid().ToString())
                    .WithCleanSession()
                    .Build();

                // 连接到MQTT服务器
                var result = await _mqttClient.ConnectAsync(options);

                if (result.ResultCode == MqttClientConnectResultCode.Success)
                {
                    UpdateMqttStatus("已连接", Color.Green);
                    mqttConnectButton.Enabled = false;
                    mqttDisconnectButton.Enabled = true;
                    mqttBrokerTextBox.Enabled = false;
                    mqttTopicTextBox.Enabled = false;
                    mqttSubscribeTopicTextBox.Enabled = false;

                    LogMessage($"MQTT连接成功: {mqttBrokerTextBox.Text}", Color.Green);
                    LogMessage($"发布主题: {_mqttPublishTopic}");

                    try
                    {
                        SaveSettings("mqtt.json", new BrokerSettings
                        {
                            Address = brokerText, DataTopic = _mqttPublishTopic, ControlTopic = _mqttSubscribeTopic
                        });
                    }
                    catch (Exception ex)
                    {
                        LogMessage("保存 MQTT 连接设置失败：" + ex.Message, warningColor);
                    }
                    await PublishAlarmConfigAsync();

                    // 订阅主题
                    if (!string.IsNullOrWhiteSpace(_mqttSubscribeTopic))
                    {
                        await SubscribeToTopic(_mqttSubscribeTopic);
                    }
                }
                else
                {
                    UpdateMqttStatus("连接失败", Color.Red);
                    LogMessage($"MQTT连接失败: {result.ResultCode}", Color.Red);
                    if (showErrors) MessageBox.Show($"MQTT连接失败: {result.ResultCode}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                UpdateMqttStatus("连接失败", Color.Red);
                LogMessage($"MQTT连接异常: {ex.Message}", Color.Red);
                if (showErrors) MessageBox.Show($"连接MQTT服务器失败: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _mqttConnecting = false;
                if (!IsDisposed) mqttConnectButton.Enabled = !_mqttClient.IsConnected;
            }
        }

        // MQTT断开按钮点击事件
        private async void MqttDisconnectButton_Click(object sender, EventArgs e)
        {
            try
            {
                if (_mqttClient != null && _mqttClient.IsConnected)
                {
                    await _mqttClient.DisconnectAsync();
                    UpdateMqttStatus("未连接", Color.Gray);
                    mqttConnectButton.Enabled = true;
                    mqttDisconnectButton.Enabled = false;
                    mqttBrokerTextBox.Enabled = true;
                    mqttTopicTextBox.Enabled = true;
                    mqttSubscribeTopicTextBox.Enabled = true;

                    LogMessage("MQTT已断开连接");
                }
            }
            catch (Exception ex)
            {
                LogMessage($"MQTT断开连接失败: {ex.Message}", Color.Red);
                MessageBox.Show($"断开MQTT连接失败: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // 自动发布复选框状态改变事件
        private void MqttAutoPublishCheckBox_CheckedChanged(object sender, EventArgs e)
        {
            _mqttAutoPublish = mqttAutoPublishCheckBox.Checked;
            LogMessage($"自动发布MQTT数据: {(_mqttAutoPublish ? "已开启" : "已关闭")}");
        }

        // 发布温湿度数据到MQTT(温湿度可空: DHT11失败帧仍发布其余字段)
        private async void PublishDataToMqtt(FrameData frame)
        {
            try
            {
                if (_mqttClient == null || !_mqttClient.IsConnected || !_mqttAutoPublish) return;

                string mode = frame.Mode == "MAN" ? "manual" : frame.Mode == "AUTO" ? "auto" : null;
                var alarmStatus = new Dictionary<string, string>
                {
                    ["temperature"] = frame.TempAlarm, ["humidity"] = frame.HumAlarm,
                    ["soilMoisture"] = frame.SoilAlarm, ["smoke"] = frame.SmokeAlarm
                };
                string jsonData = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new
                {
                    timestamp = frame.ReceivedAt.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                    temperature = frame.Temp, humidity = frame.Hum, soilMoisture = frame.Soil, lightPercent = frame.Light,
                    airQuality = frame.Air, servoStatus = frame.Servo, motorStatus = frame.Motor, mode,
                    alarmType = frame.Alarm, hasAlarm = frame.DesiredMask != 0, configVersion = frame.ConfigVersion,
                    alarmStatus, alarms = alarmStatus.Where(item => item.Value == "alarm").Select(item => item.Key).ToArray(),
                    alarmMask = frame.DesiredMask, deviceAlarmMask = frame.AppliedMask
                });

                var message = new MqttApplicationMessageBuilder()
                    .WithTopic(_mqttPublishTopic)
                    .WithPayload(jsonData)
                    .WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce)
                    .WithRetainFlag(false)
                    .Build();

                await _mqttClient.PublishAsync(message);
                LogMessage($"[MQTT发送] 温度:{frame.Temp}°C 湿度:{frame.Hum}% 土壤湿度:{frame.Soil}% 光照:{frame.Light}% 空气:{frame.Air} 模式:{mode} 报警:{frame.Alarm}", Color.Blue);
            }
            catch (Exception ex)
            {
                LogMessage($"MQTT发布数据失败: {ex.Message}", Color.Red);
            }
        }

        // 更新MQTT连接状态标签
        private void UpdateMqttStatus(string status, Color color)
        {
            // 修复: 原来直接 Invoke, 关窗瞬间会抛 ObjectDisposedException 到 MQTT 回调线程; 统一走 SafeInvoke。
            SafeInvoke(delegate
            {
                mqttStatusLabel.Text = "● " + status;
                mqttStatusLabel.ForeColor = color;
            });
        }

        // 订阅MQTT主题
        private async Task SubscribeToTopic(string topic)
        {
            try
            {
                var subscribeOptions = new MqttClientSubscribeOptionsBuilder()
                    .WithTopicFilter(topic)
                    .Build();

                await _mqttClient.SubscribeAsync(subscribeOptions);
                LogMessage($"已订阅主题: {topic}", Color.Green);

                // 修复: 原来在这里 += OnMqttMessageReceived。_mqttClient 只在 InitializeMqttClient 创建一次,
                //       用户"断开→重连"一次就多挂一个处理器 → 一条 MQTT 命令被转发到串口 N 次(小程序按一次开窗,
                //       STM32 收到多次 DUOJ-1)。而且该 += 被"订阅主题非空"门控, 订阅主题留空时处理器压根不挂载,
                //       小程序控制彻底失灵。现在改为在 InitializeMqttClient 里只挂一次, 并用 _mqttHandlerAttached 防重。
                AttachMqttMessageHandler();
            }
            catch (Exception ex)
            {
                LogMessage($"订阅主题失败: {ex.Message}", Color.Red);
            }
        }

        // 挂载 MQTT 消息处理器(全生命周期只挂一次)
        private void AttachMqttMessageHandler()
        {
            if (_mqttClient == null || _mqttHandlerAttached) return;
            _mqttClient.ApplicationMessageReceivedAsync += OnMqttMessageReceived;
            _mqttHandlerAttached = true;
        }

        // MQTT消息接收处理
        private Task OnMqttMessageReceived(MqttApplicationMessageReceivedEventArgs e)
        {
            try
            {
                string topic = e.ApplicationMessage.Topic;
                string payload = Encoding.UTF8.GetString(e.ApplicationMessage.PayloadSegment.Array,
                    e.ApplicationMessage.PayloadSegment.Offset,
                    e.ApplicationMessage.PayloadSegment.Count).Trim();

                // 只处理订阅的控制主题, 防止其他发布者的消息被误转发到串口
                if (topic != _mqttSubscribeTopic || e.ApplicationMessage.Retain)
                {
                    return Task.CompletedTask;
                }

                // 在UI线程中处理
                SafeInvoke(delegate
                {
                    switch (payload)
                    {
                        case "mode-0":
                        case "mode-1":
                        case "DUOJ-0":
                        case "DUOJ-1":
                        case "MOTOR-0":
                        case "MOTOR-1":
                            break;
                        default:
                            LogMessage($"[MQTT忽略] 主题:{topic}，消息不是设备控制指令。请检查订阅主题（默认 green/control）。", Color.Orange);
                            return;
                    }

                    LogMessage($"[MQTT接收] 主题:{topic} 消息:{payload}", Color.Purple);

                    SendSerialCommand(payload, false);
                });
            }
            catch (Exception ex)
            {
                LogMessage($"处理MQTT消息失败: {ex.Message}", Color.Red);
            }

            return Task.CompletedTask;
        }

        #endregion

        #region 设备控制方法

        // 发送串口命令
        private void SendSerialCommand(string command, bool local = true)
        {
            var now = DateTime.UtcNow;
            bool current = IsReportCurrent(now);
            string reason = !_serialPort.IsOpen ? "串口未连接"
                : _pendingCommand != null ? "上一条指令仍在等待设备回报"
                : _latestFrame?.Protocol2 == true && !current ? "请等待设备重新上报"
                : !command.StartsWith("mode-", StringComparison.Ordinal) && (!current || _modeStatus != "MAN")
                    ? "请等待设备回报手动模式" : null;
            if (reason != null)
            {
                LogMessage($"{command} 未发送：{reason}", warningColor);
                if (local) MessageBox.Show(this, reason, "设备控制");
                return;
            }

            _pendingCommand = command;
            _commandSent = false;
            _commandRequestedAt = now;
            _modeFeedback = "等待设备回报";
            // 新协议每个上报周期只发一条命令，避免覆盖固件单行接收缓存。
            if (_latestFrame?.Protocol2 != true) WritePendingCommand();
            RefreshReportStatus();
        }

        private void WritePendingCommand()
        {
            try
            {
                _serialPort.WriteLine(_pendingCommand);
                _commandSent = true;
                _commandRequestedAt = DateTime.UtcNow;
                LogMessage("发送命令：" + _pendingCommand, Color.Blue);
            }
            catch (Exception ex)
            {
                _modeFeedback = "指令写入失败";
                LogMessage($"{_serialPort.PortName} {_pendingCommand} 写入失败：{ex.Message}", dangerColor);
                _pendingCommand = null;
            }
        }

        private void RequestMode(int index)
        {
            SendSerialCommand(index == 0 ? "mode-0" : "mode-1");
        }

        private static bool CommandMatched(FrameData frame, string command)
        {
            switch (command)
            {
                case "mode-0": return frame.Mode == "AUTO";
                case "mode-1": return frame.Mode == "MAN";
                case "DUOJ-0": return frame.Servo == "OFF";
                case "DUOJ-1": return frame.Servo == "ON";
                case "MOTOR-0": return frame.Motor == "OFF";
                case "MOTOR-1": return frame.Motor == "ON";
                default: return false;
            }
        }

        // 舵机关按钮
        private void ServoOffButton_Click(object sender, EventArgs e)
        {
            SendSerialCommand("DUOJ-0");
        }

        // 舵机开按钮
        private void ServoOnButton_Click(object sender, EventArgs e)
        {
            SendSerialCommand("DUOJ-1");
        }

        // 电机关按钮
        private void MotorOffButton_Click(object sender, EventArgs e)
        {
            SendSerialCommand("MOTOR-0");
        }

        // 电机开按钮
        private void MotorOnButton_Click(object sender, EventArgs e)
        {
            SendSerialCommand("MOTOR-1");
        }

        #endregion
    }
}
