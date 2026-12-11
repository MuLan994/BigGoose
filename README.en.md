# BigGoose

[简体中文](README.md) · **English**

BigGoose is a Windows launcher and integrated runtime for a GTA VI PC port. Graphics, frame generation, input, cache migration, and troubleshooting live in an external interface. The game runs through the packaged `bin/fusion-runtime.exe`. This runtime integrates and adapts open-source code; it does not launch a separate `larp.exe` in the background.

> [Download the full package](https://github.com/MuLan994/BigGoose/releases/tag/v1.5) · [Report an issue](https://github.com/MuLan994/BigGoose/issues) · [Detailed launcher guide (Chinese)](launcher/README.md)
>
> Neither this repository nor the release package contains game files. Users must provide their own game directory. This project is not affiliated with or endorsed by the game's developer or publisher.

## Documentation hub

| Topic | Start here |
| --- | --- |
| Install, update, and verify | [Five-step quick start](#five-step-quick-start), [Updates and data locations](#updates-and-data-locations) |
| Graphics, controls, saves, and advanced options | [Features](#features-and-limits), [detailed launcher guide (Chinese)](launcher/README.md) |
| Crashes, black screens, and component messages | [Fast self-diagnosis](#fast-self-diagnosis), [reporting issues](#reporting-issues) |
| Development and upstream decisions | [Build](#building-from-source), [environment variables](docs/environment-variables.md), [five-project core review (Chinese)](docs/five-upstream-review-2026-12-11.md) |

## Download and requirements

The current public build is **[v1.5](https://github.com/MuLan994/BigGoose/releases/tag/v1.5)**. Download the complete `BigGoose-v1.5-windows-x64.zip`. Its stable `BigGoose/` folder contains `BigGoose.exe` and `bin`. No separate LARP or other launcher package is needed. The release page lists the ZIP SHA-256.

### What's new in 1.5

- Changed how NVIDIA graphics shaders read per-draw constants to address locally black models, faces, and floors. Affected pipelines will compile once again; the visual result still needs verification on affected PCs.
- On 8 GiB cards, the automatic streaming floor rises from about 2400 MiB to 2500 MiB when the live VRAM budget allows it. Recommended texture detail drops one level. This targets heavy streaming refusals associated with stalled maps, menus, and save screens. Save submission now logs its duration and result to distinguish disk writes from UI stalls on a future report.
- Automatic input ignores small stick drift during keyboard/controller handoff. Controller-only mode with automatic icons detects PlayStation pads; users can still lock an icon style.
- Troubleshooting covers low native FPS, ignored streaming budgets, and refused resource loads. It no longer reports zero refusals as a problem or mistakes a nonfatal NVIDIA updater error for failed frame generation.
- Core and launcher tests and package verification passed. A player experiencing a persistent black screen while saving should retest this build. Keep the existing `cache/` and saves when updating.

### What's new in 1.4

- GPU waits now check for device removal and wait failures and report long waits. Geometry tile mappings are ordered after pending copy-queue writes to reduce resource races on AMD.
- Card-memory placement is reserved atomically. The automatic stream budget on 6–8 GiB cards has a process-budget-limited floor to reduce missing world assets caused by an excessively low budget.
- Bulk pipeline compilation monitors both physical and committed memory. The default worker cap on 32 GiB PCs is eight, with additional throttling under low memory headroom.
- A nonfatal Streamline low-VRAM warning no longer makes BigGoose discard valid DLSS Frame Generation state.
- Shader translation and replacement shaders are unchanged. Keep the existing `cache/` when upgrading. The in-game effects still require validation on AMD and 6 GiB GPUs. See the [five-project core review](docs/five-upstream-review-2026-12-11.md).

### What's new in 1.3

- Added Baidu Netdisk and Quark Drive links for game files on Home; the Baidu button shows the extraction code.
- Added Skip intro beside Launch and a choice of Xbox, PlayStation, or keyboard prompts. The default follows the selected input mode.
- Kept Left Ctrl and Backspace return/phone-close available during the brief controller handoff in automatic input mode; Right Ctrl still leans back in vehicles.
- The ZIP filename remains versioned, while its installation folder is always `BigGoose/`; merging an update preserves the adjacent `cache/` pipeline cache.

### What's new in 1.2

- Fixed vehicle Left Ctrl back and phone dismissal. Right Ctrl keeps the backward lean action; Backspace still goes back.
- Only one launcher instance runs per user session. Launching it again brings the existing window forward.
- Release ZIP contents were placed directly at the archive root.
- Hardware recommendations now choose a concrete frame generator: DLSS on supported RTX 40/50 cards, otherwise FSR or built-in MVFG according to bundled components. Under 10 GiB of VRAM, the runtime adjusts the streaming budget from the live card budget. XeSS remains a manual option.
- Troubleshooting now gives clearer steps for pipeline compilation memory exhaustion and NVIDIA device removal.

### What's new in 1.1

- Plain-language failure prompts now lead to detailed causes, log evidence, and recovery steps in Troubleshooting. When an NVIDIA 512 MiB shader heap warning accompanies an actual device-loss crash, the guide points to the built-in 2048 MiB action; the warning alone does not prove the cause.
- Click a key field and press a key to bind it. A changed binding shows its own Restore default button and stays in sync with the advanced `controls.ini` editor.
- The runtime fixes PE TLS directories with zero VirtualSize and reduces GPU texture-upload retirement bookkeeping. Frame-rate gains have not been measured across devices.

You need Windows 10 1909 or newer, or Windows 11 (x64), and a GPU with the required D3D12 capabilities. The launcher checks DXR, SV_Barycentrics, and mesh shaders. Lowering graphics settings cannot add missing hardware features. The bundled `BigGoose.exe` includes its .NET runtime: **end users do not need Rust, the .NET SDK, or PowerShell 7**. Actual behavior depends on the GPU, driver, and game scene.

## Five-step quick start

1. Download the full ZIP and extract it to a **writable** folder. Merge its `BigGoose/` folder with the existing installation to retain `cache/`; do not delete the old folder first. Windows “Extract All” defaults to an additional folder named after the ZIP, so choose the parent of your existing `BigGoose/` folder as the extraction destination, or merge the archive's inner `BigGoose/` folder manually. Do not run it from an archive preview or copy only the EXE.
2. Open `BigGoose.exe` in the extracted root. On first launch it checks hardware and existing caches. It asks before copying a cache found in an old LARP directory.
3. On **Home / Launch**, select your own game folder containing `game_scarlett_master.exe`. Use **Check game files** to see missing or empty files.
4. Review and optionally apply the recommended settings. Confirm the upscaler and frame-generation choices under **Graphics & Performance**. Choices save immediately. The first run, or a driver change, may require pipeline preparation.
5. Select **Launch game**. The runtime console stays in the background and BigGoose hides; it reappears after the game exits. The in-game F10 settings menu is disabled. Restart the game after changing settings.

The game's layout manifest has no file hashes. The file check can only verify that listed paths exist and are nonempty; it **cannot prove that file contents are intact**. BigGoose does not download or repair game files.

## Features and limits

| Feature | What BigGoose currently does | Limit |
| --- | --- | --- |
| External UI | Simplified Chinese, English, or system language; left navigation; choices save on selection | Changing UI language reopens the launcher |
| Recommended settings | Uses VRAM, RAM, CPU threads, screen size, and bundled components for Series profile, resolution, native frame cap, textures, streaming budget, upscaling, and frame generation | A starting point, not a guarantee of frame time or stability |
| Upscaling and frame generation | Bundles DLSS, FSR, and XeSS components; FSR FG requests 2x, MVFG up to 6x, XeSS FG up to 4x; DLSS FG can use the NGX or Streamline path | Requested multipliers are not measured output; bundled DittoSR 0.7.1 is used for upscaling only |
| Input | Direct W/A/S/D and common action bindings; advanced `controls.ini`; optional SDL3 gamepad backend | SDL3 is off by default; keyboard/mouse, XInput, and native PlayStation HID do not require it |
| Migration | Import old LARP pipeline caches and saves; detect old BigGoose caches | Old LARP cache is copied only after confirmation; ordinary pipeline import makes no automatic backup |
| Diagnostics | Game-file check, package hash verification, log bundle, GPU capability check, DRED, NVIDIA shader-heap tools | An exit code provides a clue, not proof of a root cause |
| Optional trainer | WorldSmith core is built in and explicitly enabled under Tools | Off by default, intended for single-player; menus needing omitted static data may be empty |

NVIDIA DLSS **upscaling** and NVIDIA DLSS **frame generation** are different features. RTX 30 cards can use DLSS upscaling but do not support NVIDIA DLSS FG. FSR or MVFG may be tested according to the run log and actual image. AMD owners can start with FSR. Bundled DLLs do not imply that a driver successfully initialized a feature. Start frame-generation tests at 2x and inspect native frame time, ghosting, and UI artifacts. The `F9` metrics and run log are more useful than a displayed frame count alone.

Raising a native frame cap does not increase hardware throughput. Frame generation does not replace native frame rate. If the GPU is consistently saturated, compare lower upscaling quality in the same scene; reduce textures when VRAM approaches its budget. If GPU use is low but CPU preparation time is high, reducing resolution may not help. Change one option at a time and compare frame times in the same scene. There are no complete same-hardware BigGoose versus upstream A/B results yet.

## Updates and data locations

Keep the complete folder layout: `BigGoose.exe` at the root, plus `bin/fusion-runtime.exe`, `bin/shader-replace`, `bin/D3D12`, and component folders. When moving or updating the package, move its root `cache` folder too if you want to keep compiled pipelines. If the new location has no cache, the launcher looks for an older BigGoose cache. It copies an old LARP cache only after confirmation and leaves the original intact.

| Data | Default location |
| --- | --- |
| Pipeline, shader, and DirectStorage cache | `cache` beside the launcher |
| Saves and game settings | `%LOCALAPPDATA%\FusionLarp\data\<title ID>` |
| Launcher UI settings | `%LOCALAPPDATA%\FusionLarp\launcher-settings.json` |
| Run logs | `%LOCALAPPDATA%\FusionLarp\logs\run-*.log` |

Old LARP save import copies `saves` and `storage`, not old graphics settings. Existing destination saves are backed up first; exit the game before importing. Ordinary pipeline-cache import does not make an extra backup. Only the explicit **Back up and rebuild local cache** action does. Changes to the GPU, driver, or shader source can require some pipelines to compile again.

## Fast self-diagnosis

| Symptom or log line | First step |
| --- | --- |
| Launch disabled / missing game files | Check the selected game folder and run the Home file check. The launcher cannot repair game files. |
| Exit code `78` / missing GPU capability | Select a compatible discrete GPU, update its driver, and run the D3D12 check in Troubleshooting. Lower settings cannot add missing hardware capability. |
| `0x887A0005` or `0x887A0006` / device lost | Keep DRED and the full run log. Retry the same scene with frame generation off. If the log shows low Windows commit headroom, check the page file and other apps. For an NVIDIA 512 MiB shader-heap warning, check the value in Troubleshooting. The code alone does not identify the cause. |
| DLSS FG unavailable / `nvngx_dlssg.dll` message | Check GPU generation, driver, and the current log. RTX 30 does not support NVIDIA DLSS FG; consider an FSR or MVFG test. |
| Ghosting, frame-time spikes, or underwater black screen | Record the scene and settings. Disable frame generation first, then compare upscalers or quality one change at a time. Keep logs from both runs. Optional-component messages are not automatically the cause. |
| Long first run / missing models | Allow pipeline preparation to finish. Check for `shader: does not translate` or dropped draws and keep the shader hash. |
| Recompilation after cache import | Cache identity depends on GPU, driver, pipeline, and shader. A 100% hit rate is not guaranteed; Tools can search or explicitly rebuild local caches. |

Troubleshooting matches `run-*.log` to the game's process and explains common failures. Before sharing a log bundle, review it for personal paths or other information you do not want to publish.

## Reporting issues

Open a [GitHub issue](https://github.com/MuLan994/BigGoose/issues) with: BigGoose version, GPU and driver, Windows version, resolution, upscaling and frame-generation settings, the scene, and that run's `run-*.log`. If reproducible, include same-scene logs with frame generation off and on; screenshots help for image defects. Do not upload game files or saves. An exit number without a run log is usually insufficient to diagnose a GPU failure.

## Building from source

Developers need Windows, Rust, the .NET 9 SDK, and PowerShell 7. Packaging first looks for complete local DLSS/FSR/XeSS components and licenses, then obtains and verifies pinned Streamline, DittoSR, SDL3, and DirectX 12 Agility SDK packages. A first build may need network access. The source repository does not store these prebuilt DLLs.

```powershell
cargo build --release -p fusion-runtime
pwsh -NoProfile -File tools/test-launcher.ps1
```

The test script builds the EXE and full release folder and checks launch arguments, UI construction, components, file hashes, and tamper detection. You can also run `pwsh -NoProfile -File tools/package-fusion.ps1` separately. Automated tests do not replace game testing across GPUs. See the [detailed launcher guide (Chinese)](launcher/README.md) and [environment variable reference](docs/environment-variables.md).

## Origins and licenses

BigGoose uses and adapts the open-source foundation from [LarpCity](https://github.com/larpcity/larp); its original README is preserved in the [upstream archive](docs/UPSTREAM_LARPCITY_README.md). The project also reviewed [larp-amd](https://github.com/iceboerg00/larp-amd), [Victory Bogdy](https://github.com/ByBogdy/victory-bogdy), and [MiniXS](https://github.com/Androtim/MiniXS). **Review does not mean every change from those projects was imported**; see the [review record](UPSTREAM_2026_12_REVIEW.md). The optional WorldSmith integration is credited in the package's `licenses/WorldSmith-NOTICE.md`.

Repository source is released under [GPL-3.0](LICENSE). Bundled third-party components have their own licenses and notices in their component folders or `licenses`. Read those terms before using or redistributing the package. BigGoose is not an official release of any upstream project.
