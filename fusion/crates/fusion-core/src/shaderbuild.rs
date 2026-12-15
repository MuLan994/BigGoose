//! 用编译契约驱动替换着色器的构建。
//!
//! 上游把这件事写死在 `apps/larp/build.rs` 里：源在 `shaders/replace/`，
//! 产物进 `target/shader-replace/`，编译器和参数硬编码在脚本里。
//!
//! 融合版换两个做法：
//!
//! 1. **契约来自数据**（`shaders/registry.toml` 的 `[build]` / `[[variant]]`），
//!    不是代码。换版本、加变体、改优化开关都只改数据。
//! 2. **产物放哪儿由调用方决定**。层用 `LARP_SHADER_REPLACE` 指定根目录，
//!    所以完全可以编到 `<安装目录>/shaders/replace`，不必去模拟上游的 `target/` 布局。
//!
//! 规划（[`plan`]）是纯函数，可离线单测；执行（[`run`]）把编译动作当参数传进来，
//! 所以测试里可以塞一个假编译器，不需要真的 dxc。

use std::path::{Path, PathBuf};

use crate::compile::BuildContract;
use crate::registry::Registry;

/// 一份要产出的 DXIL。字段都是"算好的"，执行阶段不再做判断。
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct PlannedOutput {
    /// `<hash>.<stage>`
    pub base: String,
    pub stage: String,
    /// 绝对源路径。
    pub source: PathBuf,
    /// 相对输出根目录的路径，例如 `heap-2097152/<hash>.compute.dxil`。
    pub dest_rel: PathBuf,
    pub opt: String,
    pub heap: Option<u32>,
    pub profile: String,
    /// 完整 dxc 参数（含 `-Fo` 与输出路径）。
    pub args: Vec<String>,
}

impl PlannedOutput {
    /// 输出目录（相对根）。
    pub fn dir_rel(&self) -> &Path {
        self.dest_rel.parent().unwrap_or(Path::new(""))
    }
}

#[derive(Debug, Default)]
pub struct BuildReport {
    pub built: usize,
    pub failed: Vec<(String, String)>,
    pub skipped: Vec<(String, String)>,
}

impl BuildReport {
    pub fn ok(&self) -> bool {
        self.failed.is_empty()
    }
}

/// 规划结果：要编的东西 + 跳过的（附原因）。
#[derive(Debug, Default)]
pub struct PlanResult {
    pub outputs: Vec<PlannedOutput>,
    /// 被跳过的条目与原因。**不是错误**——B 阶段的条目可能还没有源。
    pub skipped: Vec<(String, String)>,
}

/// 源是否 include 了 `view_heap_layout.hlsli`——决定默认档要不要定义堆宏。
///
/// 判定方式与上游一致：任意一行以 `#include` 开头且含该文件名。
pub fn uses_layout(source: &Path) -> std::io::Result<bool> {
    let text = std::fs::read_to_string(source)?;
    Ok(text.lines().any(|line| {
        let t = line.trim_start();
        t.starts_with("#include") && t.contains("view_heap_layout.hlsli")
    }))
}

/// 把注册表展开成一份完整的产出清单。
///
/// `src_root` 是语料目录（含 `.hlsl` 与 `.hlsli`）；`out_root` 只用来构造绝对输出路径，
/// 此时不要求存在。
pub fn plan(
    reg: &Registry,
    contract: &BuildContract,
    src_root: &Path,
    out_root: &Path,
) -> Result<PlanResult, Vec<String>> {
    let mut result = PlanResult::default();
    let mut errs = Vec::new();

    for entry in &reg.entries {
        if entry.is_retired() {
            continue;
        }
        let stage = entry.kind.clone();
        let base = format!("{}.{}", entry.hash, stage);
        // 源路径由注册表给（`src/<hash>.<stage>.hlsl`），相对 `src_root`。
        // 单一事实来源：文件名不在这里再拼一次，免得两边长得不一样。
        let source = src_root.join(&entry.source);

        if !source.is_file() {
            let why = format!("源不存在 {}", source.display());
            // stable 的条目没源是错误；experimental 的允许先占位（B 阶段常见）。
            if entry.is_stable() {
                errs.push(format!("{base}: {why}"));
            } else {
                result.skipped.push((base, why));
            }
            continue;
        }

        let Some(profile) = contract.profile_for(&stage) else {
            errs.push(format!("{base}: 契约里没有 `{stage}` 的 profile"));
            continue;
        };
        let profile = profile.to_string();

        let layout = match uses_layout(&source) {
            Ok(v) => v,
            Err(e) => {
                errs.push(format!("{base}: 读不到源 {}: {e}", source.display()));
                continue;
            }
        };

        for v in contract.resolve(&base, layout) {
            let dest_rel = if v.dir.is_empty() {
                PathBuf::from(format!("{base}.dxil"))
            } else {
                PathBuf::from(&v.dir).join(format!("{base}.dxil"))
            };
            let dest_abs = out_root.join(&dest_rel);

            let mut args = contract.dxc_args(&profile, &v.opt, v.heap, &source.to_string_lossy());
            args.push("-Fo".to_string());
            args.push(dest_abs.to_string_lossy().to_string());

            result.outputs.push(PlannedOutput {
                base: base.clone(),
                stage: stage.clone(),
                source: source.clone(),
                dest_rel,
                opt: v.opt,
                heap: v.heap,
                profile: profile.clone(),
                args,
            });
        }
    }

    if errs.is_empty() { Ok(result) } else { Err(errs) }
}

