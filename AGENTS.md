# Host_Module 开发入口

用户当前的明确要求优先于技能和历史建议。统一上位机在本仓库开发，独立 CAN 和 USART 工程只作历史参考。

- 接续开发从 [项目记忆](PROJECT_MEMORY.md) 的当前状态和对应模块进入。按需查[操作手册](docs/QUICKSTART.md)、[构建说明](docs/BUILD.md)或[验证约定](CONTRIBUTING.md)。
- 用实际源码和测试核实行为。优先复用实现，在输入边界校验，保留设备保护、协议时序和资源释放。
- 项目状态或决定有变化时更新唯一的 PROJECT_MEMORY.md。版本历史查 Git 和 Releases。
- 外部 Origin 保持只读。固件修改、烧录、实机运动和对外发布需要对应授权。
