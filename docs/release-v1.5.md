# BigGoose 1.5

完整包：`BigGoose-v1.5-windows-x64.zip`。解压后的目录仍叫 `BigGoose/`；升级时合并到旧目录，保留 `cache/` 和用户存档。包内不包含游戏文件。

## 相对 1.4 的更新

- 调整 NVIDIA 着色器读取绘制常量的方式，针对人物面部、模型或地面局部发黑、闪烁。首次运行会重新编译受影响的管线。
- 8 GiB 显卡在实时显存预算允许时，把自动纹理流预算下限从约 2400 MiB 提高到 2500 MiB；推荐设置将纹理细节降低一级，以减少资源加载被拒绝后地图、菜单和保存界面卡住的风险。
- 存档提交记录耗时和结果。故障排查增加低原生帧率、无效流预算和纹理流被拒绝时的操作建议，并修正零次拒绝的误报。
- 自动输入忽略轻微摇杆漂移，减少键盘与手柄争用；“仅手柄＋自动图标”在启动时识别 PlayStation 手柄，图标也可手动固定。
- 修正 NVIDIA 驱动更新器的非致命报错被误认为帧生成失败的诊断。

**验证范围：**着色器 62 项、输入与存档模块 316 项测试通过；启动器自检、Release 构建和发行包校验通过。保存时持续黑屏在报告问题的电脑上仍需复测，不能仅凭自动测试断言已根治。

## English

The complete archive is `BigGoose-v1.5-windows-x64.zip` and extracts to the stable `BigGoose/` folder. Merge it into the old folder to retain `cache/` and saves. Game files are not included.

- Changed NVIDIA graphics shaders' per-draw constant access to address locally black or flickering faces, models, and floors. Affected pipelines will compile once again.
- On 8 GiB cards, the automatic texture-streaming floor rises from about 2400 to 2500 MiB when the live VRAM budget allows it. The recommended texture detail drops one level to reduce stalled map, menu, and save screens associated with streaming refusals.
- Save submissions log their duration and result. Troubleshooting now explains low native FPS, ignored streaming budgets, and refused loads, without flagging zero refusals.
- Automatic input ignores small stick drift; controller-only mode detects PlayStation button icons at launch, with a manual icon lock still available.
- A nonfatal NVIDIA driver-updater error no longer masks successful frame generation in diagnostics.

Shader, input and save-module tests, launcher self-test, Release build, and package verification passed. Persistent black screens while saving still require a retest on the affected PC.
