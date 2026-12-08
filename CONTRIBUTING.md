# 开发与验证

本仓库是独立 C# 5 / .NET Framework 4.8 / WinForms 上位机，主程序为 `MotorHost.exe`。工作路径可以自行选择，构建脚本相对脚本所在目录定位文件。无需 Visual Studio 工程或 NuGet 还原即可构建 C# 部分。

## 本地构建

完整构建入口为根目录 `Build.cmd`，或执行等价 PowerShell 命令：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\BuildAll.ps1 -Test -Package
```

脚本预检 Windows x64、.NET Framework 4.8、Rust 2024 所需的 Rust 1.85+、MSVC x64 工具和 Windows SDK；不会自动安装 SDK 或关闭用户程序。详细参数见 [BUILD.md](docs/BUILD.md)。只构建 C# 可使用 `BuildAll.ps1 -CsOnly -Test`；原 `Build.ps1 -Test` 仍兼容。

仅构建 DSLogic 桥接：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\BuildNative.ps1 -Test
```

桥接输出为 `tools/DSLogicBridge.exe`。缺少桥接时，CAN、真实 USART 串口、模拟、BIN/DSL 文件回放仍可使用；DSLogic 实时 USB 需要该桥接及可访问设备的 USB 驱动。程序不附带驱动、设备固件或 FPGA 镜像。

`BuildAll.ps1 -Package` 在构建后生成两种 ZIP，包含文件哈希和 Windows 依赖许可文本。也可在已有正确构建产物时单独运行 `tools/Prepare-Release.ps1`。`Start.cmd` 在缺少任一 EXE 时自动执行完整构建，`Start.cmd -CsOnly` 只要求 C# 主程序；普通使用者直接下载完整便携包。

## 验证范围

```powershell
.\MotorHost.exe --style-ui-smoke 'tests\results\style'
.\MotorHost.exe --display-ui-smoke 'tests\results\display'
.\MotorHost.exe --module-ui-smoke 'tests\results\module'
.\MotorHost.exe --ui-smoke 'tests\results\full'
```

使用新的输出目录，避免覆盖已有证据。自检只使用模拟和本地文件；结果不能作为真实适配器、USB、电机验收结论。GitHub Actions 执行 Windows 离线测试和 Rust 构建，不进行硬件采集或烧录。

## 修改时保留的行为

- 通信写入、状态机在后台执行；绘图操作不改变控制发送。
- Enter/应用只在运行中提交整组参考；编辑不自动发送，更新不重新使能、不延长运行时限。
- CAN/USART 连接、采集和缓存独立。暂停只冻结显示，清标签不清数据。
- 协议、反馈布局和软件限额保持一致；经典 CAN 停止只取消发送，不伪造禁能帧或使能回读。
- 固件升级的事务和单次写入边界由 CAN 工作线程维护；模拟升级通过不能视为实机安装验收。
- CH 名称表示线上列下标；不根据数值猜字段含义。TIMER 校正保留原始值，其方向假设和同步限制见文档。
- 自动日志开关与手动录波独立。自动诊断收尾不得持有接收锁等待磁盘。

`tests/data` 是构建必需的固定输入，保留其二进制内容。测试和界面结果、日志、录波、配置及 `native/target` 不提交。新增测试源文件时同步更新 `Build.ps1` 的测试编译参数。

本仓库变更范围为上位机。固件修改、实机运动、烧录需单独明确任务；外部冻结参考目录继续保持只读。
