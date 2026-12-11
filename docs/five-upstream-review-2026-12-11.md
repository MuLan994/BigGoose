# BigGoose 与五个上游项目的核心对照（2026-12-11）

此记录对应 BigGoose `c10ed70` 之后的本地改动。公开的 v1.3 发行包未包含这些改动。只记录在源码中核实过的差异；发布说明中的测试数据不推算为 BigGoose 的性能收益。

| 项目及核对版本 | 核对到的改动 | BigGoose 的处理 |
| --- | --- | --- |
| [LarpCity v1.3.1-rc.4](https://git.larpcity.xyz/larpcity/larp/releases/tag/v1.3.1-rc.4) | GPU 等待时按秒检查设备丢失；按键图标可实时跟随最后使用的设备；管线预热清单减少因安装目录变化引起的失效 | 采用有界 GPU 等待与错误识别；实时图标和清单规则暂未移植，需先核对完整输入/缓存身份链。 |
| [larp-amd amd-4.6.1](https://github.com/iceboerg00/larp-amd/releases/tag/amd-4.6.1) | 几何资源的稀疏映射与复制队列同步；并发预留显存预算；FSR 帧生成黑闪修复 | 采用队列排序和原子预算预留。FSR 黑闪涉及交换链与画面合成，当前机器没有 AMD GPU，保留待实机对照。 |
| [Vodka v0.5.4](https://github.com/skuza-oss/vodka/releases/tag/v0.5.4) | Streamline 返回显存不足警告 39 时仍提供有效 DLSS-G 状态；首次大量编译管线时同时看提交内存和物理内存 | 采用状态警告判断与启动编译限流；32 GiB 机器默认最多 8 个编译工作线程。其安装向导的分页文件盘符修复不适用于 BigGoose 的现有诊断页。 |
| [MiniXS v2.1.2-rc.7](https://github.com/Androtim/MiniXS/releases/tag/v2.1.2-rc.7) | 6 GiB 显卡过低的纹理流预算可能造成道路/人物缺失和崩溃；还增加游戏内 F10 改键等功能 | BigGoose 的自动预算增加 2.4 GiB 下限，同时不超过进程显存预算的一半。F10 编辑器与现有外部设置界面重复，不移植。 |
| [Victory Bogdy v2.0.0](https://github.com/ByBogdy/victory-bogdy/releases/tag/v2.0.0) | 按键提示实时跟随输入设备；AMD Nitidez 特定组合关闭卷积混响并调整纹理偏移 | BigGoose 已有启动时自动/手动图标选择，但尚不能实时切换。Nitidez 是针对特定 AMD 场景的画质配置，不作为所有显卡的默认设置。 |

## 本地融合内容

- GPU 等待按 1 秒片段检查设备丢失和 Win32 等待失败，长等待持续报告，不让正式版无限等待而没有诊断。
- 几何稀疏映射在需要时排到已有复制队列写入之后；`LARP_TILES_AFTER_COPIES=0` 可针对回归暂时关闭。
- 显存放置预算使用原子预留，避免多个编译/加载线程同时通过旧的“先检查、后累加”判断。
- Streamline 的状态查询接受 SDK 的非致命显存警告 39，继续读取有效帧生成状态。
- 首次批量编译时，额外工作线程在提交内存或物理内存不足 2 GiB 时暂停，均恢复到 3 GiB 后继续；32 GiB 默认并发上限降到 8。手动指定工作线程数的设置仍生效。
- 6–8 GiB 显卡的自动纹理流预算尽量保持至少 2400 MiB，但不会超过当前进程显存预算的一半；显式设置的预算仍优先。

## 验证边界

`cargo test -p larp-gpu --lib`：451 通过、32 项原有忽略、0 失败；加 `--features diagnostics`：456 通过、32 项忽略、0 失败。测试覆盖了并发预算边界、GPU 等待状态、Streamline 返回码、内存阈值和 6 GiB 预算计算。`cargo build --release -p fusion-runtime` 通过；本机 `gpu-check` 在 RTX 3060 Ti 上建立了 D3D12 设备。这里没有启动游戏或测量帧率，也没有在 AMD/6 GiB GPU 上运行。需要在对应硬件上记录游戏启动、场景资源加载、帧时、崩溃日志和退出结果，才能决定是否发布。
