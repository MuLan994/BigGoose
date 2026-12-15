//! `fusion-core`：融合运行时的自有层。
//!
//! 这一层**不依赖任何 larp-* crate**，也不碰 D3D12。它只做四件事：
//!
//! | 模块 | 职责 |
//! |---|---|
//! | [`config`] | 自有配置 schema，翻译成上游真正读的 ini 与环境变量 |
//! | [`registry`] | 替换着色器语料注册表：溯源、门控、冲突检测 |
//! | [`logfmt`] | 固定形状的结构化日志，可 grep、可回灌 |
//! | [`report`] | 一份可粘贴的诊断报告，带退出码解释与路径脱敏 |
//!
//! 拆出来的理由很实际：这四件事是融合方案里**唯一能离线验证**的部分。
//! 图形后端必须插卡才能测，但配置映射、语料冲突、日志格式、报告内容
//! 可以在任何一台机器上 `cargo test` 全绿——群友报回来的每个 bug，
//! 都应该先在这里补一个测试。

pub mod cacheplan;
pub mod compile;
pub mod config;
pub mod ini;
pub mod logfmt;
pub mod registry;
pub mod report;
pub mod shaderbuild;

pub use cacheplan::{choose as choose_cache_dir, Choice as CacheChoice, Drive, Policy as CachePolicy, Where as CacheWhere};
pub use compile::{BuildContract, HeapSpec, Variant};
pub use config::{profile_for, recommended_8gb, FusionConfig, Paths, Profile, PROFILES};
pub use logfmt::{Event, Level, Ring};
pub use registry::{Gate, Registry, Severity, ShaderEntry};
pub use report::{explain_exit, redact, Hardware, Meta, ReportInput};
pub use shaderbuild::{plan as plan_shaders, run as shaderbuild_run, BuildReport, PlannedOutput};

pub const VERSION: &str = env!("CARGO_PKG_VERSION");

/// 启动自检：配置与语料任何一处有 error 都不许进游戏。
///
/// 返回要打进日志的行；调用方决定是退出还是继续。
pub fn startup_check(config_src: &str, registry_src: &str) -> Result<Vec<String>, Vec<String>> {
    let mut notes = Vec::new();
    let mut errs = Vec::new();

    match FusionConfig::parse(config_src) {
        Ok(c) => {
            notes.push(format!("config: ok, profile={}", c.diag.level.as_str()));
            for (k, line) in &c.unmapped {
                notes.push(format!("config: 未识别的键 `{k}`（第 {line} 行），已忽略"));
            }
            for k in c.untranslated() {
                notes.push(format!("config: `{k}` 暂无上游映射，未生效"));
            }
        }
        Err(diags) => {
            for d in diags {
                errs.push(format!("config 第 {} 行：{}", d.line, d.msg));
            }
        }
    }

    match Registry::parse(registry_src) {
        Ok(r) => {
            notes.push(format!("shaders: {}", r.summary()));
            for f in r.errors() {
                errs.push(format!("shaders 第 {} 行：{}", f.line, f.msg));
            }
            for f in r.warnings() {
                notes.push(format!("shaders 警告 第 {} 行：{}", f.line, f.msg));
            }
        }
        Err(diags) => {
            for d in diags {
                errs.push(format!("shaders 第 {} 行：{}", d.line, d.msg));
            }
        }
    }

    if errs.is_empty() {
        notes.push("startup_check: pass".to_string());
        Ok(notes)
    } else {
        Err(errs)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const CFG: &str = "\
[display]
upscaler = dlss
mode = performance

[frame]
base_fps = 30
generator = mvfg
generation = 2x
";

    const REG: &str = "\
[[shader]]
hash = \"191ecaed66eea3b1\"
kind = \"compute\"
source = \"src/191ecaed66eea3b1.hlsl\"
variants = [\"default\", \"heap-2097152\"]
fork = \"larpcity\"
git_ref = \"v1.3.1\"
";

    #[test]
    fn passes_on_good_input() {
        let notes = startup_check(CFG, REG).unwrap();
        assert!(notes.iter().any(|n| n.contains("startup_check: pass")));
    }

    #[test]
    fn fails_loudly_on_bad_config() {
        let errs = startup_check("[display]\nmode = ultra\n", REG).unwrap_err();
        assert!(errs[0].contains("第 2 行"));
    }

    #[test]
    fn fails_loudly_on_shader_conflict() {
        let bad = format!("{REG}{REG}");
        let errs = startup_check(CFG, &bad).unwrap_err();
        assert!(errs.iter().any(|e| e.contains("出现了第二次")));
    }
}
