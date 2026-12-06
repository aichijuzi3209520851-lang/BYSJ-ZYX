# Windows 安装与联调

从 [Windows 发布页](https://github.com/aichijuzi3209520851-lang/BYSJ-ZYX/releases/tag/windows-2026.12.06) 下载安装包，双击运行。安装结束后可在桌面或开始菜单找到程序，也可通过 Windows「已安装的应用」卸载。

| 安装包 | 内容 |
| --- | --- |
| `ZYX-UpperComputer-2.5.1-win-x64.msi` | 智能温室 PC 上位机、界面资源和 MQTTnet，需要 .NET Framework 4.7.2 或更新版本 |
| `ZYX-IotLinkLab-1.1.1-win-x64.msi` | 物联网链路调试台和 .NET 10 Desktop 运行时 |
| `ZYX-EMQX-5.0.26-Setup-1.0.1-win-x64.exe` | EMQX 5.0.26、启动器、.NET 10 和微软 Visual C++ x64 运行库安装程序。安装缺失的 Visual C++ 运行库可能需要管理员权限 |

建议使用 Windows 11 x64。三个安装包适用于 Windows 10 22H2 x64 的相应运行环境。发布附件的 `SHA256SUMS.txt` 可用于核对下载文件。安装包当前没有代码签名。

## 第一次启动

1. 双击「启动 EMQX」，待浏览器打开管理后台。网页地址是 `http://127.0.0.1:18083`，首次使用按后台提示修改默认密码。PC 上位机和调试台使用 TCP 地址 `127.0.0.1:1883`。微信小程序配置 WebSocket 端口 `8083`，手机使用能够访问这台电脑的局域网地址。
2. 打开智能温室 PC 上位机，登录账号与密码均为 `admin`，MQTT 发布填 `green/data`，订阅填 `green/control`，勾选「自动发布数据到 MQTT」。
3. 打开调试台并连接同一台 EMQX。若直接测试小程序和 MQTT，可在调试台使用「手动发一帧」或「定时发送」。
4. 若要让上位机图表接收调试台读数，先按 [USR-VCOM 说明](../../06-Free-virtual-serialports) 配好串口对。调试台选择 COM20 并勾选「同步写串口」，上位机连接 COM21，两边均用 9600。在调试台点「手动发一帧」，上位机收到数据后再开启定时发送。通过订阅端检查上位机发布时，可以断开调试台的 MQTT 连接，只让它写入串口。

同一台电脑已有 EMQX 时，两个实例共用默认端口。需要切换到安装版时，先停止旧实例。安装版可从开始菜单选择「查看 EMQX 状态」和「停止 EMQX」。升级或卸载之前先停止服务。

## 从源码构建

在 Windows x64 上准备 PowerShell 7、.NET 10 SDK 和网络连接。执行以下命令，脚本会还原依赖、构建 Release、验证 MSI 并生成校验清单。

```powershell
pwsh -File .\packaging\windows\Build-Installers.ps1
```

输出位于 `bin/WindowsInstallers`。已有 [官方 EMQX v5.0.26 Windows x64 ZIP](https://github.com/emqx/emqx/releases/tag/v5.0.26) 时可传入 `-EmqxZip`，脚本会核对官方 SHA-256。微软运行库取自 [Microsoft 下载页](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist/)，构建前验证签名。安装内容附带 EMQX 和 MQTTnet 的许可证。

项目源码与打包脚本随 Git 维护。安装包和校验清单随 GitHub Releases 发布，配套 VCOM 使用单独的发布页。
