# 开发与验证

项目使用 C# 5、WinForms 和 .NET Framework 4.8。Rust 负责 DSLogic USB 桥接。构建环境和可选参数见[构建说明](docs/BUILD.md)。

## 改动放在哪里

| 目录 | 职责 |
|---|---|
| src/MainForm、src/Controls | 主窗口、用户输入、布局和通用控件 |
| src/Can | CAN 报文、控制状态机、工作线程、固件升级与模拟 |
| src/Usart | JustFloat 解码、时间轴、缓存、录波与示波器 |
| src/Plotting | 两路共用的刻度、坐标、交互判定和绘制 |
| src/Instruments、src/Configuration | 仪表采集、会话与日志偏好 |
| native | Rust USB 桥接和数据传输 |
| tests/CAN、tests/USART、tests/UI | 离线测试与界面自检 |

先核对现有改动和受影响的入口。用户输入、文件、设备报文在边界校验。内部代码复用已确认的约束，避免静默回退、空异常捕获和重复判断。状态由事件或返回值传递，界面文案只负责显示。

## 验证

`Build.cmd` 完成 C#、Rust、测试和打包。仅改 C# 时可执行以下命令。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Build.ps1 -Test
```

`-Test` 还会生成 `HostUiTests.exe` 与匹配的 DPI 配置。按影响范围运行下列自检，每次使用新的输出目录。主程序会转交给同目录的测试程序，便携包只包含运行所需文件。脚本检查退出码时请等待进程结束。

```powershell
.\MotorHost.exe --display-ui-smoke 'tests\results\display'
.\MotorHost.exe --style-ui-smoke 'tests\results\style'
.\MotorHost.exe --module-ui-smoke 'tests\results\module'
.\HostUiTests.exe --meter-ui-smoke 'tests\results\meter'
.\MotorHost.exe --ui-smoke 'tests\results\full'
```

布局变动检查 display 和 style。采集、回放、仪表检查 module。控制和绘图交互运行完整 UI 模拟，其中包含 module。修改 USB 桥接或准备发布时运行完整构建。以上均为离线验证，实机结果单独记录。

## 修改时保留的行为

- 通信写入、状态机在后台执行。绘图操作不改变控制发送。
- Enter/应用只在运行中提交整组参考。编辑不自动发送，更新不重新使能、不延长运行时限。
- CAN/USART 连接、采集和缓存独立。暂停只冻结显示，清标签不清数据。
- 协议、反馈布局和软件限额保持一致。经典 CAN 停止只取消发送，不伪造禁能帧或使能回读。
- 固件升级的事务和单次写入边界由 CAN 工作线程维护。模拟升级通过不能视为实机安装验收。
- CH 名称表示线上列下标。不根据数值猜字段含义。TIMER 校正保留原始值，其方向假设和同步限制见文档。
- 自动日志开关与手动录波独立。自动诊断收尾不得持有接收锁等待磁盘。

`tests/data` 是构建必需的固定输入，保留其二进制内容。测试和界面结果、日志、录波、配置及 `native/target` 不提交。把新测试放入 tests/CAN、tests/USART 或 tests/UI 对应目录的第一层，构建和打包会自动收录 .cs 文件。测试入口需调用新增用例。

本仓库变更范围为上位机。固件修改、实机运动、烧录需单独明确任务。外部冻结参考目录继续保持只读。

## 交付

更新[项目记忆](PROJECT_MEMORY.md)中受影响的事实和待办，交互改变时同步操作手册。发布前检查源码包、便携包、校验值和许可范围。仅在明确授权后提交、推送或发布。
