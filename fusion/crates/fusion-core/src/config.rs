//! 融合配置模型：自有 schema + 翻译成上游真正读的东西。
//!
//! 设计要点（这是融合方案里最关键的一条）：
//!
//! **不改上游一行代码，也不向用户暴露上游的开关。**
//!
//! 上游那几个层读两类东西：
//!   1. `data/<title>/settings.ini` —— 画面/帧生成/细节等
//!   2. `options.ini` + 启动时的 `LARP_*` 环境变量 —— 帧率、流预算、缓存路径
//!
//! 所以 fusion 自己定义一份干净的 schema，然后在启动时**生成**上面这两样。
//! 好处：上游改名换开关，你只改一张映射表；rebase 上游时零冲突。

use crate::ini::{Diag, Doc};

macro_rules! str_enum {
    ($name:ident { $($variant:ident => $lit:literal),+ $(,)? }) => {
        #[derive(Debug, Clone, Copy, PartialEq, Eq)]
        pub enum $name { $($variant),+ }

        impl $name {
            pub const ALL: &'static [&'static str] = &[$($lit),+];

            pub fn as_str(self) -> &'static str {
                match self { $(Self::$variant => $lit),+ }
            }

            pub fn parse(s: &str) -> Option<Self> {
                let s = s.trim();
                $( if s.eq_ignore_ascii_case($lit) { return Some(Self::$variant); } )+
                None
            }
        }

        impl Default for $name {
            fn default() -> Self { Self::D }
        }
    };
}

// 允许值全部照抄上游 settings.ini 注释里列出的取值，不自创。
str_enum!(Upscaler {
    D => "default", Off => "off", Dlss => "dlss", Fsr => "fsr", Xess => "xess", DittoSr => "dittosr",
});
str_enum!(UpscalerMode {
    D => "default", Native => "native", UltraQuality => "ultra quality",
    Quality => "quality", Balanced => "balanced",
    Performance => "performance", UltraPerformance => "ultra performance",
});
str_enum!(Resolution {
    D => "default", R3840x2160 => "3840x2160", R3440x1440 => "3440x1440",
    R2560x1080 => "2560x1080", R3840x1600 => "3840x1600",
    R5120x1440 => "5120x1440", R5120x2160 => "5120x2160",
    R2560x1440 => "2560x1440", R1920x1080 => "1920x1080",
    R1664x936 => "1664x936", R1280x720 => "1280x720",
    R3840x2400 => "3840x2400", R2560x1600 => "2560x1600", R1920x1200 => "1920x1200",
    R1680x1050 => "1680x1050", R1280x800 => "1280x800",
});
str_enum!(FrameGeneration {
    D => "default", Off => "off", X2 => "2x", X3 => "3x", X4 => "4x", X5 => "5x", X6 => "6x",
});
str_enum!(FrameGenerator {
    D => "default", Dlss => "dlss", Fsr => "fsr", Mvfg => "mvfg", Goosefg => "goosefg", Xess => "xess", Ditto => "ditto",
});
str_enum!(Reflex {
    D => "default", Off => "off", On => "on", Boost => "boost",
});
str_enum!(TextureDetail {
    D => "default", Full => "full", Down1 => "1 level down", Down2 => "2 levels down",
});
// 进程优先级。上游不设，属于启动器该管的进程级调优。
// 默认 `above normal`：`high` 在 6 核机器上可能饿到系统线程。
str_enum!(ProcessPriority {
    D => "default", Normal => "normal", AboveNormal => "above normal", High => "high",
});

str_enum!(LogLevel {
    D => "auto", Error => "error", Warn => "warn", Info => "info",
    Debug => "debug", Trace => "trace",
});

