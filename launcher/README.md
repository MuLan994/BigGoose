# BigGoose（Windows）

后续发行 ZIP 的文件名仍带版本号，但包内统一为 `BigGoose/`。升级时将这个目录合并到现有 `BigGoose/`，保留原有 `cache/`；Windows“全部解压”的默认目标可能另建版本号外层目录，需要改选旧安装目录的父目录。

启动器采用左侧导航和右侧页面卡片；画面设置按显示、超分与帧生成分组，最下方的启动按钮始终可见。故障排查页会解释常见的帧生成状态：RTX 30 系列可使用 DLSS 超分，但不支持 NVIDIA DLSS 帧生成；FSR 和 MVFG 的可用性仍以运行日志与实际游戏效果为准。SDL3 已随包提供，默认关闭；键鼠、XInput 和原生 PlayStation HID 路径保持原样，需要其他手柄时可在“输入与延迟”中开启 SDL3。

双击 `BigGoose.exe`。左侧导航包含首页、画面与性能、输入与延迟、实验画质、故障排查、工具与组件；右侧显示所选页面。首页选择自己持有的游戏文件目录，查看本机配置与包含 DLSS 超分质量、帧生成、输入和延迟的完整推荐，再点“启动游戏”。选项修改后自动保存，鼠标滚轮不会改动下拉设置。找到游戏程序后会显示绿色状态；未找到时启动按钮不可用。启动器对照运行时设置生成清单；与现有控件重复的项目合并，无已知作用或在当前帧率上限下不生效的项目不显示。其余项目使用中文名称、说明和可翻译的选项文字；未验证项目单列在“实验画质”，默认保持游戏原值。键鼠灵敏度、反转和驾驶选项有快捷控件；按键及实体手柄映射可展开高级 `controls.ini` 编辑框调整。首次运行会准备着色器，时间可能较长。启动游戏时核心控制台在后台运行，启动器自动隐藏；游戏退出后启动器重新显示。游戏内 F10 设置菜单已停用，请在 BigGoose 中调整设置后重启游戏。游戏窗口会禁用中文输入法的候选框，避免键盘操作时弹出输入框。这个独立 EXE 内含 .NET 运行时，不需要 PowerShell 7；`launcher.cmd` 及 `launcher.ps1` 仅作为旧界面的备用入口。

外部画质选项写入 `%LOCALAPPDATA%\FusionLarp\data\<标题 ID>\settings.ini`，只更新选中的键，保留其他设置和注释；输入编辑器写入同目录的 `controls.ini`，启动时显式指定该文件。`tools/generate_launcher_catalog.py` 从核心的 `SETTINGS` 表生成选项清单；核心增加或修改选项后须重新生成并运行启动器自检。左下角可选择跟随系统、简体中文或英语；切换后启动器自动重新打开并翻译界面。工具页只保留旧 LARP 管线缓存与游戏存档两个导入按钮，另显示缓存状态、WorldSmith 开关和 GPU 崩溃记录开关。故障排查页打开时会读取最近的运行日志，完整日志仍可打包。

首页的“检测游戏文件”按游戏自带的 `layout_*_xs.xml` 清单检查文件是否存在且非空；缺失时列出文件并禁止启动。清单不含哈希值，因此无法证明文件内容完整。没有布局清单时只核对游戏程序并明确提示。“输入与延迟”页可点击 W/A/S/D 或常用动作的按键框，再按下新键；偏离当前预设默认值时，该项会出现“恢复默认”。配置写入原有 `controls.ini`，多键绑定、飞行按键和实体手柄仍可在高级编辑框中调整。

游戏异常退出或操作失败时，前台只显示简明提示；“故障排查”页会给出对应的错误依据、处理步骤、校验启动器文件及日志打包入口。若设备丢失同时出现 NVIDIA 512 MiB 着色器堆提示，可在该页检查当前值，并尝试“设置为 2048 MiB（管理员）”，重启游戏后复测；8 GiB 显存留意显存压力。单条提示不能证明闪退根因。

