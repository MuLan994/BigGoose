# BigGoose 2.1 · Pre-release

**English** · [简体中文](https://github.com/MuLan994/BigGoose/blob/main/docs/release-v2.1.zh-CN.md)　|　[Changelog](https://github.com/MuLan994/BigGoose/blob/main/CHANGELOG.md)

**[Download the Windows x64 ZIP](https://github.com/MuLan994/BigGoose/releases/download/v2.1/BigGoose-v2.1-windows-x64.zip)** · [Quick start](https://github.com/MuLan994/BigGoose#quick-start) · [2.0 stable](https://github.com/MuLan994/BigGoose/releases/tag/v2.0) · [SHA-256](https://github.com/MuLan994/BigGoose/blob/main/docs/release-v2.1.md#sha-256)

> [!IMPORTANT]
> **Try 2.1 in a separate folder.** Close the game and launcher, back up your saves, then extract the whole ZIP. Run `Biggoose.exe` inside `BigGoose 2.1`. Check the source and date in **Import data**. Importing saves replaces matching folders. Keep 2.0 until you verify your progress.

## What's new

- **VRAM and storage**　Check estimated VRAM use before launch. If the estimate reaches the budget, review the suggested changes. **Previous settings** on Home restores the last graphics settings. Launch checks also cover free space on the system and user profile drives.
- **Lighting and reflections**　Missing constant buffers could leave one object's shader values active for the next draw. The runtime now supplies zeros for those missing inputs. Press **Ctrl + K** to find **Lighting stability**, **Reflection trails** or **Shoreline flicker**.
- **Frame generation**　On AMD, FSR checks input sizes and presents the first few frames without interpolation. **Fast motion** can pause interpolation during rapid movement or sustained turns. XeSS clears stale history after a missed frame.
- **Crash reports**　After a GPU error, Home can help you turn off frame generation or enable basic diagnostics. Before closing the launcher or starting another run, select **Performance → Export log**. Reports can include a matching device error and samples from the final 60 seconds. Check the TXT for personal information before [reporting an issue](https://github.com/MuLan994/BigGoose/issues/new/choose).

## Pipeline cache and testing

Windows now keeps separate driver caches for each GPU, driver version and PIX capture mode. Earlier unscoped caches stay on disk. Allow extra time and disk space for the first rebuild. Changing frame generation or Reflex alone now preserves the pipeline list for the same build.

In a local test with 201,512 history records, median indexing time fell from 1.285 to 0.899 seconds over three runs per configuration. The test measured in-memory indexing only. Total compilation time and game FPS remain unmeasured.

An RTX 3060 Ti passed the isolated D3D12 constant-buffer test. Object flicker on RTX 5060 Laptop and crashes after the intro on RX 6600 still need in-game verification.

The ZIP excludes game files. The launcher and runtime are unsigned.

## SHA-256

```text
8a20f8fb0911f525f520512345bac01b49edb450dd613cdae0647833b7455e9f  BigGoose-v2.1-windows-x64.zip
```