#[derive(Debug, Clone, PartialEq)]
pub struct DisplayCfg {
    pub upscaler: Upscaler,
    pub mode: UpscalerMode,
    pub resolution: Resolution,
    pub sharpening: Option<f32>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct FrameCfg {
    /// `None` = 不覆盖上游默认。取值 20/30/40/60。
    pub base_fps: Option<u32>,
    pub generator: FrameGenerator,
    pub generation: FrameGeneration,
    pub reflex: Reflex,
}

#[derive(Debug, Clone, PartialEq)]
pub struct MemoryCfg {
    /// `None` = default（自动值）。`Some(n)` = 手填 n MiB。
    pub stream_budget_mb: Option<u32>,
    /// 流式预算占进程显存预算的百分比。`None` = 上游的 1/3（33%）。
    ///
    /// 上游对小卡（物理显存 < 10 GiB）只给 1/3，实测在 3060 Ti 上
    /// 正好被顶满（2,418.6 / 2,418.6 MB，2,000 万次请求被拒），
    /// 而显存还空着约 1.7 GB。这一项通过 `FUSION_STREAM_BUDGET_PERCENT`
    /// 交给引擎侧的补丁，未设时行为与上游逐字节一致。
    pub stream_percent: Option<u8>,
    pub texture_detail: TextureDetail,
    /// 纹理驻留上限；`None` 交给上游自动。
    pub kept_mips_mb: Option<u32>,
    /// 把 64 KiB 小副本打包进共享堆（上游 `LARP_PACK_COPIES`）。
    ///
    /// 上游只在 A 卡上默认开（`cardmem.rs:304` 的 `packs_on`）。A 卡实测：
    /// 5,770 个副本各占 256 KiB 分配，1.4 GB 显存只放 361 MB 数据。
    /// `None` = 不设，保持上游按厂商决定。
    pub pack_copies: Option<bool>,
    /// 进程内保留的管线 blob 上限（MiB，上游 `LARP_PIPELINE_BLOBS_MEMORY_MB`）。
    ///
    /// blob 就是从"已编译管线"再实例化成可用 PSO 的那份缓存。上游默认只留很少，
    /// 于是每次现场创建都要**重新读盘**（日志：单次 250–1550 ms、累计阻塞 14.8 秒）。
    /// 给几百 MiB 内存缓存能把这些读盘挡掉，**完全不影响画质**。
    pub blob_cache_mb: Option<u32>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct PerfCfg {
    /// `None` = 自动（上游按内存余量决定）。
    pub compile_workers: Option<u8>,
    /// 标题录制并行渲染相位用的线程数（上游 `LARP_SUBRENDER_WORKERS`）。
    ///
    /// 上游把标题的录制线程数编译期钉在 5（`subrender.rs:52` 的 `BUILT`），
    /// 允许 6–8 覆盖。12 线程的机器上 5 条留了余量没用上。
    /// `None` = 不设，标题保持自己的 5。
    pub subrender_workers: Option<u8>,
    /// 录制线程数：`8`（层默认）或 `5`（保持标题原样）。
    ///
    /// 代码依据：层为了把录制线程从 5 加到 8，会在标题里打个补丁把
    /// **async compute 关掉**（`subrender.rs:794`）——因为每个线程要多一个
    /// async compute 的 context，而标题只有 12 个 track slot，8 条线程就是 17 个。
    ///
    /// 所以这是个二选一：`8` = 多三条录制线程但没有 async compute；
    /// `5` = 不碰标题，async compute 按标题自己的设置走。
    /// `None` 沿用层默认（8）。
    pub subrender_threads: Option<u8>,
    /// 非持久图形管线的每帧等待预算（毫秒，上游 `LARP_PIPELINE_WAIT_MS`）。
    ///
    /// 不设时上游会**无限等**：加载期每个 draw 都等它的管线编完，
    /// 标题因此停在白屏。设一个上限可以让标题继续走，代价是缺管线的 draw 被跳过。
    pub pipeline_wait_ms: Option<u32>,
    /// 四边形变体预热（上游 `LARP_QUAD_PREWARM`，只认 `1`）。
    ///
    /// 上游原话（`make.rs:1661`）：没有它的话，每个四边形遮罩变体的第一次绘制
    /// 找不到管线，会用基础管线整个画出来，直到工作线程做好
    /// ——`BudgetedWait::SkipQuadVariant`，**表现为抖动式的淡入闪烁**。
    /// 这正是我们实测到的"阴影区域频闪"的一种可能来源，而且它**不改画质**。
    pub quad_prewarm: Option<bool>,
    /// 启动时把整批管线预加载（上游 `LARP_PRELOAD`）。
    ///
    /// 游戏内现场创建管线实测累计阻塞 14.8 秒、单次 250–1550 ms，全靠它挪到加载阶段。
    /// 之前崩过一次，但那次同时写了 12 项 `[title]`（画面已证实被写坏），
    /// 所以预加载本身未必是元凶——`[title]` 停用后值得重试。
    pub preload: Option<bool>,
    /// 等四边形遮罩变体做好再画（上游 `LARP_QUAD_VARIANT_WAIT`，只认 `1`）。
    ///
    /// 这是**阴影闪烁的直接修复**。上游 `make.rs:1016` 的注释说：变体管线还没做好时，
    /// 那一次 draw 会拿基础管线整画（`draw::State::quad_pipeline` 的无缝回退），
    /// 遮罩被忽略——于是阴影整块出现/消失，看起来就是频闪。
    /// 打开后它改为**等**那个变体（缺 blob 时是一次很短的停顿），闪烁消失。
    ///
    /// 与 `quad_prewarm` 不同：它**不会多创建任何管线**，启动时间不受影响。
    pub quad_variant_wait: Option<bool>,
}

/// 路径。做成配置项，是为了**成品不需要设环境变量**：
/// 玩家只改这一个文件，双击就能跑。
#[derive(Debug, Clone, Default, PartialEq)]
pub struct PathsCfg {
    /// 游戏目录（含 `game_scarlett_master.exe`）。
    pub game_dir: Option<String>,
}

// 着色器堆的三种说法：auto（按显存自动）、off（不动驱动）、或一个具体 MiB 数。
// `D` 是宏要求的"默认"变体，这里就对应 auto。
str_enum!(ShaderHeap { D => "auto", Off => "off" });

/// 进程级调优。上游没有这一层（它是运行时，不是启动器）。
#[derive(Debug, Clone, PartialEq)]
pub struct TuningCfg {
    pub process_priority: ProcessPriority,
    /// 着色器堆：`auto` / `off` / 具体 MiB（存进 `shader_heap_mb`）。
    ///
    /// 驱动默认只给 512 MiB 放已编译管线，满了就是设备移除（崩溃）。
    /// `auto` 按显存决定：≤10 GiB 给 1024，≥12 GiB 给 2048。
    pub shader_heap: ShaderHeap,
    /// `shader_heap` 写成具体数字时放在这里。
    pub shader_heap_mb: Option<u32>,
    /// 启动时把环境快照写进日志（CPU 拓扑、内存、路径、生效的开关）。
    pub log_environment: bool,
    /// 运行期采样间隔（秒）。0 = 关。
    ///
    /// 这是**运行时**日志，不是启动快照：层自己起的采样线程每隔这么久打一行
    /// 工作集 / 私有/ 句柄 / 缺页，形成一条时间序列。优化要能归因，
    /// 就得有这条序列——"改完之后哪一段掉帧"是靠它对出来的。
    pub telemetry_seconds: u32,
}

#[derive(Debug, Clone, PartialEq)]
pub struct DiagCfg {
    pub level: LogLevel,
}

#[derive(Debug, Clone, PartialEq)]
pub struct FusionConfig {
    pub display: DisplayCfg,
    pub frame: FrameCfg,
    pub memory: MemoryCfg,
    pub perf: PerfCfg,
    pub paths: PathsCfg,
    /// `[title]` 段：游戏自己的设置，键值原样透传（写的时机在进层前）。
    pub title: Vec<(String, String)>,
    pub tuning: TuningCfg,
    pub diag: DiagCfg,
    /// 认不出来的键：不报错，但必须让用户看见（可能是上游新增，也可能是拼错）。
    pub unmapped: Vec<(String, usize)>,
}

pub const BASE_FPS_ALLOWED: &[u32] = &[20, 30, 40, 60];

impl Default for FusionConfig {
    fn default() -> Self {
        Self {
            display: DisplayCfg {
                upscaler: Upscaler::D,
                mode: UpscalerMode::D,
                resolution: Resolution::D,
                sharpening: None,
            },
            frame: FrameCfg {
                base_fps: None,
                generator: FrameGenerator::D,
                generation: FrameGeneration::D,
                reflex: Reflex::D,
            },
            memory: MemoryCfg {
                stream_budget_mb: None,
                stream_percent: None,
                texture_detail: TextureDetail::D,
                kept_mips_mb: None,
                pack_copies: None,
                blob_cache_mb: None,
            },
            perf: PerfCfg {
                compile_workers: None,
                subrender_workers: None,
            subrender_threads: None,
                pipeline_wait_ms: None,
                quad_prewarm: None,
                preload: None,
                quad_variant_wait: None,
            },
            paths: PathsCfg::default(),
        title: Vec::new(),
            tuning: TuningCfg {
                process_priority: ProcessPriority::AboveNormal,
                shader_heap: ShaderHeap::D,
                shader_heap_mb: None,
                log_environment: true,
                telemetry_seconds: 15,
            },
            diag: DiagCfg { level: LogLevel::D },
            unmapped: Vec::new(),
        }
    }
}

/// `on`/`off`（也收 1/0、true/false、yes/no），与上游那些布尔开关的读法一致。
fn parse_bool(raw: &str) -> Option<bool> {
    match raw.trim().trim_matches('"').to_ascii_lowercase().as_str() {
        "1" | "on" | "true" | "yes" => Some(true),
        "0" | "off" | "false" | "no" => Some(false),
        _ => None,
    }
}

fn enum_of<T: Copy>(
    raw: &str,
    line: usize,
    allowed: &'static [&'static str],
    parse: fn(&str) -> Option<T>,
    key: &str,
    out: &mut Vec<Diag>,
) -> Option<T> {
    match parse(raw) {
        Some(v) => Some(v),
        None => {
            out.push(Diag::new(
                line,
                format!("`{key}` 的取值 `{raw}` 不认识；只接受：{}", allowed.join(" / ")),
            ));
            None
        }
    }
}

impl FusionConfig {
    pub fn parse(src: &str) -> Result<Self, Vec<Diag>> {
        let doc = match Doc::parse(src) {
            Ok(d) => d,
            Err(e) => return Err(vec![e]),
        };
        let mut cfg = FusionConfig::default();
        let mut errs: Vec<Diag> = Vec::new();

        let known: &[&str] = &["display", "frame", "memory", "perf", "paths", "title", "tuning", "diag"];

        for (section, key, raw, line) in flatten(&doc) {
            let slot = (section.as_str(), key.as_str());
            // `[title]` 是"把游戏自己的设置写进去"的通用段：键由游戏定义，
            // 我们不做枚举，原样收下，交给运行时在进层前写 settings.ini。
            if section == "title" {
                if raw.is_empty() {
                    errs.push(Diag::new(line, format!("`{key}` 缺值")));
                } else {
                    cfg.title.push((key.clone(), raw.clone()));
                }
                continue;
            }
            match slot {
                ("display", "upscaler") => {
                    if let Some(v) = enum_of(&raw, line, Upscaler::ALL, Upscaler::parse, key.as_str(), &mut errs) {
                        cfg.display.upscaler = v;
                    }
                }
                ("display", "mode") => {
                    if let Some(v) = enum_of(&raw, line, UpscalerMode::ALL, UpscalerMode::parse, key.as_str(), &mut errs) {
                        cfg.display.mode = v;
                    }
                }
                ("display", "resolution") => {
                    if let Some(v) = enum_of(&raw, line, Resolution::ALL, Resolution::parse, key.as_str(), &mut errs) {
                        cfg.display.resolution = v;
                    }
                }
                ("display", "sharpening") => match raw.parse::<f32>() {
                    Ok(f) if (0.0..=1.0).contains(&f) => cfg.display.sharpening = Some(f),
                    _ => errs.push(Diag::new(line, format!("`sharpening` 需要 0.0–1.0，这里给了 `{raw}`"))),
                },
                ("frame", "base_fps") => match raw.parse::<u32>() {
                    Ok(n) if BASE_FPS_ALLOWED.contains(&n) => cfg.frame.base_fps = Some(n),
                    _ => errs.push(Diag::new(
                        line,
                        format!("`base_fps` 只接受 20 / 30 / 40 / 60，这里给了 `{raw}`"),
                    )),
                },
                ("frame", "generator") => {
                    if let Some(v) = enum_of(&raw, line, FrameGenerator::ALL, FrameGenerator::parse, key.as_str(), &mut errs) {
                        cfg.frame.generator = v;
                    }
                }
                ("frame", "generation") => {
                    if let Some(v) = enum_of(&raw, line, FrameGeneration::ALL, FrameGeneration::parse, key.as_str(), &mut errs) {
                        cfg.frame.generation = v;
                    }
                }
                ("frame", "reflex") => {
                    if let Some(v) = enum_of(&raw, line, Reflex::ALL, Reflex::parse, key.as_str(), &mut errs) {
                        cfg.frame.reflex = v;
                    }
                }
                ("memory", "stream_budget") => {
                    if raw.eq_ignore_ascii_case("default") || raw.eq_ignore_ascii_case("auto") {
                        cfg.memory.stream_budget_mb = None;
                    } else {
                        match raw.parse::<u32>() {
                            Ok(n) if (512..=65536).contains(&n) => cfg.memory.stream_budget_mb = Some(n),
                            _ => errs.push(Diag::new(
                                line,
                                format!("`stream_budget` 需要 default 或 512–65536 的 MiB 数，这里给了 `{raw}`"),
                            )),
                        }
                    }
                }
                ("memory", "texture_detail") => {
                    if let Some(v) = enum_of(&raw, line, TextureDetail::ALL, TextureDetail::parse, key.as_str(), &mut errs) {
                        cfg.memory.texture_detail = v;
                    }
                }
                ("memory", "stream_percent") => match raw.parse::<u8>() {
                    Ok(n) if (20..=55).contains(&n) => cfg.memory.stream_percent = Some(n),
                    _ => errs.push(Diag::new(
                        line,
                        format!("`stream_percent` 需要 20–55 的百分比，这里给了 `{raw}`"),
                    )),
                },
                ("memory", "kept_mips_mb") => match raw.parse::<u32>() {
                    Ok(n) => cfg.memory.kept_mips_mb = Some(n),
                    Err(_) => errs.push(Diag::new(line, format!("`kept_mips_mb` 需要整数 MiB，这里给了 `{raw}`"))),
                },
                ("perf", "compile_workers") => {
                    if raw.eq_ignore_ascii_case("auto") {
                        cfg.perf.compile_workers = None;
                    } else {
                        match raw.parse::<u8>() {
                            Ok(n) if (1..=32).contains(&n) => cfg.perf.compile_workers = Some(n),
                            _ => errs.push(Diag::new(
                                line,
                                format!("`compile_workers` 需要 auto 或 1–32，这里给了 `{raw}`"),
                            )),
                        }
                    }
                }
                ("perf", "subrender_threads") => match raw.parse::<u8>() {
                    Ok(n) if n == 5 || n == 8 => cfg.perf.subrender_threads = Some(n),
                    _ => errs.push(Diag::new(
                        line,
                        format!("`subrender_threads` 只接受 5 或 8，这里给了 `{raw}`"),
                    )),
                },
                ("perf", "subrender_workers") => match raw.parse::<u8>() {
                    Ok(n) if (5..=8).contains(&n) => cfg.perf.subrender_workers = Some(n),
                    _ => errs.push(Diag::new(
                        line,
                        format!("`subrender_workers` 需要 5–8，这里给了 `{raw}`"),
                    )),
                },
                ("perf", "pipeline_wait_ms") => match raw.parse::<u32>() {
                    Ok(n) if (100..=60000).contains(&n) => cfg.perf.pipeline_wait_ms = Some(n),
                    _ => errs.push(Diag::new(
                        line,
                        format!("`pipeline_wait_ms` 需要 100–60000 的毫秒数，这里给了 `{raw}`"),
                    )),
                },
                ("perf", "quad_prewarm") => match parse_bool(&raw) {
                    Some(v) => cfg.perf.quad_prewarm = Some(v),
                    None => errs.push(Diag::new(
                        line,
                        format!("`quad_prewarm` 需要 on/off（或 1/0、true/false），这里给了 `{raw}`"),
                    )),
                },
                ("perf", "quad_variant_wait") => match parse_bool(&raw) {
                    Some(v) => cfg.perf.quad_variant_wait = Some(v),
                    None => errs.push(Diag::new(
                        line,
                        format!("`quad_variant_wait` 需要 on/off，这里给了 `{raw}`"),
                    )),
                },
                ("perf", "preload") => match parse_bool(&raw) {
                    Some(v) => cfg.perf.preload = Some(v),
                    None => errs.push(Diag::new(
                        line,
                        format!("`preload` 需要 on/off（或 1/0、true/false），这里给了 `{raw}`"),
                    )),
                },
                ("memory", "blob_cache_mb") => match raw.parse::<u32>() {
                    Ok(n) if (16..=8192).contains(&n) => cfg.memory.blob_cache_mb = Some(n),
                    _ => errs.push(Diag::new(
                        line,
                        format!("`blob_cache_mb` 需要 16–8192 的 MiB 数，这里给了 `{raw}`"),
                    )),
                },
                ("memory", "pack_copies") => match parse_bool(&raw) {
                    Some(v) => cfg.memory.pack_copies = Some(v),
                    None => errs.push(Diag::new(
                        line,
                        format!("`pack_copies` 需要 on/off（或 1/0、true/false），这里给了 `{raw}`"),
                    )),
                },
                ("tuning", "process_priority") => {
                    if let Some(v) = enum_of(&raw, line, ProcessPriority::ALL, ProcessPriority::parse, key.as_str(), &mut errs) {
                        cfg.tuning.process_priority = v;
                    }
                }
                ("paths", "game_dir") => {
                    if raw.is_empty() {
                        errs.push(Diag::new(line, "`game_dir` 不能为空".to_string()));
                    } else {
                        cfg.paths.game_dir = Some(raw.clone());
                    }
                }
                ("tuning", "shader_heap") => {
                    let word = raw.trim().to_ascii_lowercase();
                    if word == "auto" {
                        cfg.tuning.shader_heap = ShaderHeap::D;
                        cfg.tuning.shader_heap_mb = None;
                    } else if word == "off" || word == "none" {
                        cfg.tuning.shader_heap = ShaderHeap::Off;
                        cfg.tuning.shader_heap_mb = None;
                    } else {
                        match word.parse::<u32>() {
                            Ok(n) if (256..=4096).contains(&n) => {
                                cfg.tuning.shader_heap = ShaderHeap::D;
                                cfg.tuning.shader_heap_mb = Some(n);
                            }
                            _ => errs.push(Diag::new(
                                line,
                                format!("`shader_heap` 需要 auto / off / 256–4096 的数字，这里给了 `{raw}`"),
                            )),
                        }
                    }
                }
                ("tuning", "telemetry_seconds") => match raw.parse::<u32>() {
                    Ok(n) if n <= 600 => cfg.tuning.telemetry_seconds = n,
                    _ => errs.push(Diag::new(
                        line,
                        format!("`telemetry_seconds` 需要 0–600，这里给了 `{raw}`"),
                    )),
                },
                ("tuning", "log_environment") => match parse_bool(&raw) {
                    Some(v) => cfg.tuning.log_environment = v,
                    None => errs.push(Diag::new(
                        line,
                        format!("`log_environment` 需要 on/off，这里给了 `{raw}`"),
                    )),
                },
                ("diag", "log_level") => {
                    if let Some(v) = enum_of(&raw, line, LogLevel::ALL, LogLevel::parse, key.as_str(), &mut errs) {
                        cfg.diag.level = v;
                    }
                }
                _ => {
                    if !known.contains(&section.as_str()) && !section.is_empty() {
                        errs.push(Diag::new(
                            line,
                            format!("未知的段 `[{section}]`；只接受 [display] [frame] [memory] [perf] [paths] [tuning] [diag]"),
                        ));
                    } else {
                        cfg.unmapped.push((format!("{section}.{key}"), line));
                    }
                }
            }
        }

        // Changing providers by hand can leave an old multi-frame rate in
        // the INI. GooseFG generates one midpoint, and never enables itself.
        if cfg.frame.generator == FrameGenerator::Goosefg
            && matches!(cfg.frame.generation, FrameGeneration::X3 | FrameGeneration::X4 | FrameGeneration::X5 | FrameGeneration::X6)
        {
            cfg.frame.generation = FrameGeneration::X2;
        }

        if errs.is_empty()
            && let Err(mut more) = cfg.cross_check()
        {
            errs.append(&mut more);
        }

        if errs.is_empty() { Ok(cfg) } else { Err(errs) }
    }

