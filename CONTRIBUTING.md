# Contributing to BigGoose

[User guide](README.md) · [使用说明](README.zh-CN.md) · [Report an issue](https://github.com/MuLan994/BigGoose/issues/new/choose)

For a bug report, export a TXT from **Performance** or **Launch checks** before the next launch. Remove personal details before sharing. If the launcher cannot open, include the exact error or a screenshot.

The desktop launcher lives in [fusion-vodka/launcher](fusion-vodka/launcher). The runtime lives in [fusion-vodka/upstream](fusion-vodka/upstream). See the [build instructions](BUILD.txt) for toolchain requirements and the [README](README.md) for launcher packaging and verification.

## Pull Request Rules
1. **Keep PRs small and focused.** One PR = one bug fix, optimization, or feature. Large multi-feature PRs are hard to bisect and will be asked to split.
2. **Never break Windows NVIDIA Stable (`main`).** Any AMD-only or Linux/Wine-only workaround must be cleanly vendor-gated (`is_amd()`, `on_wine()`) or target `amd-test` / `linux-test`.
3. **State cache impact honestly.** Any change to `crates/larp-shader/` or `shaders/` invalidates users' compiled shader/pipeline caches — note `NONE`, `PARTIAL`, or `FULL` in the PR template.
4. **Add tests and identify the hardware tested.** Run the following checks from `fusion-vodka/upstream` with the [CI build environment](.github/workflows/ci.yml).
   ```pwsh
   cargo test --workspace --locked
   cargo check --workspace --locked --features diagnostics
   cargo build --locked --release -p larp --bin vodka
   ```
   Clearly state whether a change was tested in-game (and on which GPU/driver/OS) or unit-tested only.
5. **Preserve cache isolation.** Keep native Windows PSO blobs scoped by adapter, driver version and PIX mode. Run `cargo test --locked -p larp-gpu --lib pipeline::manifest::tests::` to check manifest identities, format isolation and reuse across adapter changes.
6. **Pure LF on Linux scripts.** All files under `linux/` must use LF line endings and pass `bash -n`.
7. **Zero copyrighted or binary files.** Never commit `.exe`, `.dll`, `.pdb`, game files, dumps, keys, or piracy/repack links. All contributions are licensed under **GPL-3.0-or-later**.

## Becoming a Triage or Subsystem Maintainer
Active contributors with a track record of clean, well-tested PRs or accurate log triage may be invited to:
1. **Triage role** — label issues, request a redacted TXT or error message when needed, and close verified duplicates.
2. **Subsystem Reviewer / Maintainer:** review PRs in your area of expertise (GPU/D3D12, Shaders, AMD, Linux/Proton, Audio, Input). All merges to `main`, `amd-test`, and `linux-test` require green CI and PR review; release tags (`v*`) remain repository-admin only.

### Maintainer Triage Queues
- **New issues to triage:** `is:issue is:open label:triage`
- **Safe zero-recompile PRs to review first:** `is:pr is:open label:cache:none -label:size:XL`
- **Verified & ready for final merge:** `is:pr is:open label:reviewed-ready`
