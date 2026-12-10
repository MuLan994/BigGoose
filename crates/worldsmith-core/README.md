# worldsmith by worldsmithh

This directory contains the Rust trainer core and translations from
[WorldSmithTrainerVI](https://github.com/worldsmithh/WorldSmithTrainerVI).
Copyright remains with worldsmithh and the worldsmith contributors. See
[NOTICE.md](NOTICE.md) and [LICENSE](LICENSE) (GPL-3.0-or-later).

The fusion build links this source into `fusion-runtime.exe` as an `rlib`.
It does not build or load the upstream DLL loader. The integration replaces
the DLL entry point with a Rust `start`/`stop` lifecycle, uses the already
mapped title image, and leaves the setting off unless selected in the UI.
The external illustrated banner and the release-only data catalogues are
excluded. Features that need those data files may have empty catalogues.

Upstream source also credits CNF/LARP, VIctory, Darner, and XCL for ideas or
code, with their respective licences. This integration retains the source
comments and attribution notices; it does not import the upstream loader.