    /// 跨字段约束。上游有几条组合是必然无效的，在这里提前拦掉。
    fn cross_check(&self) -> Result<(), Vec<Diag>> {
        let mut e = Vec::new();

        // 帧生成需要一个超分器：上游注释明确写 "Needs DLSS, FSR or DittoSR upscaling"。
        if self.frame.generation != FrameGeneration::Off
            && self.frame.generation != FrameGeneration::D
        {
            let has_upscaler = matches!(
                self.display.upscaler,
                Upscaler::Dlss | Upscaler::Fsr | Upscaler::Xess | Upscaler::DittoSr
            );
            if !has_upscaler {
                e.push(Diag::new(
                    0,
                    "开了帧生成但没有可用的超分器：`display.upscaler` 需要是 dlss / fsr / xess / dittosr",
                ));
            }
        }

        // mvfg 是层自带的生成器，任何卡都能跑；dlss 需要 Ada 或 MFG Unlocker。
        // 这里不判卡型：宿主能力由运行时探测决定，解析期不该猜。
        if e.is_empty() {
            Ok(())
        } else {
            Err(e)
        }
    }

    /// 生成上游 `data/<title>/settings.ini` 的正文（只写 `[picture]` 段）。
    ///
    /// 只输出被显式设置过的键，其余留给上游默认——这保证"fusion 不接管你没要求的东西"。
    pub fn to_settings_ini(&self) -> String {
        let mut s = String::new();
        s.push_str("[picture]\n");
        let mut push = |k: &str, v: &str| {
            s.push_str(k);
            s.push_str(" = ");
            s.push_str(v);
            s.push('\n');
        };
        if self.display.resolution != Resolution::D {
            push("resolution", self.display.resolution.as_str());
        }
        if self.display.upscaler != Upscaler::D {
            push("upscaler", self.display.upscaler.as_str());
        }
        if self.display.mode != UpscalerMode::D {
            push("upscaler_mode", self.display.mode.as_str());
        }
        if let Some(f) = self.display.sharpening {
            push("upscaler_sharpening", &format!("{f:.1}"));
        }
        if self.frame.generation != FrameGeneration::D {
            push("frame_generation", self.frame.generation.as_str());
        }
        if self.frame.generator != FrameGenerator::D {
            push("frame_generator", self.frame.generator.as_str());
        }
        if self.frame.reflex != Reflex::D {
            push("reflex", self.frame.reflex.as_str());
        }
        if self.memory.texture_detail != TextureDetail::D {
            push("texture_detail", self.memory.texture_detail.as_str());
        }
        s
    }

