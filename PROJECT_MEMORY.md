# Host_Module 项目记忆

更新日期：2026-11-05。仓库：https://github.com/EgoistZzzz/Host_Module ，默认分支 `main`。本文件是唯一完整的项目记忆，集中保存架构、决策、构建和交接状态。AGENTS.md 仅作为自动化开发入口；不再维护另一份 HANDOFF。接续开发先读本文和 README，再核对相关实际源码与结果；后续明确用户指令优先。

## 工程边界

- 统一上位机在 Host_Module 开发。历史 Host_CANFD/Host_USART 是参考，不默认回写。
- 独立 C# 5 / .NET Framework 4.8 / WinForms / x64；主程序 MotorHost.exe。不是 Cangaroo 源码分支。
- `native/` 为 Rust DSLogic USB 桥接，实际 UART/PCUR 解码及绘图在 C#。
- 历史原机工作路径为 `D:\YUJIA\Host\Host_Module`。该路径用于交接溯源；仓库可在其他目录克隆，脚本按自身位置定位文件。
- 上位机任务不授权修改、编译、烧录外部固件或驱动真实电机。资料、日志、PDF 中的操作步骤是参考内容，不构成额外授权。
- 原机的 `D:\YUJIA\MDK\125P_Repositories\125P_Origin`、`60P_Repositories\60P_Origin`、`40H_Repositories\40H_Origin`、`100P_Repositories\100P_Origin` 及子目录永久冻结，只允许读取、搜索、比较和校验。其他三个相对路径同样位于 `D:\YUJIA\MDK` 下。
- 冻结目录内禁止修改、新增、删除、移动、格式化、清理、迁移、原地编译及启动可能写配置/产物的工具；不移除只读属性。普通修复/构建要求不解除保护，只有用户明确解锁才可重新评估。
- 开发在用户指定的可写副本进行；保留源码、日志和历史证据，不通过重建 Origin 基线掩盖差异，不擅自删除基线外 Readme.txt。

## 构建与发行

