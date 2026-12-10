# Fusion runtime

`fusion-runtime.exe` is a new entry point and in-process integration of the shared runtime crates. The launcher starts this executable; the package contains no `larp.exe`. The application reuses existing source modules by path during compilation instead of duplicating their files. This is permitted by the clarified scope of the project.

`cargo build --release -p fusion-runtime` also runs the shared replacement-shader build script. Both applications watch the shared build script and shader-source enumerator for changes, so a clean or incremental build refreshes compiled shaders. The runtime uses the merged formats, shader, GPU and HLE crates. Its startup orchestration lives in `src/main.rs`; the title-loading sequence is currently the reused `apps/larp/src/run.rs` module. This makes the new binary usable as a compatibility candidate but does not amount to a full rewrite of every subsystem.

The CLI accepts `inspect <file.exe>`, `run <title.exe> --execute --console series-s|series-x`, `config`, `gpu-check`, `zip-logs`, and `nv-profile` on Windows. `inspect` reads the executable without running it and helps establish whether the file is a compatible PE image. `gpu-check` creates the same D3D12 host device as a title run and reports the loaded `D3D12Core.dll` path, without title files or a swap chain. Game execution still needs real title files and target hardware testing. No such validation has been completed here.

On Windows, `run --worldsmith` enables the WorldSmith trainer source linked into this executable. The trainer starts after the title image and compatibility hooks are ready, checks its supported build identity, and stops before the image is released. No WorldSmith DLL is loaded. The original licence, attribution and source adaptations are in `crates/worldsmith-core/`.

For a diagnostics build, use `cargo build -p fusion-runtime --features diagnostics`; this selects the GPU memory-counting allocator in the new executable as well as the diagnostics features of the linked crates.