启动器只启动本包新编译的 `bin/fusion-runtime.exe`；该程序在自身进程内链接融合后的运行时模块，不依赖外部 `larp.exe`。管线和着色器等运行缓存保存在启动器旁的 `cache` 目录；游戏存档保存在 `%LOCALAPPDATA%\FusionLarp\data`，界面设置保存在 `%LOCALAPPDATA%\FusionLarp\launcher-settings.json`。将发行包移到新位置时请连同 `cache` 目录一起移动。需要 Windows 10 1909 或更新版本／Windows 11 x64，且显卡支持核心所需的 D3D12 能力。发行包是一个包含启动器 EXE、运行核心、着色器与运行库的目录，请保持这些文件的相对位置。

旧 LARP 的管线缓存可在“工具”页点“导入旧 LARP 管线缓存”，选择旧包的启动目录、`cache` 或 `pipelines` 文件夹。启动器检查 `created-pipelines.bin` / `created-shaders.bin` 的格式，将文件合并到启动器旁固定的 `cache\pipelines` 目录；再次导入会跳过相同文件并覆盖变化的同名文件，不再产生一份新的导入副本。旧 LARP 原目录保留。缓存 blob 仍受显卡、驱动、PIX 模式、管线描述和内容哈希校验；驱动变化或融合核心生成的着色器不同的部分会重新编译。旧着色器翻译缓存使用独立的版本/源码键，因此导入管线不保证跳过全部着色器翻译或预编译。复制较大的管线缓存需要相应磁盘空间；选择旧目录前请先退出正在使用该缓存的 LARP。

启动器打开时若本包没有管线缓存，会搜索旧 BigGoose 发行目录和 `%LOCALAPPDATA%\FusionLarp\cache`；找到可用的 BigGoose 缓存后迁移到当前启动器旁。相同磁盘可直接移动目录，跨磁盘先复制、逐文件校验，再删除旧副本。只有识别到 BigGoose 启动器及融合核心的目录，才会自动移动该发行目录的缓存。找不到 BigGoose 缓存时再检查旧 LARP 缓存；界面会显示来源、文件数、大小和目标，用户确认后才复制，旧 LARP 原件始终保留。搜索包含常见位置和可用本地磁盘，限制遍历时长和目录数量，并跳过系统目录；若未找到或取消复制，同一发行包下次启动不重复搜索，可点首页或工具页的“手动检测缓存”重新搜索。搜索、迁移、导入和校验期间会显示不能直接关闭的进度窗；搜索显示活动状态，文件操作显示已处理文件数与容量，完成后进度窗自动关闭。旧设置中的管线路径只作为迁移线索，游戏始终从本包 `cache\pipelines` 读取。只有主动点击“备份并重建本机缓存”时，启动器才会把本包 `cache\pipelines` 和 `cache\shaders` 移到本包 `cache-backups`；普通导入不会自动备份。

“导入旧 LARP 游戏存档”可选择旧 `%LOCALAPPDATA%\larp\data`、旧标题 ID 文件夹或 `saves` 文件夹。启动器按当前游戏 `MicrosoftGame.config` 中的标题 ID 把旧 `saves` 和 `storage` 放入 `%LOCALAPPDATA%\FusionLarp\data\<标题 ID>`，不会导入旧画面设置、临时文件或缓存。导入前会显示来源、目标、文件数和大小；复制后逐文件校验 SHA-256。目标已有存档时会先移到 `%LOCALAPPDATA%\FusionLarp\save-backups`，旧存档保持原样。旧目录只有 `settings.ini` 而没有实际存档文件时会明确拒绝。导入前须退出游戏。

每次游戏运行的标准输出与错误日志保存在 `%LOCALAPPDATA%\FusionLarp\logs\run-*.log`。工具页的“下次启动记录 GPU 崩溃详情（DRED）”默认开启；若遇到 `0x887A0005` 设备移除，GPU 故障数据会写入 `data\<标题 ID>\crashes.log`。这可能影响性能，排查结束可关闭。模型缺失、闪退和帧生成问题应先对照同一场景的运行日志与当前设置，避免把尚未确认的原因当成修复。

