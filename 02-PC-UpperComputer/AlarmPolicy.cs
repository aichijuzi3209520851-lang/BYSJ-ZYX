using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using MQTTnet;

namespace DHT11
{
    public partial class Form1
    {
        private static readonly string SettingsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BYSJ-ZYX");
        private AlarmConfiguration _alarmConfig;
        private readonly SemaphoreSlim _configPublisher = new SemaphoreSlim(1);
        private RoundedButton alarmSettingsButton;
        private FrameData? _latestFrame;

        private sealed class AlarmConfiguration
        {
            public decimal Temperature { get; set; } = 26;
            public decimal Humidity { get; set; } = 85;
            public decimal Soil { get; set; } = 40;
            public bool TemperatureEnabled { get; set; } = true;
            public bool HumidityEnabled { get; set; } = true;
            public bool SoilEnabled { get; set; } = true;
            public bool SmokeEnabled { get; set; } = true;
            public bool ConnectOnStart { get; set; } = true;
            public string Version { get; set; } = "default-v1";
            public string UpdatedAt { get; set; }

            public bool IsValid()
            {
                return Temperature >= -50 && Temperature <= 100 && Humidity >= 0 && Humidity <= 100
                    && Soil >= 0 && Soil <= 100 && !string.IsNullOrWhiteSpace(Version);
            }
        }

        private sealed class BrokerSettings
        {
            public string Address { get; set; }
            public string DataTopic { get; set; }
            public string ControlTopic { get; set; }
        }

        private static T LoadSettings<T>(string file) where T : class
        {
            string path = Path.Combine(SettingsDirectory, file);
            if (!File.Exists(path)) return null;
            return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(path));
        }

        private static void SaveSettings(string file, object settings)
        {
            Directory.CreateDirectory(SettingsDirectory);
            string path = Path.Combine(SettingsDirectory, file);
            string temporary = Path.Combine(SettingsDirectory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(settings));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        private void LoadSavedSettings()
        {
            _alarmConfig = new AlarmConfiguration();
            try
            {
                var saved = LoadSettings<AlarmConfiguration>("alarm.json");
                if (saved != null && saved.IsValid()) _alarmConfig = saved;
                else if (saved != null) LogMessage("报警设置超出允许范围，已使用默认值。", warningColor);
            }
            catch (Exception ex)
            {
                LogMessage("读取报警设置失败，已使用默认值：" + ex.Message, warningColor);
            }

            try
            {
                var saved = LoadSettings<BrokerSettings>("mqtt.json");
                if (saved == null) return;
                mqttBrokerTextBox.Text = saved.Address;
                mqttTopicTextBox.Text = saved.DataTopic;
                mqttSubscribeTopicTextBox.Text = saved.ControlTopic;
                if (_alarmConfig.ConnectOnStart && !string.IsNullOrWhiteSpace(saved.Address))
                    Shown += async (sender, args) => await ConnectMqttAsync(false);
            }
            catch (Exception ex)
            {
                LogMessage("读取 MQTT 设置失败：" + ex.Message, warningColor);
            }
        }

        private async void ShowAlarmSettings(object sender, EventArgs args)
        {
            using (var dialog = new Form
            {
                Text = "报警设置", StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                ShowInTaskbar = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Font = Font
            })
            using (var layout = new TableLayoutPanel { AutoSize = true, Padding = new Padding(16), ColumnCount = 3 })
            {
                dialog.Controls.Add(layout);
                var temp = AddThresholdRow(layout, 0, "温度", "°C", -50, _alarmConfig.Temperature, _alarmConfig.TemperatureEnabled);
                var humidity = AddThresholdRow(layout, 1, "空气湿度", "%RH", 0, _alarmConfig.Humidity, _alarmConfig.HumidityEnabled);
                var soil = AddThresholdRow(layout, 2, "土壤湿度", "%", 0, _alarmConfig.Soil, _alarmConfig.SoilEnabled);
                var smoke = new CheckBox { Text = "检测到烟雾时报警", Checked = _alarmConfig.SmokeEnabled, AutoSize = true };
                var startup = new CheckBox { Text = "启动时连接上次成功的 MQTT 服务器", Checked = _alarmConfig.ConnectOnStart, AutoSize = true };
                var note = new Label { Text = "数值严格超过上限才报警。光照只监测。", AutoSize = true };
                foreach (Control control in new Control[] { smoke, startup, note })
                {
                    layout.Controls.Add(control);
                    layout.SetColumnSpan(control, 3);
                }
                var save = new Button { Text = "保存", DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel };
                layout.Controls.Add(save, 1, 6);
                layout.Controls.Add(cancel, 2, 6);
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;

                while (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    var config = new AlarmConfiguration
                    {
                        Temperature = temp.Item2.Value, TemperatureEnabled = temp.Item1.Checked,
                        Humidity = humidity.Item2.Value, HumidityEnabled = humidity.Item1.Checked,
                        Soil = soil.Item2.Value, SoilEnabled = soil.Item1.Checked,
                        SmokeEnabled = smoke.Checked, ConnectOnStart = startup.Checked,
                        Version = Guid.NewGuid().ToString("N"), UpdatedAt = DateTimeOffset.UtcNow.ToString("o")
                    };
                    try
                    {
                        SaveSettings("alarm.json", config);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "无法保存报警设置：" + ex.Message, "报警设置");
                        continue;
                    }

                    _alarmConfig = config;
                    LogMessage("报警设置已保存。");
                    if (_latestFrame.HasValue && IsReportCurrent(DateTime.UtcNow)
                        && _latestFrame.Value.ConfigVersion != _alarmConfig.Version)
                    {
                        FrameData frame = _latestFrame.Value;
                        EvaluateAlarm(ref frame);
                        _latestFrame = frame;
                        RenderAlarm(frame);
                        await PublishAlarmConfigAsync();
                        if (IsReportCurrent(DateTime.UtcNow) && _latestFrame.Value.ReceivedAt == frame.ReceivedAt
                            && _alarmConfig.Version == frame.ConfigVersion)
                            PublishDataToMqtt(frame);
                    }
                    else await PublishAlarmConfigAsync();
                    return;
                }
            }
        }

