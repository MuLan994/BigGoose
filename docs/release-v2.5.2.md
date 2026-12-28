# BigGoose 2.5.2 · Windows x64

[Launcher](https://github.com/MuLan994/BigGoose/releases/download/v2.5.2/BigGoose-v2.5.2-windows-x64.zip) · [Optional mods (2.5.1)](https://github.com/MuLan994/BigGoose/releases/download/v2.5.1/BigGoose-v2.5.1-mods.zip) · [Offline update](https://github.com/MuLan994/BigGoose/releases/download/v2.5.2/BigGoose-v2.5.2-offline.zip) · [Gitee](https://gitee.com/bigger-goose/BigGoose/releases/tag/v2.5.2)

- The launcher combines overlapping requests on startup and window restore, reads settings once per snapshot, and keeps prelaunch checks.
- Retiring GPU work uses fewer copies and locks. The mini F9 counter reuses unchanged output and keeps detailed statistics available.
- The loading strip now displays the build version. The first start after updating may rebuild pipeline data. Keep your existing cache.

Extract the launcher and run Biggoose.exe. To upgrade, exit the game and use Check for updates or import the intact offline ZIP there. Installed mods can stay in place. Use Mods to download the optional pack or import its original ZIP.

Since 2.5.1, the Windows region selects Gitee for mainland China and GitHub elsewhere. You can switch sources manually. Failed downloads automatically fall back to the other site. Versions up to 2.5 still use GitHub for the initial upgrade.

The launcher joins Gitee volumes automatically. For manual downloads, keep .001 through .004 together and use 7-Zip to join them into the original ZIP, then check its hash below. Do not import an individual volume.

The updater verifies the signed manifest and the full ZIP digest. The launcher pins the mod pack digest. Binaries have no Windows publisher signature.

## SHA-256

~~~text
c157811537dffa8954ceca6459d2de61995b4c86fcebde5b50d41589f6b6b570  BigGoose-v2.5.2-windows-x64.zip
e65bc0205a327161f047dbe93a28ba3d293e33caaf93508e6bab22197dd8af23  BigGoose-v2.5.1-mods.zip
8ad6698ab870e703bd61e9bc1f436ab92e904fc3533d764b92977f860b7c4602  BigGoose-v2.5.2-offline.zip
~~~
