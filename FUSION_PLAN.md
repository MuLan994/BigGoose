# 单核心融合记录

当前交付目标是新编译的 `fusion-runtime.exe`：可以复用经审查的源码，但不能从启动器调用旧的 `larp.exe`。`apps/fusion-runtime` 重写了进程入口和启动编排，编译时直接链接融合后的共享模块；目前标题装载流程仍复用 `apps/larp/src/run.rs`，尚未把每个子系统全部改写。此前 `dist/FusionLarp-*` 包已废弃，只有 `dist/BigGoose-*` 属于新入口的候选包。实机兼容性尚未验证。

## 固定基线

- 基线：`larpcity/larp` `main`，`3e6c00c0ac806d8a910014dff6cb6ad297faf969`。
- 候选：`iceboerg00/larp-amd` `main`，`122dec1db720927111fadbdeb671ebb90efc19de`。
- 候选：`ByBogdy/victory-bogdy` `engine/v1`，`58b24c97110e326e87a7a03404f4c5c9f5ee331b`。其 `main` 是旧引擎快照，不作为融合源。
- `fusion-audit.json` 是逐路径 SHA-256 源码清单。`victory-bogdy` 的 `bogdy` 名称仅在清单匹配时映射为 `larp`，未改动其源码。

## 去重结果与处理

| 候选 | 同路径且字节相同 | 同路径但不同 | 候选独有 Rust 文件 | 处理 |
|---|---:|---:|---:|---|
| larp-amd | 124 | 149 | 12 | 124 个直接排除；149 个按行为/提交审查；独有文件先查集成点 |
| Bogdy engine/v1 | 67 | 218 | 21 | 67 个直接排除；218 个按行为/提交审查；保留 Bogdy 的来源记录 |

字节不同不等于功能独有，文件独有也不等于能够独立移植。尤其 `antilag.rs` 在两个候选中都有，不能复制两份。Bogdy 的 `PROVENANCE.md` 已记录多项来自 larp 和 larp-amd 的变更，这些要先对照基线确认是否已包含。

## 第一批候选

1. **BCPack AVX2 解码（已移植，待游戏实测）**：从 Bogdy 移植 `avx2.rs`、模型表、运行时 CPU 检测和标量回退，保留基线已有的 BC7 字典修复和线程内缓冲复用。`LARP_BCPACK_SCALAR=1` 用于 A/B 比较；确认游戏稳定后评估移除该临时开关。`cargo test -p larp-formats`：54 通过、5 忽略；Clippy 通过；标量/AVX2 的六种布局等价测试通过。2026-12-08 在本机的合成数据 release 基准：六种布局汇总 1.70x；该数字不是游戏 FPS。
2. **XeSS 帧生成（源码已接入，待硬件实测）**：从 larp-amd 移植 `xefg.rs`，接到基线的帧输入、呈现链和性能面板。`LARP_XESS_FG=2..4` 才启用，所需 DLL 由用户放在 `LARP_XESS_PATH`；无 DLL、无设备支持时回退普通交换链。选择 XeSS 时不初始化 Streamline 代理。依据 Intel SDK 文档补充了 XeSS-FG、XeLL 的失败清理和销毁顺序。尚未验证实际 2x–4x 画面、HDR、窗口重建和游戏稳定性，不能把它写成 6x 能力。
3. **AMD 专项修复（源码已接入，待硬件实测）**：移植了 larp-amd 的像素着色器 `WaveReadLaneFirst` 堆索引处理和指定计算着色器的非均匀索引标记。前者默认仅在 AMD 主机启用；后者默认仅在 RX 6000 设备上作用于 `3e28ebd6128bd351`。AMD PCI 设备 ID 优先决定 RDNA 世代；仅未知型号用 D3D12 byte-offset-view 能力回退，避免旧驱动 RX 9000 被误判为 RDNA 2。`LARP_HEAP_FIRST_LANE=0|1` 和 `LARP_HEAP_NONUNIFORM` 可覆盖。显卡判定在设备创建后、着色器翻译前完成；开关与有效主机模式均进入翻译缓存身份。尚未做 AMD 硬件游戏实测。
4. **显卡选择（源码已接入，待多显卡实测）**：参考 victory-bogdy 的适配器策略，在基线的 DXGI 创建设备流程中支持 `LARP_ADAPTER=<索引或名称片段>`；没有显式指定时优先采用 Windows 为本程序设置的显卡偏好，再按基线的高性能顺序尝试。各候选卡去重并执行 D3D12 增强屏障能力检查，失败后继续尝试下一张。此项不引入重复的显卡枚举模块。本机 NVIDIA RTX 3060 Ti 的受控 D3D12 创建测试已通过，AMD 和双独显切换仍未实测。
5. **AMD Anti-Lag 2（源码已接入，待 AMD 实测）**：复用 larp-amd 的驱动调用模块，接到现有游戏时钟钩子和统一设置表，默认关闭，可从 F10 或 `LARP_ANTILAG2=1` 启用。驱动接口只在请求后延迟获取；帧生成运行时自动让出节奏控制。相比候选源码，额外覆盖当前核心的 Streamline、XeSS 和内置帧生成路径。没有受支持 AMD 驱动的机器上不调用驱动接口。设置解析和启停状态测试已通过，游戏帧时与输入延迟尚未实测。
6. **内存刷新任务调度（源码已接入，待游戏实测）**：复用 victory-bogdy 的工作量估算和自适应线程唤醒策略，接到基线已有的影子内存任务队列、快照比较与主机缓冲刷新。不另起线程池；小批量任务在调用线程完成，大批量任务按估算唤醒部分后台线程，返回前仍等待整批完成。`LARP_WIDE_SMALL=0` 恢复基线唤醒方式。并发与任务完成测试 5 项通过。本机最终代码的 release 合成测试中，2000 批极小任务的自适应处理耗时 0.110 ms，唤醒全部线程耗时 4.901 ms；仅说明该合成场景的唤醒成本，游戏 FPS 和帧时间仍未实测。
7. **实体手柄按钮重映射（源码已接入，待手柄实测）**：参考 victory-bogdy 的 `padmap.rs`，复用现有 `controls.ini` 读取和游戏输入轮询，不复制其设置系统或增加 14 个环境变量。`pad_a = B` 一类条目仅作用于实体手柄；F10 菜单先读取原始按钮，键鼠映射之后合并，默认无配置时恒等映射。三项映射单元测试通过；手柄和游戏内行为尚未实测。