        private static Tuple<CheckBox, NumericUpDown> AddThresholdRow(
            TableLayoutPanel layout, int row, string label, string unit, decimal min, decimal value, bool enabled)
        {
            var check = new CheckBox { AutoSize = true, Text = label, Checked = enabled, Anchor = AnchorStyles.Left };
            var input = new NumericUpDown
            {
                Minimum = min, Maximum = 100, DecimalPlaces = 1, Increment = 0.5m, Value = value, Enabled = enabled, Width = 84
            };
            check.CheckedChanged += (sender, args) => input.Enabled = check.Checked;
            layout.Controls.Add(check, 0, row);
            layout.Controls.Add(input, 1, row);
            layout.Controls.Add(new Label { Text = unit, AutoSize = true, Anchor = AnchorStyles.Left }, 2, row);
            return Tuple.Create(check, input);
        }

        private static string RuleStatus(bool enabled, bool? overLimit)
        {
            return !enabled ? "disabled" : !overLimit.HasValue ? "missing" : overLimit.Value ? "alarm" : "normal";
        }

        private void EvaluateAlarm(ref FrameData frame)
        {
            var config = _alarmConfig;
            frame.TempAlarm = RuleStatus(config.TemperatureEnabled, frame.Temp.HasValue ? frame.Temp > (double)config.Temperature : (bool?)null);
            frame.HumAlarm = RuleStatus(config.HumidityEnabled, frame.Hum.HasValue ? frame.Hum > (double)config.Humidity : (bool?)null);
            frame.SoilAlarm = RuleStatus(config.SoilEnabled, frame.Soil.HasValue ? frame.Soil > (double)config.Soil : (bool?)null);
            frame.SmokeAlarm = RuleStatus(config.SmokeEnabled, frame.Air != null ? frame.Air == "bad" : (bool?)null);
            frame.DesiredMask = (frame.TempAlarm == "alarm" ? 1 : 0) | (frame.HumAlarm == "alarm" ? 2 : 0)
                | (frame.SoilAlarm == "alarm" ? 4 : 0) | (frame.SmokeAlarm == "alarm" ? 8 : 0);
            var names = new System.Collections.Generic.List<string>();
            if ((frame.DesiredMask & 1) != 0) names.Add("温度偏高");
            if ((frame.DesiredMask & 2) != 0) names.Add("空气湿度偏高");
            if ((frame.DesiredMask & 4) != 0) names.Add("土壤过湿");
            if ((frame.DesiredMask & 8) != 0) names.Add("烟雾异常");
            bool missing = frame.TempAlarm == "missing" || frame.HumAlarm == "missing"
                || frame.SoilAlarm == "missing" || frame.SmokeAlarm == "missing";
            frame.Alarm = names.Count == 0 ? missing ? "数据未齐" : "正常" : string.Join("、", names);
            frame.ConfigVersion = config.Version;
        }

