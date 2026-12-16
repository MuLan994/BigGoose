# BigGoose

**English** · [简体中文](README.zh-CN.md)　|　[Changelog](CHANGELOG.md) · [Troubleshooting](#troubleshooting) · [Report an issue](https://github.com/MuLan994/BigGoose/issues/new/choose)

BigGoose is a Windows x64 desktop launcher and compatibility runtime. On first launch it checks your hardware and components, then looks for existing saves and pipeline caches. In game, press **F9** to check performance or **F10** to adjust settings that take effect immediately.

**[Download BigGoose 2.1 for Windows x64](https://github.com/MuLan994/BigGoose/releases/download/v2.1/BigGoose-v2.1-windows-x64.zip)** · [Release notes and SHA-256](docs/release-v2.1.md) · [All releases](https://github.com/MuLan994/BigGoose/releases)

**What's new in 2.1**　Choose **Series S** or **Series X** on Home and check estimated VRAM use before launch. The launcher remembers whether you enabled WorldSmith. The FPS overlay starts hidden unless you've chosen a display mode.

> [!IMPORTANT]
> **Extract 2.1 to a new folder.** Keep the old installation and back up your saves. The first run can take longer while the driver rebuilds pipelines for your GPU. Leave the old cache in place. [Migration steps](#migration)

<a id="快速启动"></a>

## Quick start

1. **Extract the complete ZIP** to a writable folder. Keep `Biggoose.exe`, `vodka.exe` and all subfolders together.
2. **Run `Biggoose.exe`.** Choose your language and select the installation folder that directly contains the main executable. Wait for the file checks and data search to finish.
3. **Choose what to import.** Check the source and date first. If you have nothing to import, continue to Home.
4. **Launch with the defaults.** Wait for the pipeline progress bar at the bottom of the screen to finish. Initial compilation may take some time.

<a id="运行要求"></a>

### Requirements

| Component | Requirement |
| --- | --- |
| System and CPU | Windows x64 and an x86-64-v3 CPU with AVX2 |
| GPU and driver | Direct3D 12 feature level 12_0 or higher, Shader Model 6.6 and Enhanced Barriers |
| Desktop interface | Microsoft Edge WebView2 Runtime |
| Local files | Supply a compatible game installation. The ZIP includes the runtime, default bindings, shaders and graphics libraries. Game files are excluded. |

If the NVIDIA check reports an insufficient shader heap, choose **1024 MiB or higher**. Changing this driver setting requires administrator approval.

<a id="常用操作"></a>

## Controls and settings

| Where | What you can do |
| --- | --- |
| `Ctrl` + `K` | Search the launcher for settings and tools |
| Home banner | Choose Series S (default) or Series X. Series X has a higher estimated VRAM requirement |
| Graphics | Select upscaling, frame generator and multiplier separately. Changes save automatically. Restart-only settings apply on the next launch |
| Key bindings | Search by action or key and record primary, secondary or mouse bindings |
| `F9` | Cycle through compact, detailed and hidden views. The overlay starts hidden by default. You can choose a startup mode in Graphics |
| `F10` | Adjust settings that take effect in game |
| `F4` | Open WorldSmith in offline single-player sessions. Back up your saves before enabling it in Trainer. The trainer is off by default and stays enabled across launches until you switch it off |

The defaults are **1920 × 1080, FSR Balanced, a 30 FPS base cap and frame generation off**. Performance depends on hardware, drivers and scene complexity. To compare settings, change one option at a time and check base FPS and frame time in the same scene.

<a id="migration"></a>
<a id="从-15-迁移"></a>

<a id="migrating-from-15"></a>

## Migrating from 2.0 or 1.5

1. Close the game and launcher. Back up `data` and `cache` from 2.0. For 1.5, back up `%LOCALAPPDATA%\FusionLarp\data` and the old installation's `cache` folder.
2. Extract the whole ZIP and run `Biggoose.exe` in the new `BigGoose 2.1` folder. In **Import data**, check the source and date. BigGoose looks for BigGoose, LARP, Fusion and Vodka folders. You can also choose one manually.
3. Select saves and pipelines separately. **Importing saves replaces the corresponding folders. Progress cannot be merged.** Compatible pipeline records can be merged and deduplicated. Some pipelines may still require compilation.

In 2.1, `data` holds saves and settings, `cache` holds pipeline data and `migration-backups` holds backups made before import. Graphics settings are in `config/fusion.ini`. The default bindings path is `bindings.ini`.

<a id="常见问题"></a>

## Troubleshooting

**Why does Windows show “Unknown publisher”?**

The launcher and runtime are unsigned. Compare the ZIP's SHA-256 with the published checksum for [2.1](docs/release-v2.1.md#sha-256) or [2.0](docs/release-v2.0.md#sha-256). Optional MFG and INT8 extensions are disabled by default. MFG 1.7.3 is unsigned and INT8 includes self-signed components.

**Why are pipelines compiling after an import?**

Smart compilation uses imported draw history. On Windows, 2.1 separates compiled driver data by GPU, driver version and PIX capture mode. An upgrade or driver change can trigger a rebuild and use extra disk space. Compare first launches and repeat launches separately.

**What if individual objects flicker?**

Turn off **Frame generation** and leave upscaling unchanged. If flicker persists, press **Ctrl + K**, search for **flickering objects** and select **Lighting stability → Serial**. Restart the game. Serial can reduce FPS. Repeat the test in the same scene across several launches since the affected object may change.

**How do I report a crash, stutter or rendering issue?**

**Keep the launcher open** and select **Export log** in **Performance** or **Launch checks** before starting another run. If Home reports a GPU error, you can enable basic diagnostics for the next run and export a second report. Review the TXT for personal information. Include reproduction steps, GPU, driver, graphics settings and cache source in your [report](https://github.com/MuLan994/BigGoose/issues/new/choose). If the launcher will not open, include the error text or a screenshot. Keep game files, saves and caches private.

<details>
<summary>Building and verifying the launcher</summary>

Use a short checkout path, PowerShell 7, Rust for Windows MSVC, Visual Studio C++ build tools, a Windows SDK with DXC and Windows.winmd, .NET Framework and Node.js. Point `$dist` to an unused copy of the extracted release for its WebView2 assemblies, graphics libraries and artwork.

```powershell
$dist = (Resolve-Path -LiteralPath '../BigGoose 2.1').Path
./fusion-vodka/build.ps1
./fusion-vodka/build-launcher.ps1 -Distribution $dist -UseBuiltRuntime
./fusion-vodka/verify.ps1 -Destination $dist
```

To reproduce the shader hashes, set `$env:DXC` to the x64 `dxc.exe` from Windows SDK 10.0.26100.8249 (1.8.2502.11) before the first build. [CI](.github/workflows/ci.yml) lists the compiler and DLL hashes. In `fusion-vodka/upstream`, run `cargo test --locked -p larp-gpu --test game_ime` to verify IME isolation.

[Runtime build instructions](BUILD.txt) · [Launcher source](fusion-vodka/launcher) · [Contributing](CONTRIBUTING.md)

</details>

<a id="项目与许可"></a>

## Credits and licenses

BigGoose is independent of the game developer and publisher. The [runtime](fusion-vodka/upstream) builds on [Vodka 0.7.5](https://github.com/skuza-oss/vodka/tree/926b76cb0a931daeb6f8bf04cd99907f4ff2f1cf) and LARP. See [fusion-core](fusion/crates/fusion-core) for shared configuration. Hardware integration and launch checks draw on [vodka-rdna](https://github.com/VGLALALA/vodka-rdna) and Project Kovak.

[worldsmith by worldsmithh](fusion-vodka/upstream/crates/worldsmith-core/NOTICE.md), with artwork by Cavs. The `licenses` folder and individual component directories contain bundled licenses and notices.

[Project license](LICENSE) · [Runtime license](fusion-vodka/upstream/LICENSE) · [Third-party notices](fusion-vodka/launcher/3rd-party-licenses.md)
