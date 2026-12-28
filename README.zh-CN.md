# BigGoose

[English](README.md) · **简体中文**　|　[更新日志](CHANGELOG.zh-CN.md) · [常见问题](#troubleshooting) · [反馈问题](https://github.com/MuLan994/BigGoose/issues/new/choose)

BigGoose 是 Windows x64 桌面启动器与兼容运行时。首次运行时检查硬件和所需组件，查找已有存档与管线缓存。进入游戏后，按 **F9** 查看性能，按 **F10** 调整即时生效的设置。

**[下载 BigGoose 2.5.2（Windows x64 完整包）](https://github.com/MuLan994/BigGoose/releases/download/v2.5.2/BigGoose-v2.5.2-windows-x64.zip)** · [本版更新与 SHA-256](docs/release-v2.5.2.zh-CN.md) · [所有版本](https://github.com/MuLan994/BigGoose/releases)

**2.5.2**　减少 GPU 数据写回、精简 F9 显示和启动核验中的重复工作。[Gitee 主包分卷](https://gitee.com/bigger-goose/BigGoose/releases/tag/v2.5.2) · [离线更新包](https://github.com/MuLan994/BigGoose/releases/download/v2.5.2/BigGoose-v2.5.2-offline.zip) · [可选模组包 2.5.1](https://github.com/MuLan994/BigGoose/releases/download/v2.5.1/BigGoose-v2.5.1-mods.zip)

启动器按 Windows 地区选择下载线路，中国大陆优先使用 Gitee，其他地区优先使用 GitHub。下载失败时自动切换，也可在「检查更新」中手动选择。2.5.2 沿用原模组包，已安装的模组无需重装。

> [!IMPORTANT]
> **正在使用 2.2 至 2.5.1？** 在「工具 → 检查更新」下载，退出游戏后点击「安装并重启」。2.1 及更早正式版请手动下载完整包，按[迁移说明](#migration)操作。

## 快速启动

1. **解压完整包。** 下载上方的 Windows x64 压缩包，将整个文件夹解压到可写目录。保留 `Biggoose.exe`、`vodka.exe` 和所有子目录。
2. **完成首次核验。** 运行 `Biggoose.exe`，选择语言，再点「选择目录」，选中直接包含游戏主程序 `.exe` 的文件夹。等待文件核验和旧数据查找完成。
3. **选择是否导入。** 没有旧数据可以直接进入启动台。需要导入时，先核对来源和日期。
4. **启动游戏。** 建议先用默认设置，等画面底部的管线加载进度完成后再进入。首次编译可能需要较长时间。

### 运行要求

| 项目 | 要求 |
| --- | --- |
| 系统和处理器 | Windows x64，支持 x86-64-v3 指令集的处理器（含 AVX2） |
| 显卡和驱动 | Direct3D 12，功能级别 12_0 或更高，支持 Shader Model 6.6 和增强屏障（Enhanced Barriers） |
| 桌面界面 | Microsoft Edge WebView2 Runtime |
| 本地文件 | 自备与运行内核兼容的游戏文件。完整包已含内核、默认键位、着色器和图形组件，不含游戏本体 |

如果 NVIDIA 核验提示着色器堆不足，按提示设置为 **1024 MiB 或更高**。修改驱动设置需要管理员授权。

## 常用操作

| 入口 | 用途 |
| --- | --- |
| `Ctrl` + `K` | 在启动器中搜索设置和工具 |
| 启动台海报 | 选择主机档位。默认使用 Series S，Series X 的预估显存用量更高 |
| 画面与性能 | 分别选择超分、帧生成器和倍率。选项自动保存，需要重启的设置下次启动生效 |
| 我的配置 | 保留最近 50 份快照，可预览别人分享的画面配置。一键恢复默认会保留存档、按键和缓存 |
| 检查更新 | 用当前语言阅读更新内容，自行选择下载时机，退出游戏后安装 |
| 按键映射 | 按动作或按键搜索，录入主键、备用键和鼠标按键 |
| `F9` | 在精简、详细、隐藏三种模式间循环切换。帧率默认隐藏，可在「画面与性能」中设置启动时的显示模式 |
| `F10` | 在游戏内调整可以立即生效的选项 |
| `Ctrl` + `F12` | 在日志中标记问题发生的时刻，随后尽快到「运行日志」导出报告 |
| `F4` | 打开 WorldSmith 单人模组，可在「模组」改键。默认关闭，启用后，每次启动游戏都会生效，直到手动关闭。仅限离线单人使用，启用前请备份存档 |

默认配置为 **1920 × 1080、FSR 平衡、基础帧率上限 30 FPS、帧生成关闭**。这是起始配置，实际表现取决于硬件、驱动和场景。比较设置时，建议在同一地点每次只调整一项，并用 F9 对比基础帧率和帧时间。

<a id="migration"></a>

<a id="从-15-迁移"></a>

<a id="从-20-或-15-迁移"></a>

## 从旧版迁移

1. 关闭游戏和启动器。使用 2.1 或 2.0 时，备份旧目录下的 `data` 和 `cache`。使用 1.5 时，备份 `%LOCALAPPDATA%\FusionLarp\data` 和旧安装目录下的 `cache`。
2. 完整解压后，运行新目录 `BigGoose 2.5.2` 中的 `Biggoose.exe`。在「数据迁移」中核对来源和日期。自动查找支持 BigGoose、LARP、Fusion 和 Vodka。未找到时可手动指定目录。
3. 分别选择要导入的存档和管线缓存。**导入存档会替换对应目录，两个进度无法合并。** 兼容的管线记录可以合并去重，部分管线仍需重新编译。

新版的存档和设置保存在 `data`，管线缓存位于 `cache`，导入前的备份位于 `migration-backups`。画面配置和默认键位文件分别是 `config/fusion.ini` 和 `bindings.ini`。

<a id="troubleshooting"></a>

## 常见问题

**为什么 Windows 显示“未知发布者”？**

启动器和内核尚无 Windows 发布者代码签名。请核对完整包的 [2.5.2 SHA-256 校验值](docs/release-v2.5.2.zh-CN.md#sha-256)。启动器内的联网更新会单独验证更新清单签名。可选的 MFG 和 INT8 扩展默认关闭。MFG 1.7.3 未签名，INT8 包含自签名组件。

**为什么导入缓存后还需要编译？**

智能编译会参考导入的绘制记录。Windows 按显卡、驱动版本和 PIX 捕获模式分别保存驱动编译结果。2.5 会读取兼容的旧着色器翻译文件，新结果按分片和索引保存。请保留旧缓存，升级或更换驱动后仍可能需要重建部分管线。

**个别物体忽明忽暗怎么办？**

先关闭「帧生成」，保留原超分设置。仍有闪烁时，按 **Ctrl + K** 搜索「物体闪烁」，选择「光影稳定性 → 串行」并重启游戏。串行可能降低帧率。重启后闪烁的物体可能改变，建议在同一场景多试几次。

**怎样反馈闪烁、卡顿或启动失败？**

如果游戏仍有响应，出问题时按 **Ctrl + F12**。保持启动器打开，在下次启动游戏前点击「运行日志 → 导出运行日志」。遇到画面异常，可选「附图反馈」，选择 PNG 或 JPEG，预览截图和报告后保存本地 ZIP。请自行遮挡截图中的姓名和路径。启动器不会自动上传。

若启动台提示显卡错误，可为下一次运行开启基础诊断，复现后再导出一份。附上复现步骤、显卡和驱动、画面设置及缓存来源，提交到 [Issues](https://github.com/MuLan994/BigGoose/issues/new/choose)。请勿上传游戏文件、存档或缓存。

<details>
<summary>构建与校验（开发者）</summary>

使用短路径，准备 PowerShell 7、Rust MSVC 工具链、Visual Studio C++ 生成工具、含 DXC 和 Windows.winmd 的 Windows SDK、.NET Framework 和 Node.js。桌面编译需要完整包中的 WebView2 程序集、图形组件及界面资源。将 `$dist` 指向一份未运行过的解压副本。

```powershell
$dist = (Resolve-Path -LiteralPath '../BigGoose 2.5.2').Path
./fusion-vodka/build.ps1
./fusion-vodka/build-launcher.ps1 -Distribution $dist -UseBuiltRuntime
./fusion-vodka/verify.ps1 -Destination $dist
```

复现着色器哈希时，在首次构建前把 `$env:DXC` 指向 Windows SDK 10.0.26100.8249 中的 x64 `dxc.exe`（1.8.2502.11）。工具哈希见 [CI 配置](.github/workflows/ci.yml)。在 `fusion-vodka/upstream` 运行 `cargo test --locked -p larp-gpu --test game_ime` 可验证输入法隔离。

[内核构建说明](BUILD.txt) · [启动器源码](fusion-vodka/launcher) · [贡献指南](CONTRIBUTING.md)

</details>

## 项目与许可

BigGoose 是独立项目，与游戏开发商和发行商无关联。[运行内核](fusion-vodka/upstream)基于 [Vodka 0.7.7](https://github.com/skuza-oss/vodka/tree/6a4f304a73eb96a7ba3504a956ec93f4d6527614) 和 LARP。共享配置见 [fusion-core](fusion/crates/fusion-core)。硬件适配与启动核验参考 [vodka-rdna](https://github.com/VGLALALA/vodka-rdna) 和 Project Kovak。

[worldsmith by worldsmithh](fusion-vodka/upstream/crates/worldsmith-core/NOTICE.md)，美术由 Cavs 提供。随包组件的许可证和声明保存在 `licenses` 及对应组件目录。

[项目许可](LICENSE) · [内核许可](fusion-vodka/upstream/LICENSE) · [第三方声明](fusion-vodka/launcher/3rd-party-licenses.md)
