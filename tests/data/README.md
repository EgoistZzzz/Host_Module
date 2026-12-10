# 固定回归输入

- `justfloat-dynamic-channels.bin` 用于验证不同 JustFloat 通道数、绘图和 CSV。
- `dslogic-justfloat-10m-d0.dsl` 是离线生成的 10 Mbaud、100 MS/s、D0 UART 回放。
- 旧协议向量及接收片段保留为历史证据。当前上位机仅解码 JustFloat，其中 `pcur-no-version.bin` 用于验证旧录波会被拒绝。

这些向量不用于证明实机链路。运行新测试生成的数据位于 `tests/results`、`tests/logs`。
