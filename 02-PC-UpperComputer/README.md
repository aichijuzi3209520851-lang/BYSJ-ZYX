# 智能温室大棚监测系统 · PC 上位机

![C#](https://img.shields.io/badge/C%23-WinForms-512BD4?style=for-the-badge&logo=csharp&logoColor=white)
![.NET](https://img.shields.io/badge/.NET%20Framework-4.7.2-512BD4?style=for-the-badge)
![MQTTnet](https://img.shields.io/badge/MQTTnet-4.3.7-660066?style=for-the-badge)

上位机从串口接收 STM32 的环境和设备状态，更新读数、历史曲线与日志。连接 EMQX 后，可以发布串口读数，并把收到的有效控制指令写回串口。

[下载 Windows x64 安装包 2.5.1](https://github.com/aichijuzi3209520851-lang/BYSJ-ZYX/releases/download/windows-2026.12.06/ZYX-UpperComputer-2.5.1-win-x64.msi) · [完整操作手册](../docs/智能温室操作手册.md#serial) · [项目总览](../README.md)

## 联调实拍

[![上位机从 COM21 接收数据，显示实时读数、四条曲线及接收与 MQTT 日志](../tupian/屏幕截图%202026-12-06%20231410.png)](../tupian/屏幕截图%202026-12-06%20231410.png)

2026 年 12 月 6 日实拍。窗口标题为 v2.5.0.0，现场使用 COM21、9600 和本机 EMQX，画面包含手动模式、环境读数与接收日志。上方安装包为 2.5.1，以下操作按当前源码编写。

## 接收第一帧

1. 从桌面或开始菜单启动。演示账号和密码均为 `admin`。在主界面点「注销」可返回登录。
2. 接真实 STM32 时选它的 USB 转串口；用调试台演示时先建立 [VCOM 串口桥](../06-Free-virtual-serialports/README.md)，示例为调试台 COM20、上位机 COM21。选 `9600`，点「连接串口」。
3. 使用模拟器时，勾选「同步写串口」并点「手动发一帧」。在上位机看到「解析成功」、读数更新、图表新增数据点后，再开启定时发送。
4. 需要远程监测时先启动 [EMQX](../03-EMQX-Server/README.md)，同机填 `127.0.0.1:1883`，发布主题填 `green/data`，订阅主题填 `green/control`。连接后勾选「自动发布数据到MQTT」。用调试台写串口、由上位机发布同一组模拟读数时，保持调试台的 MQTT 断开。

## 读数、报警与控制

| 项目 | 当前行为 |
| --- | --- |
| 串口采集 | 固件使用 9600、8N1。接收端按行组帧，支持分段到达。零值正常显示，部分缺测字段可留空，DHT11 读取失败时仍可展示这一帧的其他字段。 |
| 曲线、导出 | 显示温度、湿度、土壤湿度和光照曲线。图表和「导出CSV」使用最近 100 帧，CSV 附时间与报警类型。 |
| 报警 | 温度 > 26 °C、空气湿度 > 85 %RH、土壤湿度 > 40 %、空气状态为 `bad`，或收到固件 `Warning` 时显示对应报警。光照只监测。 |
| 发布遥测 | 串口读数发布到配置的主题，默认 `green/data`，QoS 1，Retain 关闭。缺测字段在 JSON 中可为 `null`。 |
| 控制 | 上位机按订阅主题和指令白名单过滤 MQTT 消息，再写入已连接的串口。模式切换等待设备回报，10 秒未获匹配回报时给出提示。天窗和风扇按钮需串口已连接、已收到有效且未过期的手动模式回报，并且模式切换已结束。 |

上位机图表的数据入口是串口。若网页已看到 `green/data`、上位机仍无读数，先查两端 COM 号及上位机日志是否出现「接收」。[串口、主题和设备回报排查](../docs/智能温室操作手册.md#faults)

## 从源码构建

在 Windows 上安装 .NET SDK 和 .NET Framework 4.7.2 目标引用。从仓库根目录执行。

```powershell
dotnet build .\02-PC-UpperComputer\DHT11.csproj -c Release
```

[主界面与数据处理](Form1.cs) · [登录窗口](LoginForm.cs) · [配色与控件样式](AppTheme.cs) · [数据与指令契约](../docs/智能温室操作手册.md#protocol)
