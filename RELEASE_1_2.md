# BigGoose 1.2 · Windows x64

下载 `BigGoose-v1.2-windows-x64.zip`，解压后直接运行根目录的 `BigGoose.exe`。ZIP 根目录直接包含 EXE、`bin/` 和配置文件，不再多一层同名目录。发行包包含 DLSS、FSR、XeSS、Streamline、DittoSR 和可选 SDL3 组件；不包含游戏文件。更新时可把新包解压到新目录，存档仍在用户数据目录，管线缓存可用启动器迁移。

ZIP SHA-256：`3994119461BBD03943211F636F1D0055516DFB02BB7B019563E1B5441C61E23F`

## 更新内容

- 修复车内 Ctrl 返回被驾驶按键拦截：左 Ctrl 返回或收起手机，右 Ctrl 负责后仰，Backspace 仍可返回。
- 启动器限制为单实例；再次双击会唤起已有窗口。
- 修正 ZIP 结构，直接解压出启动器内容。
- 推荐设置按显卡与随包组件明确选用 DLSS、FSR 或 MVFG 2x；RTX 20/30 不再被推荐 NVIDIA DLSS 帧生成。6–10 GiB 显卡交由核心按当前 DXGI 显存预算调整流式加载上限，不用固定启动器数值覆盖它。XeSS 仍可手动选择。
- 纳入 1.1 发布后补充的管线编译内存不足与 NVIDIA 设备丢失诊断，前台说明处理步骤，故障排查页保留技术细节。

自动验证覆盖输入映射、推荐设置、双实例互斥与唤起、启动器界面、组件与包完整性。GPU 渲染改动没有根据其他项目的单机成绩直接合并；不同显卡和长时间游玩仍需实机验证。

---

# BigGoose 1.2 · Windows x64

Download `BigGoose-v1.2-windows-x64.zip` and run `BigGoose.exe` from the extracted root. The ZIP opens directly to the EXE, `bin/`, and configuration files, without another enclosing folder. The package includes DLSS, FSR, XeSS, Streamline, DittoSR, and optional SDL3 components. It contains no game files. Saves remain in the user's data directory; the launcher can migrate an existing pipeline cache.

ZIP SHA-256: `3994119461BBD03943211F636F1D0055516DFB02BB7B019563E1B5441C61E23F`

## Changes

- Fixed vehicle Ctrl back being swallowed by driving controls. Left Ctrl goes back or dismisses the phone; Right Ctrl leans back. Backspace remains available.
- Only one launcher instance runs per user session; opening it again restores the existing window.
- Fixed the release ZIP layout so its contents appear directly after extraction.
- Hardware recommendations select a concrete DLSS, FSR, or MVFG 2x generator according to the GPU and bundled components. RTX 20/30 cards are no longer recommended NVIDIA DLSS Frame Generation. On 6–10 GiB cards the runtime uses the live DXGI budget for texture streaming instead of a fixed launcher override. XeSS remains selectable manually.
- Includes post-1.1 diagnostics for pipeline compiler memory exhaustion and NVIDIA device removal, with practical steps in the launcher.

Automated checks cover input mapping, recommendations, single-instance handoff, UI, components, and package integrity. GPU changes from other projects were not copied on the strength of single-machine performance reports; varied hardware and long-session gameplay still need validation.
