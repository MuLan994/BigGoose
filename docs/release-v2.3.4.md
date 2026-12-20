# BigGoose 2.3.4

[English](release-v2.3.4.md) · [简体中文](release-v2.3.4.zh-CN.md)

**[Download for Windows x64](https://github.com/MuLan994/BigGoose/releases/download/v2.3.4/BigGoose-v2.3.4-windows-x64.zip)** · 339.9 MiB · 2.3.4.0

- The runtime now checks binding requirements once per pipeline to reduce CPU work on repeated draws and dispatches. Quality and frame generation settings stay unchanged.
- Faster startup log analysis. Diagnostic reports can show sampled compute shader IDs when pipeline creation stalls.
- Keep your 2.3.3 cache. This update adds no default shader skips.

From 2.2 through 2.3.3, open **Tools → Updates**, download, close the game and choose **Install and restart**. From 2.1 or earlier, back up your saves and extract the ZIP into a new folder.

**Verification**　1,571 GPU unit tests passed, 64 were ignored by default. All five cache compatibility tests passed. The 2.3.3 updater installed and restarted the release in an isolated folder. File hashes, settings and test saves were verified. No gameplay FPS or input latency measurements were taken.

### SHA-256

`188ee2313de8081e368036af381965c2a28e7f152053da2238c8e90df32ceeaa`
