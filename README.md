# BigGoose 2.0

**简体中文** · [English](README.en.md) · [相对 1.5 的更新](docs/release-v2.0.md) · [报告问题](https://github.com/MuLan994/BigGoose/issues)

BigGoose 是 Windows x64 启动器和运行工具，提供启动核验、画面与输入设置、数据迁移和日志诊断。2.0 采用基于 Vodka 0.7.5 的运行内核，使用 Series S 配置。项目与游戏开发商、发行商无关联，需自行准备游戏文件。

**[下载 BigGoose 2.0 完整包 · Windows x64 · 337.0 MiB](https://github.com/MuLan994/BigGoose/releases/download/v2.0/BigGoose-v2.0-windows-x64.zip)**

> **从 1.5 升级请保留旧目录。** 2.0 变更了内核与文件布局，请解压到新的可写目录。先备份旧存档和缓存，确认新版读档正常后再处理旧目录。[1.5 发行包](https://github.com/MuLan994/BigGoose/releases/tag/v1.5)和[对应源码](https://github.com/MuLan994/BigGoose/tree/v1.5)仍可查看。

## 开始使用

1. 准备 Windows x64、支持 AVX2 的处理器、DirectX 12 显卡与驱动、Microsoft Edge WebView2 Runtime。下载上方完整 ZIP，保留全部子目录。
2. 双击 `BigGoose 2.0\Biggoose.exe`，选择语言和直接包含 `game_scarlett_master.exe` 的目录。核验页会列出需要处理的项目。NVIDIA 用户如遇着色器堆提示，请按提示设置至少 1024 MiB。
3. 在「数据迁移」核对旧数据的来源和日期。可跳过导入。未找到时手动选择旧目录。退出游戏后再导入。
4. 首次建议使用 1920 × 1080、FSR 均衡、30 FPS 基础上限、帧生成关闭。启动后等待画面底部的加载条显示就绪。

| 想做什么 | 操作 |
| --- | --- |
| 找到设置 | 在启动器按 Ctrl + K 搜索，或进入「画面与性能」查看高级设置 |
| 调整画面 | 游戏中按 F10。需要重启的设置请回到启动器修改 |
| 查看性能 | F9 查看基础帧率和帧生成输出。在「运行日志」展开性能详情，查看帧时间、显存和编译速度 |
| 自定义按键 | 在「按键映射」搜索动作或按键，录入主键及备用键。游戏窗口抑制输入法候选框，切回其他应用仍可正常输入 |
| 调整编译方式 | 默认使用智能编译。若新场景首次出现明显卡顿，可在「渲染与预取」中尝试完整编译，下次启动生效 |
| 使用单人工具 | WorldSmith 默认关闭。仅限离线单人使用，备份存档后在启动器显式启用，本次游戏内按 F4 打开 |

超分与帧生成可分开选择。实际支持的组合和倍率取决于显卡、驱动与负载。MFG 和 INT8 是可选第三方扩展，默认关闭。MFG 1.7.3 未签名，INT8 包含自签名组件。可先保留默认配置，逐项对比同一场景的画质和操作延迟。

## 数据与排障

- 本版启动器和内核尚未签名。Windows 可能显示「未知发布者」。[发行说明](docs/release-v2.0.md#sha-256)列出了完整包的 SHA-256。
- 点击抖音、B 站后，如果浏览器没有弹出，可点击「复制链接」，粘贴到浏览器地址栏。

- **迁移前**备份 1.5 的 `%LOCALAPPDATA%\FusionLarp\data` 和安装目录中的 `cache`。存档导入会替换所选来源中存在的对应目录，两个进度不会合并。兼容的管线记录可合并，导入后仍可能重新编译。
- **2.0 目录**中的 `data` 保存存档与游戏设置，`cache` 保存缓存，`migration-backups` 保存迁移前的备份。`config/fusion.ini` 和 `bindings.ini` 分别保存画面设置和默认路径下的键位。
- **遇到问题**请在下次启动前从「运行日志」或「启动核验」导出 TXT，检查个人信息后附上复现步骤、显卡与驱动、画面设置以及是否导入旧缓存。无需上传游戏文件或存档。

## 构建与校验

请使用短路径。准备 PowerShell 7、Rust MSVC 工具链、Visual Studio C++ 生成工具、含 DXC 和 Windows.winmd 的 Windows SDK、.NET Framework 和 Node.js。仓库保留[内核构建说明](BUILD.txt)及[启动器源码](fusion-vodka/launcher)。桌面编译需要完整发行包中的 WebView2 程序集、图形组件和界面资源，请用一份未运行过的全新解压副本。

```powershell
$dist = 'C:\Build\BigGoose 2.0'
./fusion-vodka/build.ps1
./fusion-vodka/build-launcher.ps1 -Distribution $dist -UseBuiltRuntime
./fusion-vodka/verify.ps1 -Destination $dist
```

要复现着色器哈希，请在首次构建前把 `$env:DXC` 指向 Windows SDK 10.0.26100.8249 中的 x64 `dxc.exe`（1.8.2502.11）。[CI 配置](.github/workflows/ci.yml)列出了编译器及配套 DLL 的哈希。可在 `fusion-vodka/upstream` 运行 `cargo test --locked -p larp-gpu --test game_ime`，用两个隐藏窗口测试输入法隔离。完整包的校验值见[发行说明](docs/release-v2.0.md)。

## 源码与致谢

- [运行内核](fusion-vodka/upstream)基于 [Vodka 0.7.5](https://github.com/skuza-oss/vodka/tree/926b76cb0a931daeb6f8bf04cd99907f4ff2f1cf) 与 [LARP](https://github.com/larpcity/larp)。共享配置见 [fusion-core](fusion/crates/fusion-core)。
- [WorldSmith](fusion-vodka/upstream/crates/worldsmith-core) 由 worldsmithh 开发，美术由 Cavs 提供。显卡适配和启动核验参考 [Vodka-RDNA](https://github.com/VGLALALA/vodka-rdna) 与 [Project Kovak](https://github.com/wagnur/Project-Kovak)。
- [项目许可](LICENSE) · [内核许可](fusion-vodka/upstream/LICENSE) · [第三方说明](fusion-vodka/launcher/3rd-party-licenses.md)。发行包的 `licenses` 和各组件目录保留对应的源码、许可和声明。
