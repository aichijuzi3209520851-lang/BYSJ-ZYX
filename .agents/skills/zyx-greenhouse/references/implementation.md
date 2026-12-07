# 模块、协议与状态的源码索引

从仓库根目录解析以下路径。在只有安装版的机器上，用末列的可见证据验证行为。交接基线为 `c044038`，Windows 发布版为 PC 2.5.1、调试台 1.1.1、EMQX 启动器 1.0.1 和 Broker 5.0.26。更新版本时先查实际产品版本、源码入口和 Release 附件。

## 新电脑入口与从源码运行

- 只有安装包时，用开始菜单的「启动 EMQX」、上位机和调试台快捷方式。已发布的 2.5.1 安装包使用 `admin/admin`，从当前源码构建的 PC 上位机与小程序均使用 `zyx/zyx`，全新 Dashboard 首次为 `admin/public`。微信开发者工具用有项目权限的微信账号登录。重新安装前先确认用户使用的是哪个快捷方式，避免同时启动旧 exe。 [Windows 发行附件](https://github.com/aichijuzi3209520851-lang/BYSJ-ZYX/releases/tag/windows-2026.12.06) · [配套中文 VCOM](https://github.com/aichijuzi3209520851-lang/BYSJ-ZYX/releases/tag/vcom-5.0.5)
- 有仓库时，在 Windows 从仓库根目录执行下面对应的一行。PC 需要 .NET Framework 4.7.2 运行环境；开发构建使用 .NET SDK 和相应目标引用。调试台与启动器项目用 .NET 10 SDK。上位机与调试台是交互窗口，分别开启。启动器源码仍依赖真正的 EMQX 发行目录，单独编译启动器不会生成 Broker。

```powershell
dotnet run --project .\02-PC-UpperComputer\DHT11.csproj -c Release
dotnet run --project .\05-Testing-Tool\WinFormsApp1\WinFormsApp1.csproj -c Release
dotnet run --project .\03-EMQX-Server\MQTT.csproj -c Release -- status
```

- 最后一行只查已有实例状态，需要启动时去掉 `-- status`，或用安装版「启动 EMQX」。小程序在开发者工具导入 `04-WeChat-Miniprogram`。固件进 Keil 打开 `01-STM32-Firmware/Project.uvprojx`。需要重新制作同学能安装的三个包时，从仓库根目录运行 `pwsh -File .\packaging\windows\Build-Installers.ps1` 并核对 `bin/WindowsInstallers`。 [打包依赖和验收步骤](../../../../packaging/windows/README.md)

## 六个角色在哪一层做决定

| 模块与入口 | 输入 → 内部处理 → 输出 | 外部证据 |
| --- | --- | --- |
| [STM32 主循环](../../../../01-STM32-Firmware/User/main.c)，`Process_Serial_Command / Parse_Command_Frame / Apply_PC_Policy` | 主循环读取 DHT11、土壤和光照 ADC、消抖烟雾输入。串口中断收命令，主循环消费，再按模式执行与打印状态。USART1 打出完整帧，USART3 另收控制 | 串口完整行，OLED、指示灯、执行器，采样周期随工作量变化 |
| [上位机](../../../../02-PC-UpperComputer/Form1.cs)，`SerialPort_DataReceived / ProcessReceivedLine / ParseData` | 组合读到的字节，按行切分，保留未结束的尾部；丢弃跨旧连接排队的 UI 更新。解析可识别字段，在 UI 线程写卡片、最近 100 帧和日志，再尝试发布 | 原始「接收」→「解析成功」→ 图表 → 可选的「MQTT发送」。非法行可只出现解析失败 |
| [EMQX 启动器](../../../../03-EMQX-Server/Program.cs) | 查找 `emqx-path.txt` 等配置、随包的 `emqx/bin` 或环境位置，调用 `emqx.cmd`；根据实际 Dashboard 配置及候选端口判断启动状态。Broker 转发客户端订阅匹配的消息 | 启动器显示的监听地址、独立 MQTT 客户端收包和 Dashboard 观察结果 |
| [小程序网络层](../../../../04-WeChat-Miniprogram/utils/mqtt.js)、[连接设置](../../../../04-WeChat-Miniprogram/utils/connection-settings.js) | 创建页面自己的 SocketTask，建立 `ws://主机:端口/mqtt`，处理 CONNACK、SUBACK、PUBLISH、PUBACK 和心跳。订阅成功时保存配置和历史；异常后由用户手动重连 | 服务器连接、订阅成功、接收到有效读数是三个时间点。历史回填后仍需点「连接」 |
| [调试台模拟器](../../../../05-Testing-Tool/WinFormsApp1/SimulatorTab.cs)、[窗口消息路由](../../../../05-Testing-Tool/WinFormsApp1/Form1.cs) | 场景/数值 → `BuildFrame` → `EmitFrame` → 本地预览、FrameProduced 事件、可选写串口。主窗记录事件，并在 MQTT 可用时直发。控制主题回调单独调用 `HandleControlCommand` | 帧预览、串口字节、订阅消息三个地方各能独立取证 |
| [VCOM](../../../../06-Free-virtual-serialports/README.md) | COM20 对应 TCP SERVER :8234，COM21 对应 TCP CLIENT 127.0.0.1:8234。本地程序各开一端，由 VCOM 双向传字节 | 先有网络配对，再看串口打开及计数，最后在另一端收取完整字节。编号可换 |

### 固件的采集与执行

- USART1 设置 9600、8 数据位、无校验、1 停止位。PA9 为 TX、PA10 为 RX，USART3 用 PB11 收指令。DHT11 在 PA15，土壤 AO 在 PA0，光照 ADC 在 PB1，烟雾 DOUT 在 PA6。天窗舵机 PA1，风扇 PWM PA2 加 PA4/PA5 方向控制。按 [硬件说明](../../../../01-STM32-Firmware/README.md) 和实际板卡核对。
- `Check_Air_Quality` 低电平后延时约 50 ms 再确认烟雾输入。协议 2 固件通过 `Apply_PC_Policy` 执行上位机的报警位，自动模式下还执行天窗和风扇联动目标。手动模式只执行报警位和普通手动指令。光照只展示。PC 失联后保持最后执行状态，循环结尾仍延时 1500 ms。
- 正常帧包含 `Temp/Humi/Soil/Light/Servo/Motor/Mode/Air`。新版追加 `Protocol:2 AlarmMask:<十六进制>`，声光报警时兼容输出 `Warning`。`Soil:%(raw=…)` 中整数是土壤 ADC。DHT11 失败时保留其余字段。校准常数在 `01-STM32-Firmware/System/Water.h`。

### 上位机的两条数据通路

- 上行解析支持实际 CRLF、CR、LF，分段读入完整后才处理。可识别部分字段，温度接受 −50 至 100，百分数限制 0–100。DHT11 失败前缀可以识别；完全无可识别字段的普通行被忽略并记解析失败。不要将上位机解析范围外推为传感器规格。
- `PublishDataToMqtt` 只在连接正常且开启自动发布时发送，QoS 1、Retain 关闭。使用该串口帧接收时刻生成时间戳，缺测字段写 JSON `null`。`AUTO/MAN` 转换为 `auto/manual`，有效设备状态为大写 `ON/OFF`。图表与 `WriteCsv` 共用 100 帧历史，缺项可为空，断点应保留；清空会影响可导出数据。
- MQTT 下行先匹配配置的订阅主题，再按六条合法纯文本筛选，才 `WriteLine`。默认换行符 CRLF，`WriteTimeout=500` ms。无串口会记录无法转发；非法载荷记「MQTT忽略」。写出成功仅表示已写串口。
- `SendSerialCommand / RefreshReportStatus` 等待与模式、天窗或风扇请求匹配的后续帧。发送后 10 秒未匹配时提示未确认。设备按钮依赖串口已连接、新鲜的手动模式和无待确认指令。新版串口每帧之后最多发送一条命令，优先发用户指令。
- [报警设置与策略](../../../../02-PC-UpperComputer/AlarmPolicy.cs) 保存阈值与启用项。新样本按严格大于计算温度、空气湿度、土壤湿度的各项结果，烟雾按 `Air:bad`；同时报告多项异常。旧固件继续采用其内置联动。协议 2 回报 `AlarmMask`，PC 可据此区分判断结果与已执行声光状态。
- [登录窗](../../../../02-PC-UpperComputer/LoginForm.cs) 和 [应用入口](../../../../02-PC-UpperComputer/Program.cs) 管 PC 演示身份。主窗默认连接上次成功的 MQTT 地址，可在报警设置取消。首次连接和保存配置时，PC 发布保留消息 `<数据发布主题>/config`。实时数据附带 `configVersion` 和 `alarmStatus`。

### 调试台的并行输出与模拟范围

- [FrameCodec](../../../../05-Testing-Tool/WinFormsApp1/FrameCodec.cs) 定义模板、场景、解析及 JSON 输出。`SimulatorTab.BuildFrame(timed)` 只在定时且勾选随机时增加相位与波动，光照先变化、温度略滞后、湿度反向、土壤较慢。单发用输入基准值。切正常态会默认勾选波动，报警和故障场景默认关闭。
- `WriteSerialAsync` 在后台用 500 ms 写超时。写任务未完成时跳过新的并发串口写入；单发后释放端口，定时发送可保持端口打开，停止/取消勾选后释放。失败时会停用串口输出并写日志。MQTT 与串口可以独立成功，不能从预览条数直接推导串口无丢帧。
- [MqttLink](../../../../05-Testing-Tool/WinFormsApp1/MqttLink.cs) 支持 TCP 或 WebSocket。直发 MQTT 时，控制主题回调更新模拟器状态。开启「同步写串口」和「PC 判警」并持续发送时，模拟器通过串口接收指令并在后续帧回报，实时 JSON 由 PC 经 MQTT 发布。机械联动效果按真机单独验证。
- [监控页](../../../../05-Testing-Tool/WinFormsApp1/MonitorTab.cs) 暂停时跳过列表更新，保留最近 400 条供查看；Form1 仍可处理回调并写数据记录。 [DataStore](../../../../05-Testing-Tool/WinFormsApp1/DataStore.cs) 内存最多保留最近 50,000 条，F8 从快照导出含方向、主题、原始帧/载荷的 UTF-8 BOM CSV。 [LogStore](../../../../05-Testing-Tool/WinFormsApp1/LogStore.cs) 另写会话日志，自定义保存根目录会影响 logs 和 exports，settings.json 留在默认用户配置目录。

### 小程序的四页与两个时钟

| 页面 | 行为和检查点 |
| --- | --- |
| [登录](../../../../04-WeChat-Miniprogram/pages/login/login.js) | 内建教学账号 zyx/zyx，登录态在本地。先排查微信工具账号或本地表单中的哪一层报错 |
| [首页](../../../../04-WeChat-Miniprogram/pages/home/home.js) | 导航、主题、退出。两条业务页分别拥有连接，相同设置可以共享 |
| [环境监测](../../../../04-WeChat-Miniprogram/pages/sensor/sensor.js) | `soilMoisture` 为 null 或缺失才回退 `waterLevel`，0 保留。逐项报警读取 `alarmStatus`，旧发布方按 `hasAlarm` 和 `alarmType` 显示。配置主题从数据主题派生；断线显示该来源的最后一次阈值。每帧重建读数，接收时钟超 10 秒或断线标上次数据 |
| [设备控制](../../../../04-WeChat-Miniprogram/pages/actuator/actuator.js) | 只识别 auto/manual 和 ON/OFF。一次有效状态消息按本帧重建模式与设备；纯环境消息不会给状态续时。另一个 10 秒时钟是命令截止时间，每次只允许一个待确认请求。只有在截止前、仍连接、匹配目标字段才确认；超时/断线显示未确认 |

`utils/connection-settings.js` 用 `mqtt_config` 保存配置，成功 SUBACK 后记录最近五条已连接配置。数据主题不可填控制主题。当前代码对回环等地址有检查，演示直接填写活跃局域网网卡地址。`utils/mqtt.js` 保活 60 秒，按 30 秒发心跳。心跳、QoS 1 的 PUBACK、收到设备状态分别对应不同协议层。

### 端口和指令的逐层映射

| 设备动作 | MQTT 控制载荷，区分大小写 | 串口命令 | 表示回报的 JSON 字段 |
| --- | --- | --- | --- |
| 手动/自动 | `mode-1` / `mode-0` | 同样的文本 + CRLF | `mode` = `manual` / `auto` |
| 天窗开/关 | `DUOJ-1` / `DUOJ-0` | 同上 | `servoStatus` = `ON` / `OFF` |
| 风扇启/停 | `MOTOR-1` / `MOTOR-0` | 同上 | `motorStatus` = `ON` / `OFF` |

同机 WinForms MQTT TCP 用 `127.0.0.1:1883`，小程序用电脑 LAN 地址的 WS `8083/mqtt`，浏览器管理 HTTP 通常 `18083`，VCOM 的 TCP 桥示例用 `8234`。启动器可查询改动后的管理端口。讲解时始终说清“哪个软件、哪个输入框、哪种协议”。