“工具”页可勾选启用已编入融合核心的 **worldsmith by worldsmithh**，无需下载或安装修改器 DLL；游戏中按 F8 打开菜单。默认关闭，仅面向单人游戏。WorldSmith 源码、翻译和版权声明来自 [WorldSmithTrainerVI](https://github.com/worldsmithh/WorldSmithTrainerVI)，按 GPL-3.0-or-later 与其 `NOTICE.md` 保留署名；发行包中的声明和许可见 `licenses/WorldSmith-NOTICE.md` 与 `licenses/WorldSmith-LICENSE`。原仓库的菜单图片及单独发行时生成的数据目录未纳入本包；依赖物品、车辆等静态目录的部分菜单因此可能为空，其他核心功能仍需要实机验证。内建实现只针对上游已识别的游戏版本启用。若以前在本包 `bin` 目录放过名为 `winmm.dll` 的 WorldSmith 代理，请移走它，以免绕过开关加载旧版修改器。

完整发行包包含构建出的核心、替换着色器、DLSS、FSR、XeSS、DittoSR 超分、SDL3 和 NVIDIA Streamline 组件，但不包含游戏文件。组件随整个启动器目录移动，使用时无需另行下载 DLL。选 DLSS 帧生成器后可在“画面与性能”里选择内置 NGX 或 Streamline 后端；后者使用 `bin\streamline` 中 NVIDIA 官方签名的生产版 DLL，并需要开启 Reflex。两条路径的稳定性仍需在目标 NVIDIA 显卡上对照验证，因此默认保持 NGX。随包 DittoSR 0.7.1 只作为超分使用，不提供独立 DittoSR 帧生成。SDL3 默认关闭，避免改变现有 PlayStation HID 行为。可使用命令行 `BigGoose.exe --import-dlss "SDK 文件夹"`、`--import-fsr "文件夹"` 或 `--import-xess "文件夹"` 更换本地组件；界面工具页仅保留旧缓存与存档导入。第三方组件的对外分发须遵守各自许可。NVIDIA DLL 的许可证位于 `bin\dlss` 和 `bin\streamline`，DittoSR 与 SDL3 的许可和声明位于各自组件目录。接收者应自行阅读许可；每台电脑都需要自行选择其合法持有的游戏目录，画面与存档设置保存在各自电脑上。

本包还包含微软官方 DirectX 12 Agility SDK 1.620.2 的 `bin\D3D12\D3D12Core.dll`，供新核心在系统运行库较旧时使用。微软运行库适用独立许可，全文见 `licenses\Microsoft-DirectX.txt`；发行包不含调试层。打包脚本从固定版本的官方 NuGet 包获取该文件并验证 SHA-256，源码仓库不保存微软 DLL。

可在本目录运行 `bin\fusion-runtime.exe gpu-check`，检查 D3D12 主机设备能否在本机创建，并显示实际加载的 `D3D12Core.dll` 路径及 DXR、SV_Barycentrics、Mesh Shader 能力；该命令无需游戏文件。启动器会在提供推荐设置和启动游戏前调用同一检查；缺少必要能力时不应用推荐，也不启动游戏。游戏异常退出时，启动器按本次进程 ID 查找对应 `run-*.log`，显示可能原因、处理建议和日志路径；日志没有明确原因时会如实说明。

实体手柄按钮可通过 `controls.ini` 重映射。复制本目录的 `controls.example.ini` 为 `controls.ini`，按其中注释填写 `pad_a = B` 等条目后重新启动游戏。未填写的按钮保持原样；键鼠绑定不受这些条目影响。

| 功能 | 所需文件 |
|---|---|
| DLSS 超分 | `bin\dlss\nvngx_dlss.dll` |
| FSR 超分与帧生成 | `bin\fsr\amd_fidelityfx_loader_dx12.dll`、`amd_fidelityfx_upscaler_dx12.dll`、`amd_fidelityfx_framegeneration_dx12.dll` |
| DittoSR 超分 | `bin\dittosr\amd_fidelityfx_dx12.dll`、`dittosr.ini` |
| XeSS 帧生成 | `bin\xess\libxess_fg.dll`、`bin\xess\libxell.dll`，并选一个可用的超分 |
| Streamline DLSS 帧生成 | `bin\streamline\sl.interposer.dll`、`sl.common.dll`、`sl.dlss_g.dll`、`sl.reflex.dll`、`sl.pcl.dll`，以及 `bin\dlss\nvngx_dlssg.dll` |
| SDL3 手柄兼容 | `bin\sdl\SDL3.dll`，在“输入与延迟”中开启 |

“应用推荐设置”根据专用显存、内存、逻辑处理器数、屏幕尺寸和已放置的 SDK，设置 Series 档位、分辨率、原生帧率、纹理、流式资源预算、超分质量及 2x 帧生成；核心按运行时可用性自动选择 DLSS、FSR 或 MVFG，并把先前的游戏画面覆盖值恢复为默认。语言、键位、存档和工具选项不受影响。静态组件检测无法保证驱动能在运行时初始化帧生成，实际状态以游戏日志和 F9 指标为准。故障排查页可按 `manifest.json` 的 SHA-256 校验发行包、检测 D3D12 设备或打包诊断日志。6x 是请求倍率，实际倍率受生成器、硬件及画面输入限制；XeSS 最高请求 4x。

RTX 3060 Ti 可使用 DLSS 超分，但不支持 NVIDIA DLSS FG。要测试融合核心内置的 MVFG，在“画面与性能”页选 DLSS、2x 与 MVFG。只有核心成功取得相机与运动向量输入，并且游戏运行稳定，帧生成才可能真正工作；界面出现 DLL ✓ 仅表示文件存在，不代表硬件支持或运行成功。已有设备移除闪退时，先用关闭帧生成的配置确认稳定，再测试 2x。

“画面与性能”页的“MVFG 抗重影强度”只在明确选择 MVFG 帧生成时生效。默认 0 保持原有阈值；快速转视角出现拖影时，可在同一场景依次试 25、50、75、100，并检查人物边缘是否出现空洞或闪烁。该参数不会修复原生帧率骤降，也未经真实游戏 A/B 验证。

## 画质与流畅度调优

界面的“帧率上限”只设游戏的原生帧率上限；把 30 改为 60 不会提高硬件实际吞吐。帧生成提高呈现帧数，也不代替原生帧时间和输入延迟。画面页会显示外部超分设置下的**预计**内部渲染尺寸；`auto` 无法从启动器确定，故不猜测。LARP 自带画面路径在超分关闭时使用约 2/3 的输出尺寸；外部超分的 Quality 也是约 2/3，Balanced 约 0.58，Performance 约 0.5。相同内部尺寸下改用 DLSS/FSR 可能改善画面重建，但能否同时提高帧率取决于 GPU、SDK 和场景，不能仅凭设置推断。

建议在同一场景完成着色器预编译后，按 F9 查看原生帧时间、1% low、显卡忙碌度与显存使用，并逐项对比：显卡持续接近满载且显存未超预算时，可先将超分质量降低一级换取原生帧时间；有显卡余量时可提高一级画质。显存接近预算且有卡顿时，再考虑降低纹理一级。若显卡不忙而“preparing”时间高，降分辨率通常无法解决主要瓶颈，应保留画质并排查 CPU/提交路径。每次只改一个设置，记录相同路段的平均原生帧率和 1% low。真实游戏尚未在本机完成 A/B 测量。

AMD Anti-Lag 2 默认关闭，可在 BigGoose 的“输入与延迟”页启用。它需要支持该接口的 AMD 驱动；帧生成运行时会自动让出节奏控制。此融合版尚未完成 AMD 实机验证。

双显卡设备可在启动前设置 `LARP_ADAPTER=RTX`、`LARP_ADAPTER=Radeon` 或日志中的 DXGI 适配器索引。所选显卡若不支持核心所需的 D3D12 能力，会继续尝试其他可用显卡。尚未完成双显卡实机验证。

开发者需要 .NET SDK 9 和 Rust。运行 `cargo build --release -p fusion-runtime` 构建新核心，再执行 `pwsh -NoProfile -File tools/package-fusion.ps1`；打包脚本默认把发行包放到源码仓库旁的 `releases`，以便运行核心在发行包内写入缓存。打包时默认从本机 `target/components`、既有 `releases` 或 `dist` 发行包中寻找完整的 DLSS、FSR、XeSS 组件与许可证；从固定版本的官方发布资产获取 Streamline 2.14.16、DittoSR 0.7.1 和 SDL3 3.4.22，校验 SHA-256，另外校验 Streamline DLL 签名，再将文件写入发行包清单。构建机可以缓存这些官方压缩包；最终用户无需下载。可用 `-ComponentsFrom <旧发行包目录>` 显式指定已有 DLSS、FSR、XeSS 来源。执行 `pwsh -NoProfile -File tools/test-launcher.ps1` 检查 EXE、自检、设置映射、旧脚本备用入口、完整组件和文件篡改检测。游戏运行仍需在真实游戏文件与目标硬件上验证。