    /// 生成 `options.ini` 的正文。
    pub fn to_options_ini(&self) -> String {
        let fps = self.frame.base_fps.unwrap_or(30);
        let budget = match self.memory.stream_budget_mb {
            None => "default".to_string(),
            Some(n) => n.to_string(),
        };
        format!("frame_rate = {fps}\nstream_budget = {budget}\n")
    }

    /// 画面类设置翻译成上游读的环境变量。
    ///
    /// 为什么走环境变量而不是写 `settings.ini`：
    ///   - 不用知道标题 id（写文件要落到 `data/<标题id>/settings.ini`）
    ///   - 上游每个选项的注释都写明"`LARP_X` wins over it"，环境变量优先级更高
    ///   - 不产生半写状态（写文件可能被中途打断，留下坏配置）
    ///
    /// 变量名逐个在 `larp-hle/src/settings.rs` 与 `apps/larp/src/run.rs` 里确认过，
    /// 没有一个是猜的。取值也用上游接受的那套名字（`env_values()` 写明档位名可用）。
    ///
    /// 只输出**显式设置过**的项：没设置的保持 `default`，也就是交给标题自己的值。
    pub fn to_upstream_env(&self) -> Vec<(String, String)> {
        let mut v = Vec::new();
        let mut push = |k: &str, val: &str| v.push((k.to_string(), val.to_string()));

        if self.display.upscaler != Upscaler::D {
            push("LARP_UPSCALER", self.display.upscaler.as_str());
        }
        if self.display.mode != UpscalerMode::D {
            // 这个变量收档位名，也收 0.33–1 的数字；给名字更可读。
            push("LARP_UPSCALER_SCALE", self.display.mode.as_str());
        }
        if self.display.resolution != Resolution::D {
            push("LARP_RESOLUTION", self.display.resolution.as_str());
        }
        if self.frame.generation != FrameGeneration::D {
            push("LARP_FRAME_GENERATION", self.frame.generation.as_str());
        }
        if self.frame.generator != FrameGenerator::D {
            push("LARP_FRAME_GENERATOR", self.frame.generator.as_str());
        }
        if self.frame.reflex != Reflex::D {
            push("LARP_REFLEX", self.frame.reflex.as_str());
        }
        if let Some(pct) = self.memory.stream_percent {
            push("FUSION_STREAM_BUDGET_PERCENT", &pct.to_string());
        }
        if self.memory.texture_detail != TextureDetail::D {
            push("LARP_TEXTURE_DETAIL", self.memory.texture_detail.as_str());
        }
        if let Some(fps) = self.frame.base_fps {
            push("LARP_FRAME_RATE", &fps.to_string());
        }
        if let Some(strength) = self.display.sharpening {
            push("LARP_SHARPENING", &strength.to_string());
        }
        if let Some(workers) = self.perf.subrender_workers {
            push("LARP_SUBRENDER_WORKERS", &workers.to_string());
        }
        if let Some(ms) = self.perf.pipeline_wait_ms {
            push("LARP_PIPELINE_WAIT_MS", &ms.to_string());
        }
        // 进程内保留的管线 blob：挡住"现场创建管线时重新读盘"的卡顿。
        // 上游 `blobs.rs:126` 的 `retained_cap` 只接受纯数字（MiB）。
        if let Some(mb) = self.memory.blob_cache_mb {
            push("LARP_PIPELINE_BLOBS_MEMORY_MB", &mb.to_string());
        }
        // 四边形变体预热：上游 `make.rs:1862` 的 `parse_quad_prewarm` 只认 "1"。
        // 它消除的是"变体管线没做好时先用基础管线整画"的抖动式闪烁。
        if let Some(on) = self.perf.quad_prewarm {
            push("LARP_QUAD_PREWARM", if on { "1" } else { "0" });
        }
        // 整批预加载：把那 14.8 秒的现场建管线挪到加载阶段。
        if let Some(on) = self.perf.preload {
            push("LARP_PRELOAD", if on { "1" } else { "0" });
        }
        // 等四边形变体：修阴影频闪。上游 `make.rs:1048` 只认 "1"。
        if let Some(on) = self.perf.quad_variant_wait {
            push("LARP_QUAD_VARIANT_WAIT", if on { "1" } else { "0" });
        }
        v
    }

