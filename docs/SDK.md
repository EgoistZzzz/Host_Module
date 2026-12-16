# MotorHost v1.0.0 · SDK 接入

[使用手册](QUICKSTART.md) · [二次开发环境](DEVELOPMENT.md) · [源码](https://github.com/EgoistZzzz/Host_Module/tree/v1.0.0/src)

本版提供 C# 源码接口、串口帧格式和文件交换方式。没有单独发布 MotorHost SDK DLL 或 NuGet 包。引用程序内的类型时请使用同一版本，内部接口可能随版本调整。

## 选接入方式

| 目的 | 入口 |
|---|---|
| 让自己的板子向上位机发数据 | 按 [JustFloat 帧格式](PROTOCOL.md) 发送，见下方两路示例 |
| 在自己的 C# 程序中解析串口数据 | 引用 MotorHost.exe，调用 MotorHost.Usart.StreamParser |
| 给上位机增加 CAN 适配器 | 实现 MotorHost.ICanTransport，接到 HostWorker |
| 做离线分析 | 从暂存区另存 CSV 或 MAT，不需要启动上位机进程 |

## 串口解码示例

Windows x64，.NET Framework 4.8。将下列内容保存为 Demo.cs，与 MotorHost.exe 放在同一目录。示例只解析内存中的一帧，不打开设备。

~~~csharp
using System;
using MotorHost.Usart;

class Demo
{
    static void Main()
    {
        var parser = new StreamParser();
        byte[] data = { 0,0,128,63, 0,0,0,192, 0,0,128,127 };
        parser.Feed(data, 0, data.Length, block => {
            for (int i = 0; i < block.ChannelCount; ++i)
                Console.WriteLine("CH{0} = {1}", i, block.Values[i]);
        });
        parser.Complete();
    }
}
~~~

在 PowerShell 中编译并运行。

~~~powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /platform:x64 /reference:MotorHost.exe Demo.cs
.\Demo.exe
~~~

预期输出为 CH0 = 1、CH1 = -2。每组按发送顺序写 1～64 个小端 float32，最后加一次 `00 00 80 7F`。不要把正无穷作为通道值。波特率、采样率和物理单位由两端约定。

实际接收时每路复用一个解析器，每次把实际读取的字节数交给 Feed。跨包残片由解析器保留。流结束再调用 Complete。检查 InvalidPayloads、NoiseBytes 和 LastFailure 定位错误。BreakBefore 表示前面出现断点。详见 [Protocol.cs](https://github.com/EgoistZzzz/Host_Module/blob/v1.0.0/src/Usart/Protocol.cs)。

## CAN 适配器与厂家 SDK

- **原生 USB**。台架创芯 USBCANFD 使用[厂商驱动和 SDK](https://m.zhcxgd.com/8.html)。更新版便携包已包含 x64 ControlCANFD.dll。自行编译时，从厂家资料包取同名 x64 文件放在 MotorHost.exe 旁。当前打开设备类型 41、设备索引 0，CAN1 和 CAN2 对应通道索引 0 和 1。需要匹配函数导出、设备类型与数据布局。仅标有 ZCAN 或周立功兼容，无法保证能用。不要把其他 DLL 改名替代。
- **串口 CAN**。使用 [CANable 2.0 的 SLCAN 扩展](https://github.com/normaldotcom/canable2-fw)，串口默认 1000000、8N1。版本查询发送 V 加回车。支持普通 CAN 的串口固件不一定支持 FD。
- **源码入口**。[Transport.cs](https://github.com/EgoistZzzz/Host_Module/blob/v1.0.0/src/Can/Transport.cs) 定义接口。[ChuangXinTransport.cs](https://github.com/EgoistZzzz/Host_Module/blob/v1.0.0/src/Can/ChuangXinTransport.cs) 将内部帧与厂商二进制结构互转，使用 ZCAN_OpenDevice、ZCAN_InitCAN、ZCAN_StartCAN 和对应的收发函数。

| ICanTransport 成员 | 实现要求 |
|---|---|
| Open() | 打开资源。初始化失败时释放已取得的句柄 |
| WriteLine(string line) | 接收单条内部命令。串口实现补回车，原生 USB 实现转换为帧 |
| ReadAvailable() | 返回当前可读数据，完整帧以回车分隔。无数据时返回空字符串 |
| Advance(double nowMs) | 时间单位为毫秒，模拟器推进时间，硬件可检查连接状态 |
| Dispose() | 关闭通道和设备，释放资源 |

接入新设备时保留 MotorSession 的状态检查、超时与停止流程。模拟设备用 SimulatedTransport。USB 检测成功只说明能打开适配器，总线通信需另外确认目标应答。

## DSLogic 与扭矩仪

DSLogic 由 tools/DSLogicBridge.exe 处理 USB 采集，编译依赖见[构建指南](BUILD.md)。扭矩仪在 src/Instruments/TorqueMeter.cs 中单独解码。模式 0、2、3 使用 MeterStreamDecoder，模式 1 使用 TorqueMeterDecoder。它们是内部类型，外部分析建议使用录波文件。

## 读取录波

联合录波目录为 records/joint。运行对应文件夹中的 read_joint.m，使用 J.USART、J.CAN、J.Meter 中已选择的表，以各自的 elapsed_s 对齐。各路保留独立采样频率，时间基准为主机时间，未做硬件同步。

- USART CSV 按列名读取 CH0、CH1 等列。nominal_elapsed_s 是标称时间，启用计时校正时另有 elapsed_s。遇到 break_before 标志时分段绘图。
- 扭矩仪单独写 CSV，CH0 为扭矩，CH1 为转速，CH2 为功率。模式 2 只有 CH0。CAN 反馈另行导出。
- MAT 文件用 time_s 和 data。在 MATLAB 中执行 `plot(time_s,data(1,:))` 查看 CH0。重建的 BIN 没有原始时间列，需要保留时间时同时保存 CSV。
