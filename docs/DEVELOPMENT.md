# 扭矩酱二次开发指南

[使用手册](QUICKSTART.md) · [SDK 与数据格式](SDK.md) · [详细构建说明](BUILD.md) · [提交前检查](../CONTRIBUTING.md)

| 想改什么 | 从哪里开始 | 要装什么 |
|---|---|---|
| 只换板端上传的变量 | [debug.c 示例](QUICKSTART.md#自定义串口输出) | 使用板端已有编译环境，不用重编上位机 |
| 界面、连接流程、设置保存 | src/MainForm、src/Controls | Windows x64、.NET Framework 4.8、Windows PowerShell |
| CAN 适配器、查询与控制 | src/Can/Transport.cs、HostWorker.cs、MotorSession.cs | 同上。可使用 SimulatedTransport |
| 串口解码、缓存或录波 | src/Usart/Protocol.cs、Receiver.cs、CsvRecorder.cs | 同上 |
| 扭矩仪模式或显示 | src/Instruments/TorqueMeter.cs、src/MainForm/MainForm.TorqueMeter.cs | 同上 |
| DSLogic USB 采集、打完整包 | native、tools/BuildNative.ps1 | 另装 Rust MSVC、C++ Build Tools 和 Windows SDK |

## 从修改到看到结果

1. 在源码目录里改对应文件。程序入口在 `src/Program.cs`。主窗口分布在多个 MainForm 分文件中。
2. 从仓库根目录运行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Build.ps1`，更新根目录的 MotorHost.exe。遇到文件占用时先退出程序。
3. 从同一目录启动新 EXE。用模拟演示检查显示和交互。涉及硬件的变更另行核对设备回包。
4. 增加采集源时，分开处理显示与录波。把曲线拖上画布不会使它自动进入 USART 的 CSV。

### 开发环境

如果你只下载了 `Host_Module-windows-x64.zip`，里面是能直接运行的程序。要改代码，另取[源码 ZIP](https://github.com/EgoistZzzz/Host_Module/archive/refs/heads/main.zip) 完整解压，或者装 [Git for Windows](https://git-scm.com/install/windows)，在准备存放工程的目录打开 PowerShell，执行下面两行。

```powershell
git clone https://github.com/EgoistZzzz/Host_Module.git
cd Host_Module
```

**选工具看你要改哪部分。** 普通用户只需第 1 节的运行环境和所接设备的驱动。编译、跑离线测试不需要接电机、装串口驱动或插逻辑分析仪。

| 你要做什么 | 代码在哪儿 | 要装什么 |
| --- | --- | --- |
| 改按钮、界面、CAN 协议、串口解码、波形、录波或仪表 | `src/MainForm`、`src/Controls`、`src/Can`、`src/Usart`、`src/Instruments` | Windows x64、Windows PowerShell 5.1、[.NET Framework 4.8](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48) 及自带的 C# 编译器。编辑器可用 [VS Code](https://code.visualstudio.com/download) |
| 修改 DSLogic 直接读 USB 的代码 | `native/dslogic-usb`、`native/dslogic-bridge` | Windows x64、Windows PowerShell、[Rust 官方安装器](https://rust-lang.org/tools/install/)、[Visual Studio Build Tools](https://visualstudio.microsoft.com/zh-hans/downloads/) 和 [Windows SDK](https://developer.microsoft.com/en-us/windows/downloads/windows-sdk/) |
| 重新生成完整 Windows 便携包 | `Build.cmd` 和 `tools` | 上面两套都要。要把图文手册生成 Guide.html，再安装 [PowerShell 7](https://learn.microsoft.com/zh-cn/powershell/scripting/install/install-powershell-on-windows) 并确保能运行 pwsh |
| 只改板端 debug.c | 对应的固件工程 | 用原工程指定的编译器、芯片支持包和下载工具。上位机仓库不含板端工程，改发送变量通常无需重编上位机 |

#### 只改 C#，先跑这一步

在有 `Build.cmd` 的目录打开 PowerShell。关掉正在运行的 MotorHost，执行下面三行。

```powershell
(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full').Release
Test-Path "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\BuildAll.ps1 -CsOnly -Test
```

第一行应为 **528040 或更大**，见[微软检测方法](https://learn.microsoft.com/zh-cn/dotnet/framework/install/how-to-determine-which-versions-are-installed)。第二行通常为 True，脚本还会查 Framework 目录。第三行编译并跑 CAN、USART 离线测试。看到 **BUILD PASS**，打开根目录 `MotorHost.exe`，先用模拟演示验证改动。

- 项目直接用 `csc.exe` 编译 WinForms，按 C# 5 语法写。无需安装 NuGet、Rust、完整 Visual Studio 或另建解决方案。只装新版 .NET SDK 不能代替 .NET Framework。
- `-CsOnly` 不会生成 USB 桥接程序。调试 DSLogic 实时采集还要有匹配的 `tools/DSLogicBridge.exe`。仅改 DSLogic 的 UART 解码仍然属于 C# 部分。

#### 改 USB 桥接或打完整包

1. 在微软下载页选 **Build Tools**。安装器里勾选「使用 C++ 的桌面开发」，确认有 MSVC x64/x86 编译工具和 Windows 10 或 11 SDK。运行库只能用来运行程序，开发还需要这里的链接器和 SDK。
2. 用 rustup 安装 Windows x64 的 stable MSVC 工具链，包含 rustc 和 Cargo。脚本最低检查 Rust 1.85，建议用当前 stable。若还要生成 HTML，安装 PowerShell 7 后重新打开终端。
3. 在开始菜单打开 **Developer PowerShell for VS**，切到项目根目录，逐行检查。

```powershell
rustc -Vv
cargo --version
rustup target list --installed
where.exe link
pwsh -NoProfile -Command '$PSVersionTable.PSVersion'
```

目标列表里应有 `x86_64-pc-windows-msvc`。缺少时执行 `rustup target add x86_64-pc-windows-msvc`。链接器路径应指向 Visual Studio 的 MSVC 工具目录。如果第一条路径指向 Cygwin 或其他同名程序，改用 VS 的 x64 开发者命令行。最后一行只检查 HTML 手册生成环境。

4. 按目的选一条命令。首次构建 Rust 需要联网下载 `native/Cargo.lock` 锁定的依赖。

```powershell
# 只编译和测试 USB 桥接，更新 tools\DSLogicBridge.exe
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\BuildNative.ps1 -Test

# 完整编译、测试、打包
.\Build.cmd

# 依赖已缓存，离线重建
.\Build.cmd -Offline
```

5. 完整构建成功后，发给使用者的是 `dist/Host_Module-windows-x64.zip`。解压确认有主程序、配置、tools 下的桥接程序以及手册。没有 pwsh 时仍能打包，手册保留为 README.md。失败先看 `dist/build-logs` 里最新一份日志。

**改完代码要重新构建。** 已有 EXE 时双击 Start.cmd 会直接打开它。运行程序、编译和打包都不会自动上传 GitHub。更多选项见[构建说明](https://github.com/EgoistZzzz/Host_Module/blob/main/docs/BUILD.md)。

截图来自离线界面和模拟数据。设备接线、运动和升级前请核对设备说明书。
