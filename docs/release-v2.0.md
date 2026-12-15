# BigGoose 2.0

**从 1.5 升级，请解压到新目录，保留旧版和存档备份。** 2.0 更换了运行内核，旧版的覆盖安装方式不再适用。

[下载 Windows x64 完整包 · 337.0 MiB](https://github.com/MuLan994/BigGoose/releases/download/v2.0/BigGoose-v2.0-windows-x64.zip) · [1.5 发行页](https://github.com/MuLan994/BigGoose/releases/tag/v1.5) · [反馈问题](https://github.com/MuLan994/BigGoose/issues)

## 从 1.5 到 2.0

| 功能 | 1.5 | 2.0 |
| --- | --- | --- |
| 启动和运行 | `bin/fusion-runtime.exe`，在首页检查文件 | 切换到基于 Vodka 0.7.5 的 `vodka.exe`，采用 Series S 配置。首次启动分步核验游戏目录、硬件、图形组件和存储权限 |
| 游戏内设置 | F10 已停用，主要在启动器内调整 | **F10 恢复可用**，显示游戏内可调整的选项。需要重启的项目仍在启动器修改。F9 区分基础帧率和帧生成输出 |
| 管线编译 | 可导入旧缓存，部分管线需要重新编译 | 默认参考绘制历史进行智能编译。可切换完整编译、按需编译或预取策略。游戏画面底部显示当前批次的进度 |
| 迁移和备份 | 可导入 LARP 缓存和存档，普通管线导入不自动备份 | 可查找 BigGoose、LARP、Fusion 和 Vodka 的旧数据。兼容的管线与绘制记录可合并去重，替换前备份目标数据 |
| 键鼠操作 | 常用按键和 `controls.ini` 编辑 | 保留经典布局，独立按键页支持按动作或键名搜索、录入鼠标按键与备用键。切回游戏或切换输入语言时，游戏窗口重新关闭输入法候选框 |
| 界面和排障 | 故障排查页和日志打包 | Ctrl + K 搜索设置，运行日志可筛选、搜索及导出。性能详情可看帧时间、显存和编译进度。链接、目录和 INI 都可直接打开。点击抖音、B 站后，页面短暂显示「复制链接」 |

**画面选项有变化。** 1.5 已有 MVFG 和 WorldSmith。2.0 保留这两项，增加 XeSS 超分组件和可选的 MFG、INT8 扩展，不再随包提供 DittoSR。第三方扩展和单人修改器默认关闭。倍率取决于设备、驱动和实际负载，尚无同机同场景数据证明相对 1.5 的固定帧率提升。

## 画面与启动

- 修复局部光源阴影计算中同一像素被重复写入、邻近像素漏写的问题。已在 RTX 3060 Ti 上用合成图案核对 4096 个像素。具体场景中的衣服和车辆阴影仍需实机复测。
- 帧生成和 Reflex 都由启动参数明确关闭时，跳过 Streamline 初始化。自动选择或开启其中一项时仍保留初始化。此项优化只影响启动阶段。
- 本版启动器和内核尚未签名，Windows 可能显示「未知发布者」。可用下方 SHA-256 核对下载文件是否与发行包一致。

## 升级步骤

1. 退出游戏，备份 1.5 的 `%LOCALAPPDATA%\FusionLarp\data` 和安装目录中的 `cache`。下载完整 ZIP，解压到可写的新目录，运行 `BigGoose 2.0\Biggoose.exe`。
2. 选择语言，再选择直接包含 `game_scarlett_master.exe` 的目录。按提示完成核验。需要 Windows x64、支持 AVX2 的处理器、DX12 显卡和 WebView2 Runtime。包内不含游戏文件。
3. 在「数据迁移」核对来源和日期，再选择导入项。**存档按所选来源替换，两个进度不会合并。** 覆盖前的备份在 `migration-backups`。导入管线后仍可能需要编译。
4. 建议先保持默认的 1080p、FSR 均衡、基础帧率上限 30 FPS 和关闭帧生成。等游戏底部提示就绪后再进入。遇到问题，请在下次启动前导出运行日志，检查个人信息后再反馈。

## English · Changes since 1.5

**Extract to a new folder. Keep 1.5 and back up your saves.** Download the [Windows x64 package](https://github.com/MuLan994/BigGoose/releases/download/v2.0/BigGoose-v2.0-windows-x64.zip). The source archives do not contain the Windows application.

- The new Series S runtime uses Vodka 0.7.5. First-run setup checks your game folder, hardware, graphics components and storage access.
- F10 is available again for in-game settings. F9 separates base FPS from generated output. The default compilation policy uses draw history, and an in-game progress bar tracks the current batch.
- Migration can find BigGoose, LARP, Fusion and Vodka data, merge compatible pipeline records and back up replaced data. Save imports replace selected folders. They do not merge game progress.
- Classic bindings are retained. Search by action or key and record mouse buttons or alternative bindings. The game window suppresses IME candidates when focus or input language changes. Launcher links, folders and the INI file open directly. Douyin and Bilibili also offer a temporary copy-link action.
- Ctrl + K searches settings. Filter and export logs or inspect frame times, VRAM and pipeline progress. MVFG and WorldSmith carry over from 1.5. The package adds XeSS upscaling and optional MFG and INT8 extensions, and drops DittoSR. Extensions and the single-player trainer are off by default. No fixed FPS gain over 1.5 has been established.

- Local light shadow reconstruction now writes each pixel once. A synthetic test matched all 4,096 pixels on an RTX 3060 Ti. In-game scenes still need retesting.
- Startup skips Streamline only when both frame generation and Reflex are explicitly locked off. Automatic settings keep the original initialization path.

The launcher and runtime are unsigned. Windows may show an unknown publisher warning. The SHA-256 below identifies the release archive.

Back up `%LOCALAPPDATA%\FusionLarp\data` and the 1.5 `cache` folder. Run `BigGoose 2.0\Biggoose.exe`, select the directory containing `game_scarlett_master.exe`, then review migration sources and dates. Backups go to `migration-backups`. Imported pipelines may still need compilation. Start at 1080p with FSR Balanced, a 30 FPS base cap and frame generation off. Wait for the ready message.

Requires Windows x64, AVX2, a DX12 GPU and WebView2 Runtime. Game files are not included.

## SHA-256

```text
dadc9f6187474f6a70c55d2eb177286f2b5df4dd8c7430a9ae4028261356cdbb  BigGoose-v2.0-windows-x64.zip
```
