# 来源与许可证状态

本项目尚未指定整体开源许可证。上传准备没有自动添加 MIT、Apache 或其他授权声明。

## DSLogic 传输参考

`native/dslogic-usb` 的 USB 传输布局、协议常量及采集流程参考用户提供的 `motor-data-analyzer/dsview-cap-rs`。提供的参考目录和当前 Cargo 包声明中未找到独立 LICENSE/COPYING 文件，来源说明见 [native/REFERENCE.md](native/REFERENCE.md)。公开分发前，维护者需确认这部分参考代码的授权及项目整体许可证。

另参考 DreamSourceLab 的 [DSView GitHub 仓库](https://github.com/DreamSourceLab/DSView)及其 [dsl.c 设备控制实现](https://github.com/DreamSourceLab/DSView/blob/master/libsigrok4DSL/hardware/DSL/dsl.c)。DSView 仓库标注 GPL-3.0；具体文件的许可和本项目分发义务仍需核对。上面用户提供的 `motor-data-analyzer/dsview-cap-rs` 是另一份参考，其授权不能由 DSView 的许可证替代。此仓库未打包 DSView 程序、USB 驱动、设备固件或 FPGA 镜像。

## Rust 依赖

| 直接依赖 | 锁定版本 | 上游声明许可证 | 上游 |
|---|---|---|---|
| nusb | 0.2.3 | Apache-2.0 OR MIT | https://github.com/kevinmehall/nusb |
| tokio | 1.52.3 | MIT | https://github.com/tokio-rs/tokio |

完整依赖版本见 `native/Cargo.lock`。源码包包含本项目源文件和锁文件，不包含 Cargo 下载的依赖源码；若后续发布静态链接的桥接二进制，需要随发行包保留实际依赖的许可声明。

## 创芯 USBCANFD

更新版 Windows 便携包包含珠海创芯科技有限公司的 x64 `ControlCANFD.dll`（9.0.5.1），来源为[厂家资料包](https://www.zhcxgd.com/h-nd-91.html)中的二次开发库。珠海创芯科技有限公司保留所有权利。该二进制文件沿用原厂条款，不属于本项目开源代码。USB 驱动需另行安装。
