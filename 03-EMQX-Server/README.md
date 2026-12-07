# EMQX MQTT 服务器 · 部署与一键启动

EMQX 是项目的消息中转站。上位机或调试台把读数发布到 `green/data`，EMQX 把消息交给订阅该主题的客户端。小程序发布 `green/control` 时，上位机可转发到串口；无板 MQTT 演示中由调试台接收并模拟回报。Dashboard 内的测试订阅只服务于打开它的网页客户端。

[下载 Windows x64 一键安装包](https://github.com/aichijuzi3209520851-lang/BYSJ-ZYX/releases/download/windows-2026.12.06/ZYX-EMQX-5.0.26-Setup-1.0.1-win-x64.exe) · [下载 EMQX 5.0.26 原始 ZIP](https://github.com/aichijuzi3209520851-lang/BYSJ-ZYX/releases/download/emqx-5.0.26/emqx-5.0.26-windows-amd64.zip)

## 安装和启动

1. 运行一键安装包。它包含 EMQX 5.0.26、1.0.1 版启动器及微软 Visual C++ x64 运行库安装程序。
2. 双击桌面「启动 EMQX」，启动器检测管理端口后会打开 Dashboard。全新 EMQX 实例初次登录使用 `admin / public`，按管理页面提示修改密码。
3. 可从开始菜单选择「查看 EMQX 状态」或「停止 EMQX」。终端中可以运行 `MQTT.exe status` 或 `MQTT.exe stop`。

## 客户端应该填哪个地址

| 入口 | 默认端口与示例 | 在哪用 |
| --- | --- | --- |
| MQTT over TCP | `1883`，同机 `127.0.0.1:1883` | PC 上位机和调试台的 TCP 连接 |
| MQTT over WebSocket | `8083`，地址形式 `ws://电脑局域网IPv4:8083/mqtt` | 小程序配置只填主机和端口，代码拼上 `/mqtt` |
| Dashboard HTTP | 通常 `18083`，同机 `http://127.0.0.1:18083` | 浏览器管理。端口改过时看启动器输出 |

[![调试台 MQTT 设置实拍，服务器 127.0.0.1、1883、TCP，上行 green/data，下行 green/control](../tupian/屏幕截图%202026-12-06%20232111.png)](../tupian/屏幕截图%202026-12-06%20232111.png)

图为调试台的连接设置，取自 2026 年 12 月 6 日联调图集。画面展示默认 TCP 配置，截图时尚未连接。

## 验证消息到了哪一环

1. 打开 Dashboard 的「WebSocket 客户端」并连接同一 Broker。同机可用 `127.0.0.1`、端口 `8083`、路径 `/mqtt`。
2. 要观察上行，订阅 `green/data`。由上位机接收一帧串口数据并发布，或由连接 MQTT 的调试台直接发送一帧。
3. 要观察下行，可另订阅 `green/control`，由小程序或调试台发送指令。验证设备处理结果时，再看下一帧遥测中对应的模式、天窗或风扇字段。

## 手动部署和端口排查

- 使用 ZIP 部署时，解压到路径较短的目录。在 `MQTT.exe` 同目录建立 `emqx-path.txt`，写入 EMQX 的 `bin` 完整路径，也可使用 `EMQX_HOME`。启动器还会尝试随包的 `emqx/bin`。
- Dashboard 无法启动时，先核对启动器输出和 EMQX 日志。可用 `netsh int ipv4 show excludedportrange protocol=tcp` 查看 Windows 排除区间。若 `18083` 被保留，可选择已确认可用的端口，在 `etc/emqx.conf` 设置 `dashboard.listeners.http.bind = 18200`，并注意 `data/configs/cluster.hocon` 中是否有对应运行时配置。重启后用实际端口访问。
- 同机调试可直接用回环地址。小程序真机连接时，检查手机到电脑的局域网连通性及 `8083` 的防火墙设置。
- 源码是 .NET 10 启动器。用 `dotnet build .\03-EMQX-Server\MQTT.csproj -c Release` 构建，运行时仍需要 EMQX 发行目录。[启动器源码](Program.cs) · [故障排查](../docs/智能温室操作手册.md#faults)
