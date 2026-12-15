# 一键构建

[仅使用便携包所需的环境与驱动](QUICKSTART.md#驱动和运行环境) · [二次开发工具下载、安装和环境自检](DEVELOPMENT.md#开发环境)

## 最直接的用法

clone 后双击根目录 **Build.cmd**，依次完成：环境检查 → C# 编译和测试 → Rust 测试和 release 编译 → 复制桥接 → 便携包与源码包 → 文件哈希。构建不打开真实串口、USB 或电机。

输出：

- `MotorHost.exe` 为 C# 主程序。
- `HostUiTests.exe` 和同名配置由 `-Test` 生成，供[离线界面测试](../CONTRIBUTING.md)使用。
- `tools/DSLogicBridge.exe`：固定 `x86_64-pc-windows-msvc` 的 Rust 桥接。
- `dist/Host_Module-windows-x64.zip`：完整便携包。
- `dist/Host_Module-source.zip`：源码包。
- `dist/SHA256SUMS.txt`：ZIP 校验值。
- `dist/build-logs/*.log`、`*.json`：构建过程与完成状态。

双击 **Start.cmd**：已有完整产物时直接启动。缺少主程序或桥接时，先调用 `tools/BuildAll.ps1` 构建两部分再启动。源码修改后请主动运行 Build.cmd 重建。

## 首次需要的环境

| 项目 | 要求 |
|---|---|
| 系统 | Windows x64，Windows PowerShell 5.1 |
| 离线 HTML 手册 | [PowerShell 7](https://learn.microsoft.com/zh-cn/powershell/scripting/install/install-powershell-on-windows)，找不到 pwsh 时仅打包 Markdown 和配图 |
| C# | .NET Framework 4.8 或更新的兼容 4.x。不需要 NuGet 或 Visual Studio C# 工程 |
| Rust | stable MSVC，支持 edition 2024，最低环境检查 1.85。建议使用当前 stable |
| 链接工具 | Visual Studio Build Tools 的“使用 C++ 的桌面开发”，含 MSVC x64/x86 和 Windows SDK |

脚本检测现有环境并给出缺少项目的具体提示，SDK 安装由使用者完成。Rust 默认查 PATH，也查 `%USERPROFILE%\.cargo\bin`。不会改写系统 PATH。首次构建通常需下载 Cargo.lock 锁定的依赖。缓存齐全后可离线构建。

官方参考：[Rust 安装](https://rust-lang.org/tools/install/)、[Windows MSVC 配置](https://github.com/rust-lang/rustup/blob/main/doc/user-guide/src/installation/windows-msvc.md)、[Rust 1.85 / edition 2024](https://blog.rust-lang.org/2025/02/20/Rust-1.85.0.html)、[.NET 4.8 检测规则](https://learn.microsoft.com/dotnet/framework/install/how-to-determine-which-versions-are-installed)。

## 按改动选命令

从项目根目录打开 PowerShell。以下命令任选一条，只有完整打包会更新 dist 中的 ZIP。

### 修改界面、CAN 控制、串口解码或绘图

即便只改 CAN，下面的命令也会重新编译主程序并运行 CAN 和 USART 两套离线测试。它只需要 Windows 和 .NET Framework，不会重编 USB 桥接。生成的 HostUiTests.exe 需要[另行启动自检](../CONTRIBUTING.md)。

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Build.ps1 -Test
~~~

### 修改 DSLogic 的 USB 采集

改动 native 里的 Rust 源码后运行下面的命令。它先按 Cargo.lock 锁定的版本测试，再编译并复制到 tools\DSLogicBridge.exe。主程序保持原样。若同时修改了 C# 接收逻辑，请运行完整构建。

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\BuildNative.ps1 -Test
~~~

### 准备一份可以复制到其他电脑的程序

双击 Build.cmd。看到 BUILD PASS 后，从 dist 取走 Host_Module-windows-x64.zip，解压后运行。Host_Module-source.zip 留给需要重新编译的人。打包只生成本地文件，不会上传到 GitHub。

## 构建脚本分工

| 入口 | 用途 |
|---|---|
| `Build.cmd` | 克隆后的日常入口。运行全量编译、测试和打包，输出根目录的 `MotorHost.exe`。 |
| `tools/BuildAll.ps1` | 编排 C# 与 Rust 构建。支持只构建 C#、离线构建和打包。 |
| `tools/Build.ps1` | 单独编译 C# 主程序。GitHub 的 C# 构建和全量构建都复用这个入口。 |
| `tools/BuildNative.ps1` | 单独构建 Rust 的 `tools/DSLogicBridge.exe`。改动桥接或排查 USB 构建问题时可单独执行。 |

## 命令行选项

```powershell
# C# + Rust，含两套 C# 测试、Rust 测试和两种 ZIP
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\BuildAll.ps1 -Test -Package

# 只编译两部分，不测试、不打包
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\BuildAll.ps1

# 使用已缓存依赖，禁止 Cargo 联网
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\BuildAll.ps1 -Test -Package -Offline

# 不需要 Rust：只编译 C# 并运行 C# 测试
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\BuildAll.ps1 -CsOnly -Test

# 单独构建 Rust 桥接并测试
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\BuildNative.ps1 -Test -Offline
```

只使用 CAN/USART 串口、模拟或文件回放时，`Start.cmd -CsOnly` 可忽略缺失的 Rust 桥接。`-CsOnly` 与 `-Package` 不能组合，因为完整便携包必须有桥接。

`tools/Build.ps1 -Test` 仍只构建/测试 C#。`tools/Build.ps1 -BuildNative -Test` 也可构建测试两部分。完整流程优先使用 tools/BuildAll.ps1 或 Build.cmd。

## 故障处理

- 找到了错误的 link.exe：在 VS 的 x64 开发者命令行中执行 `where.exe link`，确认 MSVC 链接器排在第一位，再执行 `Build.cmd`。

- 输出被占用：关闭正在运行的上位机/桥接，再重建。脚本不强杀用户进程。
- 缺 Rust：安装 stable MSVC 并重新打开终端。缺目标库时执行 `rustup target add x86_64-pc-windows-msvc`。
- 缺 MSVC/SDK：在 Visual Studio Installer 中添加 C++ 桌面开发和 Windows 10/11 SDK。
- 离线缺依赖：去掉 `-Offline` 完成一次联网构建。锁文件保持 `--locked`，不自动升级版本。
- 某步骤失败：构建以错误返回，后续打包不执行。查看输出及 build-logs 中 `Completed=false` 的记录。

`Build.cmd`、PowerShell 入口和 GitHub Actions 使用同一套构建脚本。Actions 模板已准备，实际云端结果仍以仓库运行记录为准。正常使用便携包无需上述开发工具。

## 创芯 CANFD 分析仪运行库

从[厂家资料包](https://www.zhcxgd.com/h-nd-91.html)取二次开发库 x64 目录中的 ControlCANFD.dll，放到根目录。打包脚本只包含哈希匹配的原厂文件。缺少该文件时仍可生成不带分析仪运行库的包。源码包不含此 DLL。
