# BigGoose 2.0

**[下载 Windows x64 完整包 · 337.0 MiB](https://github.com/MuLan994/BigGoose/releases/download/v2.0/BigGoose-v2.0-windows-x64.zip)** · [快速启动](https://github.com/MuLan994/BigGoose#快速启动) · [English](#english) · [SHA-256](#sha-256)

> [!IMPORTANT]
> **从 1.5 升级请使用新目录。** 2.0 更换了运行内核和文件布局。请保留旧版并备份存档，勿覆盖安装。

## 新增与改进

- **首次启动**　选择语言和安装目录后，自动核验文件、硬件、图形组件及写入权限，同时查找旧存档和管线缓存。核验完成后可跳过导入。
- **游戏内设置**　按 `F10` 即可修改当前能生效的选项。`F9` 分别显示基础帧率和帧生成后的输出帧率，方便判断设置对流畅度的影响。
- **管线加载**　默认按绘制历史进行智能编译，画面底部显示当前批次进度。也可以选择完整编译、按需编译或预取。
- **按键与搜索**　保留经典键位。支持按动作或键名查找并录入备用键、鼠标按键。按 `Ctrl` + `K` 搜索启动器设置和工具。
- **运行日志**　可按来源和问题类型筛选、搜索并导出 TXT。性能详情显示帧时间、显存占用与管线编译进度。

## 性能与修复

- 当启动参数明确关闭帧生成和 Reflex 时，跳过 Streamline 初始化，减少启动阶段的额外工作。自动选择和开启状态保留原有流程。
- 修复局部光源下阴影像素重复写入和漏写。RTX 3060 Ti 合成测试的 4,096 个像素全部匹配，实际场景中的衣物和车辆阴影仍需复测。
- 切回游戏或切换输入语言时，游戏窗口会重新关闭输入法候选框。
- 抖音和 B 站按钮改用 Windows 的默认浏览器接口。点击后可复制链接。运行期间仍能打开日志目录。

## 升级与兼容性

1. 退出游戏。备份 1.5 的 `%LOCALAPPDATA%\FusionLarp\data` 和旧安装目录中的 `cache`。
2. 将完整 ZIP 解压到可写的新目录，运行 `Biggoose.exe`。首次核验完成后，在「数据迁移」中确认来源和日期。
3. **存档会替换对应目录，进度不会合并。** 原有数据的备份在 `migration-backups`。兼容的管线记录可以合并，导入后仍可能需要编译。

本版基于 Vodka 0.7.5。保留 MVFG 和 WorldSmith，新增 XeSS 超分与可选的 MFG、INT8 扩展，移除随包提供的 DittoSR。第三方扩展和单人修改器默认关闭。可用功能取决于显卡及驱动。

完整包不含游戏本体。启动器和内核尚未签名，Windows 可能显示“未知发布者”。遇到问题，请在下次运行前从「运行日志」或「启动核验」导出 TXT，检查个人信息后[提交反馈](https://github.com/MuLan994/BigGoose/issues/new/choose)。

---

## English

**[Download for Windows x64 · 337.0 MiB](https://github.com/MuLan994/BigGoose/releases/download/v2.0/BigGoose-v2.0-windows-x64.zip)** · [Quick start](https://github.com/MuLan994/BigGoose/blob/main/README.en.md#quick-start) · [Report an issue](https://github.com/MuLan994/BigGoose/issues/new/choose)

**Upgrading from 1.5?** Back up `%LOCALAPPDATA%\FusionLarp\data` and the old `cache` folder. Extract 2.0 to a new, writable folder and run `Biggoose.exe`. Keep the old installation until you verify your saves.

### What's new

- **Setup and migration.** Choose your language and installation folder. Wait for the checks and data search to finish. Importing is optional. **Saves replace matching folders.** Backups go to `migration-backups`. Compatible pipeline records can merge but may require compilation.
- **Controls.** Press `F10` for live settings, `F9` for base and output FPS, or `Ctrl` + `K` in the launcher to find settings. Search by action or key and record mouse buttons or secondary bindings.
- **Performance and logs.** Smart compilation uses draw history. The in-game progress bar tracks the current batch. Filter logs by source or issue, inspect frame times and VRAM, and export a TXT before relaunching.

### Performance and fixes

- Startup skips Streamline when both frame generation and Reflex are explicitly locked off. Automatic settings retain the original startup path.
- Local light shadow reconstruction now writes each pixel once. All 4,096 synthetic test pixels matched on an RTX 3060 Ti. Clothing and vehicle shadows still need in-game verification.
- The game window suppresses IME candidates when focus or input language changes. Douyin and Bilibili links now use Windows browser activation and offer a copy action.

The runtime is based on Vodka 0.7.5 and retains MVFG and WorldSmith. XeSS upscaling and optional MFG and INT8 extensions are included. DittoSR is no longer bundled. Extensions and the trainer are off by default. Features depend on the GPU and driver.

The ZIP excludes game files. The launcher and runtime are unsigned, so Windows may display an unknown publisher warning.

## SHA-256

```text
dadc9f6187474f6a70c55d2eb177286f2b5df4dd8c7430a9ae4028261356cdbb  BigGoose-v2.0-windows-x64.zip
```