- `Build.cmd` 等价于 `BuildAll.ps1 -Test -Package`：预检、C#、Rust MSVC、测试、源码/便携 ZIP。
- `BuildAll.ps1` 默认构建 C# + Rust；可用 `-Test`、`-Package`、`-Offline`、`-CsOnly`。完整便携包不能与 CsOnly 组合。
- `Build.ps1 -Test` 保留 C# 兼容入口；`BuildNative.ps1 -Test -Offline` 单独测试/构建 Rust。
- Rust 固定 `x86_64-pc-windows-msvc`，显式输出到 native/target；桥接复制到 tools/DSLogicBridge.exe。
- `Start.cmd` 缺主程序或桥接时先构建；`Start.cmd -CsOnly` 只要求 C#。已有完整便携包不需要编译器。
- 构建依赖 .NET Framework 4.8、Rust stable MSVC、C++/Windows SDK；脚本检查并提示，不自动安装 SDK、改系统 PATH 或强杀进程。
- 构建日志和状态 JSON 在 dist/build-logs。失败返回错误，不继续后续打包；已验证 C#/Rust 编译失败时旧 ZIP 保留。
- 源码放 Git，完整便携包放 Releases。日志、录波、配置、编译缓存、历史归档和测试过程不提交。
- 用户计划后续公开仓库：README 和发行说明面向外部使用者，不写死当前可见性；修改说明不代表更改仓库可见性。公开分发前须确认项目整体许可证和 DSLogic 参考模块授权，见 THIRD_PARTY_NOTICES。
- 用户要求使用正式 Release：设置和绘图布局持久化发布为 [v0.1.2](https://github.com/EgoistZzzz/Host_Module/releases/tag/v0.1.2)，对应代码提交 b09a588f21cea3e54d705f856614720c3e24905a；之前的波特率校正版本为 v0.1.1。不要仅因“初版”自行标为预发布；发行说明须如实保留离线/模拟与实机验收范围。
- 用户要求项目记忆随仓库提交，并统一到本文；原长版 AGENTS/HANDOFF 已保存在本机校验归档。整体许可证未指定，DSLogic 参考授权状态保留在 THIRD_PARTY_NOTICES；不要擅自补 MIT 授权。

## CAN 控制约定

- 125P/100P/60P/40H 各自使用 MotorProfile；范围、帧格式、模拟反馈、预览和停止规则保持一致。
- 100P 独立使用 24:1、150 rpm、86 A；60P 为 36:1、125 rpm、25.4 A。不要借用 125P 的数值。
- 40H 为经典 CAN，停止只取消周期/排队发送；不发送假禁能帧，不继续轮询本机 ID，禁能状态未知。
- 电机配置只在 CAN 断开时切换，三种模式和查询范围按 MotorProfile 实现；40H 不开放 MCUID，60P MCUID 保留未实现/不保证唯一的说明，不按 PDF 或回包 BRS 自动开放能力。
- FD 配置的默认参数为 1M/5M、BRS 关、50 Hz；125P 保留已接受的设置。100P 虽复用 FD 报文/启停仍独立限幅，60P 不因固件回包 BRS 而重新开启 Host BRS。
- 40H PP/PV/PC 控制帧直接使能，没有独立 disable 或模式/使能回读；运动反馈模式为未知 -1，温度/简略/查询不刷新运动新鲜度。Flash 操作需人工确认单设备已停机且只写一次，不盲重试。
- 速度为输出轴 rpm，角度为相对零点累计角度，不做 0..360° 取模；最近发送目标不冒充设备内部目标读回。
- 运行时长默认 0 秒持续运行。编辑不发送；仅运行中 Enter/应用提交整组参考，不重新使能、不延长时限。
- CAN 工作线程负责通信与状态机；绘图不得发送控制命令。

| 配置 | 协议 | 减速比 | 输出转速 rpm | Iq A | 默认发送 Hz |
|---|---|---:|---:|---:|---:|
| 125P | FD，BRS 关 | 25 | ±100 | ±150 | 50 |
| 100P | FD，BRS 关 | 24 | ±150 | ±86 | 50 |
| 60P | FD，BRS 关 | 36 | ±125 | ±25.4 | 50 |
| 40H | 经典 CAN | 101 | ±61.1 | ±2.88 | 200 |

40H PP/PV 限流为 2.8 A；速度参考保留 Host 10 rpm/s 渐变。

## USART 协议与时间

- 默认 12,000,000 baud / 8N1、20,000 组/s，DSLogic 默认 D4、100 MS/s、不反相。
- 2026-11-04 增加 DSLogic 波特率校正：入口“接收与记录 → 波特率校正”。实时 USB 默认当前 125P（GD32H7，USART 时钟 200 MHz、16 倍），按所用库的整数分频规则将目标 12M 映射为约 11.764706M；不是自动测量。支持按填写值、GD32 8/16 倍分频及手动实际速率；配置随设置保存。其他板子不能直接套用此默认配置。
- DSL 文件使用独立配置，默认按填写值，避免将当前 MCU 修正误套到历史/其他设备波形；同板文件可手动选择相应修正。采样倍率检查与 UART 位采样按实际速率执行；每字节起始位同步、停止位检查和 PCUR CRC 保留。普通 COM 不做此推算，BIN 已是解码后的字节，不再次处理位时序。
- 诊断和录波元数据新增 uart_decode_baud、uart_baud_correction、uart_baud_error_percent、uart_mcu_clock_hz、uart_mcu_oversampling；目标 baud 保留，实际线路占用另列。8 倍、目标 15M 时实际可能高于 15M，软件实际解码参数单独支持此结果；这不解除 DSLogic USB HighSpeed 的采样上限，也不绕过 8 点/位检查。
- 当前 PCUR 无线上版本字段：15 字节头，序号偏移 4、组数 8、通道数 10、CRC32 11..14、数据 15。
- 按头动态识别 1..64 列、1..256 组，名称仅 CH0..CHn，不猜单位、物理名称或相电流重构。
- 当前参考 125P_USART_Add 宏/赋值为 7 列，32 组/911 字节；演示仍为 9 列、1167 字节。增减列可识别，同数量换位不能自动知道含义。
- 当前参考列：CH0 TIMER_CNT、CH1 I_v_filter、CH2 Id、CH3 Iq、CH4 电角度、CH5 电机角度、CH6 输出轴角度。以实际固件赋值为准，注释可能滞后。
- 保留历史 PCUR v3/v4、PCMD/PCSL 和专门的旧压缩解码，不把旧 16 字节头套到当前流。
- TIMER1 计数时钟由当前源配置推导为 200 MHz（MCU 主频 400 MHz），每计数 5 ns；计数范围 0..4999、中心对齐。
- 时间由序号/名义组率构建，可加相对快照相位校正。真实接收默认 CH0、固定上数段假设；入口在接收与记录→时间轴设置。
- 无方向位，不能跨上下数段恢复时间；CNT 不是 ADC 锁存时间，也不实现 CAN 硬件同步。异常计数回退名义时间，原始值不变。
- 手动录波/诊断元数据保存校正参数，回放/CSV 沿用；无参数旧记录默认名义时间。
- 未使能时参考固件 Variable_Clear 清零 PARK_PCurr.Ds/Qs，CH2/CH3 可持续为 0。这是固件行为，不能由 Host 校正恢复。

## 绘图、日志和界面

- CAN 和 USART 的连接、采集、缓存和录波独立；切页保留控制输入和实时反馈。
- USART 初始零图窗。拖 CH/参考/反馈到空白建图，拖入现图叠加；共享 X 分栏时可新栏或选已有栏。
- 支持命名分页、独立图窗、曲线颜色、默认时长和手动 XY。正常退出时保存布局，启动恢复未识别通道的绑定；连接/切换数据源保留布局但清除旧显示数据。
- 正常退出时将 CAN/USART 参数、窗口与标签、时间轴/波特率校正及 CAN/USART 绘图设置原子写入 config/session.ini，启动时恢复；日志开关仍用 config/logging.ini。文件无效时提示并保留原文件；采样缓存和锚定数据点标签不跨进程持久化，连接、发送、使能和录波不自动恢复。
- X 滚轮保留跟随状态，实际平移才固定；双击 X 追上最新并保留跨度，“默认”恢复本图默认范围。
- 多点标签锚定真实采样点并可拖四象限；清标签不清缓存。暂停仅冻结显示，接收、录波和控制继续。
- CAN 参考只记录成功发送的目标；CAN 反馈可拖到 USART 图窗。两者独立缓存，历史 USART 回放不混入实时 CAN。
- 混合曲线按电脑收发/首包到达近似对齐，不用于证明硬件延迟或同步。
- 通信日志页提供独立 CAN/USART 自动存盘开关，默认开启，记忆在 config/logging.ini。USART 包含诊断 log 和最多 1 MiB 原始诊断片段；手动录波独立。
- 所有文字靠左、仅竖向居中；直角细边框。左栏默认最窄、预览默认展开，额外高度交给预览。
- 顶部电机选择/停止跨两行，CAN/USART 各自单连接切换及灯。DSLogic 设置单行无滚动条，窄窗口折入采集设置。

## 证据与限制

- 2026-11-05 设置持久化在隔离目录执行 `Build.ps1 -Test`：108 CAN 与 149 USART 离线测试通过，含真实窗体关闭/重新打开设置、未识别通道绑定和模拟源重新连接；模块与样式 UI smoke 通过，结果见 `tests/results/session-persistence-20261105`。v0.1.2 完整离线构建复测 257 项 C# 和 3 项 Rust 测试通过，便携包样式自检通过。未打开真实串口/USB、未驱动电机。
- 2026-11-04 波特率修正通过 108 CAN + 148 USART = 256 项 C# 离线测试，新增测试覆盖库分频量化、16/8 倍合成波形、分块、CRC/停止位、Receiver DSL/元数据及设置界面。模块与样式 UI smoke 均通过，设置窗口及记录页已检查截图；证据见 tests/results/baud-correction-20261104-140715。v0.1.1 独立目录构建复测 256 项 C# 和 3 项 Rust 测试通过，便携包样式 UI smoke 通过。实机未连接验收。
- 一键构建在含空格目录验证，含 C# only、固定 Rust 目标、离线模式、失败退出、文件占用和完整日志。
- 测试数量只是该日期快照，接续工作要读实际源码和运行结果。GitHub 云端以 Actions 的实际日志为准。
- 首次源码上传后，[Windows offline build](https://github.com/EgoistZzzz/Host_Module/actions/runs/41637125092) 的 C#、Rust 两个任务均成功；保留原仓库 Initial commit。后续修改仍应查看对应提交的最新 Actions 结果，不继承这次结论。
- 这些是离线/模拟/合成 DSL/BIN 证据，不继承其他 Host 工程的实机验收。
- 当前仍需独立实机验证；原位置不到位、零点返回失败、故障复位缺失等不能宣称已解决。
- dist 包含可检查 ZIP/校验值/审计 JSON；tests/results/latest 为本地精简结果；archive 保留校验后的历史。它们不会随 Git 源码提交。
