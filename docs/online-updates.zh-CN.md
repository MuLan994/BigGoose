# BigGoose 联网更新

从 Windows x64 构建 **2.1.0.7** 起，启动器可直接检查、下载和安装 GitHub 正式版。当前 GitHub v2.1 旧包没有更新模块。第一次请把新版完整解压到可写的新目录，保留旧版，按需使用「数据迁移」。以后安装更新会沿用当前目录。

## 玩家操作

1. 完成首次启动核验，在左侧「工具」下选择「检查更新」（Updates）。也可按 Ctrl+K 搜索「更新」。
2. 确认版本号、更新说明和包大小，点击「下载更新」。下载时可以关闭弹窗，保持启动器运行。2.3.0.1 起，中断后再次下载会复用已经完成的分段。
3. 退出游戏，等扫描、迁移等任务结束，再点击「安装并重启」。更新助手会等待旧进程退出。新界面成功加载并完成确认后，才提交这次更新。

默认每天在启动器打开时检查一次。关闭「每天自动检查更新」后仍可手动检查。检查失败不阻塞游戏，下次自动重试至少间隔约一小时。启动器不会自动下载安装包。

从 2.1.0.8 开始，更新窗口使用与启动器相同的语言。在窗口内切换中文或英文会同步保存到启动器，无需重新联网。已是最新版时显示当前安装包自带的说明。发现新版时只显示与该包匹配的更新说明。缺失或校验失败时隐藏说明，已通过验证的更新依然可用。

