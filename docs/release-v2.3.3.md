# BigGoose 2.3.3

[English](release-v2.3.3.md) · [简体中文](release-v2.3.3.zh-CN.md)

**[Download BigGoose 2.3.3 for Windows x64](https://github.com/MuLan994/BigGoose/releases/download/v2.3.3/BigGoose-v2.3.3-windows-x64.zip)** · 339.9 MiB · Build 2.3.3.0

**Upgrading from 2.2 through 2.3.2?** Open **Tools → Updates**, download the package, close the game and select **Install and restart**. Keep the existing folder and cache. For a first install or an upgrade from public 2.1 or earlier, back up existing saves and extract the full ZIP to a new writable folder.

### Changes since 2.3.2

- **Intel Arc on Windows** now uses separate submissions for adjacent command lists and extra synchronization for exposure and shared GPU data. The translator removes unused trailing barycentric inputs that can cause pipeline creation failures on Arc A-series. This is experimental. Frame rates may drop in some scenes.
- **Radeon loading hang** — eight ray tracing shaders now check for a hit before reading the instance index. This addresses a known cause of GPU hangs during world entry. The guard applies to every GPU.
- **Diagnostics** now count sampled pipeline refusals with error `0x80070057` separately from retries. If the issue persists, select **Full** under **GPU crash details**, restart, reproduce and export the log before launching again.

**First launch** may take longer while translations rebuild. Your settings, saves and caches stay in place. No extra DLLs or manual graphics changes are required.

### Verification

1,879 automated GPU, shader and cache checks passed, with 71 tests skipped. The original 2.2.0.0, 2.3.0.1 and 2.3.2.0 updaters installed the signed package in isolated Windows copies and restarted successfully. All 272 indexed files matched. Sample settings, bindings, saves, mods and caches were preserved.

The reported Arc A750 and Radeon RX 9070 GRE crashes still need hardware retests. No Proton test. The update manifest and bilingual notes are signed. Windows executables have no publisher certificate. Game files are not included.

## SHA-256

`BigGoose-v2.3.3-windows-x64.zip`

`509946e48c63f9b1c3e68c8b40f34461953cbde08547e31183a34b0f7bea01b9`

## Technical references

[Vodka #2968](https://github.com/skuza-oss/vodka/issues/2968) · [Vodka #3313](https://github.com/skuza-oss/vodka/issues/3313) · [Vodka #3699](https://github.com/skuza-oss/vodka/pull/3699)
