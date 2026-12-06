# 智能温室大棚监测小程序 · Smart Greenhouse Monitoring

![WeChat Mini Program](https://img.shields.io/badge/WeChat-MiniProgram-07C160?style=for-the-badge&logo=wechat&logoColor=white)
![MQTT](https://img.shields.io/badge/MQTT-over%20WebSocket-660066?style=for-the-badge&logo=eclipsemosquitto&logoColor=white)
![License](https://img.shields.io/badge/License-MIT-blue?style=for-the-badge)

STM32 智能温室物联网系统的**移动端**：通过 MQTT over WebSocket 订阅 PC 上位机发布的环境数据，
实时展示温度 / 空气湿度 / 土壤湿度 / 光照强度 / 空气质量五项环境状态，并可远程控制天窗与风扇。

> 系统总览、固件烧录、EMQX 部署请看仓库根目录的 README。

## 功能特性

- **登录和首页**：登录使用本地账号与登录记忆。首页提供「查看环境」和「控制设备」两个入口，可切换浅色、深色主题，选择会保存在本机。
- **环境监测**：接收上位机通过 MQTT 发布的五项环境数据。断开连接或连续 10 秒未收到有效数据时，将已有读数显示为「上次数据」并附接收时间。
- **环境报警**：展示固件报警和超限指标文字，首次进入报警状态时震动一次。监测页提供「报警阈值」入口，光照只监测。
- **设备控制**：根据设备回报显示自动联动、手动控制或模式未知。下发指令后等待匹配的状态回报，10 秒未确认或连接断开时提示用户检查设备状态。
- **连接设置**：监测和控制分别连接，使用同一份服务器配置与最近 5 条成功连接历史。订阅主题手动填写；断开后可手动重连。

## 四页界面与背景

界面从玻璃温室的清晨取色。照片使用松绿阴影和日出暖光，浅色主题以暖白承载表单与数据，深色主题用低饱和林绿。连接状态紧接背景图，报警在读数前显示，设备状态与操作按钮保持在同一行。

| 页面 | 设计 | 本地背景 |
| --- | --- | --- |
| 登录 | 全宽苗床背景与下沿叠放的表单，账号密码和提交按钮采用纵向阅读顺序。 | [温室苗床](images/background-login.jpg) |
| 首页 | 大幅玻璃温室全景，下方并排展示查看环境和控制设备。主题与退出位于下方。 | [温室全景](images/background-home.jpg) |
| 环境监测 | 传感器背景，接着是连接、更新时间、报警和读数。无数据时提示下一步。 | [环境传感器](images/background-monitor.jpg) |
| 设备控制 | 通风设备背景，接着是连接、模式、指令回报和设备操作。 | [风扇与天窗](images/background-control.jpg) |

四张背景使用内置 ImageGen 生成。提示词统一采用纪实摄影风格，使用真实玻璃、镀锌金属、松绿阴影和清晨暖光，左侧为标题保留暗部。场景分别是沿苗床走道望向晨光、种植区外的玻璃温室全景、菜叶间的百叶罩传感器，以及温室风扇与屋顶通风天窗。文字和操作控件由小程序组件渲染。监测空态沿用本地传感器插图。

[首页、环境监测与设备控制实拍](../tupian/README.md#微信小程序)

## 快速上手

1. 微信开发者工具导入本目录，AppID 使用自己的测试号或已有 AppID
2. 「详情 → 本地设置」勾选 **不校验合法域名、web-view（业务域名）、TLS 版本以及 HTTPS 证书**
3. 先启动 EMQX 服务器并让上位机连上（见仓库根目录 README），然后在「环境监测」页点击 **设置连接**：
   - 服务器地址：EMQX 所在电脑的**局域网 IP**（必须填 `ipconfig` 里**有默认网关**的那张网卡地址；VMware / Hyper-V / Tailscale 的虚拟网卡地址手机连不上，详见 `真机调试MQTT连接指南.md` 开头）
   - WebSocket 端口：`8083`
   - 订阅主题：与上位机发布主题一致（默认 `green/data`，**不能填 `green/control`** —— 那是指令通道）
4. 点击「保存并连接」，确认服务器已连接且页面收到环境数据。
5. 切到「设备控制」页后点击「重新连接」，等设备回报当前状态。选择「手动控制」并等模式更新，再操作天窗或风扇。

## MQTT 数据契约

上位机发布到 `green/data`（QoS 1）的 JSON：

```json
{
  "timestamp": "2026-10-25 15:30:45.123",
  "temperature": 26,
  "humidity": 60,
  "soilMoisture": 35,
  "lightPercent": 72,
  "airQuality": "nice",
  "servoStatus": "OFF",
  "motorStatus": "OFF",
  "mode": "auto",
  "alarmType": "正常",
  "hasAlarm": false
}
```

小程序发布到 `green/control` 的**纯文本指令**（上位机订阅后原文经串口转发固件）：

| 指令 | 含义 | 生效条件 |
|------|------|----------|
| `mode-0` / `mode-1` | 自动 / 手动模式 | 任意时刻 |
| `DUOJ-0` / `DUOJ-1` | 天窗关(0°) / 天窗开(180°) | 仅手动模式 |
| `MOTOR-0` / `MOTOR-1` | 风扇停 / 风扇全速 | 仅手动模式 |

## License

MIT
