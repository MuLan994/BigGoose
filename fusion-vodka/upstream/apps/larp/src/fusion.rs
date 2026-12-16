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

// The two-bank Wave64-on-Wave32 path can trail reflections (Vodka #2789).
// Select the conservative path before any worker or shader-cache lookup.
// Keep the translator unchanged: explicit overrides and the original unset
// cache key must remain reachable without touching global Windows settings.
fn reflection_default(original: bool, inherited: bool) -> bool {
    !original && !inherited
}

// Reflect the two parsers in emit/lower.rs and subrender.rs. Only output
// Boolean values, never arbitrary text inherited from the environment.
fn switch_value(raw: Option<&str>, lighting: bool) -> bool {
    let Some(s) = raw.map(str::trim) else { return true };
    if lighting {
        !matches!(s, "0" | "false" | "off" | "no")
    } else {
        !(s == "0" || s.eq_ignore_ascii_case("off") || s.eq_ignore_ascii_case("false"))
    }
}

#[cfg(test)]
mod compatibility_tests {
    use super::*;
    #[test]
    fn only_an_unconfigured_biggoose_run_defaults_to_safe_reflections() {
        assert!(reflection_default(false, false));
        for state in [(true, false), (false, true), (true, true)] {
            assert!(!reflection_default(state.0, state.1));
        }
    }
    #[test]
    fn diagnostics_follow_the_translation_and_split_parsers() {
        for lighting in [true, false] {
            assert!(switch_value(None, lighting));
            assert!(switch_value(Some("1"), lighting));
            assert!(!switch_value(Some(" 0 "), lighting));
            assert!(!switch_value(Some("off"), lighting));
        }
        assert!(!switch_value(Some("FALSE"), false));
        assert!(switch_value(Some("FALSE"), true));
        assert!(switch_value(Some("no"), false));
        assert!(!switch_value(Some("no"), true));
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
    if reflection_default(
        std::env::var("BIGGOOSE_REFLECTIONS").as_deref() == Ok("original"),
        std::env::var_os("LARP_PINGPONG_EXCHANGE").is_some(),
    ) {
        default_env("LARP_PINGPONG_EXCHANGE", "0");
    }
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
        // Keep the first line unchanged for older performance readers. The
        // opaque label can also be shared after the launcher is restarted.
        if let Ok(id) = std::env::var("BIGGOOSE_RUN_ID")
            && valid_run_label(&id)
        {
            println!("Biggoose run {id}");
        }
    }
    println!("Fusion / Vodka {} | profile {}", env!("VODKA_BUILD_ID"), ini.display());
    for (name, lighting) in [
        ("LARP_PINGPONG_EXCHANGE", false), ("LARP_PROMOTE_BINDINGS", false),
        ("LARP_LIGHTING_SPLIT", true), ("LARP_P11_SPLIT", true),
    ] {
        println!("  {name}={}", u8::from(switch_value(std::env::var(name).ok().as_deref(), lighting)));
    }
    for key in [
        "LARP_UPSCALER", "LARP_UPSCALER_SCALE", "LARP_RESOLUTION", "LARP_FRAME_RATE",
        "LARP_FRAME_GENERATOR", "LARP_FRAME_GENERATION", "LARP_SUBRENDER_WORKERS", "LARP_FSR_VERSION",
        "LARP_TEXTURE_DETAIL", "LARP_REFLEX", "LARP_LAZY_PIPELINES", "LARP_MVFG_GHOST",
        "FUSION_STREAM_BUDGET_PERCENT", "LARP_PRELOAD", "LARP_WARM_SIBLINGS", "LARP_CUT_PSO_PRELOAD",
        "LARP_FG_PAUSE_SPEED", "LARP_D3D12_DRED",
    ] {
        if let Ok(value) = std::env::var(key) { println!("  {key}={value}"); }
    }
    PROFILE.set(cfg).map_err(|_| anyhow::anyhow!("duplicate profile initialization"))?;
    Ok(true)
}

fn valid_run_label(id: &str) -> bool {
    id.len() == 10 && id.bytes().all(|b| b.is_ascii_digit() || (b'a'..=b'f').contains(&b))
}

#[test]
fn anonymous_run_label_is_exactly_ten_lower_hex_digits() {
    assert!(valid_run_label("a00b123cde"));
    for id in ["", "A00B123CDE", "123456789", "12345678901", "123456789\n", "name=12345"] {
        assert!(!valid_run_label(id));
    }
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