| 遇到的情况 | 处理方式 |
|---|---|
| 没有新版本 | 继续使用当前版本。只有更高的四段构建号能触发更新 |
| GitHub 暂不可用 | 2.3.0.1 起可在「检查更新」内点「离线更新」，直接选择发布者提供的带签名清单的离线 ZIP |
| 提示手动升级 | 从[正式发布页](https://github.com/MuLan994/BigGoose/releases/latest)获取完整包，解压到新目录 |
| 文件被占用或修改 | 退出游戏和其他启动器窗口。保留修改过的文件，必要时在新目录安装 |
| 安装中断 | 保留 `.biggoose-update` 及备份，重新启动原目录中的 Biggoose.exe。若仍失败，请保留原目录，在新目录重新解压完整包 |

## 发版操作

构建前先编辑[启动器专用更新说明](../fusion-vodka/launcher/ui/update-notes.json)。中文写在 `zh`，英文写在 `en`。两项均须填写，每种语言最多 1,200 个字符。使用纯文本，换行写作 `\n`。启动器不会抓取或翻译 GitHub 正文。请在更改说明后重新构建，以便内置文案与发布附件一致。

在 Windows 上使用 PowerShell 7，进入仓库根目录。以下示例假设下一版的标签为 `v2.1.1`，并且已把 `fusion-vodka/launcher/Launcher.cs` 的 AssemblyFileVersion 设为 `2.1.1.0`。同时核对产品显示版本、界面文案、使用指南和所需运行组件。变更产品显示版本或内核构建号时，同步更新 `fusion-vodka/verify.ps1` 中对应的 ProductVersion 和内核版本断言。不要用旧标签覆盖已发布的包。

用未运行过的完整发行目录构建，保留默认的 `game_dir = .\Game`。准备好本版内核、着色器和所有随附组件后，再生成文件清单。若同时更新内核和着色器，按原构建流程先生成它们，并给 build-launcher.ps1 加上 `-UseBuiltRuntime`。

```powershell
$dist = 'D:\Build\BigGoose 2.1.1'
$assets = 'D:\Build\release-2.1.1'
& .\fusion-vodka\build-launcher.ps1 -Distribution $dist
& .\fusion-vodka\verify.ps1 -Destination $dist
& .\fusion-vodka\launcher\tests\UpdateChecks.ps1 -Distribution $dist -Online
& .\tools\release\Test-NewBigGooseUpdate.ps1
& .\tools\release\Test-InstalledBigGooseUpdate.ps1 -Distribution $dist
& .\tools\release\New-BigGooseUpdate.ps1 -Distribution $dist -OutputDirectory $assets -Tag v2.1.1 `
  -SigningKeyPath "$env:LOCALAPPDATA\BigGooseReleaseKeys\updates-v1.dpapi" `
  -PublicKeyPath .\fusion-vodka\launcher\UpdateKey.xml
```

最后一条命令只生成本地附件。输出目录请使用新的路径。若文件校验、版本号、密钥或目录检查失败，应先修正原因。不要手工编辑清单。

在 [GitHub Releases](https://github.com/MuLan994/BigGoose/releases) 新建与标签一致的草稿。先上传下面四个文件，检查名称、大小以及摘要后，再发布为最新正式版。玩家只需下载 ZIP，更新器会自行读取另外三个附件。

| 附件 | 用途 |
|---|---|
| `BigGoose-v2.1.1-windows-x64.zip` | 全量应用，顶层目录为 `BigGoose 2.1.1/` |
| `update.json` | 含构建号、最低客户端、平台、文件名、大小、SHA-256 及有效期 |
| `update.json.sig` | 清单的 RSA-3072 / SHA-256 签名 |
| `update-notes.json` | 发版工具生成的双语说明和签名，绑定标签、构建号与压缩包 SHA-256 |

请使用输出目录内已签名的说明附件。仓库中同名的原始文案只用于构建。保留了 2.1.0.7 的清单格式，该版本可以安装后续完整包。双语切换将在升级到 2.1.0.8 后生效。

发布后，从仍运行上一版的独立测试目录检查并安装正式更新。验证首次打开、个人设置、键位和存档目录。私有测试包不要上传到正式发布页。

## 密钥与验证

- 客户端使用 [GitHub 最新正式版接口](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)，不需要玩家登录或提供令牌。只允许固定仓库的 HTTPS 下载及受限的 GitHub 附件跳转。草稿及预发布版本不在更新范围。
- 清单默认有效期为 90 天。到期后仍停留在更旧版本的玩家需手动安装，或等待新的有效版本。临近过期时检查发版计划。
- 更新公钥嵌入启动器和更新助手。私钥在发布电脑上用 Windows [DPAPI CurrentUser](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.dataprotectionscope) 保护，保存在 `%LOCALAPPDATA%\BigGooseReleaseKeys\updates-v1.dpapi`。不要上传、打入 ZIP 或发送给玩家。换机前要规划可恢复的密钥备份，单独复制加密文件不能保证能在新机解密。日常发版不要重新初始化密钥。换钥时先用旧密钥发布嵌入新公钥的过渡版。旧密钥丢失时需要手动升级。
- 更新助手再次验签并验证压缩包和逐文件哈希。整包大小上限 1 GiB，解压上限 2 GiB。自动升级仅处理程序清单中的路径，跳过首次安装使用的默认配置。保留用户配置、键位、缓存、存档和日志。更新事务日志保存于安装目录的 `.biggoose-update`。
- 本地升级验收脚本使用临时密钥和独立安装目录，会启动测试用的真实界面。离线测试还覆盖新版提前退出后的回滚。均不启动游戏或向 GitHub 发布内容。
- 更新签名用于识别本项目的发行包。Windows 的发布者显示仍沿用原有状态。

## 2.3.0.1 的下载与离线分发

启动器从 GitHub Releases 下载公开文件，连接失败时可切换到同一资源的 GitHub API 入口。两条路径可能共用同一资源服务器。普通下载按 4 MiB 分段，最多并发 4 段。中断后再次下载相同版本即可续传。完成后会校验整个包，校验失败的缓存会被丢弃。网络不支持 Range 时，在线更新可回退到普通下载。

- 已检测到新版本时，「导入 ZIP」接受该版本原始 ZIP。清单和签名从更新检查获取。
- 无法获取清单时，「离线更新」接受一个 ZIP，根目录恰好包含原版发行 ZIP、update.json 和 update.json.sig。签名、版本、有效期、包大小和 SHA-256 仍会校验。只有覆盖文件的补丁要手工解压，不适用此入口。
- 制作离线包时保留正式版的原始文件。使用 `tools/release/New-BigGooseOffline.ps1 -Release <已签名的发行目录> -Destination <新的离线ZIP路径>`。不需要把密钥发给分发者。未签名的本地构建不能用作离线更新。
- 启动器不会自动下载或启用第三方模型和插件。DLSS 5 的「下载并开启」仅请求所选显卡的压缩模型片段，分别校验压缩数据和解压文件。可在「画面与性能 → DLSS 5」直接导入 NR v0.10.11 standalone ZIP 或匹配的 nvngx_dlssnr.dll。RTX 20、30、40 系使用实验性 openNR，需原生 Windows、610.88 或更新的驱动并开启超分，实际可用性由内核运行时确定。
- 「修改器与模组」可直接选择 ZIP 或单个 x64 ASI、DLL。插件及其同名 INI、JSON、TOML 放入 mods。脚本、安装器和任意目录结构不在导入范围内。已安装文件保留，重名插件会中止安装。启用的插件会在下一次启动时执行，只使用可信来源。

### 验证

在项目根目录运行 `fusion-vodka/launcher/tests/AddonChecks.ps1 -Distribution <干净的发行目录>`。参数 `-OfflineBundle` 追加离线包和伪造包测试，`-Online` 会实际下载两个模型、两个示例模组和更新包，但不会加载这些 DLL 或启动游戏。界面测试用 `node fusion-vodka/launcher/tests/addon-ui.cjs`，需要 playwright-core 和 Edge。