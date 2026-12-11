# BigGoose

**简体中文** · [English](README.en.md)

BigGoose 是用于 GTA VI PC 移植版的 Windows 启动器和融合运行核心。它把画面、帧生成、输入、缓存迁移和故障排查集中到外部界面；游戏由本包的 `bin/fusion-runtime.exe` 运行。该核心整合并改造了开源代码，不会在后台调用另一个 `larp.exe`。

> [下载完整包](https://github.com/MuLan994/BigGoose/releases/tag/v1.4) · [报告问题](https://github.com/MuLan994/BigGoose/issues) · [启动器详细说明](launcher/README.md)
>
> 仓库与发行包**不包含游戏文件**。使用者需自行提供游戏目录。本项目与游戏开发商或发行商无关联。

## 文档导航

| 需要什么 | 查看 |
| --- | --- |
| 安装、更新与校验 | [五步启动](#五步启动)、[更新与数据位置](#更新与数据位置) |
| 画面、按键、存档和高级设置 | [功能一览](#功能一览)、[启动器详细说明](launcher/README.md) |
| 闪退、黑屏、组件提示 | [快速排查](#快速排查)、[提交问题](#提交问题) |
| 开发与上游取舍 | [构建](#从源码构建)、[环境变量](docs/environment-variables.md)、[五库核心对照](docs/five-upstream-review-2026-12-11.md) |

## 下载与要求

当前公开版本是 **[v1.4](https://github.com/MuLan994/BigGoose/releases/tag/v1.4)**。下载完整的 `BigGoose-v1.4-windows-x64.zip`，无需叠加 LARP 或其他启动器。发行包内统一为 `BigGoose/` 目录，里面是 `BigGoose.exe`、`bin` 等内容；ZIP 的 SHA-256 会在发行页列出。

### 1.4 更新内容

- GPU 等待改为定期检查设备丢失和等待失败，长时间等待会记录诊断信息；几何稀疏资源映射与复制队列按顺序执行，减少 AMD 上的资源竞争风险。
- 显存预算预留改为原子操作；6–8 GiB 显卡的自动纹理流预算增加受进程显存余量约束的下限，减少道路、人物等资源因过低预算无法载入的风险。
- 首次批量编译管线时同时监测物理内存与提交内存；32 GiB 机器默认最多使用 8 个编译工作线程，内存余量过低时继续限流。
- Streamline 返回非致命的显存紧张警告时，继续读取 DLSS 帧生成状态，避免误判为帧生成失效。
- 此版未改动着色器翻译器或替换着色器；升级时保留原 `cache/`，无需主动清理。上述游戏内效果仍需在 AMD 和 6 GiB 显卡上验证。具体取舍见[五库核心对照](docs/five-upstream-review-2026-12-11.md)。

### 1.3 更新内容

- 首页增加百度网盘和夸克网盘的游戏文件获取入口；百度网盘按钮标出提取码。
- 首页启动按钮旁可勾选“跳过片头”；输入页可选 Xbox、PlayStation 或键盘图标，默认跟随输入方式。
- 修复自动输入模式下手柄刚有动作时左 Ctrl／Backspace 暂时无法返回或收起手机的问题；右 Ctrl 仍用于车内后仰。
- 发布 ZIP 名称继续带版本号，包内安装目录固定为 `BigGoose/`；合并升级可保留同目录的 `cache/` 管线缓存。

### 1.2 更新内容

- 修复车内左 Ctrl 返回失效和手机无法收起：左 Ctrl 发送返回，右 Ctrl 保留车内后仰；Backspace 仍可返回。
- 同一用户会话只保留一个启动器实例；再次双击会唤起已打开的窗口。
- 发布 ZIP 的内容直接位于压缩包根目录。
- 推荐设置明确选择可用帧生成器：RTX 40/50 且组件齐全时选 DLSS；其他设备按组件选择 FSR 或内置 MVFG。低于 10 GiB 显存时让核心按当前显存预算自动调整纹理流预算；XeSS 仍可手动选择。
- 故障排查补充管线编译内存不足与 NVIDIA 设备丢失的具体建议。

### 1.1 更新内容

- 游戏异常退出和启动操作失败时，前台用简明文字提示，故障排查页给出日志依据和可执行步骤。NVIDIA 512 MiB 着色器堆提示与实际设备丢失同时出现时，会指向页内的 2048 MiB 设置；这仍是排查线索，不能单独证明闪退原因。
- 键位可点击输入框后直接按键录入；改动的键位单独显示“恢复默认”，并与高级 `controls.ini` 编辑同步。
- 核心修复 PE TLS 的零大小目录处理，并减少 GPU 纹理上传后的回收记录开销；具体收益随场景变化，尚无跨设备帧率 A/B 结果。

需要 Windows 10 1909 或更新版本、Windows 11（x64），以及支持核心所需 D3D12 能力的显卡。启动器可检查 DXR、SV_Barycentrics 和 Mesh Shader；缺少必要硬件能力不能靠调低画质补齐。普通用户只需运行随包 `BigGoose.exe`，**无需安装 Rust、.NET SDK 或 PowerShell 7**。实际运行取决于 GPU、驱动和游戏场景。

## 五步启动

1. 下载完整 ZIP，解压到**可写**目录。包内的 `BigGoose/` 可直接覆盖旧版同名目录，保留其中的 `cache/` 管线缓存。不要先删除旧目录，也不要在压缩包预览窗口里直接运行或只拷贝 EXE。Windows“全部解压”会默认另建一个与 ZIP 同名的外层目录；升级时请把解压目标选为旧 `BigGoose/` 的父目录，或将包内 `BigGoose/` 合并到旧目录。
2. 双击根目录 `BigGoose.exe`。首次打开会检测硬件和现有缓存；发现旧 LARP 缓存时，会显示来源并等待确认后复制。
3. 在“首页 · 启动”选择自己的游戏目录，应包含 `game_scarlett_master.exe`。点击“检测游戏文件”查看缺失或空文件。
4. 查看推荐设置并按需应用，在“画面与性能”确认超分和帧生成。选项修改后自动保存。首次启动或驱动变更后，管线准备可能需要一段时间。
5. 点击“启动游戏”。核心控制台在后台运行，启动器隐藏；游戏退出后重新显示启动器。游戏内 F10 设置已停用，改动设置后请重启游戏。

游戏布局清单没有文件哈希。文件检查只能验证列出的路径存在且非空，**不能证明文件内容完全正确**；BigGoose 不会下载或补齐游戏文件。

## 功能一览

| 功能 | 当前能力 | 边界 |
| --- | --- | --- |
| 外部界面 | 简体中文、英语或跟随系统；左侧导航；设置选中即保存 | 切换语言会重新打开启动器 |
| 推荐配置 | 根据显存、内存、处理器线程、屏幕和本包组件选择 Series 档位、分辨率、原生帧率、纹理、流预算、超分与帧生成 | 推荐是起点，不保证每台机器的帧时或稳定性 |
| 超分与帧生成 | 随包 DLSS、FSR、XeSS 相关组件；FSR FG 请求 2x，MVFG 最高请求 6x，XeSS FG 最高请求 4x；DLSS FG 可选 NGX 或 Streamline 路径 | 请求倍率不等于实测倍率；DittoSR 0.7.1 在本包仅用于超分 |
| 输入 | 可直接设 W/A/S/D 和常用动作键；高级 `controls.ini`；可选 SDL3 手柄后端 | SDL3 默认关闭，键鼠、XInput 和原生 PlayStation HID 不依赖它 |
| 迁移 | 可导入旧 LARP 管线缓存及存档；自动检测旧 BigGoose 缓存 | 旧 LARP 缓存在用户确认后复制；普通管线导入不自动备份 |
| 诊断 | 游戏文件检查、包哈希校验、日志打包、GPU 能力检查、DRED、NVIDIA 着色器堆工具 | 退出码只能给出线索，不能单独证明根因 |
| 可选工具 | 内建 WorldSmith 核心，工具页显式开启 | 默认关闭，仅面向单人游戏；部分依赖静态目录的菜单可能为空 |

NVIDIA DLSS **超分**与 DLSS **帧生成**是两种功能。RTX 30 系列可使用 DLSS 超分，但不支持 NVIDIA DLSS FG；可根据日志和实际画面测试 FSR 或 MVFG。AMD 显卡可先测试 FSR。DLL 存在并不表示驱动已成功初始化相应功能。帧生成先从 2x 测试，关注原生帧时间、拖影与界面效果；`F9` 指标和运行日志比单看显示帧数更可靠。

原生帧率上限不等于实际吞吐，帧生成也不能替代原生帧率。显卡持续满载时可逐级测试超分质量；显存接近预算时再考虑降低纹理。若 GPU 不忙而 CPU 准备时间较高，单纯降分辨率可能无效。请一次只改一个选项，在相同场景比较帧时间；目前没有 BigGoose 与各上游在同硬件上的完整 A/B 数据。

## 更新与数据位置

保持完整目录结构：根目录 `BigGoose.exe`、`bin/fusion-runtime.exe`、`bin/shader-replace`、`bin/D3D12` 及各组件文件夹。移动或更新时，若要保留已编译管线，请连同根目录 `cache` 一起移动。新位置没有缓存时，启动器会尝试寻找旧 BigGoose 缓存；旧 LARP 缓存只在确认后复制，旧目录保留。

| 数据 | 默认位置 |
| --- | --- |
| 管线、着色器、DirectStorage 缓存 | 启动器目录的 `cache` |
| 存档与游戏设置 | `%LOCALAPPDATA%\FusionLarp\data\<标题 ID>` |
| 启动器界面设置 | `%LOCALAPPDATA%\FusionLarp\launcher-settings.json` |
| 运行日志 | `%LOCALAPPDATA%\FusionLarp\logs\run-*.log` |

旧 LARP 存档导入复制 `saves` 与 `storage`，不会导入旧画面设置；目标已有存档时会先备份，导入前请退出游戏。普通管线缓存导入不会生成额外备份，只有主动选择“备份并重建本机缓存”才会备份本机缓存。GPU、驱动或着色器源码变化后，部分管线重新编译是正常的。

## 快速排查

| 现象或日志 | 先做什么 |
| --- | --- |
| 启动按钮不可用／游戏文件缺失 | 检查选中的游戏目录；在首页运行文件检查。启动器不会修复游戏文件。 |
| 退出代码 `78`／GPU 能力不足 | 选择兼容独显、更新驱动，并在故障排查页检查 D3D12 能力。硬件缺失无法靠降画质解决。 |
| `0x887A0005` 或 `0x887A0006`／设备丢失 | 保留 DRED 和完整日志；先关闭帧生成在同一场景复测。若日志报告 Windows 提交内存余量不足，检查分页文件及其他程序；NVIDIA 512 MiB 着色器堆提示可在故障排查页核对。单个错误码不能确定根因。 |
| DLSS FG 不可用或 `nvngx_dlssg.dll` 提示 | 检查 GPU 代际、驱动及本次日志。RTX 30 不支持 NVIDIA DLSS FG；可测试 FSR/MVFG。 |
| 重影、帧率骤降或水下黑屏 | 记录场景与设置，先关帧生成，再逐项对照超分和画质；保存两份日志。不要把可选组件提示直接当成画面问题根因。 |
| 首次准备久／模型缺失 | 等待管线准备，查看日志有无 `shader: does not translate` 或 dropped draw，保存对应 shader hash。 |
| 导入缓存后仍重新编译 | 缓存受 GPU、驱动、管线和着色器身份约束，不保证全部命中；工具页可手动检测或主动重建本机缓存。 |

故障排查页会按本次游戏进程匹配 `run-*.log` 并解释常见错误。分享日志前请检查其中是否包含个人路径或不愿公开的信息。

## 提交问题

请在 [Issues](https://github.com/MuLan994/BigGoose/issues) 提供：BigGoose 版本、GPU 与驱动、Windows 版本、分辨率、超分与帧生成设置、出错场景及本次 `run-*.log`。若可复现，最好附同一场景“关闭／开启帧生成”的两份日志；画面问题可附截图。请勿上传游戏文件或存档。只有退出数字通常不足以定位 GPU 故障。

## 从源码构建

开发者需要 Windows、Rust 工具链、.NET 9 SDK 和 PowerShell 7。打包脚本优先查找本机完整的 DLSS/FSR/XeSS 组件及许可证，再获取并校验固定版本的 Streamline、DittoSR、SDL3 和 DirectX 12 Agility SDK。首次打包可能需要联网；源码仓库不保存这些预编译 DLL。

```powershell
cargo build --release -p fusion-runtime
pwsh -NoProfile -File tools/test-launcher.ps1
```

测试脚本构建 EXE、生成完整发行目录，检查启动参数、界面、组件、文件哈希及篡改检测。也可单独运行 `pwsh -NoProfile -File tools/package-fusion.ps1`。自动测试不能代替多 GPU 实机游戏验证。详细设置见[启动器文档](launcher/README.md)和[环境变量参考](docs/environment-variables.md)。

## 来源与许可

BigGoose 使用并改造了 [LarpCity](https://github.com/larpcity/larp) 的开源基础；其原说明保存在[上游文档归档](docs/UPSTREAM_LARPCITY_README.md)。项目还对照了 [larp-amd](https://github.com/iceboerg00/larp-amd)、[Victory Bogdy](https://github.com/ByBogdy/victory-bogdy) 和 [MiniXS](https://github.com/Androtim/MiniXS)；**对照不代表它们的全部改动已移植**，实际取舍见[复查记录](UPSTREAM_2026_12_REVIEW.md)。可选 WorldSmith 功能的来源与声明在发行包 `licenses/WorldSmith-NOTICE.md`。

本仓库源码按 [GPL-3.0](LICENSE) 发布。随包第三方组件遵循各自许可，声明放在对应组件目录或 `licenses`。使用或再分发前请阅读相关条款。BigGoose 不是上述上游项目的官方版本。