        private void RenderAlarm(FrameData frame)
        {
            bool hasAlarm = frame.DesiredMask != 0;
            bool physicalAlarm = frame.Protocol2 ? frame.AppliedMask.GetValueOrDefault() != 0 : frame.Warning;
            bool awaiting = frame.Protocol2 && frame.AppliedMask != frame.DesiredMask;
            bool polluted = frame.Air == "bad";
            airQualityLabel.ForeColor = frame.SmokeAlarm == "alarm" ? dangerColor
                : frame.Air == null ? textSecondaryColor : polluted ? darkColor : successColor;
            TrySetIcon(airQualityIconPictureBox, polluted ? "ICON\\空气质量劣状态.png" : "ICON\\空气质量优状态.png");
            buzzerLabel.Text = awaiting ? "待确认" : physicalAlarm ? "报警" : "静音";
            buzzerLabel.ForeColor = awaiting ? warningColor : physicalAlarm ? dangerColor : darkColor;
            ShowSensorWarning(tempLabel, tempWarningLabel, frame.TempAlarm == "alarm" ? "偏高" : "");
            ShowSensorWarning(humLabel, humWarningLabel, frame.HumAlarm == "alarm" ? "偏高" : "");
            ShowSensorWarning(waterLabel, soilWarningLabel, frame.SoilAlarm == "alarm" ? "过湿" : "");
            TrySetIcon(tempIconPictureBox, frame.TempAlarm == "alarm" ? "ICON\\温度_报警状态.png" : "ICON\\温度.png");
            TrySetIcon(humIconPictureBox, frame.HumAlarm == "alarm" ? "ICON\\湿度_报警状态.png" : "ICON\\湿度.png");
            TrySetIcon(waterIconPictureBox, frame.SoilAlarm == "alarm" ? "ICON\\水位_报警状态.png" : "ICON\\水位.png");
            TrySetIcon(buzzerIconPictureBox, physicalAlarm ? "ICON\\蜂鸣器-开状态.png" : "ICON\\蜂鸣器-关状态.png");
            if (hasAlarm && _displayedAlarm != frame.Alarm) LogMessage("环境报警：" + frame.Alarm, dangerColor);
            else if (!hasAlarm && _displayedAlarm != frame.Alarm && frame.Alarm == "正常") LogMessage("当前读数无越限", successColor);
            _displayedAlarm = frame.Alarm;
        }

        private string _displayedAlarm;

        private void SendAlarmPolicy(FrameData frame)
        {
            string window = "N", fan = "N";
            if (frame.Mode == "AUTO")
            {
                window = (frame.DesiredMask & 3) != 0 ? "1"
                    : frame.TempAlarm == "missing" || frame.HumAlarm == "missing" ? "N" : "0";
                fan = frame.SmokeAlarm == "alarm" ? "1" : frame.SmokeAlarm == "missing" ? "N" : "0";
                if (frame.Servo == (window == "1" ? "ON" : "OFF")) window = "N";
                if (frame.Motor == (fan == "1" ? "ON" : "OFF")) fan = "N";
            }
            if (frame.AppliedMask == frame.DesiredMask && window == "N" && fan == "N") return;
            try
            {
                _serialPort.WriteLine($"PC:{frame.DesiredMask:X}:{window}:{fan}");
            }
            catch (Exception ex)
            {
                LogMessage("报警与联动指令写入失败：" + ex.Message, dangerColor);
            }
        }

        private async Task PublishAlarmConfigAsync()
        {
            await _configPublisher.WaitAsync();
            try
            {
                if (_mqttClient == null || !_mqttClient.IsConnected) return;
                var config = _alarmConfig;
                string json = new JavaScriptSerializer().Serialize(new
                {
                    schema = 1, configVersion = config.Version, updatedAt = config.UpdatedAt,
                    temperature = new { enabled = config.TemperatureEnabled, max = config.Temperature },
                    humidity = new { enabled = config.HumidityEnabled, max = config.Humidity },
                    soilMoisture = new { enabled = config.SoilEnabled, max = config.Soil },
                    smoke = new { enabled = config.SmokeEnabled }
                });
                var message = new MqttApplicationMessageBuilder().WithTopic(_mqttPublishTopic + "/config")
                    .WithPayload(json).WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce)
                    .WithRetainFlag(true).Build();
                var result = await _mqttClient.PublishAsync(message);
                if (!result.IsSuccess) throw new InvalidOperationException(result.ReasonCode.ToString());
                LogMessage("报警阈值已发布到 " + message.Topic, successColor);
            }
            catch (Exception ex)
            {
                LogMessage("发布报警阈值失败，下次连接时重试：" + ex.Message, dangerColor);
            }
            finally
            {
                _configPublisher.Release();
            }
        }
    }
}
