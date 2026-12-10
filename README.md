# BigGoose

BigGoose 是面向 GTA VI PC 移植版的 Windows 启动器与独立融合运行核心。它把画面、输入、帧生成和故障排查设置集中在外部界面，支持简体中文和英语。项目基于开源 LARP 系列的设计与代码继续开发；保留上游版权与许可声明。**发行包不包含游戏文件，使用时需要自行选择已有的游戏目录。**

## 下载与使用

从 [Releases](https://github.com/MuLan994/BigGoose/releases) 下载完整 ZIP，解压到可写目录，运行根目录的 `BigGoose.exe`。在首页选择游戏目录，检查游戏文件，再按需应用推荐设置和启动游戏。不要直接在 ZIP 内运行。启动器目录保存管线缓存；存档等用户数据保存在 Windows 用户目录。

发行包带有 DLSS、FSR、XeSS，以及 Streamline、DittoSR 和可选 SDL3 组件。文件存在不代表显卡或驱动一定能启用对应功能；运行状态以游戏日志为准。`manifest.json` 列出打包文件的 SHA-256，可在启动器“故障排查”页校验。遇到设备移除时，先关闭帧生成在相同场景复测，保存两次运行日志。

## 构建

需要 Windows、Rust 工具链、.NET 9 SDK、PowerShell 7，以及打包脚本所需的官方组件归档。先运行 `cargo build --release -p fusion-runtime`，再运行 `pwsh -NoProfile -File tools/test-launcher.ps1`；测试脚本会构建启动器、生成完整发行目录并校验组件与文件哈希。组件来源和版本固定在 `tools/package-fusion.ps1`，首次打包可能需要联网。更多设置说明见 [启动器文档](launcher/README.md)。

## 项目状态与来源

此版通过了自动测试、Release 构建和发行包校验。GPU 帧生成与长期稳定性仍取决于显卡、驱动和游戏场景，尚不能以自动测试代替多硬件实机验证。已知取舍见 [上游对比记录](UPSTREAM_2026_12_REVIEW.md)。

核心沿用并改造了 [LarpCity](https://github.com/larpcity/larp) 等开源实现；上游原说明保存在 [文档归档](docs/UPSTREAM_LARPCITY_README.md)。[larp-amd](https://github.com/iceboerg00/larp-amd)、[Victory Bogdy](https://github.com/ByBogdy/victory-bogdy) 与 [MiniXS](https://github.com/Androtim/MiniXS) 的相关设计和修复已逐项对照，实际移植范围记录在上游对比文档。项目源码按 [GPL-3.0](LICENSE) 发布；发行包内附带第三方组件各自的许可证与声明。
