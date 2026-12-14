# Host_Module 项目记忆

## 当前状态

- v0.6.0 图文手册维护在 docs/QUICKSTART.md 和 docs/images。打包时有 PowerShell 7 则同步生成 Guide.html。固件适配只讲如何找到 usart_baudrate_set 并匹配波特率。

- 2026-12-14 扭矩功率仪仅保留串口。USART 数据源为实际串口、DSLogic、模拟演示。在接收与记录的暂存文件区拖入 JustFloat BIN、MotorHost CSV 或本程序导出的 MAT 副本，选中后点击回放。

- USART 长时间窗降采样保留像素内有效峰谷及断点边缘，跳过的断点仍分隔曲线。数值步进、可编辑和只读下拉框共用 DPI 缩放箭头。

- CAN、USART 和扭矩功率仪展开串口菜单时按 PortName 匹配 Windows 当前设备名。收起、连接、端口互斥和配置仍使用原始 COM 号。设备名缺失时仅显示端口号，不推断设备用途。

- 本轮版本为 [v0.5.0](https://github.com/EgoistZzzz/Host_Module/releases/tag/v0.5.0)，2026-12-14。上一个版本为 [v0.4.1](https://github.com/EgoistZzzz/Host_Module/releases/tag/v0.4.1)，提交 `2e0724f`。
- CAN 和 USART 共用坐标轴、刻度、拖动判定、曲线裁剪和标签布局。两者独立管理自动跟随状态，X 轴最小跨度分别为 10 ms 和 0.2 ms。
- 串口模块统一使用 `MotorHost.Usart`。SignalSample 通过数组和偏移访问通道，x64 下每组结构体由 104 B 降至 56 B，通道数组另计。JustFloat CSV 保留 wire_version 空列，导出和回放沿用原有列顺序。
- CAN 日志创建、写入和刷新失败会提示。串口超时保留半帧，流结束时才结算残帧。读取无效 TIMER 配置会在事件日志中说明。
- 界面自检在 `tests/UI`，通过 `tools/Build.ps1 -Test` 生成独立程序和 DPI 配置。原有主程序自检命令仍可转发。
- 离线测试通过 133 项 CAN、79 项 USART、3 项 Rust。界面报告见本机 `tests/results/refactor-final-20261214`。display、style、完整 UI 模拟（含 module）通过。终端设备、台架和实际跨屏效果待现场确认。

- 构建脚本统一在 tools/，根目录 Build.cmd 完整构建，Start.cmd 启动。分项命令见[构建说明](docs/BUILD.md)。

## 待办与接手点

- 下次现场验证优先在 2K 和不同 DPI 双屏上检查首次打开、移动窗口、录波工具栏和保存重开。
- 同一台架工况复测 CiH408 使能时序与过流现象。位置不到位、零点返回失败、故障复位缺失仍保留为待查事项。
- 独立验收速度及位置波形、扭矩功率仪串口和网口的单位与读数、DSLogic 实时 USB。模拟、回放和 TCP 回环分别记录。
- 固件版本查询、复位与实际安装需分别取得目标板证据。天工 2.0 40H 28.00.20.98 调试流按用户决定暂缓。

## 按任务定位

| 任务 | 实现与职责 | 首选验证 |
|---|---|---|
| 窗口、缩放、配置 | [显示](src/MainForm/MainForm.Display.cs)、[布局](src/MainForm/MainForm.Layout.cs)、[持久化](src/MainForm/MainForm.Persistence.cs)、[图窗布局](src/Usart/CurveView.Persistence.cs) | display、style、ScopePlotTests |
| 运动与协议 | [工作线程](src/Can/HostWorker.cs) → [状态机](src/Can/MotorSession.cs) → [协议](src/Can/Protocol.cs)，[波形](src/Can/MotionWaveform.cs) | tests/CAN/Tests.cs、完整 UI 模拟 |
| 版本与升级 | [镜像](src/Can/FirmwareImage.cs)、[识别](src/Can/FirmwareVersionDetector.cs)、[升级事务](src/Can/FirmwareUpgrade.cs) | 模拟升级、超时和中断 |
| 串口输入与时间 | [接收](src/Usart/Receiver.cs) → [解码](src/Usart/Protocol.cs) → [样本与缓存](src/Usart/SignalData.cs) | DynamicChannelTests、TimerTimeTests |
| 示波器与录波 | [曲线](src/Usart/CurveView.cs)、[绘图](src/Usart/SignalPlot.cs)、[录波](src/Usart/CsvRecorder.cs)、[暂存](src/Usart/UsartView.Staging.cs) | ScopePlotTests、module 模拟 |
| 仪表与混合曲线 | [采集](src/Instruments/TorqueMeter.cs) → [界面](src/MainForm/MainForm.TorqueMeter.cs) → [主机信号](src/Can/ReferenceHistory.cs) | TestTorqueMeter、MainForm.WaveMeterSmoke |
| DSLogic | [USB 桥接](native/dslogic-bridge/src/main.rs)、[UART 位解码](src/Usart/LogicUartDecoder.cs) | Rust 测试、DslogicTests |
| 共用绘图 | [刻度](src/Plotting/PlotTicks.cs)、[视口](src/Plotting/PlotViewport.cs)、[坐标与绘制](src/Plotting/PlotDrawing.cs) | CAN 缩放、ScopePlotTests、多点标签 |

## 维护约定

本仓库维护统一上位机，Host_CANFD 和 Host_USART 只作历史参考。仅将发生变化的事实、验证范围和待办写回本文件。发布后将本轮摘要移至历史，关联实际标签与提交。用户要求项目记忆随源码提交。

[操作手册](docs/QUICKSTART.md) · [开发与测试](CONTRIBUTING.md) · [构建](docs/BUILD.md) · [发布](docs/GITHUB.md) · [授权状态](THIRD_PARTY_NOTICES.md)

外部 125P、100P、60P、40H 等 Origin 均为冻结参考。只读、搜索、比较和校验。开发使用独立副本。禁止在 Origin 内编辑、构建、清理、生成日志、移除只读或重建基线。只有明确解锁才可重新评估。固件、烧录和实机运动需独立授权。

## 长期约定

### 显示与存储

- `form.scalePercent=0` 跟随 Windows。窗口坐标按屏幕 DPI 换算，图窗按 `scope.dpi` 恢复。命中测试与绘图共用布局 DPI。工具栏按文字实测宽度换行。
- 会话配置写入 `config/session.ini`，自动日志开关写入 `config/logging.ini`。正常退出保留布局和连接参数。启动后手动连接，运动参考归零。异常配置需要报告。
- 采集、录波与控制独立。暂停冻结显示，续显重置本段时间。标签始终锚定真实样本，清除标签时保留数据。实时来源按主机时间近似对齐，历史回放独立。
- 缓存按时长、组数、通道值三个上限淘汰。手动 CSV 录波独立写盘。删除暂存仅处理所选文件及其元数据。USART 自动诊断最多保留 1 MiB 原始片段。
- 窄窗重排连接栏和操作区。左侧依次为控制、实时反馈、发送预览，右侧供曲线、日志和 USART 使用。显示约定与控件样式见 src/Controls。

<details>
<summary>协议、固件升级、时间轴和仪表的实现约束</summary>

### CAN 控制约定

#### 协议与反馈

- 顶部选择 CiH408 V1.6（CAN FD）或 E V1.2（CAN 2.0B），基准为 TienKung_3_Origin 根目录的两份协议 PDF。编解码、预览、模拟器使用同一协议与布局；协议、反馈布局和软件限额仅断开时修改。
- CiH408 默认仲裁 1 Mbit/s、数据 5 Mbit/s、BRS 关闭、50 Hz；支持 0x10 启停、0x11～0x14 四种控制、0x17 状态查询和应用侧固件升级。
- CiH408 V1.6 的 0x11 帧通过 uint16 × 0.1 解码 KP/KD。125P .96 的 FPC_Kd 初始值为 0.003，收到 0x11 后会被帧中值覆盖。上位机对不可编码的增益在参数区和发送预览显示相邻可编码值，禁止发送该组参考，不静默取整。
- E V1.2 固定 1 Mbit/s、8 字节和 5 ms 控制周期，PV 的 Byte7 固定 FF，0xE0 01 查询位置。反馈布局在 CAN 设置中人工选择：谐波 24/16/16 位或行星 16/12/12 位；两者帧 ID、长度和类型相同，不能从字节自动区分。
- CiH408 模式 2（力位混合）至模式 5 的有效反馈进入实时曲线和 CAN 示波器缓存。2026-12-08 的实机日志验证了 0x11 控制与模式 2 回包，最后一段 10 rpm 速度参考下速度接近零且有 Iq 反馈。力位混合的速度参考参与 KD 加权的速度误差项。
- 两种协议均可通过关节 ID+0x400 查询版本；请求长度和填充按协议区分，需固件支持。经典 CAN 运动反馈模式未知；温度、简略报文、位置查询不刷新运动反馈新鲜度。
- 旧四种型号运行档案和专用模拟分支已移除；旧 `can.motor` 会话下标迁移到对应协议和原软件限速、限流。软件限额按具体关节额定参数设置，不代表固件或机械额定值。

#### 控制与安全边界

- 速度、位置、电流和力位混合在启动、切模式、切协议时均回到零参考。混合模式速度、前馈、KP 和 KD 同样归零。旧会话不恢复运动目标。发送频率及正值限速、限流保留。位置 0° 指向已设零点。

- CiH408 按禁能确认、0x17 只读状态查询、使能确认、约 50 ms 后发送首条运动目标的顺序启动。收到目标模式反馈前暂时接受模式 1（已使能），该反馈不刷新 80 ms 运动状态超时。发帧时序已做离线模拟验证，台架过流待实机复测。
- 经典 CAN 停止只取消周期和排队发送，不虚构禁能帧或使能回读；禁能状态未知。Flash 设置只写一次，需人工确认单设备已停机。VF 模式及固件未实现的功能不接入实时运动控制。
- 速度为输出轴 rpm，角度为相对零点累计角度，不做 0..360° 取模；最近发送目标不冒充设备内部目标读回。
- 运行时长默认 0 秒持续运行。编辑不发送；仅运行中 Enter/应用提交整组参考，不重新使能、不延长时限。
- CAN 工作线程负责通信与状态机；绘图不得发送控制命令。经典 CAN 速度参考保留 Host 10 rpm/s 渐变。

- 波形选项按 xSight V0.1.11.34_11 的控制菜单。速度为无、正弦、方波、梯形，位置为无、正弦、方波。调制由 CAN 工作线程按首个实际发送时刻计算，正弦和方波以 0 为中心，梯形使用可设的升速、保持、降速时间，回零后停止。预览显示首采样点。Enter/应用仍提交快照；显示和曲线记录实际发送值。CiH408 保留先使能再发运动目标，经典 CAN 保留速度斜率限制。

#### 固件版本与升级

- 空闲时可单次只读查询版本，超时 1 秒；TienKung_3 交付源码实现了该接口，旧版 125P_Project 缺少相关命令入口。版本查询尚未实机验证。
- CiH408 应用侧升级需人工选择链接到 `0x08040000` 的 BIN/HEX 和目标版本。先确认禁能、校验在线版本前三字节；02/82 均为 5 字节，83 未完成时按固定间隔查询并设总超时；逐包匹配序号及回显，05 只发一次。
- 复位后通过 01 只读确认目标版本，才允许 06 清标志；07 确认为 1 才显示完成。中途停止不再发升级帧；安装请求已提交而结果未知时断开 CAN，不盲目重试。原始接收缓存为 100000 字节，传输长度按 8 字节对齐后上限 99992 字节。
- 版本优先从固件内容识别：校验 `true_version` 的指令布局与 `reverse_bytes` 的调用目标且要求唯一；与文件名冲突时采用识别结果并提示，未识别时允许文件名预填或手动输入。升级需要设备具备复位后安装暂存固件的启动链路；不得把模拟通过当作真实安装验收。

### USART 协议与时间

- JustFloat 单流。SampleTimeline 管理组序号、时间、分段和 TIMER 校正。Receiver 的单个 SignalHistory 提供曲线、冻结快照与缓存暂存。曲线以来源和下标绑定。旧会话中非零 kind 的旧协议通道跳过。CSV 的 frame_type 和 control_stride 列继续写 JustFloat 和 1，保留文件兼容性。

- 2026-12-09 串口改用 VOFA+ JustFloat。每组为 1..64 个小端 float32 和帧尾 `00 00 80 7F`，没有线上序号、采样率、版本字段或 CRC。实时 COM、DSLogic、模拟、录波回放和 CSV 转换共用解析器，旧 PCUR / PCMD / PCSL 解码已移除。历史录波需用原版读取。
- 核对范围为 Firmware_Develop/TienKung_2_Develop 与 TienKung_3_Develop 的 37 份 Base / Dev debug.c。18 个 Dev 含 JustFloat 发送实现，多数 7 通道、天工 3.0 40H 为 14 通道。有发送函数的工程是否实际发流还取决于调用点。天工 2.0 40H 28.00.20.98 无调试发送实现，用户已确认先跳过该版本。
- 默认 12,000,000 baud / 8N1、采样率 (Hz) 默认 20,000，DSLogic 默认 D4、100 MS/s、不反相。实机波特率按版本选择（1,152,000 / 1,200,000 / 2,500,000 / 12,000,000），采样率按固件发帧频率填写。设定采样率用于时间轴，实收频率按完整有效帧统计，DSLogic 逻辑采样率以 MS/s 标识。
- DSLogic 波特率校正继续可用。实时 USB 默认的 GD32H7 200 MHz、16 倍分频配置适用于天工 3.0 的 125P USART 12M 试验工程，预计实际 11.764706M。DSL 默认按填写值解码。COM 与 BIN 不做逻辑位时序解码。
- 通道根据每帧长度识别为 CH0..CHn，保留原始顺序，不根据编号猜测物理量。时间轴按主机接收顺序和填写的名义率计算。无效帧后的曲线断开，没上报的设备样本无法精确计数。
- TIMER_CNT 相位校正默认关闭，仅在选定通道确实传送 TIMER_CNT 时启用。旧会话的 TIMER 开关不自动套用到 JustFloat 的 CH0。保留参数配置、元数据及新录波的回放校正。

### 扭矩功率仪

- 独立串口和 TCP 接收。MeterState 区分监听、首包等待、接收及超时。0.7 秒没有有效回包会标记超时，下一帧有效读数恢复接收。DYN-200 默认 COM7、19200/8N1、模式 1、地址 1。查找按实收协议判定，跳过已连接端口，唯一匹配才填入，不依赖 USB 标识。台架 COM7 已验证静态全零帧 CRC，动态量纲待验。CAN 查询 SLCAN 版本，兼容 COM3 实测的 CANable 2 Git 回包。USART 被动检查连续三帧同通道数 JustFloat，清除旧缓存并检查有效字节占比。COM4 在 12 Mbaud 实测 7 通道。TCP 监听默认 4197、默认仪表 IP 192.168.2.201。连接需要手动开启。
- 只读测量 01 03 00 00 00 06 C5 C8。校验 RTU CRC 后按大端 signed int32 解码。串口连接先读 0x0008 两寄存器取得小数位 d，扭矩除以 10^d，失败停止。COM7 19200 实测 d=1，12 秒 373 帧，约 31.25 Hz，0.9 N·m。11 N·m 仅合成帧回归，待台架同步比对。网口 TCP 原始 RTU 扭矩 ÷10。功率 ÷10，转速不缩放。
- 扭矩仪错误状态占满整行并自适应换行，接收时显示实测回包率。扭矩仪目标频率可选最快或 1–1000 整数 Hz，回车、应用或连接时生效。meter.serialHz 默认 0（最快），meter.tcpHz 默认 5，分别持久化。请求按发送起点限频，串口保留 RTU 帧间隔，超期不补发。COM7 在线切换 5、10、20、30 Hz 和最快，状态栏分别实测 5.0、10.0、19.8、29.8、31.3 Hz，TCP 仅回环验证。
- 「显示测量曲线」可创建三栏共用 X 的图。通道可拖放，使用单独的有界历史和主机到达时刻，支持暂停和布局恢复。协议有分包与 CRC 反例、TCP 本机回环及界面模拟验证。现场仪表和电机运动待确认。

</details>

## 历史版本和证据

<details>
<summary>展开历史交接与离线验证索引</summary>

### [v0.4.1](https://github.com/EgoistZzzz/Host_Module/releases/tag/v0.4.1) · 2e0724f

主窗口支持跟随 Windows 或固定缩放，修复录波操作栏裁字、图窗重复缩放和切换来源后残留数据。扭矩仪首包超时可见。发布时已核对 main、标签与便携包哈希。此前隔离构建通过 132 项 CAN、78 项 USART 和 3 项 Rust 测试。本地记录见 tests/results/host-review-20261212、tests/results/release-v0.4.1-ui 和 dist/build-logs/20261214_115014_742_af6730.log。

### v0.4.0 · 6e84c39

- 速度、位置、电流、力位混合的默认目标为零。力位混合默认速度、前馈、KP 和 KD 为零。打开程序、切换模式及切换协议均回到零参考，旧配置的运动参考不再加载。发送频率和正值限速、限流继续参与现有校验。
- 包含速度和位置波形，以及独立串口/TCP 扭矩功率仪的三栏实时曲线。仪表协议和运动行为已离线验证，实际仪表和电机台架仍待验收。

### v0.3.1 · 2bc3407

- CiH408 的运动指令在使能确认之后发送。启动前使用 0x17 只读查询状态。台架过流仍需按同一工况实机复测。
- 修复高 DPI 下运动参数名称、顶部连接控件、八位数波特率、CAN 曲线按钮和曲线底部状态行裁字。窗口显示及 DPI 变化时重新按目标屏幕尺寸布局。`--display-ui-smoke` 覆盖 150% 宽窗口中控件残留 96 DPI 尺寸的回归。
- 通过根目录 `Build.cmd` 构建，GitHub 正式 Release 随同源码发布 Windows x64 便携包及校验值。桌面显示、自检和协议时序以模拟和离线测试为准。

### v0.3.0 · 1f2b246

- 本版把统一上位机的 USART 输入切换为 JustFloat。串口、DSLogic 和模拟共用有效帧解析。读取 PCUR 等历史录波时使用 v0.2.0 或对应旧版。CAN 仍按 CiH408 V1.6 / E V1.2 选择协议。固件、原厂 Bootloader 和 xSight 保持现状。
- 本版包含左侧紧凑反馈、通道列表低闪烁刷新、暂停与续显独立计时、可配置环形缓存、CSV 录波与快照、暂存预览和删除、MAT 与 JustFloat BIN 转换。设置正常退出后持久化。重连和清理内存缓存不影响暂存文件。
- 原机已有 COM 记录支持 12,000,000 baud / 8N1、7 通道约 20,000 Hz。近期 MATLAB 已读回模拟录波导出的 MAT。DSLogic 实时 USB、真实 CAN 运动和 Bootloader 安装仍需分别验收。天工 2.0 40H 28.00.20.98 的调试流继续按用户要求跳过。
- v0.3.0 标签和 Release 保留对应的源码与便携包。GitHub Actions 结果须与具体提交匹配。运行日志、个人设置和录波继续保存在本机。

### v0.2.0 及更早版本

[v0.2.0](https://github.com/EgoistZzzz/Host_Module/releases/tag/v0.2.0) 对应提交 `89740dae0e32279461b674c36927060c373a6feb`，包括 CAN 协议、固件工具与显示适配；此前设置和布局持久化版本为 v0.1.2，波特率校正版本为 v0.1.1。

### 既有验证记录

- 2026-12-10 v0.3.0 的隔离构建通过 123 项 CAN、77 项 USART 和 3 项 Rust 测试。模块、CAN 控制与升级模拟、便携版样式和 DPI 自检通过，覆盖了运行中删除暂存、保留已另存副本、录波写盘和缓存时长重连。此次发布验证未打开真实串口或 USB，也未驱动电机或烧录。
- 2026-12-08 上传前，以隔离源码副本执行 `BuildAll.ps1 -Test -Offline`：当时 121 项 CAN、149 项 USART 和 3 项 Rust 测试通过；`--ui-smoke` 覆盖协议选择与模拟升级，`--display-ui-smoke` 通过。记录位于 `tests/results/git-upload-20261208`；未打开真实串口/USB，未进行电机运动或固件烧录。
- GitHub 提交 `870c9574994aa6217f86f102b4913d509da4afac` 对应的 [Windows offline build](https://github.com/EgoistZzzz/Host_Module/actions/runs/47987123852) 的 C# 与 Rust 任务均通过；这是云端离线构建，不是硬件验收。
- v0.2.0 发行验证修正了混合模式新增行后样式自检引用的旧行号，覆盖四种控制模式；重新构建的便携包样式自检通过，四个发行附件的大小和 SHA-256 经 GitHub 核验一致。
- 2026-12-08 协议与旧配置迁移的既有离线记录：`build-protocol.log` 记录 122 CAN、149 USART 测试通过，界面模拟记录位于 `tests/results/can-protocols-20261208`；当前界面自检还检查四种旧型号配置迁移。
- 2026-12-04 版本识别的既有记录：8 套交付共 16 份 BIN/HEX 已识别，部分文件名与固件版本不同。针对当时一块实板的只读检查记录暂存区 .97、应用区 .96、`BOOT_ADDR0=0x08040000`，不能推广到其他设备，也不证明升级安装成功。
- 2026-12-03 固件查询和升级分别有模拟测试记录；升级记录包含 115 CAN、149 USART 测试、完整模拟界面及 8 份 HEX 文件校验。版本查询、实际复位和升级安装仍需独立实机验证。
- 2026-12-03 显示缩放模拟记录位于 `tests/results/display-scaling-20261203`；测试窗口 800×490 至 1440×930，以及 1280×720 工作区的模拟 125%/150%/200% DPI，不能代替多显示器实机验收。
- 2026-11-05 设置持久化在隔离目录执行 `Build.ps1 -Test`：108 CAN 与 149 USART 离线测试通过，含真实窗体关闭/重新打开设置、未识别通道绑定和模拟源重新连接；模块与样式 UI smoke 通过，结果见 `tests/results/session-persistence-20261105`。v0.1.2 完整离线构建复测 257 项 C# 和 3 项 Rust 测试通过，便携包样式自检通过。未打开真实串口/USB、未驱动电机。
- 2026-11-04 波特率修正通过 108 CAN + 148 USART = 256 项 C# 离线测试，新增测试覆盖库分频量化、16/8 倍合成波形、分块、CRC/停止位、Receiver DSL/元数据及设置界面。模块与样式 UI smoke 均通过，设置窗口及记录页已检查截图；证据见 tests/results/baud-correction-20261104-140715。v0.1.1 独立目录构建复测 256 项 C# 和 3 项 Rust 测试通过，便携包样式 UI smoke 通过。实机未连接验收。
- 一键构建在含空格目录验证，含 C# only、固定 Rust 目标、离线模式、失败退出、文件占用和完整日志。
- 测试数量只是该日期快照，接续工作要读实际源码和运行结果。GitHub 云端以 Actions 的实际日志为准。
- 首次源码上传后，[Windows offline build](https://github.com/EgoistZzzz/Host_Module/actions/runs/41637125092) 的 C#、Rust 两个任务均成功；保留原仓库 Initial commit。后续修改仍应查看对应提交的最新 Actions 结果，不继承这次结论。
- 这些是离线/模拟/合成 DSL/BIN 证据，不继承其他 Host 工程的实机验收。
- 当前仍需独立实机验证；原位置不到位、零点返回失败、故障复位缺失等不能宣称已解决。
- dist 包含可检查 ZIP/校验值/审计 JSON；tests/results/latest 为本地精简结果；archive 保留校验后的历史。它们不会随 Git 源码提交。

</details>
