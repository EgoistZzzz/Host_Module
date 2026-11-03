# 协议文档入口

当前实现以 `src/Usart/Protocol.cs`、`src/Usart/Receiver.cs` 为准。PCUR 为无线上版本字段的 15 字节头；当前参考固件 32×7、911 字节，演示 32×9、1167 字节，通道按帧头动态识别。默认 12000000 baud、20000 组/s。

[TIMER_CNT 时间轴校正](TIMER_CNT-TimeAxis.md) 说明当前时钟推导、CH0 配置、记录/回放/CSV、方向假设和 Iq 来源，纠正旧方法文档与当前源码不一致之处。

[当前帧格式](PROTOCOL.md) · [开发和验证](../CONTRIBUTING.md) · [GitHub 上传准备](GITHUB.md) · [第三方来源](../THIRD_PARTY_NOTICES.md)

旧独立 Host_USART 文档和本机验收记录保留在开发目录，由 Git 忽略；其旧帧头、物理名称和实机结论不代表当前 Host_Module。
