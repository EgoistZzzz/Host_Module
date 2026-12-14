# 串口调试数据协议

上位机使用 [VOFA+ JustFloat](https://www.vofa.plus/docs/learning/dataengines/justfloat/) 波形格式。每个包表示一组采样。依次发送各路的小端 IEEE 754 float32，最后发送 `00 00 80 7F`。7 通道每帧 32 字节，14 通道每帧 60 字节。

接收端按帧尾和长度识别 1–64 路 CH，使用原始顺序。固件没有发送通道名称、单位、采样率、CRC 或序号。显示时间由接收顺序和「采样率 (Hz)」构建，接收统计保留非法帧、UART 错误和非有限数值。

在 `Driver/Source/hw_config.c` 搜索 `usart_baudrate_set(`，将调试串口的第二个参数填入上位机。还要确认发送函数已被调用。详见[自定义串口输出](QUICKSTART.md#自定义串口输出)。

COM、DSLogic、模拟和 BIN 回放共用 JustFloat 解码。新录波直接保存解码后的 CSV。导出的 JustFloat BIN 重建有效采样帧；旧版直接写入的 BIN 还可包含原始噪声。旧 PCUR 等协议录波用对应的历史版上位机读取。
