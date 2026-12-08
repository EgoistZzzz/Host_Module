# MotorHost Windows 便携版

## 运行

1. 将整个 ZIP 解压到普通可写目录。
2. 双击 `MotorHost.exe`，或双击 `Start.cmd`。
3. 选择 CAN 协议、数据源和端口，再主动连接。经典 CAN 的反馈布局和软件限速、限流需按目标关节设置。首次体验可在来源菜单选择“模拟演示”，不需要硬件。

支持 Windows x64，需要 .NET Framework 4.8。便携包已包含主程序和 DSLogic USB 桥接，使用时无需 Visual Studio、Rust 或编译源码。不要只复制主 EXE，保留 `tools/DSLogicBridge.exe` 和 `MotorHost.exe.config`。

## 连接硬件

- CAN 通过相应串口 CAN 适配器连接；USART 串口与 CAN 使用各自端口。
- USART 默认 12000000 baud、20000 组/s，需与固件一致。
- DSLogic 默认 D4、100 MS/s、UART 不反相。接板端 TX 并共地，实时采集时关闭占用设备的 DSView。
- “USART 数据 → 接收与记录 → 波特率校正”可设置 DSLogic 位解码速率。实时 USB 默认按当前 125P 的 USART 时钟 200 MHz、16 倍过采样计算：目标 12000000 对应约 11764706 bit/s；这是依据配置推算，并非自动测量。其他固件请核对时钟和过采样，或手动填写实际速率。DSL 文件使用独立配置，默认不修正；普通 COM 和 BIN 回放不受影响。设置在正常退出时保存。
- DSLogic 实时 USB 需要系统已配置好设备驱动。新上电设备若需加载设备固件/FPGA，可先用 DSView 完成初始化并退出后，再连接上位机。便携包不安装驱动，也不附带设备固件或 FPGA 镜像。

## 常用操作

- USART 初始只列已识别 CH，拖到空白画布创建图窗，拖到现有图窗叠加或分栏。
- X 轴滚轮缩放保留跟随状态；拖动后固定，双击 X 轴追上最新数据。
- 暂停只冻结显示，接收和控制继续。
- 运行时长 0 秒表示持续运行。运行中 Enter/应用提交参考；输入框编辑本身不发送。
- “通信日志”页顶部可分别关闭 CAN、USART 自动存盘；手动录波保持独立。
- 时间轴参数在 USART 的“接收与记录 → 时间轴设置”，含义和限制见 [TIMER 说明](TIMER_CNT-TimeAxis.md)。

日志、配置及录波按操作写入程序目录。已有文件不会因关闭自动日志而删除。

正常退出时会保存界面、CAN/USART 参数、校正参数和绘图布局，下次启动自动恢复；连接设备及开始控制仍需手动操作。采样缓存和数据标签不会保存，需要留存时请录波或导出。

## 包内说明

`MANIFEST.json` 记录文件 SHA256；`DEPENDENCIES.json` 和 `third-party/` 保留 Rust 依赖清单及许可声明。项目整体许可证和参考模块来源见 [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md)。此便携包的本地打包和界面验证不等于真实硬件验收。