## 每项变更的验收

- 记录来源仓库/提交、基线是否已有等价行为、涉及的缓存格式和新增开关。
- 单独提交，附对应回归测试；`cargo fmt --check`、`cargo test`、`cargo clippy` 和 Windows 构建通过。
- 着色器或 GPU 改动额外检查缓存键、NVIDIA wave32 与 AMD wave64；帧生成与性能改动要有同场景帧时间和稳定性数据。
- 游戏实测前只标注“源码已合并/自动测试通过”，不标注“运行稳定”或“达到 60 FPS”。

当前环境有 Visual Studio 2022，Rust 1.98.1 已安装。`cargo check -p fusion-runtime` 和 `cargo build --release -p fusion-runtime` 已通过；新入口的单元测试 67 通过。GPU 模块测试 434 通过、32 忽略，HLE 模块测试 304 通过、8 忽略。新增的 RTX D3D12 适配器选择测试已在本机单独执行并通过。生成的 `target/release/fusion-runtime.exe` 能执行 `--help`、`config` 和只读的 `inspect`；`inspect` 已用 Windows 的 `notepad.exe` 做 PE 解析冒烟测试（运行游戏尚未验证）。NVIDIA 配置命令默认只登记新核心的可执行文件，不再顺带登记 `larp.exe`。AVX2 文件已加入 BCPack 的解码器身份，因此旧的派生纹理缓存会按现有机制失效重建。

## 启动器与打包

`launcher/launcher.ps1` 是 Windows PowerShell 5.1/7 WinForms 启动器，只启动本仓库新构建的 `fusion-runtime.exe`，包内没有 `larp.exe`。它验证游戏可执行文件、已编译着色器和用户选择的 SDK DLL，保存配置到 `%LOCALAPPDATA%\FusionLarp`，提供保守推荐、画质/帧生成选择及 SHA-256 文件检查。`tools/package-fusion.ps1` 打包一个新核心与着色器，并生成逐文件哈希清单；不打包游戏或可选的超分/帧生成 SDK。`tools/test-launcher.ps1` 用虚拟目录测试带空格路径、Series 档位、6x/MVFG、XeSS 参数、界面构建、PowerShell 5.1 回退、哈希校验和篡改检测。真实游戏启动和 UI 人工操作尚未验证。
打包时从固定版本的微软 NuGet 包读取 Agility SDK 1.620.2 的 x64 `D3D12Core.dll`，先验证 NuGet 包 SHA-256，再连同微软许可全文放入忽略的 `dist/` 发布目录；不把微软二进制加入源码或 Git。发行包不含只供开发调试使用的 `d3d12SDKLayers.dll`。无网络的构建可向打包脚本传入已下载的 `-AgilityPackage` 路径。
`fusion-runtime.exe gpu-check` 在发行包内实测成功创建 NVIDIA GeForce RTX 3060 Ti 的 D3D12 设备，并通过模块路径确认实际加载的是包内 `bin/D3D12/D3D12Core.dll`，而不是系统副本。此项只验证本机图形初始化，不代表游戏画面或 AMD 硬件通过。

第二轮差异审查：`larp-amd` 的 `ultrawide.rs` 对应能力在当前基线已有 `hooks::ultrawide_output`、HUD 布局和宽屏呈现；其 `mnk.rs` 对应能力在当前基线已有更完整的 `gameinput/mouse.rs`，因此没有复制这两个模块。Bogdy 的 `padmap.rs` 是当前基线缺少的输入能力，已按现有 `controls.ini` 路径与解析器接入，避免引入候选的独立开关系统。

## 独立 EXE 界面

`launcher/FusionLauncher` 是 Windows x64 WinForms 程序，打包为自包含的单文件 `BigGoose.exe`，无需 PowerShell 7 或目标机器预装 .NET。它通过 DXGI 读取显卡与专用显存，通过 Windows API 读取物理内存，并展示 CPU、系统与主屏幕信息；推荐规则只使用明确的内存、显存、处理器、分辨率和 SDK 门槛，不宣称可预测实际 FPS。界面包含画面与性能、帧生成、输入与延迟、工具四页；选项直接映射到现有 `LARP_*` 环境变量，并在启动前校验核心、着色器、游戏文件和所选 SDK。`ProcessStartInfo.ArgumentList` 处理带空格的游戏路径。旧 PowerShell 界面留作备用。发布目录仍需保留 `bin/` 和着色器，不能只复制一个启动器 EXE。
