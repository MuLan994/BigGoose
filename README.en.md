# BigGoose 2.0

[简体中文](README.md) · **English** · [Changes since 1.5](docs/release-v2.0.md#english--changes-since-15) · [Report an issue](https://github.com/MuLan994/BigGoose/issues)

BigGoose is a Windows x64 launcher and runtime for a user-provided game installation. This release uses a Vodka 0.7.5 based runtime with the Series S profile. The project is independent of the game developer and publisher. Game files are not included.

**[Download the complete Windows x64 package · 337.0 MiB](https://github.com/MuLan994/BigGoose/releases/download/v2.0/BigGoose-v2.0-windows-x64.zip)**

> **Upgrading from 1.5?** Keep your old installation. Extract 2.0 to a new writable folder. Back up your 1.5 saves and cache first. The [1.5 release](https://github.com/MuLan994/BigGoose/releases/tag/v1.5) and [source](https://github.com/MuLan994/BigGoose/tree/v1.5) remain available.

## Getting started

1. Use Windows x64, an AVX2-capable CPU, a DX12 GPU with compatible drivers and Microsoft Edge WebView2 Runtime. Extract the complete archive, keeping all subfolders.
2. Run `BigGoose 2.0\Biggoose.exe`. Choose a language and select the folder that directly contains `game_scarlett_master.exe`. Complete the startup checks. If prompted on NVIDIA hardware, select a shader heap of at least 1024 MiB.
3. Review migration sources and dates before importing. Close the game before copying data. You can skip migration or select the old directory manually.
4. Start with 1920 × 1080, FSR Balanced, the 30 FPS base cap and frame generation off. Wait for the progress bar to indicate readiness.

| Task | How |
| --- | --- |
| Find a setting | Press Ctrl + K in the launcher. Open advanced graphics for additional settings. |
| Adjust the game | Press F10. Use the launcher for changes that require a restart. |
| Check performance | F9 separates base FPS from generated output. Expand performance details in the log viewer for frame times, VRAM and pipeline progress. |
| Change bindings | Search for an action or key and record primary or alternative keys, including mouse buttons. The game window suppresses IME composition without affecting other applications. |
| Adjust pipeline compilation | Smart compilation uses draw history. Try full compilation on the next launch if you encounter stalls when entering new areas. |
| Use WorldSmith | Back up your saves. Opt in for the next launch, then press F4 in offline single-player. The trainer is off by default. |

Upscaling and frame generation can use different providers. Actual support depends on hardware, drivers and workload. The optional MFG and INT8 extensions are off by default. MFG 1.7.3 is unsigned and the INT8 package contains self-signed components.

## Data and troubleshooting

- The launcher and runtime are unsigned. Windows may show an unknown publisher warning. The [release notes](docs/release-v2.0.md#sha-256) include the archive SHA-256.
- If the browser does not appear after clicking Douyin or Bilibili, select **Copy link** and paste the address in your browser.

- Back up `%LOCALAPPDATA%\FusionLarp\data` and the old installation’s `cache` folder. Save imports replace corresponding data and cannot combine game progress. Compatible pipeline records can be merged. Recompilation may still be necessary.
- The 2.0 installation stores game data under `data`, caches under `cache` and migration backups under `migration-backups`. Graphics settings use `config/fusion.ini`. The default key binding file is `bindings.ini`.
- Export the runtime log before restarting. Review it for personal information. Include reproduction steps, GPU, driver, settings and cache history when reporting an issue. Do not upload saves or game files.

## Build and test

Use a short checkout path, PowerShell 7, Rust for Windows MSVC, Visual Studio C++ build tools, a Windows SDK with DXC and Windows.winmd, .NET Framework and Node.js. See [runtime build instructions](BUILD.txt) and [launcher source](fusion-vodka/launcher). Use an unused copy of the extracted Windows release for the WebView2 assemblies, redistributables and artwork.

```powershell
$dist = 'C:\Build\BigGoose 2.0'
./fusion-vodka/build.ps1
./fusion-vodka/build-launcher.ps1 -Distribution $dist -UseBuiltRuntime
./fusion-vodka/verify.ps1 -Destination $dist
```

To reproduce the shader hashes, set `$env:DXC` to the x64 `dxc.exe` from Windows SDK 10.0.26100.8249 (1.8.2502.11) before the first build. [CI](.github/workflows/ci.yml) lists the compiler and DLL hashes. In `fusion-vodka/upstream`, run `cargo test --locked -p larp-gpu --test game_ime` to check IME isolation using two hidden windows. The original archive checksum is in the [release notes](docs/release-v2.0.md#sha-256).

## Credits

The [runtime](fusion-vodka/upstream) builds on [Vodka 0.7.5](https://github.com/skuza-oss/vodka/tree/926b76cb0a931daeb6f8bf04cd99907f4ff2f1cf) and [LARP](https://github.com/larpcity/larp), with [Fusion configuration support](fusion/crates/fusion-core). [WorldSmith](fusion-vodka/upstream/crates/worldsmith-core) is by worldsmithh, with artwork by Cavs. Hardware integration and startup checks were informed by [Vodka-RDNA](https://github.com/VGLALALA/vodka-rdna) and [Project Kovak](https://github.com/wagnur/Project-Kovak).

[Project license](LICENSE) · [Runtime license](fusion-vodka/upstream/LICENSE) · [Third-party notices](fusion-vodka/launcher/3rd-party-licenses.md). See the release's `licenses` and component directories for bundled source and notices.
