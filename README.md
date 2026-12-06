# 智能温室大棚物联网监测系统

![晨光下的玻璃温室，苗床之间布有环境传感器，温室后方装有风扇](./tupian/illustrations/greenhouse-cover.jpg)

用 STM32 采集温湿度、土壤湿度、光照和空气质量，在电脑上看趋势，在微信里查报警、开天窗和关风扇。没有单片机时，也能用调试台模拟设备。

[Windows 安装包](https://github.com/aichijuzi3209520851-lang/BYSJ-ZYX/releases/tag/windows-2026.12.06) · [界面实拍](#界面实拍) · [各司其职](#各司其职) · [数据怎么走](#数据怎么走) · [快速开始](#快速开始)

![STM32](https://img.shields.io/badge/STM32-F103C8T6-blue?style=for-the-badge&logo=stmicroelectronics&logoColor=white)
![Bare-metal](https://img.shields.io/badge/固件-裸机分时隙主循环-2496ED?style=for-the-badge)
![C#](https://img.shields.io/badge/C%23-WinForms-512BD4?style=for-the-badge&logo=csharp&logoColor=white)
![EMQX](https://img.shields.io/badge/EMQX-5.0.26-FF6A00?style=for-the-badge&logo=eclipsemosquitto&logoColor=white)
![WeChat](https://img.shields.io/badge/微信小程序-Native-07C160?style=for-the-badge&logo=wechat&logoColor=white)
![License](https://img.shields.io/badge/License-MIT-green?style=for-the-badge)

## 界面实拍

| 小程序首页 | 环境监测 | 设备控制 |
| --- | --- | --- |
| ![小程序首页，展示温室背景、环境监测和设备控制入口](./tupian/屏幕截图%202026-12-06%20231320.png) | ![环境监测页，显示连接状态和环境读数](./tupian/屏幕截图%202026-12-06%20231326.png) | ![设备控制页，显示手动模式和天窗、风扇状态](./tupian/屏幕截图%202026-12-06%20231334.png) |

| PC 上位机 | 物联网链路调试台 |
| --- | --- |
| ![上位机收到串口数据，显示环境数值、趋势曲线和日志](./tupian/屏幕截图%202026-12-06%20231410.png) | ![调试台的发送设置、帧预览、JSON 载荷和运行日志](./tupian/屏幕截图%202026-12-06%20232056.png) |

[查看全部 10 张截图与联调步骤](./tupian/README.md)

## 各司其职

![六个火柴人从左到右、从上到下分别是 STM32、PC 上位机、EMQX、微信小程序、调试台和 VCOM](./tupian/illustrations/greenhouse-roles.jpg)

| 角色 | 负责什么 | 技术栈 |
| --- | --- | --- |
| [STM32 固件](./01-STM32-Firmware) | 给环境「量体温」。采集传感器、刷新 OLED、触发声光报警，并驱动天窗和风扇。 | C / Keil MDK5 / 标准外设库 |
| [PC 上位机](./02-PC-UpperComputer) | 把串口帧翻译成 MQTT JSON，绘制曲线、导出 CSV，把合法控制指令送回串口。 | .NET Framework 4.7.2 / WinForms / MQTTnet |
| [EMQX 与启动器](./03-EMQX-Server) | 当「邮差」，按主题把消息送给订阅的客户端。启动器负责启动、停止、查询状态和打开管理后台。 | EMQX 5.0.26 / .NET 10 |
| [微信小程序](./04-WeChat-Miniprogram) | 在手机上看五项读数、报警和更新时间，操作天窗与风扇，等待设备回报。 | 原生小程序 / MQTT over WebSocket |
| [物联网链路调试台](./05-Testing-Tool) | 模仿温室设备，生成正常、随机、报警或故障帧，支持 MQTT 监控、发指令和模拟设备状态。 | .NET 10 / WinForms / MQTTnet |
| [USR-VCOM](./06-Free-virtual-serialports) | 给调试台和上位机搭一对互通串口，让模拟帧走真实的上位机串口解析逻辑。 | Windows 虚拟串口 |

主线固件使用裸机分时隙主循环。采集、报警、通信、显示拆为四任务的 FreeRTOS 版本保存在 [`rtos-backup` 分支](https://github.com/aichijuzi3209520851-lang/STM32-IoT-Greenhouse/tree/rtos-backup)。

## 数据怎么走

![真实设备的上行由 STM32 经串口到上位机，再经 EMQX 到小程序。下行从小程序经 EMQX 到上位机，再由串口将指令送回 STM32。](./tupian/illustrations/greenhouse-data-flow.jpg)

绿色向右是环境数据与状态回报，橙色向左是控制指令。图中的箭头在上位机处断开，左段走串口，右段走 MQTT。

| 方向 | 路径 |
| --- | --- |
| **上行 · 环境与状态** | STM32 → 9600 波特串口文本帧 → 上位机解析为 JSON → EMQX 转发 `green/data` → 小程序显示读数和设备状态 |
| **下行 · 控制指令** | 小程序发布 `green/control` → EMQX 转发 → 上位机将合法纯文本指令写入串口 → STM32 执行 → 状态随之后的上行帧回报 |

**电脑端连 `1883`（MQTT TCP），小程序连 `8083`（MQTT WebSocket，路径 `/mqtt`），浏览器用 `18083` 打开管理后台。** 实际订阅由上位机、小程序和调试台等客户端建立。Dashboard 的 WebSocket 客户端可以另订阅 `green/data` 或 `green/control` 观察报文。

### 没有硬件时的两种接法

| 想验证什么 | 怎么连 |
| --- | --- |
| 上位机能收到数据并发布到 MQTT | **调试台 COM20 → VCOM → 上位机 COM21 → EMQX → 小程序**。两边波特率均填 `9600`。让调试台断开 MQTT，只同步写串口，这样 `green/data` 由上位机单独发布。 |
| 小程序能收到数据、发送指令并看到模拟回报 | **调试台 ⇄ EMQX ⇄ 小程序**。调试台连上 Broker 并开启定时发送，直接发布 `green/data`。调试台经 MQTT 收到指令后更新模拟状态，在后续帧回报。 |

## Windows 安装包

在 [Windows 发布页](https://github.com/aichijuzi3209520851-lang/BYSJ-ZYX/releases/tag/windows-2026.12.06) 下载三个安装包。适用于 Windows 11 x64 或配有相应运行时的 Windows 10 22H2 x64。

1. 安装 EMQX 与一键启动器，再双击桌面的「启动 EMQX」。
2. 安装智能温室 PC 上位机和物联网链路调试台，从桌面或开始菜单打开。
3. 同一台电脑上的两个客户端都用 `127.0.0.1:1883`。需要让调试台通过串口给 PC 上位机发数据时，另装 [USR-VCOM](./06-Free-virtual-serialports) 并配置一对端口。

观看安装后的操作顺序与数据链路，或从源码重新打包，见 [Windows 安装与联调](./packaging/windows/README.md)。

## 核心特性

- **下位机裸机主循环**：`while(1)` 分时隙顺序执行 采集 → OLED 刷新 → 协议帧打印 → 串口指令消费 → 报警联动，周期 = 各步耗时 + 1.5s 延时；USART1/USART3 中断收帧、主循环消费，指令响应为**毫秒级**；ISR 共享变量统一 `volatile` 声明，DHT11 µs 级时序以关中断保护
- **统一报警阈值（三端一致，固件为权威判定源）**：

  | 指标 | 报警条件 | 联动 |
  | --- | --- | --- |
  | 温度 | > 26 °C | 黄灯 + 天窗开启 180° + 蜂鸣器 |
  | 空气湿度 | > 85 %RH | 黄灯 + 天窗开启 180° + 蜂鸣器 |
  | 土壤湿度 | > 40 %（过湿） | 蓝灯 + 蜂鸣器 |
  | 空气质量 | 烟雾判定 bad | 红灯 + 风扇全速排风 + 蜂鸣器 |
  | 光照强度 | — | **仅采集展示，不联动**（与固件 `Light.h` 约定一致） |

- **稳定的小程序 MQTT 接入**：keep-alive 60s + 30s PINGREQ 心跳 + 指数退避自动重连 + DISCONNECT 优雅退出
- **小程序登录与首页**：使用内置温室背景，支持登录记忆、浅色与深色主题。首页可直接进入环境监测或设备控制。
- **小程序监测与控制反馈**：环境监测显示接收时间，断线或超时后保留上次读数。设备控制以设备回报为准，指令发出后显示等待、确认或超时状态。
- **调试台完整落盘**：界面日志框只留最近 500 行，完整会话日志始终写入 `%APPDATA%\IotLinkLab\logs\`；一键查看 / 另存为
- **调试台数据导出**：上行帧 / 下行指令 / 订阅消息统一记录，导出 UTF-8 带 BOM 的 CSV（Excel 直接打开不乱码，一条记录一行）
- **上位机附加能力**：GDI+ 实时四曲线图（温度/湿度/土壤/光照）、CSV 导出、登录鉴权（默认 `admin` / `admin`，支持注销重登）

## 数据契约

### 串口帧（STM32 → 上位机，`\r\n` 结尾）

```
Temp:26C   Humi:60%RH   Soil:35%(raw=1200)  Light:72%  Servo:OFF Motor:OFF  Mode:AUTO  Air:nice
```

| 字段 | 含义 | 备注 |
| --- | --- | --- |
| `Temp:` | 温度 °C | DHT11 |
| `Humi:` | 空气湿度 %RH | DHT11 |
| `Soil:` / `raw=` | 土壤湿度 % / ADC 原始值 | D2-5-2K，两点校准用 |
| `Light:` | 光照强度 % | 光敏电阻 ADC1_IN9，仅展示 |
| `Servo:` / `Motor:` | 天窗 / 风扇状态 | ON / OFF |
| `Mode:` | 控制模式 | AUTO=自动联动 / MAN=手动，供上位机/小程序回显防失步 |
| `Air:` | 空气质量 | nice / bad |
| `Warning` | 行尾报警标记 | 出现即表示固件判定报警 |

### MQTT JSON（主题 `green/data`，QoS 1，Retain 关闭）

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

### 控制指令（主题 `green/control` → 串口透传）

| 指令 | 作用 |
| --- | --- |
| `mode-0` / `mode-1` | 自动 / 手动模式 |
| `DUOJ-0` / `DUOJ-1` | 天窗关(0°) / 开(180°)，手动模式生效 |
| `MOTOR-0` / `MOTOR-1` | 风扇停 / 全速，手动模式生效 |

## 快速开始

### 1. 硬件与固件

1. 硬件：STM32F103C8T6 最小系统板 + DHT11 + D2-5-2K 土壤湿度模块 + MQ-2 烟雾模块 + 0.96" OLED + SG90 舵机 + 直流电机 + LED/蜂鸣器（完整引脚表见 [01-STM32-Firmware/README](./01-STM32-Firmware/README.md)）
2. Keil MDK5 打开 `01-STM32-Firmware/Project.uvprojx`，编译并烧录
3. 首次使用需按 `System/Water.h` 中的 `SOIL_AIR_ADC / SOIL_WATER_ADC` 两点校准土壤湿度
4. USB 转串口接 USART1（PA9/PA10），上位机选 9600 波特率连接

### 2. 启动 EMQX 服务器

安装版已把服务端放在启动器旁，从开始菜单可启动、查看状态和停止。下面说明手动部署发行包时的目录配置。

`03-EMQX-Server` 内的启动器可自动定位并启动 EMQX（默认路径 `D:\EMQX-MQTT\emqx-5.0.26-windows-amd64`，
也识别 `D:\EMQX\emqx-*`；找不到时可在启动器同目录写 `emqx-path.txt` 指定 `bin` 路径）：

- 双击 `MQTT.exe` → 启动并打开 Web 控制台（`http://localhost:18083`，admin/public）
- 命令行 `MQTT.exe status` / `MQTT.exe stop` → 查看状态 / 停止服务器

> Dashboard 端口由 `etc/emqx.conf` 的 `dashboard.listeners.http.bind` 决定，启动器会自动读取。
> 默认使用 **18083**。若启动报 `eacces`，可先检查端口是否落入 Windows 排除区间。确认被排除时，可将后台端口改为可用端口，例如 18200。详见
> [`03-EMQX-Server/README.md`](./03-EMQX-Server/README.md) 的「端口被 Windows 保留」一节。

EMQX 发行包（52MB）已作为仓库 Release 附件提供：
**[⬇️ emqx-5.0.26-windows-amd64.zip 一键下载](https://github.com/aichijuzi3209520851-lang/BYSJ-ZYX/releases/download/emqx-5.0.26/emqx-5.0.26-windows-amd64.zip)**
（也可从 [EMQX 官网](https://www.emqx.io/zh/downloads) 下载 5.0.26 Windows amd64 版本）
解压到 D 盘 1~2 级浅层目录（深路径会导致 Erlang 启动异常）。防火墙需放行 **1883 / 8083 / 18083** 端口。

### 3. 运行 PC 上位机

安装版可从「智能温室 PC 上位机」快捷方式打开。需要开发时使用下面的编译方式。

Visual Studio 2019+ 打开 `02-PC-UpperComputer/DHT11.csproj`（NuGet 会自动还原 MQTTnet 4.3.7），
编译运行 `智能温室.exe`：

1. 使用演示账号与密码 `admin` 登录，选择串口与 9600 波特率后连接。
2. MQTT 服务器填 EMQX 主机 IP + `:1883` → 连接 MQTT（发布主题 `green/data` / 订阅主题 `green/control`）
3. 勾选"自动发布数据到 MQTT"即可看到日志持续发布

### 4. 微信小程序

微信开发者工具导入 `04-WeChat-Miniprogram`，勾选"不校验合法域名"。

1. 用演示账号与密码 `zyx` 登录。首页进入「环境监测」，点「设置连接」。填写手机能访问的 EMQX 地址、WebSocket 端口 `8083`、主题 `green/data`，再点「保存并连接」。
2. 切到「设备控制」，点击「重新连接」，等待设备状态上报。选择「手动控制」，等模式回报后操作天窗或风扇。
3. 登录记忆、连接历史和主题选择保存在本机。四页背景和使用细节见[小程序说明](./04-WeChat-Miniprogram/README.md)。

### 5. 无硬件联调（可选）

安装[物联网链路调试台](./05-Testing-Tool/README.md)，根据[两种接法](#没有硬件时的两种接法)选一路。在「设备模拟器」先点「手动发一帧」，确认目标端收到后，再点「定时发送」。需要看曲线波动时，在正常态勾选「随机波动」。

## 各端默认配置速查

| 配置项 | PC 上位机 | 微信小程序 |
| --- | --- | --- |
| 服务器 IP | 同机用 `127.0.0.1`，异机填 Broker 地址 | 填手机能够访问的 Broker 地址 |
| 端口 | 1883 (TCP) | 8083 (WebSocket) |
| 数据主题 | 发布 `green/data` | 订阅 `green/data`（默认留空，手动输入） |
| 控制主题 | 订阅 `green/control` | 发布 `green/control` |

## 相关文档

- [固件说明与引脚表](./01-STM32-Firmware/README.md)
- [固件 FreeRTOS 版（`rtos-backup` 分支）](https://github.com/aichijuzi3209520851-lang/STM32-IoT-Greenhouse/tree/rtos-backup)
- [上位机 MQTT 使用说明](./02-PC-UpperComputer/MQTT功能使用说明.md)
- [EMQX 部署与一键启动器](./03-EMQX-Server/README.md)
- [小程序说明](./04-WeChat-Miniprogram/README.md)
- [MQTT 连接故障排查](./04-WeChat-Miniprogram/MQTT连接故障排查.md) / [真机调试指南](./04-WeChat-Miniprogram/真机调试MQTT连接指南.md)
- [物联网链路调试台（无硬件联调）](./05-Testing-Tool/README.md)
- [项目联调截图与插图来源](./tupian/README.md)
- [Windows 安装包构建与联调说明](./packaging/windows/README.md)

## License

[MIT](./LICENSE) © 2026 爱吃橘子
