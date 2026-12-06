# 排错顺序与可重复实验

面向执行联调的 Agent。以下实验给出输入与预期，执行过才在报告记“通过”。实验前记录窗口实际版本和路径、串口名、模式、主题、周期、自动发布与同步写开关。将数据源限定到本次实验。多人共用的 Broker 可以先观察；准备发控制命令前核对是否有真实设备订阅同一主题。

## 从第一处证据缺口定位

| 最后一个确认点 | 下一步只查这一件事 | 若通过，再往哪走 |
| --- | --- | --- |
| 调试台预览更新 | 在另一串口端是否收到以 CRLF 结束的原文？查相同 COM、写端勾选但未发送、VCOM 计数、定时状态 | 上位机有「接收」但没「解析成功」时，检查行尾、字段与范围 |
| 上位机「解析成功」 | 用独立客户端先订阅 `green/data`，再发特征帧；只保留 PC 发布 | 若没有消息，检查自动发布、发布主题、实际 Broker 和发布错误 |
| 网页订阅收到数据 | 从手机所在网络检查 WS 地址与订阅；取最新 JSON 核对字段 | 若环境页更新而控制页空，查看控制页自身连接和设备状态字段 |
| 小程序按钮已发指令 | 独立网页客户端订阅 `green/control`，核对原文、时间和唯一的设备端 | 有指令时，B 查模拟器收下行，C/D 查 PC「转发到串口」及对端字节 |
| 控制指令到达设备端 | 模拟器继续发帧，或实物回报有效 `mode/servoStatus/motorStatus`，并核对是否在 10 秒内 | 若数据抵达仍未确认，排查同主题多个发布源、大小写、字段与待确认目标 |
| 状态已回报，实物未动 | 独立检查固件模式、驱动输出、执行器电源、连接和机构 | 记录“协议回报通过、实物动作失败/待验证”，保留原始状态帧 |

端口枚举用 [Inspect-Greenhouse.ps1](../scripts/Inspect-Greenhouse.ps1)。`NotListening` 仅指检查时该本机 TCP 端口无监听；`Unknown` 表示查询不成功。能看到 COM 号也无法断言归属、配对或可读写。对现场的有效判断必须来自下一跳接收证据。

## 实验 1．分清图表数据来源

1. PC 打开 COM21/9600；调试台选 COM20/9600 且启用同步写，断开调试台 MQTT。PC 的 MQTT 发布 `green/data`、订阅 `green/control`，自动发布打开。在 Dashboard 单独订阅数据主题。
2. 正常态关闭随机，把温度填 `25`。单发两次。记录两条 PC 解析日志和独立订阅端收到的对应帧。比较四个指标和模式，不要求不同程序的接收时间毫秒完全相同。
3. 关闭 PC 自动发布，再单发一个 `23`。PC 图表应增加，独立客户端不应收到来自这条链路的新 `23`。重新打开自动发布，再发 `23`，这次应收到。另一客户端仍在发布会破坏此项归因。
4. 开随机，1.5 秒一帧持续约 5 分钟，记录开始/结束时间、独立订阅数及样本。上位机只保留最近 100 帧。时钟调度、传输和 QoS 重传都会影响数量，按实际记录解释。导出前先停止发送，避免图表继续滑动。

## 实验 2．PC 串口下行，实收字节后模拟设备回报

**仅在确认 COM20/COM21 是独立测试虚拟对、PC 未连接真实设备时使用。** 停止调试台定时，取消同步写，断开它的 MQTT，释放 COM20。保持 PC 独占 COM21/9600，连接测试 Broker，订阅控制主题并自动发布数据。独立网页客户端同时订阅数据和控制主题。留一个 PowerShell 窗口做虚拟设备端。

先在该窗口逐行执行。打开失败先回查端口持有者。若要换号，只改第一行的测试端编号。

