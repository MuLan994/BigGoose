# BigGoose 2.3.2

[English](release-v2.3.2.md) · [简体中文](release-v2.3.2.zh-CN.md)

**[Download BigGoose 2.3.2 for Windows x64](https://github.com/MuLan994/BigGoose/releases/download/v2.3.2/BigGoose-v2.3.2-windows-x64.zip)** · 339.9 MiB · Build 2.3.2.0

**Already on 2.2, 2.3 or 2.3.1?** Open **Updates**, download the release, close the game and select **Install and restart**. Keep the current folder and pipeline cache. For a first installation or an upgrade from public 2.1 or earlier, back up saves and extract the full ZIP to a writable folder.

### Changes since 2.3.1

- **Low RAM mode** activates by default on PCs with up to 16 GiB of RAM, less than 4 GiB of available RAM or less than 10 GiB of Windows commit headroom. Startup checks display both available figures. Your selection in **Rendering and diagnostics** takes priority.
- **Texture streaming** limits speculative prefetch and gradually returns unused budget under pressure. Nearby textures get priority. Initial compilation may take longer and distant detail may temporarily drop.
- **Windows error 1455** triggers rollback of the affected streaming allocation, reclamation of unused pages and up to two retries. After exit, the launcher can show advice specific to the affected session. If the warning persists, check free disk space and Windows page file settings. BigGoose leaves those settings unchanged.

### Verification

79 focused runtime tests passed. The original 2.3.1 updater installed this signed update in an isolated Windows copy, restarted the launcher and preserved test files for settings, bindings, saves, mods and caches. The reported crash still needs a repeat test on the affected laptop. AMD hardware and Proton were not tested for this release.

The update manifest and bilingual notes are signed. The Windows executables do not have a publisher certificate. The package excludes game files.

## SHA-256

`BigGoose-v2.3.2-windows-x64.zip`

`ddc3543b6f14216dfe0094da5829aa5444173a08c21ec08bf46287ed673f1e8e`
