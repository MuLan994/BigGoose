# 融合核心实机 A/B 测试方案

本文件记录如何对 `fusion-core` 已合入的融合改动做**同场景 A/B**。目标是拿到可复核的帧时/显存数据，再决定是否把 `UPSTREAM_1_3_REVIEW.md` / `UPSTREAM_2026_12_REVIEW.md` 里暂缓的 GPU 修复移植进来。

## 边界与前提（先读）

- 本工作区**不含游戏本体**（只有 `target/sdk-spec-fixture-*/game/` 下的假 exe）。实机 A/B 必须由持有游戏本体的操作者在装有游戏的机器上完成；这里只提供方案、开关矩阵和采集命令。
- 采集主机：Windows x64，本机实测 GPU 为 NVIDIA RTX 3060 Ti（驱动 32.0.16.1656 / 571.56）。**RTX 30 系不支持 NVIDIA DLSS FG**；当前完整发行包已包含 XeSS-FG DLL，但仍需设备与驱动实际支持。
- 判定纪律（沿用 `AGENTS.md`）：没有同场景 before/after 数据，不写"稳定""60 FPS""已验证"。A/B 只给观测值，不给结论性宣传。

## 采集准备

1. 着色器预编译到 100%，每次测试复用同一份缓存；换驱动/换核心后先重新编译。
2. 固定同一存档、同一地点、同一路段、同一画质设置；每次只动**一个**开关。
3. 每次运行记录到 `%LOCALAPPDATA%\FusionLarp\logs\run-*.log`，日志内含 presentation summary，`frame_report.py` 才能切窗口。
4. 需要 GPU 耗时列时设 `LARP_CARD_TIMES=1`；需要显存曲线时确认日志含 card-memory summary。
5. 每个配置至少跑 2 次以排除抖动；两次差异大先查缓存/后台占用，不要直接取好值。

## 开关矩阵（按本机可测性排序）

| 改动 | A 组（关/基线） | B 组（开/融合） | 3060 Ti 可测 | 观察指标 |
|---|---|---|---|---|
| BCPack AVX2 解码 | `LARP_BCPACK_SCALAR=1` | 默认（AVX2） | 是 | 加载/纹理流式段的 preparing 帧时、卡顿 |
| 内存刷新自适应调度 | `LARP_WIDE_SMALL=0` | 默认（adaptive） | 是 | preparing 时间、帧时 p95、CPU 忙碌度 |
| XeSS 帧生成 | 不开（`LARP_XESS_FG` 未设） | 界面选择 XeSS 2x + 一层超分 | 组件已随包，设备条件性 | 呈现 FPS、输入延迟、画面伪影 |
| 内置 MVFG / DLSS 超分 | 超分关 | DLSS 超分 + 2x + MVFG | 稳定性观察为主 | 是否取得相机/MV、是否闪退或黑闪 |
| 显卡选择 `LARP_ADAPTER` | 自动 | `LARP_ADAPTER=RTX` | 单卡，测不了效果 | 仅验证日志选中正确适配器 |
| AMD Anti-Lag 2 / `LARP_HEAP_*` / padmap | — | — | 否（需 AMD / 手柄） | 留待 AMD 机器与手柄实测 |

## 拖影 / 重影 A/B（MVFG 抗伪影旋钮）

快速转视角或开车时帧生成的拖影，可能来自 MVFG 对"运动中被遮挡的采样仍算可见"的宽松判定。新增旋钮 `LARP_MVFG_GHOST`（`0..=100`）把该判定的除数从 `150` 提到 `150 + 值*4`，值越大判定越严格，可能减少重影，代价是快速接近物体时可能出现少量空洞。默认 `0` 保持原有判定阈值；着色器已经改动，仍需实机比较默认档与旧版本，再逐档试。

步骤（只动这一个开关，倍率保持你原来的档位，不牺牲帧数）：

1. 基线：`LARP_MVFG_GHOST` 不设（=0），用固定存档在同一路段做匀速转视角 / 开车，录一段画面或截图边角细节（电线杆、栏杆、角色轮廓）。
2. 对照：分别设 `LARP_MVFG_GHOST=25`、`50`、`100` 各跑同一段，比较边缘拖影 / 重影是否减轻、是否出现空洞闪烁。
3. 判定：选"拖影明显减少且无明显空洞"的最小档位；`100` 仍不满意说明是插帧原理性伪影，此时唯一有效手段是降低倍率（2x/3x）或关帧生成——这属于取舍，不算 bug。
4. 该旋钮只作用于 MVFG；若帧生成器是 DLSS/FSR/DittoSR 则无效。日志里出现 `LARP_MVFG_GHOST tightens fast-motion ghosting` 表示已生效。

## 用 frame_report.py 比较窗口

从运行日志里取相同场景的两个时间窗口，切出来对比。带时间戳偏移（如 `-03:00` 或 `Z`）：

```bash
python tools/frame-report/frame_report.py "<A组日志>" <A窗口起点> <A窗口终点> A
python tools/frame-report/frame_report.py "<B组日志>" <B窗口起点> <B窗口终点> B
python tools/frame-report/frame_report.py "<B组日志2>" <B窗口起点2> <B窗口终点2> B2
```

输出：`A.csv` / `A.json` 等。看 JSON 里的 frame-weighted FPS、窗口 p95 中位数、最大间隔、VRAM 峰值与预算占比。注意：整段 p95 无法由窗口分位数还原，别拿窗口 p95 当全程 p95。

## 可选：PresentMon + analyze.py 生成脱敏报告

`tools/measure/analyze.py` 能把一次采集变成 schema 校验过、脱敏的 `<tag>.report.json` / `<tag>.summary.md`，并给 pass/fail/inconclusive 结论。但需要 PresentMon CSV 和 `<tag>.summary.json`——**采集脚本 `Measure-Scene.ps1` 不在本工作区**（上游 #664 单独提供），需先补齐，否则只能用上面的日志路径。

```powershell
python tools\measure\analyze.py --summary measure-out\<tag>.summary.json `
  --scene-id <场景ID> --measure-sec 300 --presentmon-exit 0 `
  --game <游戏exe> --save <存档> --presentmon <PresentMon.exe>
```

## 结果记录表

| 项 | A 组 | B 组 | 差异 | 结论 |
|---|---|---|---|---|
| 场景 / 存档 / 设置 | | | | 必须一致 |
| 采样时长 (s) | | | | ≥120 |
| 帧加权 FPS | | | | |
| 窗口 p95 中位数 (ms) | | | | |
| 最大间隔 (ms) | | | | |
| 1% low (ms) | | | | 若可采集 |
| VRAM 峰值 / 预算占比 | | | | |
| 崩溃 / 设备移除 | | | | 有则一票否决 |

只有 B 组在**同场景、多次重复**下稳定优于 A 组且无崩溃，才把该项记为"通过"，再决定后续是否宣传或移植对应 upstream 修复。
