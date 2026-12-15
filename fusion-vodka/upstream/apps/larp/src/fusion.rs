//! Translate the Fusion launcher profiles before Vodka starts its workers.
use std::ffi::OsStr;
use std::path::{Path, PathBuf};
use std::sync::OnceLock;

use anyhow::{Context, Result, bail};
use fusion_core::FusionConfig;

static PROFILE: OnceLock<FusionConfig> = OnceLock::new();

const THEME: &str = "bg=#10121c;bg-elevated=#141724;surface=#1b2030;surface-hover=#28334a;border=#2c3246;border-strong=#4b5975;fg=#f7f6fa;fg-muted=#a9b1c8;fg-subtle=#8994af;accent=#a4cfff;ok=#79e8c6;warn=#ffb28c;danger=#ff9991";

fn default_env(key: &str, value: impl AsRef<OsStr>) {
    if std::env::var_os(key).is_none() {
        // SAFETY: configure runs in main before the logger and worker threads start.
        unsafe { std::env::set_var(key, value) };
    }
}

pub(super) fn configure(write_log: bool) -> Result<bool> {
    let exe = std::env::current_exe()?;
    let dir = exe.parent().context("runtime directory")?;
    let explicit = std::env::var_os("FUSION_CONFIG");
    let ini = explicit.as_ref().map(PathBuf::from).unwrap_or_else(|| dir.join("config/fusion.ini"));
    if explicit.is_none() && !ini.exists() {
        return Ok(false);
    }
    let text = std::fs::read_to_string(&ini).with_context(|| format!("reading {}", ini.display()))?;
    let cfg = FusionConfig::parse(text.trim_start_matches('\u{feff}')).map_err(|rows| {
        anyhow::anyhow!("{}: {}", ini.display(), rows.iter().map(|d| format!("line {}: {}", d.line, d.msg)).collect::<Vec<_>>().join(", "))
    })?;
    if let Some((unknown, line)) = cfg.unmapped.first() {
        bail!("{}:{line}: unknown profile option {unknown}", ini.display());
    }
    // Allocate separate save and cache directories even when the parent launcher
    // was started in a shell configured for the main Fusion distribution.
    for (name, subdir) in [("LARP_CACHE_DIR", "cache"), ("LARP_DATA_DIR", "data"), ("LARP_SHADER_REPLACE", "shader-replace")] {
        unsafe { std::env::set_var(name, dir.join(subdir)) };
    }
    default_env("LARP_DLSS_PATH", dir.join("dlss"));
    default_env("LARP_FSR_PATH", dir.join("fsr"));
    default_env("LARP_OVERLAY_THEME", THEME);
    if let Some(game) = &cfg.paths.game_dir {
        default_env("LARP_GAME_DIR", game);
    }
    for (key, value) in cfg.to_upstream_env() {
        // Fusion stores the named preset. Vodka's settings loader and GPU both
        // consume its numeric render scale. Use Vodka's own preset table.
        if key == "LARP_UPSCALER_SCALE" {
            let preset = larp_game::settings::SETTINGS.iter()
                .find(|s| s.env == Some("LARP_UPSCALER_SCALE"))
                .and_then(|s| s.choices.iter().find(|p| p.text == value))
                .with_context(|| format!("unsupported Vodka upscaler preset: {value}"))?;
            default_env(&key, preset.value.to_string());
        } else {
            default_env(&key, value);
        }
    }
    if let Some(workers) = cfg.perf.compile_workers {
        default_env("LARP_PIPELINE_WORKERS", workers.to_string());
    }
    if write_log {
        crate::fusion_tee::start(&dir.join("logs/last.log"));
        // A stable per-run key for comparing samples, even when last.log is truncated in place.
        let stamp = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap_or_default();
        println!("Biggoose session {}-{}", stamp.as_millis(), std::process::id());
    }
    println!("Fusion / Vodka {} | profile {}", env!("VODKA_BUILD_ID"), ini.display());
    for key in [
        "LARP_UPSCALER", "LARP_UPSCALER_SCALE", "LARP_RESOLUTION", "LARP_FRAME_RATE",
        "LARP_FRAME_GENERATOR", "LARP_FRAME_GENERATION", "LARP_SUBRENDER_WORKERS", "LARP_FSR_VERSION",
        "LARP_TEXTURE_DETAIL", "LARP_REFLEX", "LARP_LAZY_PIPELINES", "LARP_MVFG_GHOST",
        "FUSION_STREAM_BUDGET_PERCENT", "LARP_PRELOAD", "LARP_WARM_SIBLINGS", "LARP_CUT_PSO_PRELOAD",
    ] {
        if let Ok(value) = std::env::var(key) { println!("  {key}={value}"); }
    }
    PROFILE.set(cfg).map_err(|_| anyhow::anyhow!("duplicate profile initialization"))?;
    Ok(true)
}

pub(super) fn apply_title(path: &Path) -> Result<()> {
    let Some(cfg) = PROFILE.get() else { return Ok(()) };
    let mut values = cfg.title.clone();
    for (key, _) in &mut values {
        if key == "object_detail_distance" {
            *key = "lod_scale".to_owned();
        }
    }
    crate::fusion_titleset::apply(path, &values).map_err(anyhow::Error::msg)?;
    Ok(())
}
