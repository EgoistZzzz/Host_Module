<p align="center"><img src="docs/images/icon.png" width="148" alt="扭矩酱应用图标"></p>

# MotorHost

通过 CAN 控制电机，在同一张图里对比串口变量、CAN 反馈和扭矩仪读数。支持 Windows 10 / 11 x64。

**[下载 v1.0.0 便携包](https://github.com/EgoistZzzz/Host_Module/releases/download/v1.0.0/Host_Module-windows-x64.zip)**　·　**[先读图文使用手册](docs/QUICKSTART.md)**　·　[全部版本与校验值](https://github.com/EgoistZzzz/Host_Module/releases)

完整解压，双击 **MotorHost.exe**。首次使用建议先看手册第 1 章。暂时没有硬件，也可以在 USART 行选「模拟演示」，点「连接」，把 CH0 拖进「通道曲线」。离线阅读请打开包内的 **Guide.html**。

| 我想做什么 | 阅读入口 |
|---|---|
| 找线材、装驱动、识别 COM 口 | [接线清单](docs/QUICKSTART.md#台架线材) · [驱动下载](docs/QUICKSTART.md#驱动和运行环境) |
| 用 CANFD 分析仪或 CANable 找电机 | [接线和检测通道](docs/QUICKSTART.md#选择适配器) · [CAN 参数](docs/QUICKSTART.md#can-参数怎么填) |
| 看电流、转速等内部变量 | [串口接线](docs/QUICKSTART.md#调试串口接线) · [DSLogic 采集](docs/QUICKSTART.md#用-dslogic-采集) |
| 读取 DYN-200 | [接线、通信模式和小数位](docs/QUICKSTART.md#扭矩仪接线) |
| 录波、导出数据或回看 | [联合录波与 MATLAB 示例](docs/QUICKSTART.md#联合录波) · [独立录波与回放](docs/QUICKSTART.md#保存与回放) |

> v1.0.0 更新版便携包已包含创芯 x64 `ControlCANFD.dll`。使用 CANFD 分析仪只需另装[厂家 USB 驱动](https://m.zhcxgd.com/8.html)。仅使用串口或模拟演示可跳过。

![主界面，左侧为扭矩仪示例，右侧等待 CAN 信号](docs/images/start.png)

## 开发者

[二次开发指南](docs/DEVELOPMENT.md) · [SDK 接入与接口示例](docs/SDK.md) · [构建脚本](docs/BUILD.md) · [贡献与验证](CONTRIBUTING.md) · [第三方来源](THIRD_PARTY_NOTICES.md)

只改板子发送的变量，看[修改 debug.c](docs/QUICKSTART.md#自定义串口输出)。只用便携包，无需安装开发工具。
