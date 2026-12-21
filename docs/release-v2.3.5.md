# BigGoose 2.3.5

[English](release-v2.3.5.md) · [简体中文](release-v2.3.5.zh-CN.md)

**[Download for Windows x64](https://github.com/MuLan994/BigGoose/releases/download/v2.3.5/BigGoose-v2.3.5-windows-x64.zip)** · 339.9 MiB · 2.3.5.0

- Pipeline history now loads in batches to reduce temporary memory use at startup. Complete records remain usable if the last write was interrupted.
- Cache imports keep full SHA-256 digests in a compact form to reduce allocations while checking for duplicate records.
- Keep your 2.3.4 cache. This update preserves graphics settings, frame generation, GPU compatibility policies and saves.

From 2.2 through 2.3.4, open **Tools → Updates**, download, close the game and choose **Install and restart**. From 2.1 or earlier, back up your saves and extract the ZIP into a new folder.

**Local verification**　On one 119.7 MiB history file, median peak working set fell from 163.5 to 44.8 MiB across seven runs per standalone reader after warmup. We checked order, shader IDs and graphics state for all 203,400 records. This measures history loading only. Gameplay FPS and total system memory were not measured.

1,573 GPU unit tests and five cache compatibility tests passed. The 2.3.4 updater installed and restarted the release in an isolated folder. File hashes, settings and test saves were verified.

### SHA-256

`bc2a443e54f8973a0828271c68fe03d60b144fa95e4811136296faf30d5ac0aa`
