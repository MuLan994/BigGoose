# 2026-12-09 上游融合核对

## BigGoose 1.2：四库更新取舍（2026-12-10）

| 来源 | 近期更新 | 1.2 的处理 |
|---|---|---|
| LarpCity v1.3.0 / v1.3.1 RC | 着色器缓存分域、输入与管线修复、低流预算模糊纹理提示 | 复用本核心现有的显存感知流预算：6–10 GiB 显卡推荐 `auto`，由运行时按实际 DXGI 预算决定，不再用启动器的固定值盖掉它。未把 RC 的 GPU 热路径批量搬入。 |
| larp-amd 4.6.1 | FSR 帧生成黑闪修复，XeSS 在 8 GiB 显卡上可能严重降低游戏原生帧率 | 推荐配置明确选 DLSS、FSR 或 MVFG；XeSS 保留手动选择，不在低显存设备上自动启用。FSR 呈现修复需要 AMD 实机对照后单独移植。 |
| Victory Bogdy V1.8 / launcher 1.3 | 启动器设置曾被启动脚本覆盖，现已修复；新增 HDR、原生画质及显存节约 | BigGoose 的设置继续从单一启动器生成运行参数；自检核对帧生成器与超分传递，不再叠加一套脚本覆盖。HDR 和对象密度不在缺少实测时改变默认值。 |
| MiniXS v2.1 | 动态显存预算、零缓存可玩性、管线等待策略 | 采用“启动器不覆盖核心实时预算”的思路；核心已按当前显存预算调整小显卡的流预算。没有复制其堆分配器或声称相同的帧率、崩溃率。 |

1.2 的具体输入修复、单实例与压缩包根目录属于 BigGoose 自身问题。四库的帧率与稳定性数字均来自各自测试机器，不能当作本包的实测结果。

