# TIMER_CNT 时间轴校正

2026-11-03，适配只修改 Host_Module。参考固件工程为 `125P_USART_Add`，以下固件路径相对该工程；固件不随本仓库分发。本次适配未修改或编译固件，也未连接硬件。

## 核实后的时钟与通道

Keil 工程 `MDK/MC125P_7D0E0A06.uvprojx` 当前启用 GD32H757VG 及其 `RTE/Device/GD32H757VG/system_gd32h73x_75x.c`，VM 配置标为 removed。

| 配置 | 实际源码 | 结果 |
|---|---|---|
| SYSCLK | `__SYSTEM_CLOCK_400M_PLL0_HXTAL` | 400 MHz |
| AHB | `RCU_AHB_CKSYS_DIV2` | 200 MHz |
| APB1 | `RCU_APB1_CKAHB_DIV2` | 100 MHz |
| TIMER 时钟 | SystemInit 清 TIMERSEL；库 `rcu_timer_clock_prescaler_config()` 对该 APB 分频规定取 CK_AHB | 200 MHz |
| TIMER1 预分频 | `prescaler = 0` | 200 MHz，每计数 5 ns |
| TIMER1 计数方式 | `TIMER_COUNTER_CENTER_UP`，`period = 4999` | 中心对齐，上下往返，范围 0..4999 |

`system.c` 的“A​​HB = SYSCLK / 1”注释与实际 DIV2 不符。用户提供方法文档的 400 MHz/2.5 ns、CH8、16 字节帧头不能照搬到当前固件。源码推导不等于板上寄存器验收。

当前 `debug.h` 的宏是 **7 通道**，`debug_fill_sample()` 实际顺序为：CH0 TIMER_CNT、CH1 I_v_filter、CH2 PARK_PCurr.Ds、CH3 PARK_PCurr.Qs、CH4 E_theta、CH5 M_theta、CH6 M_Pos_theta。文件头的九通道注释尚未同步；以实际赋值及宏为准。32 组帧为 15 + 32×7×4 = **911 字节**，Host 继续按帧头动态识别通道。

## 用法与边界

入口：**USART 数据 → 接收与记录 → 时间轴设置**。真实串口及 DSLogic 默认使用 CH0、200 MHz、上限 4999，并假定读取 CNT 时处于固定上数段。断开后可关闭、换列、调整计数时钟/上限或切到固定下数段。参数在正常退出时保存；接收中可查看，不能更改已有缓存的解释方式。演示保持名义时间。

每段第一组有效 CNT 作为相位参考，序号仍负责连续时间、丢包间隔和 uint32 回绕：

```
t_nominal = 序号累计 / 设定采样率 (Hz)
t_display = t_nominal + sign × (CNT - CNT_ref) / timer_clock_hz
sign = 上数 +1，下数 -1
```

偏差带符号，负偏差不会被错误地加上整周期。中心对齐 CNT 是三角波，不能当自由运行的连续时间戳做逐点展开。线上没有方向位，**无法自动判断读取时在上数还是下数段**；这里的方向是显式前提。当前 ADC 的 PWM0 上升沿在近零处，完成转换和控制后再读取 CNT，默认上数是基于该时序的假设；运行时跨越峰/谷不能保证本方法成立。若改变 ISR 时序，应重新确认方向，必要时关闭校正或让未来固件另传方向/自由运行时间戳。

JustFloat 仅在显式启用且配置了实际 TIMER_CNT 通道时使用此校正，默认按设定采样率；缺列、非整数、非有限值、超出计数范围时回退名义时间，并在统计、报告和 CSV 标出。状态切换处断线显示。配置要求最大相位偏差小于半个采样间隔，保证时间始终递增。重启/布局变化建立新参考，丢包仍保留缺口。

CNT 在 `debug_fill_sample()` 内、ADC/控制/Safety_Check 之后读取，表示**调试快照读取相位**，不是 ADC 硬件锁存时间；它也不能把不同时刻更新的字段变成同时采样。该修正不会消除 USB/串口缓冲延迟，CAN 仍按电脑接收时刻近似对齐，不能据此测量准确的跨路响应延时。

## 记录、回放和 CSV

- 原始 BIN 和所有 CH 数值保持原样；手动录波及自动诊断 BIN 的 `.meta.txt` 记录启用状态、列、时钟、计数上限、方向和方法标识。
- 新录波回放及 BIN 转 CSV 自动读取这些参数；旧文件无参数时，界面要求选择解释方式，默认关闭校正。直接 API 处理无元数据旧文件也保持名义时间，除非显式提供参数。
- 缓存 CSV 与完整 CSV 使用同一算法。启用时在 CH 列后追加 `elapsed_s`、`segment_elapsed_s`、`timer_correction_s`、`timer_status`；原有 `nominal_elapsed_s`、`segment_nominal_s` 仍是名义时间，不把校正时间冒充名义时间。名义导出的原有列结构不变。
- 每个独立记录/数据段以自身第一组有效计数为参考；比较不同记录宜比较时间间隔，不能比较各自零点为绝对硬件时刻。

## Iq 数值差异

当前 USART **CH3** 直接发送 `PARK_PCurr.Qs` 浮点数；CAN `Task/Source/tsk_com.c` 将同一变量乘 100 转 int16，Host 再除以 100，因此 CAN 量化步长是 **0.01 A**。两路抓取/发送频率、电脑接收延迟及绘图抽点也不同。本功能只调整横坐标，不滤波、不缩放、不修改 Iq。

参考固件停机时 `M_STOP()` 调用 `Variable_Clear()`，会把 `PARK_PCurr.Ds/Qs` 清零；调试发送随后读取它们，因此未使能时 CH2/CH3 可持续为 0，其他通道仍更新。要观察停机实测 dq，需要固件另行计算观测值；时间校正不会恢复被固件清零的数据。

校正为每组常数次检查和算术操作，在接收线程执行，绘图沿用有界缓存和异步抽点；不会给 MCU 增加计算。当前验收见 `tests/results/latest`，均为离线/模拟，未进行本轮实机验收。
