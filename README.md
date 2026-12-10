# 电机调试上位机 · CAN / USART

独立 C# / WinForms 电机调试工具，集成 CAN 控制、USART/DSLogic 接收和可拖放的多通道绘图。运行环境为 Windows x64、.NET Framework 4.8，主程序 `MotorHost.exe`。

[GitHub 仓库](https://github.com/EgoistZzzz/Host_Module) · [下载便携版](https://github.com/EgoistZzzz/Host_Module/releases) · [项目记忆](PROJECT_MEMORY.md)

**只想使用**：从仓库 Releases 下载 `Host_Module-windows-x64.zip`，完整解压后双击 `MotorHost.exe`，无需安装开发工具。便携包包含 DSLogic 桥接；系统仍需 .NET Framework 4.8，连接硬件时需相应驱动。见 [便携版使用说明](docs/QUICKSTART.md)。

## 克隆仓库后生成 EXE

1. 在 Windows x64 上准备 .NET Framework 4.8。完整构建还需要 Rust stable MSVC、Visual Studio C++ Build Tools 和 Windows SDK。
2. 克隆仓库，在项目根目录双击 **Build.cmd**。构建完成后，双击根目录的 `MotorHost.exe`。完整构建也生成 `tools/DSLogicBridge.exe` 和 `dist/Host_Module-windows-x64.zip`，构建日志在 `dist/build-logs`。
3. 只需要 CAN、普通 USART 串口、模拟和文件回放时，可在根目录执行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1 -Test`，只生成主程序并运行 C# 测试。

`BuildAll.ps1` 负责全量构建和打包编排，`Build.ps1` 负责 C# 主程序，`BuildNative.ps1` 负责 Rust DSLogic USB 桥接。`Start.cmd` 用于启动，缺少产物时会先构建。 [完整构建说明](docs/BUILD.md)

**退出与恢复**：正常退出时保存 CAN/USART 连接参数、参考输入、校正设置及绘图页面、图窗、曲线、颜色和坐标等界面状态；下次启动自动恢复。设置存放在程序目录 `config/session.ini`，自动日志开关仍保存在 `config/logging.ini`。采样缓存和数据标签不会跨进程保存；如需保留数据，请使用录波或导出。启动后需手动连接设备和启动控制。

## 连接与控制

- 左上选择 **CiH408 · CAN FD** 或 **CAN 2.0B · E V1.2**，断开 CAN 后可以切换。经典 CAN 在「CAN 设置」选择谐波或行星反馈布局，接线前按关节资料设定软件限速和限流。CAN 和 USART 独立连接、采集和记录。
- 两路均用一个“连接 / 断开连接”按钮；状态灯表示连接状态。最右停止按钮跨两行，Esc 执行同一 CAN 停止流程。
- USART 使用 JustFloat。默认 12000000 baud、20000 组/s，匹配 125P 串口调试试验版的设置入口。其他工程按固件设定选择波特率，采样组率按实际输出填写。DSLogic 默认通道 4、100 MS/s、关闭反相。DSLogic 模式隐藏 COM/刷新，窄窗口参数位于“采集设置”，连接栏单行且无滚动条。
- “采样率 (MS/s)”是 DSLogic 的逻辑采集速率，500 MS/s 表示设置每秒 5 亿个采样点；“采样组/s”用于解释串口数据的名义时间，不改变固件频率。
- “接收与记录 → 波特率校正”设置 DSLogic 实际解码速率。实时 USB 默认匹配当前 125P 的 GD32H7 库：USART 时钟 200 MHz、16 倍过采样，目标 12M 推算实际约 11.764706M。界面仍填写固件目标值；可选择按填写值、GD32 分频修正（8/16 倍）或手动实际速率。此功能是按配置计算，不是自动测量；其他板子须核对参数。DSL 文件单独默认不修正，来自同板的文件可在打开前选对应修正。设置随正常退出保存，仅作用于 DSLogic 位解码；普通 COM、BIN 回放和电流采样组率保持原有含义。诊断/录波元数据保留目标值、实际解码值和修正参数。
- 控制模式提供输出轴速度 rpm、相对零点累计角度 °、Iq 电流 A。运行时长默认 0 秒，表示持续运行。
- 运行中按 Enter 或点击应用提交整组目标与限幅。编辑本身不发送；空闲 Enter 不启动，应用目标不延长运行时限。
- 两种协议均提供位置、速度、电流及力位混合。CiH408 默认仲裁 1 Mbit/s、数据 5 Mbit/s、BRS 关闭。启动时先确认停机，用 0x17 查询设备状态，确认无故障后发送使能。收到使能应答约 50 ms 后开始发送运动目标。E V1.2 固定 1 Mbit/s、8 字节，每 5 ms 发一次控制帧，停止发帧后禁能状态未知。

空闲时，可进入“查询与设置”，选择“查询版本号”，点击“发送查询 / 设置”读取上方目标关节的固件版本。CiH408 和 E V1.2 均可查询版本，关节固件须实现版本查询。CiH408 可查询当前状态，E V1.2 可查询当前位置。固件升级入口用于 CiH408。

### CAN 固件升级

支持 TienKung_3 应用侧升级协议。CAN 连接空闲时，在“查询与设置 → 固件升级”选择链接到 0x08040000 的应用 BIN 或 Intel HEX，确认目标版本及关节。可识别的应用从固件内容自动填写版本。暂未识别时，可依据完整文件名预填或手动填写。上位机先读取当前版本，前三段匹配才开始传输。按 CiH408 V1.6 发送 5 字节版本握手，对仍在擦除的设备查询进度，擦除完成后逐包校验应答。复位后先只读确认目标版本，再发 06/07 确认升级状态。

请先停机并仅连接目标关节。升级过程中可用停止按钮取消后续发送。安装请求已发出时，设备仍可能完成写入。此功能已用模拟器验证。设备需具备复位后安装暂存固件的启动程序。

窗口按所在屏幕的 Windows 显示比例重排，恢复的窗口位置和大小会限制在当前屏幕工作区。运动参数标签、CAN 曲线工具栏和波特率编辑框会按当前缩放重新分配空间。窄屏的连接栏及日志按钮允许换行，左侧控制区可以上下滚动，停止按钮固定在顶部。

## 自动日志开关

“通信日志”页右上角的 **CAN 自动存盘 / USART 自动存盘** 可分别开关，默认保持原来的开启状态，选择会保存到 `config/logging.ini` 并在下次启动恢复。运行中可切换：关闭会收尾当前文件，重新开启会创建新文件；不停止控制、采集或界面日志。USART 开关同时控制自动诊断 `.log` 和最多 1 MiB 的诊断 `.rx.bin`，与手动“开始录波”独立。关闭不删除已有记录。

## 绘图与记录

USART 按收到的数据列出 CH0、CH1……，初始无图窗。拖到空白处创建图窗，拖进已有图窗叠加；共享 X 分栏时可新开一栏或加入已有栏。

- “新建页面”增加绘图页，双击页签改名，右键可删除。页面和布局随退出保存；尚未收到的通道会保留绑定，等数据到达后显示。
- 图窗可移动、缩放，绘图画布可双向滚动。“清空本页”不清缓存或其他页。
- 图例菜单可改曲线颜色；“设置”可选择共享 X 分栏、默认时长或手动 XY。“默认”恢复本图默认范围。
- X 滚轮保留跟随状态，拖动 X/XY 才固定。双击 X 追上最新并保留跨度。
- 点击多个真实采样点保留标签，拖动标签改变位置，角点保持锚定采样点。清除标签不清数据。
- 暂停时冻结显示和「本段接收」时长。点击「继续显示」后，本段时长归零，新数据从零点重新绘制，接收缓存、录波和 CAN 控制继续。「数据总时长」和「本段接收」按有效采样组数与配置组率换算。录波时长从点击开始计时，结束后保留本次时长。
- 「接收与记录 → 缓存时长」支持 1–600 秒，默认 60 秒，设置随会话保存，下次连接 USART 时生效。计时栏按名义组率及识别到的通道数显示估算上限。目标不超过 60 秒时最多保留 120 万组或 800 万个通道值，超过 60 秒时分别为 300 万组和 2400 万个通道值。20,000 组/s、7 通道且目标 120 秒时可保留约 120 秒。缓存按需分配，CSV 录波独立写盘。
- CAN 参考只记录实际成功发送值，未提交编辑不绘制，停止留缺口。与 USART 按首包到达时刻近似对齐，不是硬件同步。
- “CAN 反馈”提供角度、转速和 Iq，可拖入 USART 的新图窗、已有图窗或共享 X 分栏，也可与 CH、发送参考混画。无需连接 USART 就能单独画 CAN 反馈；历史 USART 文件回放不叠加当前 CAN 数据。
- 「暂存缓存」保存 USART 接收缓冲区里仍保留的全部样本。新录波在接收时直接写 CSV，结束后与缓存快照一起列在「接收与记录 → 暂存文件」。双击或拖到「通道曲线」页签可打开独立预览。超出显示缓冲范围的录波预览显示末段，另存保留整份文件和时间参数。
- 选中文件后可用「删除暂存」移除暂存文件及其元数据。已另存的副本继续保留。
- 「另存到本机」可选 CSV、MAT 或 JustFloat BIN。「录波格式转换」可读取磁盘上的录波 CSV，也保留原始 BIN 转 CSV。MAT 中的 time_s、break_before、channel_count 对应每个采样组，data 每一列为一组样本，第 1 行为 CH0。BIN 从 CSV 的通道值重建 JustFloat 帧，帧内不含 CSV 时间戳。
- “接收与记录 → 时间轴设置”可配置 TIMER_CNT 相位校正。默认关闭。仅在明确某个 JustFloat 通道传送 TIMER CNT 时启用并配置时钟、计数范围、计数方向。异常值回退名义时间；原始值不变。录波保存参数，回放沿用；旧文件默认名义时间。详见 [校正说明](docs/TIMER_CNT-TimeAxis.md)，该功能不实现 CAN 硬件同步。

JustFloat 每组携带一组小端 float32，帧尾为 `00 00 80 7F`。通道按有效帧长度识别，名称为 CH 下标。普通 COM、DSLogic、BIN 回放和 BIN 转 CSV 共用此解码。旧 PCUR 录波用对应的历史上位机版本查看；旧录波文件无需转换或删除。详见 [串口协议](docs/PROTOCOL.md)。

## 构建与验证

```powershell
# 在仓库根目录执行
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1 -Test
.\MotorHost.exe --style-ui-smoke 'tests\results\style-check'
.\MotorHost.exe --display-ui-smoke 'tests\results\display-check'
.\MotorHost.exe --module-ui-smoke 'tests\results\module-check'
# 完整 CAN 及合并界面回归
.\MotorHost.exe --ui-smoke 'tests\results\full-check'
```

这些自检使用模拟和本地回放，不打开真实串口或 USB。运行结果保存在本地 `tests/results/`，不随源码提交；开发与验证约定见 [CONTRIBUTING.md](CONTRIBUTING.md)。实机链路与电机行为需单独验收。

## 目录

| 路径 | 内容 |
|---|---|
| `src/` | 当前 C# 源码和离线界面自检 |
| `tests/` | 测试源码和固定输入；运行结果保存在本地 |
| `native/` | DSLogic 桥接源码；构建后生成 `tools/DSLogicBridge.exe` |
| `docs/` | 协议入口与历史参考 |
| `logs/`、`records/` | 运行日志与录波，按需生成 |
| `archive/` | 本地历史归档，不随源码提交 |

源码打包和发布方法见 [发布说明](docs/GITHUB.md)，项目架构与开发约定见 [项目记忆](PROJECT_MEMORY.md)。项目整体许可证尚未指定，DSLogic 参考模块的授权状态仍待确认；详情见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
