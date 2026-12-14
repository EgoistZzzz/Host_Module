# GitHub 构建与发布

[仓库首页](https://github.com/EgoistZzzz/Host_Module) · [下载最新版本](https://github.com/EgoistZzzz/Host_Module/releases/latest) · [查看自动测试](https://github.com/EgoistZzzz/Host_Module/actions)

## 下载还是克隆

| 使用方式 | 入口 | 本机条件 |
|---|---|---|
| 直接使用 | Releases 的 `Host_Module-windows-x64.zip`，解压运行 EXE | Windows x64、.NET Framework 4.8。连接硬件时配置驱动 |
| 修改源码 | clone 后双击 `Build.cmd` 生成程序和压缩包，再双击 `Start.cmd` 启动 | Windows、.NET Framework 4.8、Rust stable MSVC、C++ 工具与 SDK。`Start.cmd -CsOnly` 可只构建 C# |

GitHub 的 Releases 可附带预编译软件。页面自动生成的 “Source code” ZIP/TAR 是源码，不是本程序的便携版。参考 [GitHub Releases 官方说明](https://docs.github.com/en/repositories/releasing-projects-on-github/about-releases)。

## 制作便携发行包

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\BuildAll.ps1 -Test -Package
```

输出 `dist/Host_Module-windows-x64.zip` 和 SHA256。包含两个 EXE、配置、启动入口、使用说明、TIMER 文档、来源说明、锁文件和 Windows 依赖许可文本。不带个人日志、录波、设置或测试结果。打包者需要 Cargo 从锁文件生成依赖许可清单，首次可能需要下载锁定的依赖元数据。缓存完整时可加 `-Offline`。最终使用者不需要 Cargo。

同一流程也生成源码 ZIP，并写入 `dist/build-logs`。双击 `Build.cmd` 等价于上述完整命令。具体选项见 [构建说明](BUILD.md)。

发布时将版本标签指向已测试的提交。上传 Host_Module-windows-x64.zip 和同名 .sha256，下载后用 Get-FileHash 比对。GitHub 按标签提供源码。公开分发前应确认项目整体许可证及参考模块授权，现状见 [来源与许可证状态](../THIRD_PARTY_NOTICES.md)。`.github/workflows/portable-package.yml` 支持手动构建并下载包供检查。该工作流不自动发布 Release。

## 文件范围

提交源码、固定测试输入、构建脚本、当前文档、Cargo.lock、`.github` 工作流，以及用户要求统一维护的 PROJECT_MEMORY 项目记忆。AGENTS 仅保留短入口，旧 HANDOFF 已合并并归档。`.gitignore` 排除运行日志、录波、个人配置、历史归档、测试结果和编译产物。这些文件继续保留在本地。

测试输入位于 `tests/data`，约 670 KiB，包含合成向量及历史接收/错误片段，用于回归兼容协议。它们是测试数据，不代表当前固件或当前硬件验收。

## 生成可检查的源码包

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Prepare-GitHub.ps1
```

输出 `dist/Host_Module-source.zip`、文件清单和 SHA256。脚本按明确清单选择文件，并逐项核对 ZIP 内容。不依赖当前是否已初始化 Git，不复制 EXE、日志或归档，也不创建远程仓库。

解压源码包后可在任意工作目录构建。包内 `SOURCE-MANIFEST.json` 用于核对内容，Git 默认忽略该生成文件。ZIP 本身不能代替 GitHub 网页中展开的源码树。建仓库时提交解压后的文件。

## 提交更新

目标仓库为 `https://github.com/EgoistZzzz/Host_Module`。维护者在已有 clone 的源码目录提交更新前，检查 [来源与许可证状态](../THIRD_PARTY_NOTICES.md)，然后执行：

```powershell
git add .
git status --short
git diff --cached --stat
git commit -m "Update Host_Module"
git push origin main
```

上传前查看暂存清单，确保没有个人录波或凭据。不要把历史归档 ZIP 放进 Git 仓库。完整便携包放 Releases。保留远程已有提交，不使用强制推送覆盖历史。

## 自动构建

`.github/workflows/build.yml` 在 Windows 执行 C# 离线测试及 Rust 桥接测试/构建。构建日志作为 Actions 工件保存。不会自动发布 Release、操作真实硬件或修改电机固件。

工作流用法依据官方 [checkout](https://github.com/actions/checkout)、[upload-artifact](https://github.com/actions/upload-artifact) 和 [Windows runner 软件清单](https://github.com/actions/runner-images/blob/main/images/windows/Windows2022-Readme.md)。各次构建的实际结果请查看对应提交的 Actions 记录。
