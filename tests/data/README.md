# 固定回归输入

这些文件由离线测试读取，须随源码保留，禁止按“运行日志”清理或改写二进制内容。

- `pcur-no-version.*`：当前 15 字节头的不同列数/组数向量。
- `dynamic-channels-float32.*`：动态列数与布局变化。
- `layered-float32-v1.*`：历史 PCUR/PCMD/PCSL。
- `v4-sensor9-golden.*`、`c-v4*`：历史九列/压缩协议独立黄金向量及量化输入。
- `dslogic-pcur-10m-d0.dsl`：合成逻辑电平输入，用于离线 UART/CRC 解码，不打开设备。
- 其余 BIN：历史接收片段和错误/截断/丢包输入，用于诊断与兼容回归。

这些向量不证明当前实机链路、物理量标定或电机行为。运行新测试生成的数据位于 `tests/results`、`tests/logs`，由 Git 忽略。
