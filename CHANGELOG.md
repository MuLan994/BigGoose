# Changelog

**English** · [简体中文](CHANGELOG.zh-CN.md)　|　[User guide](README.md) · [All releases](https://github.com/MuLan994/BigGoose/releases) · [Report an issue](https://github.com/MuLan994/BigGoose/issues/new/choose)

<a id="english"></a>

Dates use UTC. Each version links to the original download and release notes.

## [2.5.2](https://github.com/MuLan994/BigGoose/releases/tag/v2.5.2) · 2026-12-28

[SHA-256](docs/release-v2.5.2.md#sha-256)

- GPU writeback now reuses a single batch of ranges, indexes larger merges and skips empty readback queues.
- The F9 mini counter sends only the displayed FPS number to the drawing thread and reuses the previous image when the number stays the same. Detailed mode retains the full statistics.
- The launcher combines overlapping startup checks and simultaneous window refreshes. Each refresh reads the configuration once. Full checks still run before the game starts.
- Fixed the version number on the pipeline compilation progress bar.
- [Gitee](https://gitee.com/bigger-goose/BigGoose/releases/tag/v2.5.2) hosts the launcher in four volumes. GitHub offers the full ZIP and the [offline update](https://github.com/MuLan994/BigGoose/releases/download/v2.5.2/BigGoose-v2.5.2-offline.zip). The [2.5.1 mod pack](https://github.com/MuLan994/BigGoose/releases/download/v2.5.1/BigGoose-v2.5.1-mods.zip) is unchanged. Existing mods can stay installed.

## [2.5.1](https://github.com/MuLan994/BigGoose/releases/tag/v2.5.1) · 2026-12-28

Downloads prefer Gitee when the Windows region is mainland China and GitHub elsewhere. Change the preference under Check for updates. A failed transfer switches sources automatically. [SHA-256](docs/release-v2.5.1.md)

## [2.5](https://github.com/MuLan994/BigGoose/releases/tag/v2.5) · 2026-12-28

[SHA-256](docs/release-v2.5.md)

- A new teal interface with warm highlights, settings navigation and Ctrl+K shortcuts.
- F9 Mini shows one line of real FPS at the top center with a partially transparent background. Full retains output and frame timing details.
- For one launch, back up saves, disable frame generation or skip WorldSmith and the mods folder. Independent VISE plugins use their own switch.
- Match graphics faults to the game process and session. Game++ warnings offer a wait or continue choice. These diagnostics do not guarantee a fix for driver crashes.
- WorldSmith, ViceMenu and co-op menus follow the launcher language. Existing shortcuts are preserved.

## [2.4.1](https://github.com/MuLan994/BigGoose/releases/tag/v2.4.1) · 2026-12-23

[SHA-256](docs/release-v2.4.1.md)

- Review GPU suggestions before saving. Compare current and proposed values, select changes and see the updated VRAM estimate.
- Back up local saves in Import data. Restore a manual backup after confirmation and keep the previous folders in migration-backups.
- Keeps the 2.4 runtime, caches and existing graphics settings.

## [2.4](https://github.com/MuLan994/BigGoose/releases/tag/v2.4) · 2026-12-23

[Installation, verification and SHA-256](docs/release-v2.4.md)

- Import ZIP, ASI or DLL files at the top of Mods. Edit supported keys, reset defaults and review conflicts. Mods remain opt-in.
- WorldSmith fills missing vehicle and character lists when enabled and preserves existing files. The mod list explains requirements and controls.
- Key previews load in one batch. New installs offer ViceHook 0.31.0 and Spotify Radio 0.3.3. Existing plugins are left in place.

## [2.3.5](https://github.com/MuLan994/BigGoose/releases/tag/v2.3.5) · 2026-12-21

[Installation, verification and SHA-256](docs/release-v2.3.5.md)

- Pipeline history now loads in batches to reduce temporary memory use at startup. Complete records remain usable if the last write was interrupted.
- Cache imports keep full SHA-256 digests in a compact form to reduce allocations while checking for duplicate records.
- Keep your 2.3.4 cache. This update preserves graphics settings, frame generation, GPU compatibility policies and saves.

## [2.3.4](https://github.com/MuLan994/BigGoose/releases/tag/v2.3.4) · 2026-12-20

[Installation, verification and SHA-256](docs/release-v2.3.4.md)

- The runtime now checks binding requirements once per pipeline to reduce CPU work on repeated draws and dispatches. Quality and frame generation settings stay unchanged.
- Faster startup log analysis. Diagnostic reports can show sampled compute shader IDs when pipeline creation stalls.
- Keep your 2.3.3 cache. This update adds no default shader skips.

## [2.3.3](https://github.com/MuLan994/BigGoose/releases/tag/v2.3.3) · 2026-12-18

[Installation, verification and SHA-256](docs/release-v2.3.3.md)

- On Windows, Intel Arc gets automatic compatibility changes for pipeline creation and command submission during scene loading. Frame rates may drop in some scenes.
- Eight ray tracing shaders now check for a hit before reading the instance index. This targets a loading hang reported on Radeon.
- Settings, saves and caches stay in place. Updated translation rules may require a longer first launch to rebuild shaders. Keep your cache.
- Arc A750 and RX 9070 GRE still need hardware retests. If the issue persists, select Full under GPU crash details, restart and export the log immediately after reproducing it.

## [2.3.2](https://github.com/MuLan994/BigGoose/releases/tag/v2.3.2) · 2026-12-18

[Installation, verification and SHA-256](docs/release-v2.3.2.md)

- Startup checks show available RAM and Windows commit headroom. Low RAM mode turns on by default on PCs with up to 16 GiB or when memory is tight. Your manual choice takes priority.
- Under pressure, BigGoose limits optional prefetch and releases unused texture budget, favoring nearby detail. Initial compilation may take longer.
- On Windows error 1455, the streaming allocator releases unused pages and retries up to twice. If allocation still fails, the launcher can suggest page file and disk space checks after exit.
- In-place updates keep your settings, saves and pipeline cache. Windows virtual memory settings stay unchanged.

## [2.3.1](https://github.com/MuLan994/BigGoose/releases/tag/v2.3.1) · 2026-12-18

[Installation, checks and SHA-256](docs/release-v2.3.1.md)

- **DLSS 5** downloads just the model for your GPU. ZIP and DLL import are available. RTX 20/30/40 cards use experimental third-party openNR.
- **Trainer & mods** lets you preview ZIPs, import x64 ASI and DLL plugins and install them disabled. Existing plugins are preserved.
- **Transfers** support parallel downloads, retries, resume and signed offline update bundles. The installed launcher handles the initial upgrade to 2.3.1.
- **Runtime** stays on the 2.3 build. Keep your pipeline cache.

## [2.3](https://github.com/MuLan994/BigGoose/releases/tag/v2.3) · 2026-12-17

[Installation and verification](docs/release-v2.3.md)

- **Keyboard input.** Key presses, releases and focus changes wake the sampler in keyboard-only sessions. Repeated keydown messages do not queue directions. Periodic mouse sampling and controller polling retain their own timing.
- **Startup and updates.** The launcher can recover missing managed WebView2 libraries from embedded copies. Window resizing during startup and late download notifications after closing are guarded.
- **Small Radeon cards.** Applying recommendations on cards with up to 6 GiB reduces texture detail by two levels and limits streaming to 35%. Existing lower limits stay in place. A warning remains if the estimate still exceeds budget.
- **Reports.** Log exports separate input polling, game reads and the next presentation. A newer input replacing an unread one is counted separately. GPU diagnostics distinguish missing counters, zero progress and overwritten command history. They omit resource names and addresses from the summary.

## [2.2](https://github.com/MuLan994/BigGoose/releases/tag/v2.2) · 2026-12-17

**In-app updates, graphics profiles and shader storage** · [Full release notes and checksum](docs/release-v2.2.md)

- **Upgrade**　Users of the public 2.1 release need to download the full ZIP once. In 2.2, choose **Updates** to check for new versions, read localized notes and install a verified package after closing the game.
- **Graphics**　Save up to 50 snapshots, restore defaults or preview a shared `.bgpreset` before applying it. **Smooth** and **Quality** leave frame generation unchanged.
- **GooseFG**　Try the 2× preview with your choice of upscaler. The runtime checks for invalid motion and exposure inputs and releases unused frame generation textures.
- **Performance**　The scheduler avoids repeatedly planning splits for similar batches that remain indivisible. Low RAM mode limits concurrent compilation and background prefetch. The launcher warns if recommended settings still exceed the estimated VRAM budget.
- **Shader cache**　The runtime groups new translations into 32 indexed shards and can reuse compatible older files. Keep existing caches. Some pipelines may need to compile again.
- **Diagnostics**　Press **Ctrl + F12** to mark a problem. In **Performance**, save a text report or add a screenshot and review the ZIP contents before sharing. GPU wait reports include the queue and fence values.

## [2.1](https://github.com/MuLan994/BigGoose/releases/tag/v2.1) · 2026-12-16

**Console selection, saved preferences and graphics compatibility** · [Full release notes and checksum](docs/release-v2.1.md)

- **Home**　The Series S and Series X selector is back on the banner. Series S is the default. Series X has a higher VRAM estimate.
- **Trainer**　WorldSmith is off by default. Once enabled, it stays on across launches until you turn it off. Press F4 to open the menu.
- **Performance overlay**　FPS starts hidden by default. Your saved display mode still applies. Use F9 to switch views.
- **Before launch**　Home and Graphics show estimated VRAM usage. Launch checks warn about low disk space and flag unsupported DLSS settings after a GPU change.
- **Rendering**　Missing shader inputs can no longer inherit a previous object's constants on the corrected path. Added controls for lighting, reflection trails and shoreline flicker.
- **Frame generation**　AMD FSR checks its initial inputs and can pause interpolation during rapid movement. XeSS clears stale history when processing resumes after an interruption.
- **Pipelines**　Windows stores compiled driver data separately by GPU, driver and PIX mode. Keep the old cache. The first run may recompile pipelines.
- **Diagnostics**　A short run ID connects the launch to the exported report. After a GPU error, Home offers steps for the next run.

## [2.0](https://github.com/MuLan994/BigGoose/releases/tag/v2.0) · 2026-12-15

**Launch checks, data migration and in-game settings** · [Full release notes and checksum](docs/release-v2.0.md)

- **Upgrade.** Extract the new runtime to a fresh folder. Keep the old installation and back up your saves before using **Import data**.
- **Added.** First launch finds existing saves and pipeline records. Search settings, edit key bindings and export logs from the launcher.
- **Improved.** F10 restores live settings. F9 shows base and output FPS separately. Pipeline progress appears in game.
- **Performance.** Skip Streamline initialization when both frame generation and Reflex are explicitly locked off.
- **Fixed.** Corrected local light shadow writes, IME interference after switching windows and unresponsive author links.

## [1.5](https://github.com/MuLan994/BigGoose/releases/tag/v1.5) · 2026-12-11

- Adjusted how NVIDIA shaders read draw constants to address dark patches and flickering. Affected pipelines need to recompile.
- Updated texture budgets and recommendations for 8 GiB GPUs, expanded memory diagnostics and reduced input switching caused by minor controller drift.

## [1.4](https://github.com/MuLan994/BigGoose/releases/tag/v1.4) · 2026-12-11

- Added diagnostics for long GPU waits and device loss. Corrected the order of resource mapping and copy operations.
- Adjusted texture budgets for 6–8 GiB GPUs. Initial pipeline compilation limits concurrent work according to available memory.

## [1.3](https://github.com/MuLan994/BigGoose/releases/tag/v1.3) · 2026-12-11

- Added options to skip the intro and select keyboard, mouse or controller icons. Fixed intermittent back navigation after automatic input switching.

## [1.2](https://github.com/MuLan994/BigGoose/releases/tag/v1.2) · 2026-12-10

- Reopening the launcher brings the existing window forward. Resolved conflicting keys and updated recommendations to account for the GPU and bundled components.

## [1.1](https://github.com/MuLan994/BigGoose/releases/tag/v1.1) · 2026-12-10

- Added startup and crash guidance, file checks and troubleshooting steps. Common actions support direct rebinding and individual reset.

## [1.0](https://github.com/MuLan994/BigGoose/releases/tag/v1.0) · 2026-12-10

- First numbered release with a bilingual launcher, hardware detection, recommended settings, file checks, and import tools for saves and pipeline caches.
