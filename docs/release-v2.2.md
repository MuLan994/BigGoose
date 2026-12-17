# BigGoose 2.2

**English** · [简体中文](https://github.com/MuLan994/BigGoose/blob/v2.2/docs/release-v2.2.zh-CN.md)　|　Windows x64 · Build `2.2.0.0` · Vodka 0.7.7 / LARP

**[Download BigGoose 2.2](https://github.com/MuLan994/BigGoose/releases/download/v2.2/BigGoose-v2.2-windows-x64.zip)** · [Quick start](https://github.com/MuLan994/BigGoose#quick-start) · [Changelog](https://github.com/MuLan994/BigGoose/blob/v2.2/CHANGELOG.md) · [Previous release](https://github.com/MuLan994/BigGoose/releases/tag/v2.1)

## Installing or upgrading

The public 2.1 release needs a **manual download**. Choose `BigGoose-v2.2-windows-x64.zip` under Assets. The ZIP includes the launcher, runtime and graphics libraries. Supply your own compatible game installation.

1. Close the launcher and game. Back up your saves and keep the old folder.
2. Extract the full ZIP to a writable location. Open `BigGoose 2.2\Biggoose.exe`. Choose a language, then the folder containing the game's main `.exe` file.
3. Wait for the checks and scan to finish. In **Import data**, check the source and date. Importing saves replaces matching folders. Compatible pipeline records can be merged. Some pipelines may need to compile again.

For future releases, open **Updates**. Daily checks are optional. Download and install when ready. The launcher verifies the signed manifest and package hash. Close the game before selecting **Install and restart**.

## What to try

- **Keep a working configuration.** In **Graphics → My profiles**, save and name a snapshot before changing settings. Keep up to 50. Preview shared graphics presets before applying them. **Restore defaults** preserves your language, game folder, saves, bindings and caches.
- **Try GooseFG 2×.** Select **GooseFG (Preview)** as the frame generator and set frame generation to 2×. Press **F9** to compare base FPS, output FPS and 1% low in the same scene. Check fast turns for ghosting.
- **Reduce memory pressure.** Low RAM mode limits compilation and prefetch. First launches may take longer. If VRAM estimates remain above budget after applying recommendations, review texture detail and output resolution.
- **Report a problem.** Press **Ctrl + F12** when you see a hitch or rendering issue. Open **Performance → Export log** before starting a new run. **Log + screenshot** lets you select a PNG or JPEG and save the report and image to a local ZIP. Redact personal details in the image yourself. The launcher does not upload it.

## Runtime and test coverage

The CPU scheduler skips repeated split planning when similar batches cannot be divided. It periodically tries again and preserves submission order. The shader translation cache now uses 32 indexed shards and checks older files before reuse. GPU wait diagnostics record the queue and fence values.

In a local test of the code carried over from bg14, 4,096 simulated translations totaling 64 MiB occupied 64 files instead of 4,096. Median time to reopen and read the data fell from 337 ms to 56 ms across three runs per method. These results measure cache I/O only. Game FPS and total pipeline compilation time remain unmeasured.

An isolated DLSS upscaling and GooseFG test ran for 240 frames. Radeon configuration checks used simulated inputs. Full gameplay, AMD hardware and Linux/Proton testing remain pending. Reports of a white scene with a visible HUD and intermittent crashes still need reproduction.

## SHA-256

The launcher and runtime lack a Windows publisher signature. To verify your download, run `Get-FileHash .\BigGoose-v2.2-windows-x64.zip -Algorithm SHA256` in PowerShell and compare the result below.

```text
9e309e97fa26bac2eeb239ccd68d920f9f4390b9e66068d6ebd711237d9d58e7  BigGoose-v2.2-windows-x64.zip
```