    /// 启动时需要的环境变量。变量名来自上游 `launch.ps1` 实际读取的那几个。
    pub fn to_launch_env(&self, paths: &Paths) -> Vec<(String, String)> {
        let mut v = vec![
            ("LARP_CACHE_DIR".to_string(), paths.cache.clone()),
            ("LARP_DATA_DIR".to_string(), paths.data.clone()),
            ("LARP_DLSS_PATH".to_string(), paths.dlss.clone()),
            ("LARP_FSR_PATH".to_string(), paths.fsr.clone()),
        ];
        if let Some(n) = self.frame.base_fps {
            v.push(("LARP_FRAME_RATE".to_string(), n.to_string()));
        }
        v
    }

    /// 这一层没能翻译到上游的项。必须出现在日志和报告里，不许静默丢弃。
    pub fn untranslated(&self) -> Vec<&'static str> {
        let mut v = Vec::new();
        if self.memory.kept_mips_mb.is_some() {
            v.push("memory.kept_mips_mb");
        }
        if self.perf.compile_workers.is_some() {
            v.push("perf.compile_workers");
        }
        v
    }
}

fn flatten(doc: &Doc) -> Vec<(String, String, String, usize)> {
    let mut out = Vec::new();
    let mut cur = String::new();
    for it in &doc.items {
        match it {
            crate::ini::Item::Section { name, .. } => cur = name.clone(),
            crate::ini::Item::Key { key, value, line } => {
                if let Some(s) = value.as_str() {
                    out.push((cur.clone(), key.clone(), s.trim().to_string(), *line));
                } else {
                    // 列表值在配置里没有合法语义：留给上层报错。
                    out.push((cur.clone(), key.clone(), value.to_list().join(","), *line));
                }
            }
        }
    }
    out
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Paths {
    pub cache: String,
    pub data: String,
    pub dlss: String,
    pub fsr: String,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Profile {
    pub id: &'static str,
    pub vram_min_gb: u32,
    pub vram_max_gb: u32,
}

/// 按显存选档。这是 fusion 相对上游唯一有结构性优势的地方：上游默认按 16 GB 调。
pub const PROFILES: &[Profile] = &[
    Profile { id: "vram-6gb-1080p", vram_min_gb: 0, vram_max_gb: 6 },
    Profile { id: "vram-8gb-1080p", vram_min_gb: 7, vram_max_gb: 9 },
    Profile { id: "vram-10-12gb-1440p", vram_min_gb: 10, vram_max_gb: 12 },
    Profile { id: "vram-16gb-plus", vram_min_gb: 13, vram_max_gb: 1024 },
];

pub fn profile_for(vram_gb: u32) -> &'static Profile {
    PROFILES
        .iter()
        .find(|p| vram_gb >= p.vram_min_gb && vram_gb <= p.vram_max_gb)
        .unwrap_or(&PROFILES[PROFILES.len() - 1])
}

/// 8 GB 档的推荐配置：先把基帧压稳到 30，再 2x 到 60。
///
/// 这不是"最高画质"，是"最稳的 60 输出帧"。两者经常相反。
///
/// **`texture_detail` 必须是 `1 level down`**，这一条是实测出来的：
/// 用 `default` 在 3060 Ti 上跑游戏内，日志出现
///
/// ```text
/// streamed memory: 20,030,194 refusals of 2,754,594 MB in all
/// in use 2418.6 MB of a 2418.6 MB budget (automatic for this card's memory)
/// ```
///
/// 也就是流式预算被顶满、几乎每个额外请求都被拒绝，帧率中位数只有 23 fps。
/// 降一级纹理细节把预算需求压下去，才有空间给几何和帧生成。
pub fn recommended_8gb() -> FusionConfig {
    FusionConfig {
        display: DisplayCfg {
            upscaler: Upscaler::Dlss,
            mode: UpscalerMode::Performance,
            resolution: Resolution::R1920x1080,
            sharpening: Some(0.3),
        },
        frame: FrameCfg {
            base_fps: Some(30),
            generator: FrameGenerator::Mvfg,
            generation: FrameGeneration::X2,
            reflex: Reflex::On,
        },
        memory: MemoryCfg {
            stream_budget_mb: None,
            // 1/3（上游默认）在 8 GB 卡上会被顶满：2,418.6 / 2,418.6 MB，
            // 2,000 万次请求被拒，而显存还空着约 1.7 GB。给到 40%。
            stream_percent: Some(40),
            // 不降纹理细节 → 流式预算同样饱和 → 帧率掉到 10–23 fps。
            texture_detail: TextureDetail::Down1,
            kept_mips_mb: None,
            pack_copies: None,
            blob_cache_mb: None,
        },
        perf: PerfCfg {
            compile_workers: None,
            subrender_workers: None,
            subrender_threads: None,
            pipeline_wait_ms: None,
            quad_prewarm: None,
            preload: None,
            quad_variant_wait: None,
        },
        paths: PathsCfg::default(),
        title: Vec::new(),
        tuning: TuningCfg {
            process_priority: ProcessPriority::AboveNormal,
            shader_heap: ShaderHeap::D,
            shader_heap_mb: None,
            log_environment: true,
            telemetry_seconds: 15,
        },
        diag: DiagCfg { level: LogLevel::Info },
        unmapped: Vec::new(),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const SAMPLE: &str = "\
[display]
upscaler = dlss
mode = performance
resolution = 1920x1080

[frame]
base_fps = 30
generator = mvfg
generation = 2x
reflex = on

[memory]
stream_budget = default
texture_detail = 2 levels down
";

    #[test]
    fn parses_the_8gb_intent() {
        let c = FusionConfig::parse(SAMPLE).unwrap();
        assert_eq!(c.display.upscaler, Upscaler::Dlss);
        assert_eq!(c.display.mode, UpscalerMode::Performance);
        assert_eq!(c.frame.base_fps, Some(30));
        assert_eq!(c.frame.generation, FrameGeneration::X2);
        assert_eq!(c.frame.generator, FrameGenerator::Mvfg);
        assert_eq!(c.memory.stream_budget_mb, None);
        assert_eq!(c.memory.texture_detail, TextureDetail::Down2);
    }

    #[test]
    fn rejects_bad_value_with_line() {
        let err = FusionConfig::parse("[display]\nmode = ultra\n").unwrap_err();
        assert_eq!(err.len(), 1);
        assert_eq!(err[0].line, 2);
        assert!(err[0].msg.contains("ultra"));
    }

    #[test]
    fn rejects_unknown_section_but_only_warns_on_unknown_key() {
        let err = FusionConfig::parse("[pictur]\nupscaler = dlss\n").unwrap_err();
        assert!(err[0].msg.contains("未知的段"));

        let c = FusionConfig::parse("[display]\nupscaler = dlss\nnonsense = 1\n").unwrap();
        assert_eq!(c.unmapped.len(), 1);
        assert_eq!(c.unmapped[0].0, "display.nonsense");
    }

    #[test]
    fn vodka_widescreen_output_presets() {
        for resolution in ["1280x800", "1680x1050", "1920x1200", "2560x1600", "3840x2400",
            "2560x1080", "3840x1600", "5120x1440", "5120x2160"] {
            let cfg = FusionConfig::parse(&format!("[display]\nresolution = {resolution}\n")).unwrap();
            assert!(cfg.to_upstream_env().iter().any(|(k, v)| k == "LARP_RESOLUTION" && v == resolution));
        }
    }

    #[test]
    fn goosefg_limits_explicit_rates_but_preserves_off_and_default() {
        for (rate, expected) in [
            ("off", FrameGeneration::Off), ("default", FrameGeneration::D),
            ("2x", FrameGeneration::X2), ("3x", FrameGeneration::X2), ("6x", FrameGeneration::X2),
        ] {
            let input = format!("[display]\nupscaler = fsr\n[frame]\ngenerator = goosefg\ngeneration = {rate}\n");
            let cfg = FusionConfig::parse(&input).unwrap();
            assert_eq!(cfg.frame.generator, FrameGenerator::Goosefg);
            assert_eq!(cfg.frame.generation, expected);
            assert!(cfg.to_settings_ini().contains("frame_generator = goosefg"));
            assert!(cfg.to_upstream_env().iter().any(|(k, v)| k == "LARP_FRAME_GENERATOR" && v == "goosefg"));
        }
        let cfg = FusionConfig::parse("[display]\nupscaler = fsr\n[frame]\ngenerator = mvfg\ngeneration = 6x").unwrap();
        assert_eq!(cfg.frame.generation, FrameGeneration::X6);
    }

    #[test]
    fn xess_super_resolution_is_independent_of_frame_generation() {
        for rate in ["off", "2x"] {
            let input = format!("[display]\nupscaler = xess\nmode = quality\n[frame]\ngenerator = fsr\ngeneration = {rate}\n");
            let cfg = FusionConfig::parse(&input).unwrap();
            assert_eq!(cfg.display.upscaler, Upscaler::Xess);
            assert!(cfg.to_settings_ini().contains("upscaler = xess"));
            assert!(cfg.to_upstream_env().iter().any(|(k, v)| k == "LARP_UPSCALER" && v == "xess"));
        }
        let off = FusionConfig::parse("[display]\nupscaler = off\n[frame]\ngeneration = off\n").unwrap();
        assert!(off.to_upstream_env().iter().any(|(k, v)| k == "LARP_UPSCALER" && v == "off"));
    }

    #[test]
    fn frame_generation_requires_an_upscaler() {
        let err = FusionConfig::parse("[display]\nupscaler = off\n[frame]\ngeneration = 2x\n")
            .unwrap_err();
        assert!(err[0].msg.contains("超分器"));
    }

    #[test]
    fn emits_only_explicitly_set_keys() {
        let c = recommended_8gb();
        let ini = c.to_settings_ini();
        assert!(ini.contains("upscaler = dlss"));
        assert!(ini.contains("upscaler_mode = performance"));
        assert!(ini.contains("frame_generation = 2x"));
        assert!(ini.contains("frame_generator = mvfg"));
        assert!(ini.contains("resolution = 1920x1080"));
        // 实测：8 GB 档不降纹理细节会让流式预算 100% 饱和，所以这一项必须显式给
        assert!(ini.contains("texture_detail = 1 level down"));
    }

    #[test]
    fn options_ini_defaults_to_30() {
        let c = recommended_8gb();
        assert_eq!(c.to_options_ini(), "frame_rate = 30\nstream_budget = default\n");
    }

    #[test]
    fn launch_env_names_match_upstream_launch_ps1() {
        let c = recommended_8gb();
        let p = Paths {
            cache: "C:\\c".into(),
            data: "D:\\d".into(),
            dlss: "E:\\dlss".into(),
            fsr: "E:\\fsr".into(),
        };
        let env = c.to_launch_env(&p);
        let keys: Vec<&str> = env.iter().map(|(k, _)| k.as_str()).collect();
        assert_eq!(
            keys,
            vec!["LARP_CACHE_DIR", "LARP_DATA_DIR", "LARP_DLSS_PATH", "LARP_FSR_PATH", "LARP_FRAME_RATE"]
        );
    }

    #[test]
    fn profile_matching_covers_8gb_card() {
        assert_eq!(profile_for(8).id, "vram-8gb-1080p");
        assert_eq!(profile_for(6).id, "vram-6gb-1080p");
        assert_eq!(profile_for(16).id, "vram-16gb-plus");
    }

    #[test]
    fn upstream_env_uses_only_verified_names() {
        let c = recommended_8gb();
        let env = c.to_upstream_env();
        let map: std::collections::BTreeMap<_, _> = env.iter().cloned().collect();

        // 8 GB 档该设的六项
        assert_eq!(map.get("LARP_UPSCALER").map(String::as_str), Some("dlss"));
        assert_eq!(map.get("LARP_UPSCALER_SCALE").map(String::as_str), Some("performance"));
        assert_eq!(map.get("LARP_RESOLUTION").map(String::as_str), Some("1920x1080"));
        assert_eq!(map.get("LARP_FRAME_GENERATION").map(String::as_str), Some("2x"));
        assert_eq!(map.get("LARP_FRAME_GENERATOR").map(String::as_str), Some("mvfg"));
        assert_eq!(map.get("LARP_REFLEX").map(String::as_str), Some("on"));
        // 实测必需：不降纹理细节时流式预算 100% 饱和（2,418.6/2,418.6 MB），
        // 帧率中位数只有 23 fps。所以 8 GB 档必须显式给这一项。
        assert_eq!(
            map.get("LARP_TEXTURE_DETAIL").map(String::as_str),
            Some("1 level down")
        );
        // The in-process runtime uses to_upstream_env, not to_launch_env.
        assert_eq!(map.get("LARP_FRAME_RATE").map(String::as_str), Some("30"));
    }

    #[test]
    fn the_non_quality_switches_reach_the_environment() {
        // 这三个开关都不改画质，只改缓存/预热/线程；值必须是上游认的形式：
        // `parse_quad_prewarm` 只认 "1"，`preload_asked` 认 "1"/"on"…，
        // `retained_cap` 只认数字。
        let c = FusionConfig::parse(
            "[perf]\nquad_prewarm = on\npreload = on\n[memory]\nblob_cache_mb = 512\n",
        )
        .expect("都该接受");
        let env = c.to_upstream_env();
        let get = |k: &str| env.iter().find(|(n, _)| n == k).map(|(_, v)| v.clone());
        assert_eq!(get("LARP_QUAD_PREWARM").as_deref(), Some("1"));
        assert_eq!(get("LARP_PRELOAD").as_deref(), Some("1"));
        assert_eq!(get("LARP_PIPELINE_BLOBS_MEMORY_MB").as_deref(), Some("512"));
    }

    #[test]
    fn explicit_off_is_forwarded_and_unset_keeps_upstream_default() {
        let c = FusionConfig::parse("[perf]\nquad_prewarm = off\npreload = off\n").expect("接受");
        let env = c.to_upstream_env();
        assert!(env.iter().any(|(n, v)| n == "LARP_QUAD_PREWARM" && v == "0"), "{env:?}");
        assert!(env.iter().any(|(n, v)| n == "LARP_PRELOAD" && v == "0"), "{env:?}");
    }

    #[test]
    fn title_section_takes_any_key_verbatim() {
        // `[title]` 的键由游戏定义，我们不能枚举；这里锁住"原样收下、不报未识别"。
        let c = FusionConfig::parse(
            "[title]\ndirectional_shadow_quality = low\nwater_reflection_res_x = 256\n",
        )
        .expect("任何键都该接受");
        assert_eq!(
            c.title,
            vec![
                ("directional_shadow_quality".to_string(), "low".to_string()),
                ("water_reflection_res_x".to_string(), "256".to_string()),
            ]
        );
    }

    #[test]
    fn runtime_controls_reach_the_verified_upstream_keys() {
        let c = FusionConfig::parse("[display]\nsharpening = 0.3\n[perf]\nsubrender_workers = 5\npipeline_wait_ms = 250\nquad_variant_wait = off\n").unwrap();
        let env: std::collections::BTreeMap<_, _> = c.to_upstream_env().into_iter().collect();
        for (key,value) in [("LARP_SHARPENING","0.3"),("LARP_SUBRENDER_WORKERS","5"),("LARP_PIPELINE_WAIT_MS","250"),("LARP_QUAD_VARIANT_WAIT","0")] {
            assert_eq!(env.get(key).map(String::as_str),Some(value),"{key}");
        }
        assert!(FusionConfig::parse("").unwrap().to_upstream_env().is_empty());
    }

    #[test]
    fn stream_percent_maps_to_its_own_variable() {
        // 上游没有这个概念；这是 fusion 补丁自己的开关，名字也刻意用 FUSION_ 前缀。
        let c = FusionConfig::parse("[memory]\nstream_percent = 40\n").unwrap();
        let map: std::collections::BTreeMap<_, _> = c.to_upstream_env().into_iter().collect();
        assert_eq!(
            map.get("FUSION_STREAM_BUDGET_PERCENT").map(String::as_str),
            Some("40")
        );

        // 未设 → 不出现，引擎侧保持上游的 1/3
        let d = FusionConfig::parse("[memory]\n[display]\n").unwrap();
        let m2: std::collections::BTreeMap<_, _> = d.to_upstream_env().into_iter().collect();
        assert!(!m2.contains_key("FUSION_STREAM_BUDGET_PERCENT"));

        // 越界要报错，且带行号
        let err = FusionConfig::parse("[memory]\nstream_percent = 90\n").unwrap_err();
        assert_eq!(err[0].line, 2);
        assert!(err[0].msg.contains("20–55"));
    }

    #[test]
    fn upstream_env_is_empty_for_an_all_default_config() {
        let c = FusionConfig::parse("[display]\n[frame]\n").unwrap();
        assert!(c.to_upstream_env().is_empty(), "{:?}", c.to_upstream_env());
    }

    #[test]
    fn upstream_env_skips_defaults_but_keeps_explicit_ones() {
        let c = FusionConfig::parse(
            "[display]\nupscaler = fsr\n[frame]\ngeneration = 3x\nreflex = boost\n",
        )
        .unwrap();
        let map: std::collections::BTreeMap<_, _> = c.to_upstream_env().into_iter().collect();
        assert_eq!(map.get("LARP_UPSCALER").map(String::as_str), Some("fsr"));
        assert_eq!(map.get("LARP_FRAME_GENERATION").map(String::as_str), Some("3x"));
        assert_eq!(map.get("LARP_REFLEX").map(String::as_str), Some("boost"));
        // mode 未设 → 不出现
        assert!(!map.contains_key("LARP_UPSCALER_SCALE"));
    }
}
