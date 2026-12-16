# 更新日志

[English](CHANGELOG.md) · **简体中文**　|　[使用说明](README.zh-CN.md) · [完整发行记录](https://github.com/MuLan994/BigGoose/releases) · [反馈问题](https://github.com/MuLan994/BigGoose/issues/new/choose)

以下日期按 GitHub 发布时间（UTC）记录。点击版本号可查看当时的安装说明、下载文件和完整变更。

## [2.0](https://github.com/MuLan994/BigGoose/releases/tag/v2.0) · 2026-12-15

**首次核验、数据迁移与游戏内设置**　[完整说明与校验值](docs/release-v2.0.zh-CN.md)

- **升级**　更换运行内核，需解压到新目录。保留旧版和备份，再从「数据迁移」导入。
- **新增**　首次启动会查找存档和管线记录。启动器支持设置搜索、独立按键映射和运行日志导出。
- **改进**　恢复 F10 即时设置。F9 区分基础与输出帧率，管线加载进度在游戏内显示。
- **优化**　帧生成和 Reflex 均明确关闭时，跳过 Streamline 初始化。
- **修复**　修正局部光源的阴影像素写入、切回窗口后的输入法干扰，以及作者主页按钮无响应的问题。

## [1.5](https://github.com/MuLan994/BigGoose/releases/tag/v1.5) · 2026-12-11

- 调整 NVIDIA 着色器的绘制常量读取，改善局部发黑和闪烁。受影响的管线需要重新编译。
- 调整 8 GiB 显卡的纹理预算与推荐设置，增加显存诊断，减少轻微摇杆漂移引起的输入切换。

## [1.4](https://github.com/MuLan994/BigGoose/releases/tag/v1.4) · 2026-12-11

- 增加 GPU 长时间等待和设备丢失诊断，修正资源映射与复制队列的执行顺序。
- 调整 6–8 GiB 显卡的纹理预算，首次管线编译按内存余量限制并发。

## [1.3](https://github.com/MuLan994/BigGoose/releases/tag/v1.3) · 2026-12-11

- 新增跳过片头选项和键鼠、手柄图标选择。修复自动切换输入方式后返回键偶尔失效的问题。

## [1.2](https://github.com/MuLan994/BigGoose/releases/tag/v1.2) · 2026-12-10

- 再次打开启动器时唤起已有窗口。修正返回键冲突，并按显卡与随包组件调整推荐设置。

## [1.1](https://github.com/MuLan994/BigGoose/releases/tag/v1.1) · 2026-12-10

- 增加启动失败和异常退出提示、文件校验与故障排查说明。常用动作支持直接录入按键和单项恢复默认值。

## [1.0](https://github.com/MuLan994/BigGoose/releases/tag/v1.0) · 2026-12-10

- 首个正式版本，提供中英文启动器、硬件检测与推荐设置、文件核验、管线缓存和存档导入。
