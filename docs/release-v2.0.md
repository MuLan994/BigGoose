# BigGoose 2.0

**English** · [简体中文](https://github.com/MuLan994/BigGoose/blob/main/docs/release-v2.0.zh-CN.md)　|　[Changelog](https://github.com/MuLan994/BigGoose/blob/main/CHANGELOG.md)

**[Download for Windows x64 · 337.0 MiB](https://github.com/MuLan994/BigGoose/releases/download/v2.0/BigGoose-v2.0-windows-x64.zip)** · [Quick start](https://github.com/MuLan994/BigGoose#quick-start) · [Report an issue](https://github.com/MuLan994/BigGoose/issues/new/choose) · [SHA-256](https://github.com/MuLan994/BigGoose/blob/main/docs/release-v2.0.md#sha-256)

<a id="english"></a>

> [!IMPORTANT]
> **Upgrading from 1.5? Extract 2.0 to a new folder.** The runtime and file layout have changed. Keep the old installation and a backup of your saves until you verify that 2.0 can load them.

## What's new

- **First launch.** Choose your language and installation folder. BigGoose checks files, hardware, graphics components and write access while looking for existing saves and pipeline caches. Wait for the checks to finish. Importing is optional.
- **In-game settings.** Press `F10` for options that take effect immediately. `F9` shows base FPS and output FPS separately so you can see the effect of frame generation.
- **Pipeline loading.** Smart compilation uses draw history by default. The in-game progress bar tracks the current batch. Full compilation, on-demand compilation and prefetch options are also available.
- **Controls and search.** The classic layout is still available. Search by action or key and record secondary bindings and mouse buttons. Press `Ctrl` + `K` to find launcher settings and tools.
- **Logs and performance.** Filter by source or issue, search entries and export a TXT file. The performance view shows frame times, VRAM usage and compilation progress.

## Performance and fixes

- Startup skips Streamline initialization when both frame generation and Reflex are explicitly locked off. Automatic and enabled settings keep the existing startup path.
- Corrected duplicate and missing pixel writes in local light shadows. All 4,096 synthetic test pixels matched on an RTX 3060 Ti. Clothing and vehicle shadows still need in-game verification.
- The game window suppresses IME candidates when you switch back to the window or change input language.
- Douyin and Bilibili buttons now use the default browser and offer a copy link action. The log folder remains accessible during play.

## Upgrade and compatibility

1. Exit the game. Back up `%LOCALAPPDATA%\FusionLarp\data` and the old `cache` folder.
2. Extract the complete ZIP to a new writable folder and run `Biggoose.exe`. After the checks finish, verify the source and date in **Import data**.
3. **Importing saves replaces matching folders. Progress cannot be merged.** Backups go to `migration-backups`. Compatible pipeline records can merge, but some pipelines may still require compilation.

This release uses Vodka 0.7.5 and retains MVFG and WorldSmith. It adds XeSS upscaling and optional MFG and INT8 extensions. DittoSR is no longer bundled. Extensions and the trainer are off by default. Available features depend on your GPU and driver.

Game files are excluded. The launcher and runtime are unsigned, so Windows may show an unknown publisher warning. To [report an issue](https://github.com/MuLan994/BigGoose/issues/new/choose), choose **Export log** in **Performance** or **Launch checks** before the next launch. Review the TXT file for personal information before sharing it.

## SHA-256

```text
dadc9f6187474f6a70c55d2eb177286f2b5df4dd8c7430a9ae4028261356cdbb  BigGoose-v2.0-windows-x64.zip
```