```powershell
$devicePort = [System.IO.Ports.SerialPort]::new('COM20', 9600, 'None', 8, 'One')
$devicePort.NewLine = [string][char]13 + [char]10
$devicePort.ReadTimeout = 3000
$devicePort.WriteTimeout = 1000
$devicePort.Open()
$autoFrame = 'Temp:24.0C Humi:62.0%RH Soil:35%(raw=2080) Light:72% Servo:OFF Motor:OFF Mode:AUTO Air:nice'
$devicePort.WriteLine($autoFrame)
```

1. 确认 PC 卡片刷新，网页收到 `"mode":"auto"`。在 Dashboard 向 `green/control` 发原文 `mode-1`，Retain 关闭。从网页发送，不要在这个 PowerShell 窗口向 PC 伪造下行命令。
2. 在 PowerShell 中真实读取这条命令的 8 个字节，包括结尾 CRLF。`ReadByte` 超时或比较失败时，先记录实际字节及 PC 日志，停止本次实验。
3. 读到后马上写回手动状态帧，用下一段代码一次完成读取与回报。想验证 PC 的模式确认提示，请在发命令前备好代码，确保回报在 10 秒之内；过期后到达的帧仍可更新当前状态。

```powershell
$expected = [Text.Encoding]::ASCII.GetBytes("mode-1" + $devicePort.NewLine)
$captured = foreach ($byte in $expected) { $devicePort.ReadByte() }
$capturedHex = [BitConverter]::ToString([byte[]]$captured)
$capturedHex
if ($capturedHex -ne '6D-6F-64-65-2D-31-0D-0A') { throw 'Unexpected mode command bytes' }
$manualFrame = $autoFrame.Replace('Mode:AUTO', 'Mode:MAN')
$devicePort.WriteLine($manualFrame)
```

4. 网页应收到 `"mode":"manual"`，PC 显示手动。在网页发纯文本 `DUOJ-1`，回到 PowerShell 执行下面代码。风扇可同法使用 `MOTOR-1`，用最新帧把 `Motor:OFF` 改为 `Motor:ON` 后写回。若从 PC 本地按钮做同样实验，应在读取到指令后检查新帧；在没有定时上报的独立测试端，操作前补一帧手动状态以确保数据新鲜。

```powershell
if ($devicePort.ReadLine() -cne 'DUOJ-1') { throw 'Unexpected window command' }
$openFrame = $manualFrame.Replace('Servo:OFF', 'Servo:ON')
$devicePort.WriteLine($openFrame)
```

5. 若测试非法载荷，发 `{"msg":"hello"}` 到控制主题，PC 应记「MQTT忽略」，独立串口端不应收到相应字节。断开 PC 串口后发有效控制，预期记录「串口未连接，无法转发消息」。
6. **完成或中断实验都执行释放**，之后才让调试台重新选择 COM20。在自动化脚本中把释放放进 `finally`。

```powershell
$devicePort.Dispose()
```

这一实验覆盖 PC 将 MQTT 指令发到串口，以及模拟状态进入 PC、再次发布。它没有驱动实物，不能替代机械动作验收。

## 实验 3．边界帧与预期结果

串口实验用独立虚拟端点，按实验 2 打开。用 `$devicePort.WriteLine('…')` 发一行，用 `Write` 发分段，用完 `Dispose()`。小程序实验用隔离的 `green/data` 发布端，停掉其他生产者，所有手工发布关闭 Retain。