来源：[LarpCity v1.3.0](https://github.com/larpcity/larp/releases/tag/v1.3.0)、[v1.3.1 RC3](https://github.com/larpcity/larp/releases/tag/v1.3.1-rc.3)、[larp-amd 4.6.1](https://github.com/iceboerg00/larp-amd/releases/tag/amd-4.6.1)、[Victory Bogdy v1.8](https://github.com/ByBogdy/victory-bogdy/releases/tag/v1.8.0)、[MiniXS v2.1.0](https://github.com/Androtim/MiniXS/releases/tag/v2.1.0)。

核对对象：LarpCity `v1.3.0`、larp-amd `amd-4.6.1`、Victory Bogdy `v1.5.0` 的发行说明，及本仓库现有源码。发行说明中的性能数据是各项目自己的测试，未对 BigGoose 做同机 A/B。

| 上游优势 | 当前处理 | 后续验证 |
|---|---|---|
| LarpCity 的描述符表越界和矩形范围修复 | 已在 `UPSTREAM_1_3_REVIEW.md` 记录并移植 | 仍需游戏长时间运行 |
| LarpCity 的按规则细分着色器缓存 | 当前核心已有按程序规则参与缓存键的实现，不复制一套 | 对照更新前后缓存命中率与重编译数 |
| larp-amd 的问题排查页、明确提示缺失组件 | 外部界面新增故障排查页及最近日志线索；启动前已有 SDK 文件校验 | 实机重现模型、闪退、帧生成问题 |
| Victory Bogdy 的缓存查看与安全管理 | 新增缓存大小查看、打开目录、仅备份重建本机缓存；旧导入缓存保留 | 在大缓存及正在运行游戏时验证 |
| 三者的丰富设置 | 对照核心 104 项 F10 选项生成清单，合并重复项，隐藏 5 项无已知作用或当前不生效的项目；增加输入配置编辑和完整中文界面文案 | 逐项核对实际游戏效果 |
| larp-amd 的 FSR 黑闪、XeSS 资源寿命和显存映射竞态修复；Bogdy 的管线变体和纹理渐进释放；LarpCity 的 AMD copyheaps、DLSS FG 相机修复 | 尚未合入 GPU 热路径。它们涉及队列同步、显存寿命和画面历史，当前没有对应 AMD/多显卡实机 A/B，不能按发行说明直接整包覆盖 | 取得同场景崩溃日志、GPU/驱动信息与画面/帧时数据后，逐项移植、回归与比较 |

来源：<https://github.com/larpcity/larp/releases/tag/v1.3.0>、<https://github.com/iceboerg00/larp-amd/releases/tag/amd-4.6.1>、<https://github.com/ByBogdy/victory-bogdy/releases/tag/v1.5.0>。

## 12 月 9 日追加审查

核对分支：LarpCity `main` `0fb659f`、larp-amd `main` `6b5c936`、Victory Bogdy `engine/v1` `9346710`。本节记录源码合入状态；不把上游硬件测量写成 BigGoose 的效果。

| 项目 | 本轮处理 | 尚需验证 |
|---|---|---|
| LarpCity #3772 / #3062 管线 warm manifest | 合入诊断开关不改缓存身份，以及 D3D12 模块按内容识别；新增对应单元测试 | 旧缓存与升级后首次启动的实际命中率 |
| LarpCity #4434 编译去重 | 在现有管线队列中移植按共享 shader 跳过并发重复编译的调度；未复制 Bogdy 的第二套实现，新增队列测试 | 冷缓存的编译总时长、CPU 时间与游戏稳定性 |
| LarpCity #4014 DirectStorage 实时优先级 | 保留低、正常、高、实时四档，沿用上游队列回归测试 | 纹理/模型流式加载的实际帧时 |
| Bogdy v1.6 线程优先级限制、绘制路径和音频优化 | 暂不复制。上游测量来自 RX 9060 XT，当前 NVIDIA 主机需单项 A/B | 同场景 p95/p99 帧时与声音完整性 |
| Bogdy v1.7 XeSS FG | 本核心已有 `xefg.rs`、外部选择和 DLL 配套；不重复合入 | 设备与驱动组合的画面和稳定性 |
| larp-amd 4.6.1 GPU 同步与 FSR 黑闪 | 保留先前待测判断，不整包覆盖 | AMD 实机 DRED、FSR 画面和帧时 |

启动器审查：原本只找 `game_scarlett_master.exe`；现按游戏自带布局 XML 核对列出的文件存在且非空，缺失时阻止启动。XML 不提供哈希值，所以不能声明内容校验。输入页已复用 `controls.ini` 增加移动和常用动作键的直接选择；小窗口和英文界面仍可滚动到其余设置。界面按钮改用统一平面样式，并增加品牌、标题和设置说明的间距。以上属于启动器实现与静态/自动测试结果，未代替实机游戏测试。

## 12 月 10 日：三库能力与推荐设置

依据公开发行说明和本仓库源码；性能数字只属于各上游的测试机器，不能当作 BigGoose 的实测收益。

| 项目 | 可取之处 | BigGoose 当前状态与取舍 |
|---|---|---|
| LarpCity | GPU/驱动分域的缓存、细粒度着色器缓存身份、管线编译去重、DirectStorage 优先级、丰富的运行时指标 | 已沿用单一融合核心中的缓存和编译机制，并移植管线去重与 DirectStorage 优先级。继续优先吸收可用日志和可验证的低风险修复，不另建第二套缓存或设置系统。 |
| larp-amd | AMD 专项故障修复、FSR 帧生成呈现路径、HUD 分离及显存回收经验 | HUD 分离和 XeSS/FSR 入口在核心中已有；AMD 自有 swap chain 及页故障竞态改动属于 GPU 同步热路径，不能只按发行说明合并，须以 AMD 机器的黑闪、设备丢失和帧时 A/B 验证。 |
| Victory Bogdy | 线程优先级上限、密集场景绘制优化、对象距离与 XeSS 帧生成体验 | 管线编译去重和 XeSS 已有同类能力；线程上限与对象距离会影响所有游戏线程/场景，暂不按单机数据全局启用。先复用 F9 的 p95/p99 帧时及对象数，找到 BigGoose 实际瓶颈。 |
| BigGoose | 独立可分发的统一核心、外部双语设置、游戏文件核对、旧缓存/存档迁移、组件校验 | 原推荐只设少数运行选项：帧生成固定关闭、无流预算，且保留旧画面覆盖值，导致一键应用后仍需调整。本轮补齐流预算、按硬件与 SDK 选择超分/2x 帧生成、清除旧画面覆盖值，同时保留语言、按键、存档和附加工具。 |

推荐逻辑是 BigGoose 的硬件与组件决策，不照抄上游的固定档位：16 GiB 级显存且内存/线程足够才选 Series X；12 GiB 和 8 GiB 级显存选 Series S，并给出 3000/2500 MiB 的流预算；6 GiB 级继续降低纹理与流预算。仅在有可用超分组件且显存充足时推荐 2x 帧生成，运行时自动按实际可用性选择 DLSS、FSR、MVFG。手动指定生成器时不自动改用其他方案。DLL 存在不等于驱动初始化成功，实机日志仍是最终依据。

来源：<https://github.com/larpcity/larp/releases>、<https://github.com/iceboerg00/larp-amd/releases>、<https://github.com/ByBogdy/victory-bogdy>；本仓库 `launcher/FusionLauncher/LauncherSettings.cs`、`crates/larp-gpu/src/dlssfg.rs`、`crates/larp-gpu/src/pipeline/make.rs`、`crates/larp-hle/src/modules/dstorage.rs`。

## 12 月 10 日：四库复查与发行包自检

核对分支：LarpCity `main` `40578334`，larp-amd `main` `6b5c936a`，Victory Bogdy `engine/v1` `7be67f31`，MiniXS `main` `8a58d63b`。仅比较公开源码和提交；没有四方同硬件、同场景测量。

| 来源 | 新增或仍有优势 | BigGoose 的处理 |
|---|---|---|
| LarpCity | DirectStorage 解码结果缓存留出磁盘空间；异常卷积输入按静音处理；持续完善崩溃说明 | 已在单一缓存写入路径加入保留 10 GiB 空间的检查和边界测试；音频异常路径无本机复现，暂不增加音频热路径扫描。 |
| larp-amd | FSR 画面黑闪、XeSS 资源寿命、AMD 显存映射等专项修复 | 公开 `main` 与此前核对的 4.6.1 相同。同步与资源寿命修复仍需 AMD 实机 A/B，不能整包替换。 |
| Victory Bogdy V1.8 | HDR 自动启用、8 GiB 显存节约、native 画质模式、启动器传递设置 | BigGoose 已有 native 超分档位和按显存推荐流预算，但 HDR 当前仅是核心手动开关，外部界面还没有。自动 HDR 涉及交换链和多屏，暂不默认开启。 |
| MiniXS 2.1 RC | 高性能 DXGI 适配器优先、动态显存压力调度、PSO 等待策略 | BigGoose 推荐配置已从非软件适配器中选显存最大的卡，核心创建主机设备优先高性能 DXGI 适配器；已有逐帧卡预算与缓存回收，未采用 MiniXS 对游戏流预算的动态改写。后者会改变流式加载行为，需帧时与画质 A/B。 |

本轮自检还确认：发行包有 DLSS、FSR、XeSS、Streamline、DittoSR 和可选 SDL3；Streamline 生产版 DLL 签名有效。打包器新增 HLSL/HLSLI 与 DXIL 时间戳检查，避免源码更新后误发旧着色器。尚未做 RTX 40/50 的 Streamline 实机对照，也没有 AMD 的长期稳定性实测。

源码：<https://github.com/larpcity/larp/commit/0f50bf7b>、<https://github.com/larpcity/larp/commit/5ef4c229>、<https://github.com/ByBogdy/victory-bogdy/commit/7be67f31>、<https://github.com/Androtim/MiniXS/commit/8a58d63b>、<https://github.com/iceboerg00/larp-amd/commit/6b5c936a>。

## 12 月 10 日：四库再次核对

核对时的默认分支：LarpCity `main` `0605797f`；larp-amd `main` `6b5c936a`；Victory Bogdy `main` `0f4a0261`、引擎分支 `engine/v1` `7be67f31`；MiniXS `main` `8a58d63b`。发行版分别为 LarpCity `v1.3.0`、larp-amd `amd-4.6.1`、Victory Bogdy `v1.8.0`、MiniXS `v2.1.1`。默认分支提交与发行版不一定相同，以下按源码和发行说明分别判断。

| 来源 | 新发现与 BigGoose 现状 | 处理 |
|---|---|---|
| LarpCity | 近期修复 `VirtualSize=0` 的 PE 节中 TLS 目录读取失败；BigGoose 的 RVA 映射已认可这种节，但 TLS 解析仍使用另一规则。又有 mip 上传缓冲回收去重、批量查找显示槽位，以及 GPU shadow 失败写入追踪。 | **已合入 TLS 映射修复和回归测试**，复用同一文件范围规则；mip 和 shadow 改动涉及 GPU 资源生命周期，留待对应日志、帧时和长时间测试。 |
| larp-amd | `amd-4.6.1` 的 FSR 黑闪、tile 映射竞态和 XeSS 资源寿命修复仍是 AMD 机器的高优先级候选；本次默认分支未见新的实现提交。 | BigGoose 已提供 FSR/XeSS 入口，但不能因此认定这些同步修复已经包含。先在 RX 设备上收集黑帧、DRED 和帧时间，再逐项移植。 |
| Victory Bogdy | `v1.8.0` 的 HDR 自动切换、8 GiB 显存节约和 FPS 模式有明确使用场景；发行说明只给出其测试机器的数据。BigGoose 已有原生画质档和低显存推荐预算。 | 不全局改 HDR、对象密度或显存上限；先分别比较 SDR/HDR、纹理清晰度、显存峰值和 p95/p99 帧时间。启动器选项传给核心的能力已有，不再建第二套。 |
| MiniXS | `v2.1.1` 的堆打包、缓存修剪、动态显存策略与结构化 Doctor 诊断值得评估；高性能 DXGI 适配器与 XeSS/Streamline 入口 BigGoose 已有同类实现。 | 缓存修剪要先明确可删除项和缓存身份；显存策略须比较 8 GiB/12 GiB 卡的画质与卡顿。故障排查可借鉴错误码归类，但沿用 BigGoose 现有日志和外部界面。 |

本轮只改 PE 解析器：`cargo test -p larp-pe` 的 11 项测试和 `cargo build --release -p fusion-runtime` 通过。没有在游戏中或 AMD/NVIDIA 多显卡上验证 GPU 热路径，也没有把上游的性能数字当作 BigGoose 的收益。以上源码修复尚未进入已发布的 BigGoose 1.0 ZIP。

来源：<https://github.com/larpcity/larp/commit/2533ecb4>、<https://github.com/larpcity/larp/commit/0605797f>、<https://github.com/larpcity/larp/commit/cdaa2a70>、<https://github.com/iceboerg00/larp-amd/releases/tag/amd-4.6.1>、<https://github.com/ByBogdy/victory-bogdy/releases/tag/v1.8.0>、<https://github.com/Androtim/MiniXS/releases/tag/v2.1.1>。

### 本轮 BigGoose 提交路径优化

对照 LarpCity 的 mip 上传缓冲回收改动后，检查 BigGoose `Host::mips_send`：同一条 GPU 列表使用的每个上传缓冲都调用一次 `retire`，而这些缓冲都只需保持到同一次提交完成。现把本列表的缓冲作为一个 `Vec` 登记一次，保留原有的回收门、完成序号和释放时机；有 N 个上传操作时，登记次数从 N 次变成 1 次。重复的 COM 引用仍由原 `Vec` 持有和释放，没有新建资源缓存或显存预算策略。

槽位查询与描述符重建之间存在状态依赖：前一次重建可能改变后一次查询结果，因此本轮保留逐次查询。没有移植上游的槽位批量快照实现，也没有把登记次数的减少写成已测得的 FPS 收益。

验证：新增分组回收在提交完成前不得释放任一成员的测试；`execute_own_retirement_tests` 共 12 项通过，`cargo build --release -p fusion-runtime` 通过。游戏内 p95/p99 帧时间和 AMD/NVIDIA 长时间运行仍待验证。本节源码改动未包含在已发布的 BigGoose 1.0 ZIP。
