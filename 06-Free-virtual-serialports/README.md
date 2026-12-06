# USR-VCOM 虚拟串口

虚拟串口用于在同一台 Windows 电脑上让物联网链路调试台模拟 STM32 串口发送。使用真实 STM32 或调试台直接发布 MQTT 时可跳过。

- [配套 USR-VCOM 5.0.5 安装包](https://github.com/aichijuzi3209520851-lang/BYSJ-ZYX/releases/tag/vcom-5.0.5)
- [厂商下载和版本说明](https://www.usr.cn/Download/924.html)

在 VCOM 中创建两条，端口号可以选本机空闲的任意一对。

| 软件 | VCOM 串口 | VCOM 网络角色 | 软件的串口设置 |
| --- | --- | --- | --- |
| 物联网链路调试台 | COM20 | TCP SERVER，本地端口 8234 | 勾选同步写串口，选 COM20、9600 |
| 智能温室 PC 上位机 | COM21 | TCP CLIENT，目标 `127.0.0.1:8234` | 选 COM21、9600 后连接 |

等 VCOM 的 TCP CLIENT 显示「已连接」，在调试台点击「手动发一帧」。上位机读数更新后，再开启定时发送。
如果 COM20 或 COM21 被占用，改选空闲端口，并同步修改两个程序的设置。

[VCOM 配对与两端配置截图](../tupian/README.md#vcom-虚拟串口)