| 输入（串口为文本、小程序为 JSON） | 观察与判据 |
| --- | --- |
| `Temp:0C Humi:0%RH Soil:0%(raw=2080) Light:0% Servo:OFF Motor:OFF Mode:AUTO Air:nice` | PC 四项显示 0，JSON 输出 0，CSV 中保留 0；小程序保留零值 |
| `DHT11 Read Failed! Soil:35%(raw=2080) Light:72% Servo:OFF Motor:OFF Mode:AUTO Air:nice` | PC 温湿度留空，土壤与光照有效。MQTT 温湿度为 null。小程序温湿度占位，其他项仍可更新 |
| `Temp:26C Humi:85%RH Soil:40% Light:72% Air:nice`，然后分别单次改为 27、86、41 | 边界相等时三项不越限；每次只改一项，核对对应指标及报警文字 |
| `Temp:24C Humi:62%RH Soil:35% Light:72% Air:bad Warning` | PC 空气污染，MQTT `hasAlarm=true`，小程序应标烟雾异常。实物风扇联动另测 |
| `Temp:24C Light:0%`，随后 `nonsense` | 首帧有效字段更新，缺项占位，模式未知。后一行解析失败，不新增历史点 |
| 分两次写 `Temp:24C Hu` 和 `mi:62%RH`，第二段末尾补 CRLF | 无行尾的第一段不会单独入图；拼成整行后新增一个点 |
| `{"waterLevel":35,"temperature":0}`，再发 `{"soilMoisture":0,"waterLevel":88}` | 小程序先显示土壤 35、温度 0，然后优先显示新字段土壤 0 |
| `{"servoStatus":"OFF"}`，再发 `{"temperature":25}` | 第一帧可更新控制页，缺少模式显示未知；第二帧只给环境页有效输入，不为设备状态续时 |
| 保持 MQTT 连接，停止数据超过 10 秒，再恢复正常帧 | 环境页保留上次有效读数和接收时间。控制页数据过期，禁止设备操作。收到新有效数据恢复 |
| 先回报手动与天窗关，从小程序开窗，连续回报 `OFF` 或仅回报风扇，超 10 秒后才给天窗 `ON` | 期间不能误确认；超时记未确认。晚到的 ON 仍可刷新当前状态。若先断线，待处理命令同样应结束为未确认 |

## 实验 4．错误身份、端口、UI 和日志

- **连接层**：分别观察 PC 接错 Dashboard 端口、正确 TCP 端口、Broker 暂不可达和恢复。改错输入的测试使用测试客户端；生产 Broker 无需关闭。已登录 Dashboard 与已建立 MQTT 订阅分别留证。手机真机使用实际 LAN 地址及 WS 8083。
- **端口占用**：在纯虚拟实验中已有一端定时占用 COM20 时，让第二个测试客户端尝试同一端。记录占用错误、界面能否继续操作，随后停止并释放、验证重新连接。遇到超时先查载荷是不是完整遥测 JSON、订阅主题是什么；对合法指令再查串口实际写入。
- **帮助、布局与输入**：调试台 1256×728、1080×640、最大化，点三页、问号、设置、日志抽屉和 F4/F7/F8。上位机默认、约 960×680、最大化，查账号错误/成功、注销重登、数据卡片、控制按钮、图表图例。小程序 320/375 宽度查登录键盘、连接弹窗、深浅主题、禁用原因和底部安全区。记录逻辑尺寸与截图实际像素、系统 DPI/缩放，明确发生在哪个窗口。若截图只显示灰色设备按钮，先验证业务禁用条件。
- **证据与还原**：保留同一时段的一组串口输入、PC 解析、MQTT 上下行、页面显示和导出样本。注明运行版本、测试日期与证据路径；对外分享截图用副本遮盖个人 ID、凭据。恢复原配置、原连接与模式，释放自己打开的串口。既有 Broker 由原使用者管理。

## 新手问答示范

**“订阅两个主题到底在哪里点？”** 告诉他上位机配置行填“发布 green/data、订阅 green/control”。再请他到 Dashboard 的 WebSocket 客户端单独订阅 green/data，只为看一帧；想旁观控制才添加第二个主题。接着发一帧看网页“已接收”。

**“你说改对了，为什么上位机没数据？”** 先指出截图里上位机最后一行是“等待接收数据”。在调试台找“同步写串口”、端口和“定时发送/停止发送”。让他只点“手动发一帧”，盯上位机的接收行。网页有 JSON 时也按这个顺序查。

**“能不能说已经跑通？”** 写明成功到哪一步，例如“COM21 已收到 25 °C 串口帧，同一时段独立订阅端收到 25 °C；还没有实测手机开窗或真实风扇”。给下一项留下具体输入与判据，便于任何同伴复测。
