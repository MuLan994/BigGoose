# BigGoose 2.5.2 · Windows x64

[启动器](https://github.com/MuLan994/BigGoose/releases/download/v2.5.2/BigGoose-v2.5.2-windows-x64.zip) · [可选模组包（沿用 2.5.1）](https://github.com/MuLan994/BigGoose/releases/download/v2.5.1/BigGoose-v2.5.1-mods.zip) · [离线更新包](https://github.com/MuLan994/BigGoose/releases/download/v2.5.2/BigGoose-v2.5.2-offline.zip) · [Gitee](https://gitee.com/bigger-goose/BigGoose/releases/tag/v2.5.2)

- 合并启动、窗口恢复时重叠的状态查询，减少重复读取配置。启动前仍会完整检查文件。
- 减少 GPU 完成一批任务后合并写回范围、检查空队列的 CPU 开销。精简 F9 在数字相同时复用上次显示，保留详细统计。
- 修正渲染管线加载条显示旧版本的问题。更新后首次启动可能需要重新预编译，既有缓存可以保留。

新用户解压启动器并运行 Biggoose.exe。已有启动器的用户请退出游戏，在「检查更新」中联网更新或导入完整的离线更新 ZIP。模组包没有变化，已装用户无需重新下载。可在「模组」页在线安装或导入原 ZIP。

从 2.5.1 起，Windows 地区为中国大陆时优先使用 Gitee，其他地区优先使用 GitHub。可手动切换线路，失败时自动换源。2.5 及更早版本首次联网升级仍通过 GitHub。

启动器会自动合并 Gitee 分卷。手动下载时，把同一版本的 .001 到 .004 放在一起，用 7-Zip 从 .001 合并还原完整 ZIP，并核对下方摘要。单个分卷不能用于离线升级。

更新器验证清单签名及完整 ZIP 的 SHA-256。模组由启动器内置摘要校验。程序未做 Windows 代码签名。

## SHA-256

~~~text
c157811537dffa8954ceca6459d2de61995b4c86fcebde5b50d41589f6b6b570  BigGoose-v2.5.2-windows-x64.zip
e65bc0205a327161f047dbe93a28ba3d293e33caaf93508e6bab22197dd8af23  BigGoose-v2.5.1-mods.zip
8ad6698ab870e703bd61e9bc1f436ab92e904fc3533d764b92977f860b7c4602  BigGoose-v2.5.2-offline.zip
~~~
