# 电机调试上位机 · MotorHost

在同一个窗口里通过 CAN 控制电机，用串口观察固件内部变量，并把扭矩仪读数和电机反馈画在一起。适用于 Windows x64，需要 .NET Framework 4.8。

**[下载 Windows x64 便携包](https://github.com/EgoistZzzz/Host_Module/releases/latest/download/Host_Module-windows-x64.zip)** · [版本说明和校验文件](https://github.com/EgoistZzzz/Host_Module/releases/latest) · [操作手册](docs/QUICKSTART.md) · [从源码构建](docs/BUILD.md)

## 驱动与连接

[.NET Framework 4.8](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48) · [CH9111 串口驱动](https://www.wch.cn/downloads/CH343SER_EXE.html) · [CANable 2.0 串口模式](https://canable.io/getting-started.html) · [DSLogic U3Pro16 驱动与 DSView](https://www.dreamsourcelab.com/download/) · [VC++ x64 运行库](https://aka.ms/vc14/vc_redist.x64.exe)

[二次开发需要装什么](docs/QUICKSTART.md#开发环境) · [如何确认驱动装对了](docs/QUICKSTART.md#驱动和运行环境) · [查找 COM 口](docs/QUICKSTART.md#自动查找串口) · [CAN 参数怎么填](docs/QUICKSTART.md#can-参数怎么填) · [按钮和控件速查](docs/QUICKSTART.md#按钮和控件速查)

## 图文指南

**[打开图文使用说明](docs/QUICKSTART.md)** · [如何对齐固件波特率](docs/QUICKSTART.md#波特率怎么对上) · [改 debug.c 和查变量](docs/QUICKSTART.md#自定义串口输出) · [波特率校正](docs/QUICKSTART.md#波特率校正) · [时间轴校正](docs/QUICKSTART.md#时间轴校正) · [录波和回放](docs/QUICKSTART.md#保存与回放)

解压后也可双击 **Guide.html** 离线阅读。新版支持按设备响应查找端口、调节扭矩仪查询频率，以及把 BIN、CSV、MAT 拖到暂存区回放。扭矩仪仅保留串口，DSLogic 保留实时采集。

![MotorHost 主界面](docs/images/start.png)

从旧版更新时请先解压到新目录，保留原目录下的配置、录波和日志。开发者请注意，三个 PowerShell 构建脚本已移到 tools/，根目录的 Build.cmd 用法不变。

## 第一次打开

下载 Release 附件 `Host_Module-windows-x64.zip`，完整解压到可写目录，双击 **MotorHost.exe**。想先熟悉界面，可以把数据源切到「模拟演示」。窗口默认跟随 Windows 缩放，右下角可以手动调整。

| 我要做什么 | 从哪里开始 |
|---|---|
| 调速度、位置、电流或力位混合参数 | 在左上角选择 CiH408 CAN FD 或 CAN 2.0B E V1.2，再打开「运动控制」 |
| 看串口调试数据 | 选串口和波特率，按固件每秒发送的帧数填写「采样率 (Hz)」，然后把 CH 通道拖到「通道曲线」 |
| 采集 UART 逻辑信号 | 选择 DSLogic |
| 同时看扭矩、转速和功率 | 在「扭矩仪」选择串口，连接后点击「显示测量曲线」 |
| 保留刚才的数据 | 点「暂存缓存」，在「接收与记录 → 暂存文件」回放，再另存为 CSV、MAT 或 BIN |
| 查版本或升级固件 | 在 CAN 空闲时打开「查询与设置」。升级前核对[设备与固件要求](docs/QUICKSTART.md#查询设置与升级) |

**暂停曲线时设备仍会运行。** 接入台架前请核对协议、关节 ID、限速和限流。经典 CAN 停止时只停止发帧，设备是否禁能需另行确认。

## 克隆后如何生成 EXE

只改 C# 界面或协议，直接运行下方的 C# 测试命令。需要打完整包时安装 Rust 和 MSVC，生成离线 HTML 手册还需 PowerShell 7。[安装与自检步骤](docs/QUICKSTART.md#开发环境)。

在根目录双击 **Build.cmd**，它会运行测试，生成 `MotorHost.exe`、`tools/DSLogicBridge.exe` 和 `dist/` 下的压缩包。完整构建还需 Rust stable MSVC、Visual Studio C++ Build Tools 和 Windows SDK。

改界面、CAN 控制或串口曲线时用 [Build.ps1](tools/Build.ps1)。改 DSLogic 的 USB 采集时用 [BuildNative.ps1](tools/BuildNative.ps1)。需要两部分一起测试、打包时双击 Build.cmd，它调用 [BuildAll.ps1](tools/BuildAll.ps1)。[查看命令、输出位置和故障处理](docs/BUILD.md)。

只使用 CAN、普通串口、模拟或文件回放时，在根目录打开 PowerShell 执行以下命令即可生成主程序并运行 C# 离线测试。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Build.ps1 -Test
```

双击 **Start.cmd** 可以启动已有程序。修改源码后请重新构建。

## 开发资料

- [JustFloat 帧格式和时间轴](docs/PROTOCOL.md) · [TIMER_CNT 校正](docs/TIMER_CNT-TimeAxis.md)
- [项目状态与源码入口](PROJECT_MEMORY.md) · [开发与验证](CONTRIBUTING.md) · [打包与发布](docs/GITHUB.md)
- 项目整体许可证及 DSLogic 参考代码的分发授权尚待确认，详见[来源与许可说明](THIRD_PARTY_NOTICES.md)。