/// 执行清单。`compile` 收到一份 [`PlannedOutput`]，返回编译结果。
///
/// 测试里传一个假编译器即可；生产里传真正调 dxc 的闭包。
/// 每个产出的 `.views` / `.interface` 会一并拷到输出目录（层把它们当元数据读）。
pub fn run<F>(plan: &[PlannedOutput], out_root: &Path, mut compile: F) -> BuildReport
where
    F: FnMut(&PlannedOutput) -> Result<(), String>,
{
    let mut report = BuildReport::default();

    for item in plan {
        let dir = out_root.join(item.dir_rel());
        if let Err(e) = std::fs::create_dir_all(&dir) {
            report
                .failed
                .push((item.dest_rel.display().to_string(), format!("建目录失败: {e}")));
            continue;
        }
        match compile(item) {
            Ok(()) => {
                report.built += 1;
                for ext in ["views", "interface"] {
                    let side = item.source.with_extension(ext);
                    if side.is_file() {
                        let to = dir.join(side.file_name().unwrap_or_default());
                        if let Err(e) = std::fs::copy(&side, &to) {
                            report.skipped.push((
                                to.display().to_string(),
                                format!("拷贝 {ext} 失败: {e}"),
                            ));
                        }
                    }
                }
            }
            Err(e) => report
                .failed
                .push((item.dest_rel.display().to_string(), e)),
        }
    }

    report
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::ini::Doc;

    fn temp_dir(tag: &str) -> PathBuf {
        let mut p = std::env::temp_dir();
        p.push(format!(
            "fusion-shaderbuild-{tag}-{}",
            std::process::id()
        ));
        let _ = std::fs::remove_dir_all(&p);
        std::fs::create_dir_all(&p).unwrap();
        p
    }

    const REG: &str = "\
[[shader]]
hash = \"7c649c422f6208e4\"
kind = \"pixel\"
source = \"src/7c649c422f6208e4.pixel.hlsl\"
variants = [\"default\", \"heap-2097152\"]
gate = \"any\"
fork = \"larpcity\"
git_ref = \"v1.3.1\"
";

    /// 那个被上游硬编码成 -Od 的源，单独一份注册表，避免其它测试要准备它的源。
    const REG_OD: &str = "\
[[shader]]
hash = \"191ecaed66eea3b1\"
kind = \"compute\"
source = \"src/191ecaed66eea3b1.compute.hlsl\"
variants = [\"default\", \"heap-2097152\", \"nvidia-od\"]
gate = \"any\"
fork = \"larpcity\"
git_ref = \"v1.3.1\"
";

    fn write_source(dir: &Path, base: &str, layout: bool) {
        // 与注册表一致：源放在 `src/` 下
        let src = dir.join("src");
        std::fs::create_dir_all(&src).unwrap();
        let head = if layout {
            "#include \"view_heap_layout.hlsli\"\n"
        } else {
            ""
        };
        std::fs::write(src.join(format!("{base}.hlsl")), format!("{head}// stub\n")).unwrap();
    }

    #[test]
    fn plans_two_variants_for_a_layout_source() {
        let dir = temp_dir("layout");
        write_source(&dir, "7c649c422f6208e4.pixel", true);
        std::fs::write(dir.join("src/view_heap_layout.hlsli"), "// stub\n").unwrap();

        let reg = Registry::parse(REG).unwrap();
        let contract = BuildContract::upstream_default();
        let plan = plan(&reg, &contract, &dir, &dir.join("out")).unwrap().outputs;

        let this: Vec<&PlannedOutput> = plan
            .iter()
            .filter(|p| p.base == "7c649c422f6208e4.pixel")
            .collect();
        assert_eq!(this.len(), 2, "layout 源要有两份");
        assert_eq!(this[0].dest_rel, PathBuf::from("7c649c422f6208e4.pixel.dxil"));
        assert_eq!(this[0].heap, Some(1_000_000));
        assert_eq!(
            this[1].dest_rel,
            PathBuf::from("heap-2097152").join("7c649c422f6208e4.pixel.dxil")
        );
        assert_eq!(this[1].heap, Some(2_097_152));
        // 参数里必须带堆宏和 qstrip
        assert!(this[1].args.iter().any(|a| a == "-DLARP_VIEW_HEAP_SIZE=2097152u"));
        assert!(this[0].args.iter().any(|a| a == "-Qstrip_reflect"));
        assert!(!this[0].args.last().unwrap().contains("-Fo"));
        std::fs::remove_dir_all(&dir).ok();
    }

    #[test]
    fn plans_no_heap_define_for_a_source_without_layout() {
        let dir = temp_dir("plain");
        write_source(&dir, "7c649c422f6208e4.pixel", false);
        let reg = Registry::parse(REG).unwrap();
        let contract = BuildContract::upstream_default();
        let plan = plan(&reg, &contract, &dir, &dir.join("out")).unwrap().outputs;
        assert_eq!(plan.len(), 1);
        assert_eq!(plan[0].heap, None);
        assert!(!plan[0].args.iter().any(|a| a.contains("LARP_VIEW_HEAP_SIZE")));
        std::fs::remove_dir_all(&dir).ok();
    }

    #[test]
    fn missing_source_is_reported_not_ignored() {
        let dir = temp_dir("missing");
        let reg = Registry::parse(REG).unwrap();
        let contract = BuildContract::upstream_default();
        let errs = plan(&reg, &contract, &dir, &dir.join("out")).unwrap_err();
        assert!(errs.iter().all(|e| e.contains("源不存在")));
        std::fs::remove_dir_all(&dir).ok();
    }

    #[test]
    fn run_writes_outputs_and_copies_views() {
        let dir = temp_dir("run");
        write_source(&dir, "7c649c422f6208e4.pixel", true);
        std::fs::write(dir.join("src/view_heap_layout.hlsli"), "// stub\n").unwrap();
        std::fs::write(dir.join("src/7c649c422f6208e4.pixel.views"), "# view\n").unwrap();

        let reg = Registry::parse(REG).unwrap();
        let contract = BuildContract::upstream_default();
        let out = dir.join("out");
        let plan = plan(&reg, &contract, &dir, &out).unwrap().outputs;

        // 假编译器：往 -Fo 指定的位置写字节
        let report = run(&plan, &out, |item| {
            let fo = item.args.iter().position(|a| a == "-Fo").unwrap();
            std::fs::write(&item.args[fo + 1], b"DXBC fake").map_err(|e| e.to_string())
        });

        assert!(report.ok(), "failed: {:?}", report.failed);
        assert_eq!(report.built, 2);
        assert!(out.join("7c649c422f6208e4.pixel.dxil").is_file());
        assert!(out
            .join("heap-2097152/7c649c422f6208e4.pixel.dxil")
            .is_file());
        // .views 应被拷到每个变体目录
        assert!(out.join("7c649c422f6208e4.pixel.views").is_file());
        assert!(out.join("heap-2097152/7c649c422f6208e4.pixel.views").is_file());
        std::fs::remove_dir_all(&dir).ok();
    }

    #[test]
    fn compile_failure_is_collected_not_fatal() {
        let dir = temp_dir("fail");
        write_source(&dir, "7c649c422f6208e4.pixel", false);
        let reg = Registry::parse(REG).unwrap();
        let contract = BuildContract::upstream_default();
        let out = dir.join("out");
        let plan = plan(&reg, &contract, &dir, &out).unwrap().outputs;
        let report = run(&plan, &out, |_| Err("dxc said no".to_string()));
        assert!(!report.ok());
        assert_eq!(report.failed.len(), 1);
        assert!(report.failed[0].1.contains("dxc said no"));
        std::fs::remove_dir_all(&dir).ok();
    }

    #[test]
    fn plans_three_variants_for_the_hardcoded_od_shader() {
        let dir = temp_dir("od");
        write_source(&dir, "191ecaed66eea3b1.compute", true);
        std::fs::write(dir.join("src/view_heap_layout.hlsli"), "// stub\n").unwrap();

        let reg = Registry::parse(REG_OD).unwrap();
        let contract = BuildContract::upstream_default();
        let plan = plan(&reg, &contract, &dir, &dir.join("out")).unwrap().outputs;

        // layout + 硬编码 -Od 特例 → 4 份
        assert_eq!(plan.len(), 4, "该源应有 4 个变体");
        let od: Vec<&PlannedOutput> = plan.iter().filter(|p| p.opt == "-Od").collect();
        assert_eq!(od.len(), 2);
        assert!(od.iter().any(|p| p
            .dest_rel
            .to_string_lossy()
            .replace('\\', "/")
            .starts_with("nvidia-od/")));
        std::fs::remove_dir_all(&dir).ok();
    }

    #[test]
    fn contract_from_doc_is_used() {
        // 用注册表里真正的 [build] 段，确认数据能驱动规划
        let src = format!(
            "[build]\nbase_args = [\"-nologo\", \"-E\", \"main\"]\nprofiles = [\"compute=cs_6_6\", \"pixel=ps_6_6\"]\n\n{REG}"
        );
        let doc = Doc::parse(&src).unwrap();
        let contract = BuildContract::parse(&doc);
        assert!(!contract.has_errors(), "{:?}", contract.findings);

        let dir = temp_dir("contract");
        write_source(&dir, "7c649c422f6208e4.pixel", false);
        let reg = Registry::parse(&src).unwrap();
        let plan = plan(&reg, &contract, &dir, &dir.join("out")).unwrap().outputs;
        assert_eq!(plan.len(), 1);
        assert_eq!(plan[0].profile, "ps_6_6");
        assert_eq!(plan[0].args[0], "-T");
        assert_eq!(plan[0].args[1], "ps_6_6");
        std::fs::remove_dir_all(&dir).ok();
    }
}
