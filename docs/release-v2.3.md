# BigGoose 2.3

**English** · [简体中文](https://github.com/MuLan994/BigGoose/blob/v2.3/docs/release-v2.3.zh-CN.md)　|　Windows x64 · 2.3.0.0 · Vodka 0.7.7 / LARP

**[Download BigGoose 2.3](https://github.com/MuLan994/BigGoose/releases/download/v2.3/BigGoose-v2.3-windows-x64.zip)** · [Quick start](https://github.com/MuLan994/BigGoose#quick-start) · [Full changelog](https://github.com/MuLan994/BigGoose/blob/v2.3/CHANGELOG.md)

## Upgrading

- **From 2.2** open **Updates**, download the package, close the game and select **Install and restart**. Your folder may still say 2.2. Check the version inside the launcher. There is no need to clear your cache.
- **First install, public 2.1 or earlier, or a damaged installation** — back up saves and extract the full ZIP to a writable folder. Run `Biggoose.exe`, select a language and choose the folder containing your game's main executable. Wait for verification to finish. Check the source and date before importing saves. Importing replaces matching saves.
- The package includes the launcher, runtime and graphics components. You supply the game files. Microsoft Edge WebView2 Runtime is still required for the full interface.

## What changed since 2.2

- **Keyboard input.** Key presses, releases and focus changes wake the sampler in keyboard-only sessions. Repeated keydown messages do not queue directions. Periodic mouse sampling and controller polling retain their own timing.
- **Startup and updates.** The launcher can recover missing managed WebView2 libraries from embedded copies. Window resizing during startup and late download notifications after closing are guarded.
- **Small Radeon cards.** Applying recommendations on cards with up to 6 GiB reduces texture detail by two levels and limits streaming to 35%. Existing lower limits stay in place. A warning remains if the estimate still exceeds budget.
- **Reports.** Log exports separate input polling, game reads and the next presentation. A newer input replacing an unread one is counted separately. GPU diagnostics distinguish missing counters, zero progress and overwritten command history. They omit resource names and addresses from the summary.

## Verification and limits

A clean copy of the published 2.2 launcher installed the signed 2.3 package and restarted. Test settings, bindings, saves and cache markers survived. The 2.2 and 2.3 shader manifests agree across 4,096 programs and five profiles. Driver changes can still trigger compilation.

Windows testing included an RTX 3060 Ti, synthetic GPU readbacks, seven window sizes, both languages, missing browser files and update rollback. Radeon profiles were simulated. Windows AMD hardware, Linux/Proton and end-to-end gameplay latency remain unverified. The D3D12 debug-layer check requires Windows Graphics Tools. The separate data-only texture comparison passed. These tests do not establish an FPS gain or a fix for every GPU timeout.

## SHA-256

`BigGoose-v2.3-windows-x64.zip` · 356,399,606 bytes · 339.89 MiB

`2fbb2763c4f3deb1c11d138efaebc17b9efb13f42dc7903eb158ccdb43412a96`

The updater verifies the signed manifest and ZIP hash. Windows publisher signing is unavailable. For manual installation download only the Windows ZIP. The JSON and signature files are for the updater.
