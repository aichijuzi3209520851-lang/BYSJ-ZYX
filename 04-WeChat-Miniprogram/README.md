# 智能温室大棚监测小程序

![WeChat Mini Program](https://img.shields.io/badge/WeChat-MiniProgram-07C160?style=for-the-badge&logo=wechat&logoColor=white)
![MQTT](https://img.shields.io/badge/MQTT-over%20WebSocket-660066?style=for-the-badge&logo=eclipsemosquitto&logoColor=white)
![License](https://img.shields.io/badge/License-MIT-blue?style=for-the-badge)

小程序通过 MQTT over WebSocket 查看温室读数和报警，显示下位机回报的模式，并控制天窗与风扇。接实物时由上位机转发。无板演示时可由调试台直接提供数据和模拟回报。

## 界面实拍

| 首页 | 环境监测 | 设备控制 |
| --- | --- | --- |
| [![小程序浅色首页，查看环境、控制设备和切换主题](../tupian/屏幕截图%202026-12-06%20231320.png)](../tupian/屏幕截图%202026-12-06%20231320.png) | [![环境监测已连接，显示最近接收时间及五项读数](../tupian/屏幕截图%202026-12-06%20231326.png)](../tupian/屏幕截图%202026-12-06%20231326.png) | [![手动控制模式，风扇停止指令显示设备已确认](../tupian/屏幕截图%202026-12-06%20231334.png)](../tupian/屏幕截图%202026-12-06%20231334.png) |
| 从两个入口进入监测或控制，可切换浅色和深色主题。 | 已连接并收到五项有效读数，画面显示「更新中」。 | 手动模式，天窗关闭、风扇停止，「风扇停止」收到匹配回报。 |

三张图取自 2026 年 12 月 6 日联调图集。登录页使用[苗床背景](images/background-login.jpg)，其余三页分别使用[温室全景](images/background-home.jpg)、[传感器](images/background-monitor.jpg)和[通风设备](images/background-control.jpg)背景。

## 从登录到控制

1. 用微信开发者工具导入本目录，使用有权限的 AppID。局域网的 `ws://` 地址可在开发者工具中用本地调试配置联调。演示登录账号和密码均为 `zyx`，登录与主题选择保存在本机。
2. 启动 [EMQX](../03-EMQX-Server/README.md)，让有串口输入的上位机，或已连 MQTT 的调试台，持续发布 `green/data`。
3. 进入「环境监测」，点「设置连接」（已有配置时点「连接设置」）。服务器地址填手机能访问的电脑局域网 IPv4，WebSocket 端口填 `8083`，数据订阅主题填 `green/data`，或填写与生产端一致的具体数据主题。点「连接」，订阅成功后会自动记住这次配置。
4. 进入「设备控制」。两页各自建立 MQTT 连接，共享已保存的配置。有配置时可点「重新连接」。等页面收到设备状态，选择「手动控制」并等模式回报，再点天窗或风扇按钮。

[模拟器与手机联调步骤](../docs/智能温室操作手册.md#mobile) · [连接问题排查](../docs/智能温室操作手册.md#faults)

## 数据和状态如何更新

- **环境监测**显示温度、空气湿度、土壤湿度、光照和空气质量。断线或 10 秒未收到有效环境数据时，已有读数标为「上次数据」，保留最近接收时间。兼容旧版土壤字段 `waterLevel`，`soilMoisture` 为 `0` 时按零值显示。
- **报警**根据 PC 上位机发布的逐项报警状态标出异常，旧版发送方仍可通过 `hasAlarm` 和 `alarmType` 显示整体报警。点「报警阈值」可查看从 `<数据订阅主题>/config` 收到的各项上限和开关，断开后显示最近缓存并标注来源。阈值在 PC 上位机修改，光照只监测。
- **设备控制**使用设备回报的 `mode`、`servoStatus` 和 `motorStatus`。缺少有效模式时显示「模式未知」。设备按钮需要已连接、状态有效且处于手动模式。指令发出后等待匹配状态回报，10 秒内未确认或连接断开时提示未确认。
- **连接配置**保存最近 5 条成功订阅的历史。断开后可手动重连，切换数据源后需要等待新数据。

## MQTT 契约

上位机或调试台将环境数据和设备回报一起发布到 `green/data`。以下为示例。

```json
{
  "timestamp": "2026-12-06 23:13:23.000",
  "temperature": 25.9,
  "humidity": 60,
  "soilMoisture": 35,
  "lightPercent": 73,
  "airQuality": "nice",
  "servoStatus": "OFF",
  "motorStatus": "OFF",
  "mode": "manual",
  "alarmType": "正常",
  "hasAlarm": false
}
```

小程序向 `green/control` 发布以下纯文本指令，等待数据主题中的对应字段回报。

| 动作 | 指令 | 匹配的回报 |
| --- | --- | --- |
| 自动 / 手动 | `mode-0` / `mode-1` | `mode` 为 `auto` / `manual` |
| 天窗关 / 开 | `DUOJ-0` / `DUOJ-1` | `servoStatus` 为 `OFF` / `ON` |
| 风扇停 / 启 | `MOTOR-0` / `MOTOR-1` | `motorStatus` 为 `OFF` / `ON` |

[项目总览](../README.md) · [完整协议](../docs/智能温室操作手册.md#protocol) · [MIT 许可证](../LICENSE)
