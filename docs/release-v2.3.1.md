# BigGoose 2.3.1

[简体中文](release-v2.3.1.zh-CN.md) · [Changelog](../CHANGELOG.md)

**[Download BigGoose 2.3.1 for Windows x64](https://github.com/MuLan994/BigGoose/releases/download/v2.3.1/BigGoose-v2.3.1-windows-x64.zip)** · 339.9 MiB · Build 2.3.1.0

**Already on 2.2 or 2.3?** Open **Updates → Download**, exit the game and choose **Install and restart**. Keep your current folder and pipeline cache. Your old launcher handles this download. Resume and offline import are available after upgrading.

### What changed since 2.3

- **DLSS 5** — Open **Graphics → DLSS 5** to download only the model for your GPU, about 174–183 MiB instead of the 711 MiB archive. You can also import a compatible ZIP or DLL. Enable upscaling first. RTX 20/30/40 use experimental, unsigned third-party openNR. RTX 50 uses the NVIDIA-signed model. Support depends on the driver and runtime.
- **Trainer & mods** — Preview a ZIP without unpacking it, or select an x64 ASI or DLL. Choose which plugins to install and whether to enable them on the next launch. Existing plugins are preserved. ViceHook and Spotify Radio have download and review buttons. Only enable plugins you trust.
- **Downloads** — Up to four parallel transfers, automatic retries, GitHub endpoint fallback and resume for interrupted downloads. For future updates you can import a matching release ZIP after checking online, or a separate offline bundle with a signed manifest.

The game runtime and shaders are unchanged from 2.3. The package does not include game files, optional neural rendering models or external mods. For a first install or an upgrade from public 2.1 or earlier, back up saves and extract the complete ZIP into a writable folder.

## Verification

Verified an in-place upgrade from 2.3 with its original updater, including WebView2 restart, file hashes and preservation of settings, saves, mods and caches. In-game model quality, individual mod compatibility and regional download speeds were not tested across all systems. The update manifest is signed. The Windows executables have no publisher certificate.

## SHA-256

`BigGoose-v2.3.1-windows-x64.zip`

`e900567598140fa530b10cca385aac83aba420008be5e015ed96b29def30e67d`
