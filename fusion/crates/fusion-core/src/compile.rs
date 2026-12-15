//! 着色器编译契约。
//!
//! 这一层把上游 `apps/larp/build.rs` 里写死的编译规则变成**可校验的数据**，
//! 让"给定一个源，该编哪几份"可以被算出来、被测试、被 diff。
//!
//! 规则来源：`larpcity/larp` @ `f2d29fea`（包里 `BUILD.txt` 写明的 commit），
//! 实测 174/174 个变体字节一致。见 `docs/里程碑1-编译复现.md`。
//!
//! dxc 参数（照抄，不要自己设计）：
//! ```text
//! dxc -nologo -T <profile> -E main -HV 2021 <opt> -Qstrip_reflect -Qstrip_debug
//!     [-DLARP_VIEW_HEAP_SIZE=<n>u] <src> -Fo <out>
//! ```
//! `-Qstrip_reflect` / `-Qstrip_debug` 不能省——上游原话是这两个让输出
//! "byte-for-byte identical"。

use crate::ini::{Doc, Table};
use crate::registry::{Finding, Severity};

/// 着色器堆宏的取值方式。
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum HeapSpec {
    /// 不定义 `LARP_VIEW_HEAP_SIZE`。
    None,
    /// 固定值。
    Fixed(u32),
    /// 仅当源 include 了 `view_heap_layout.hlsli` 时定义成这个值，否则不定义。
    LayoutDefault(u32),
}

impl HeapSpec {
    pub fn parse(s: &str) -> Result<Self, String> {
        let s = s.trim();
        if s.is_empty() || s.eq_ignore_ascii_case("none") {
            return Ok(HeapSpec::None);
        }
        if let Some(rest) = s.strip_prefix("layout:") {
            let n = rest.trim().parse::<u32>().map_err(|_| {
                format!("`layout:` 后面要写整数，这里给了 `{rest}`")
            })?;
            return Ok(HeapSpec::LayoutDefault(n));
        }
        match s.parse::<u32>() {
            Ok(n) => Ok(HeapSpec::Fixed(n)),
            Err(_) => Err(format!("不认识堆取值 `{s}`；只接受 none / <整数> / layout:<整数>")),
        }
    }

    pub fn resolve(self, uses_layout: bool) -> Option<u32> {
        match self {
            HeapSpec::None => None,
            HeapSpec::Fixed(n) => Some(n),
            HeapSpec::LayoutDefault(n) => {
                if uses_layout {
                    Some(n)
                } else {
                    None
                }
            }
        }
    }

    pub fn as_str(self) -> String {
        match self {
            HeapSpec::None => "none".to_string(),
            HeapSpec::Fixed(n) => n.to_string(),
            HeapSpec::LayoutDefault(n) => format!("layout:{n}"),
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Variant {
    pub name: String,
    /// 输出子目录；空串表示输出根目录。
    pub dir: String,
    pub opt: String,
    pub heap: HeapSpec,
    /// 只有这个基名（`<hash>.<stage>`）才需要这一份。上游是硬编码的。
    pub only_for: Option<String>,
    /// 源必须 include `view_heap_layout.hlsli` 才产出这一份。
    pub requires_layout: bool,
    pub line: usize,
}

/// 已经算好的一份具体产物。
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Resolved {
    pub dir: String,
    pub opt: String,
    pub heap: Option<u32>,
}

#[derive(Debug, Clone, Default)]
pub struct BuildContract {
    pub base_args: Vec<String>,
    /// 阶段 → dxc profile，例如 `compute` → `cs_6_6`。
    pub profiles: Vec<(String, String)>,
    pub variants: Vec<Variant>,
    pub findings: Vec<Finding>,
}

const DEFAULT_ARGS: &[&str] = &[
    "-nologo",
    "-E",
    "main",
    "-HV",
    "2021",
    "-Qstrip_reflect",
    "-Qstrip_debug",
];

const DEFAULT_PROFILES: &[(&str, &str)] = &[
    ("compute", "cs_6_6"),
    ("pixel", "ps_6_6"),
    ("vertex", "vs_6_6"),
    ("mesh", "ms_6_6"),
];

fn is_hash_stage(s: &str) -> bool {
    match s.split_once('.') {
        Some((h, stage)) => {
            h.len() == 16
                && h.bytes().all(|b| b.is_ascii_digit() || (b'a'..=b'f').contains(&b))
                && DEFAULT_PROFILES.iter().any(|(st, _)| *st == stage)
        }
        None => false,
    }
}

impl BuildContract {
    /// 没有 `[build]` 段时用上游默认值——这样注册表可以只写语料、不写契约。
    pub fn upstream_default() -> Self {
        Self {
            base_args: DEFAULT_ARGS.iter().map(|s| s.to_string()).collect(),
            profiles: DEFAULT_PROFILES
                .iter()
                .map(|(a, b)| (a.to_string(), b.to_string()))
                .collect(),
            variants: vec![
                Variant {
                    name: "default".into(),
                    dir: String::new(),
                    opt: "-O3".into(),
                    heap: HeapSpec::LayoutDefault(1_000_000),
                    only_for: None,
                    requires_layout: false,
                    line: 0,
                },
                Variant {
                    name: "heap-2097152".into(),
                    dir: "heap-2097152".into(),
                    opt: "-O3".into(),
                    heap: HeapSpec::Fixed(2_097_152),
                    only_for: None,
                    requires_layout: true,
                    line: 0,
                },
                Variant {
                    name: "nvidia-od".into(),
                    dir: "nvidia-od".into(),
                    opt: "-Od".into(),
                    heap: HeapSpec::LayoutDefault(1_000_000),
                    only_for: Some("191ecaed66eea3b1.compute".into()),
                    requires_layout: false,
                    line: 0,
                },
                Variant {
                    name: "nvidia-od/heap-2097152".into(),
                    dir: "nvidia-od/heap-2097152".into(),
                    opt: "-Od".into(),
                    heap: HeapSpec::Fixed(2_097_152),
                    only_for: Some("191ecaed66eea3b1.compute".into()),
                    requires_layout: true,
                    line: 0,
                },
            ],
            findings: Vec::new(),
        }
    }

    pub fn parse(doc: &Doc) -> Self {
        let mut c = BuildContract::upstream_default();
        c.findings.clear();

        let build = doc.section("build");
        let has_build = !build.is_empty();
        let mut saw_args = false;
        let mut saw_profiles = false;

        for (k, v, line) in &build {
            match k.as_str() {
                "base_args" => {
                    let args = v.to_list();
                    if args.is_empty() {
                        c.findings.push(Finding {
                            line: *line,
                            severity: Severity::Error,
                            msg: "`base_args` 不能为空".into(),
                        });
                    } else {
                        c.base_args = args;
                        saw_args = true;
                    }
                }
                "profiles" => {
                    let list = v.to_list();
                    let mut parsed = Vec::new();
                    for item in &list {
                        match item.split_once('=') {
                            Some((stage, prof)) => {
                                parsed.push((stage.trim().to_string(), prof.trim().to_string()))
                            }
                            None => c.findings.push(Finding {
                                line: *line,
                                severity: Severity::Error,
                                msg: format!(
                                    "`profiles` 的项要写成 `stage=profile`，这里给了 `{item}`"
                                ),
                            }),
                        }
                    }
                    if !parsed.is_empty() {
                        c.profiles = parsed;
                        saw_profiles = true;
                    }
                }
                other => c.findings.push(Finding {
                    line: *line,
                    severity: Severity::Warning,
                    msg: format!("未知的构建字段 `{other}`，已忽略"),
                }),
            }
        }

        // 只有写了 [build] 才用表里定义的变体；否则保留上游默认四条。
        let variant_tables = doc.tables("variant");
        if !variant_tables.is_empty() {
            c.variants.clear();
            for t in &variant_tables {
                c.push_variant(t);
            }
        } else if has_build {
            c.findings.push(Finding {
                line: 0,
                severity: Severity::Warning,
                msg: "写了 [build] 但没有 [[variant]]：沿用上游默认的四条变体".into(),
            });
        }

        if has_build && !saw_args {
            c.findings.push(Finding {
                line: 0,
                severity: Severity::Warning,
                msg: "没有 `base_args`：沿用上游默认参数".into(),
            });
        }
        if has_build && !saw_profiles {
            c.findings.push(Finding {
                line: 0,
                severity: Severity::Warning,
                msg: "没有 `profiles`：沿用上游默认 profile".into(),
            });
        }

        c.check();
        c
    }

    fn push_variant(&mut self, t: &Table) {
        let name = t.str_of("name").unwrap_or("").trim().to_string();
        if name.is_empty() {
            self.findings.push(Finding {
                line: t.line,
                severity: Severity::Error,
                msg: "`[[variant]]` 缺少 `name`".into(),
            });
            return;
        }
        let dir = match t.str_of("dir") {
            Some(d) => d.trim().to_string(),
            // 名字里带 '/' 的（nvidia-od/heap-2097152）默认就是输出路径
            None => {
                if name == "default" {
                    String::new()
                } else {
                    name.clone()
                }
            }
        };
        let opt = t.str_of("opt").unwrap_or("-O3").trim().to_string();
        if !opt.starts_with('-') {
            self.findings.push(Finding {
                line: t.line_of("opt"),
                severity: Severity::Error,
                msg: format!("`opt` 应是 dxc 的优化开关（如 -O3 / -Od），这里给了 `{opt}`"),
            });
        }
        let heap = match t.str_of("heap") {
            Some(h) => match HeapSpec::parse(h) {
                Ok(v) => v,
                Err(e) => {
                    self.findings.push(Finding {
                        line: t.line_of("heap"),
                        severity: Severity::Error,
                        msg: e,
                    });
                    HeapSpec::None
                }
            },
            None => HeapSpec::None,
        };
        let only_for = t.str_of("only_for").map(|s| s.trim().to_string());
        if let Some(o) = &only_for
            && !is_hash_stage(o)
        {
            self.findings.push(Finding {
                line: t.line_of("only_for"),
                severity: Severity::Error,
                msg: format!(
                    "`only_for` 要写成 `<16 位小写十六进制>.<阶段>`，这里给了 `{o}`"
                ),
            });
        }
        let requires_layout = t
            .str_of("requires_layout")
            .map(|s| s.trim())
            .map(|s| s.eq_ignore_ascii_case("true") || s == "1" || s.eq_ignore_ascii_case("yes"))
            .unwrap_or(false);

        self.variants.push(Variant {
            name,
            dir,
            opt,
            heap,
            only_for,
            requires_layout,
            line: t.line,
        });
    }

    fn check(&mut self) {
        // 变体名唯一
        for i in 0..self.variants.len() {
            for j in 0..i {
                if self.variants[i].name == self.variants[j].name {
                    let (a, b) = (self.variants[j].line, self.variants[i].line);
                    self.findings.push(Finding {
                        line: b,
                        severity: Severity::Error,
                        msg: format!("变体名 `{}` 重复（首次在第 {a} 行）", self.variants[i].name),
                    });
                }
            }
        }
        // 必须有一个根输出（dir 为空）
        if !self.variants.iter().any(|v| v.dir.is_empty()) {
            self.findings.push(Finding {
                line: 0,
                severity: Severity::Error,
                msg: "没有任何变体输出到根目录：至少要有一条 `dir` 为空（或 `name = \"default\"`）"
                    .into(),
            });
        }
        // profiles 必须覆盖 compute 与 pixel（我们实际发布的两个阶段）
        for want in ["compute", "pixel"] {
            if !self.profiles.iter().any(|(s, _)| s == want) {
                self.findings.push(Finding {
                    line: 0,
                    severity: Severity::Error,
                    msg: format!("`profiles` 缺少 `{want}` 阶段"),
                });
            }
        }
    }

    pub fn profile_for(&self, stage: &str) -> Option<&str> {
        self.profiles
            .iter()
            .find(|(s, _)| s == stage)
            .map(|(_, p)| p.as_str())
    }

    /// 给定一个源该编哪几份。这就是上游 `build.rs` 那段 `chain(...)` 的等价物。
    pub fn resolve(&self, base: &str, uses_layout: bool) -> Vec<Resolved> {
        let mut out = Vec::new();
        for v in &self.variants {
            if v.requires_layout && !uses_layout {
                continue;
            }
            if let Some(only) = &v.only_for
                && only != base
            {
                continue;
            }
            out.push(Resolved {
                dir: v.dir.clone(),
                opt: v.opt.clone(),
                heap: v.heap.resolve(uses_layout),
            });
        }
        out
    }

    /// 生成一条完整的 dxc 命令行（不含 dxc 自身路径与 `-Fo`）。
    pub fn dxc_args(&self, profile: &str, opt: &str, heap: Option<u32>, src: &str) -> Vec<String> {
        let mut args: Vec<String> = Vec::new();
        // `-T <profile>` 紧跟 base_args 之前，与上游顺序一致
        args.push("-T".into());
        args.push(profile.to_string());
        args.extend(self.base_args.iter().cloned());
        args.push(opt.to_string());
        if let Some(n) = heap {
            args.push(format!("-DLARP_VIEW_HEAP_SIZE={n}u"));
        }
        args.push(src.to_string());
        args
    }

    pub fn has_errors(&self) -> bool {
        self.findings.iter().any(|f| f.severity == Severity::Error)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn contract() -> BuildContract {
        BuildContract::upstream_default()
    }

    #[test]
    fn default_matrix_matches_upstream() {
        let c = contract();
        // 不带 layout 的源：只有 default，且不定义堆宏
        let plain = c.resolve("002e93a6cc2aa355.compute", false);
        assert_eq!(plain.len(), 1);
        assert_eq!(plain[0].dir, "");
        assert_eq!(plain[0].opt, "-O3");
        assert_eq!(plain[0].heap, None);

        // 带 layout 的源：default(1000000) + heap-2097152
        let layout = c.resolve("002e93a6cc2aa355.compute", true);
        assert_eq!(layout.len(), 2);
        assert_eq!(layout[0].heap, Some(1_000_000));
        assert_eq!(layout[1].dir, "heap-2097152");
        assert_eq!(layout[1].heap, Some(2_097_152));
    }

    #[test]
    fn nvidia_od_only_for_the_hardcoded_shader() {
        let c = contract();
        // 那个特殊源：4 份
        let od = c.resolve("191ecaed66eea3b1.compute", true);
        assert_eq!(od.len(), 4);
        let dirs: Vec<&str> = od.iter().map(|r| r.dir.as_str()).collect();
        assert!(dirs.contains(&"nvidia-od"));
        assert!(dirs.contains(&"nvidia-od/heap-2097152"));
        // 它的 -Od 变体
        assert!(od.iter().any(|r| r.opt == "-Od" && r.dir == "nvidia-od"));

        // 别的源不该出现 nvidia-od
        let other = c.resolve("7c649c422f6208e4.pixel", true);
        assert_eq!(other.len(), 2);
        assert!(!other.iter().any(|r| r.dir.starts_with("nvidia-od")));
    }

    #[test]
    fn dxc_args_follow_upstream_order() {
        let c = contract();
        let args = c.dxc_args("ps_6_6", "-O3", Some(1_000_000), "x.hlsl");
        assert_eq!(args[0], "-T");
        assert_eq!(args[1], "ps_6_6");
        assert!(args.contains(&"-Qstrip_reflect".to_string()));
        assert!(args.contains(&"-Qstrip_debug".to_string()));
        assert!(args.contains(&"-DLARP_VIEW_HEAP_SIZE=1000000u".to_string()));
        assert_eq!(args.last().unwrap(), "x.hlsl");
    }

    #[test]
    fn heap_spec_parsing() {
        assert_eq!(HeapSpec::parse("none").unwrap(), HeapSpec::None);
        assert_eq!(HeapSpec::parse("2097152").unwrap(), HeapSpec::Fixed(2_097_152));
        assert_eq!(
            HeapSpec::parse("layout:1000000").unwrap(),
            HeapSpec::LayoutDefault(1_000_000)
        );
        assert!(HeapSpec::parse("big").is_err());
        assert_eq!(HeapSpec::LayoutDefault(5).resolve(false), None);
        assert_eq!(HeapSpec::LayoutDefault(5).resolve(true), Some(5));
    }

    #[test]
    fn accepts_a_minimal_build_section() {
        let src = "\
[build]
base_args = [\"-nologo\", \"-E\", \"main\"]
profiles = [\"compute=cs_6_6\", \"pixel=ps_6_6\"]

[[variant]]
name = \"default\"
opt = \"-O3\"
heap = \"layout:1000000\"
";
        let doc = Doc::parse(src).unwrap();
        let c = BuildContract::parse(&doc);
        assert!(!c.has_errors(), "findings: {:?}", c.findings);
        assert_eq!(c.variants.len(), 1);
        assert_eq!(c.profile_for("compute"), Some("cs_6_6"));
        assert_eq!(c.resolve("x.compute", true).len(), 1);
    }

    #[test]
    fn rejects_duplicate_variant_names_and_bad_only_for() {
        let src = "\
[[variant]]
name = \"default\"

[[variant]]
name = \"default\"

[[variant]]
name = \"x\"
only_for = \"NOTAHASH\"
";
        let doc = Doc::parse(src).unwrap();
        let c = BuildContract::parse(&doc);
        assert!(c.has_errors());
        assert!(c.findings.iter().any(|f| f.msg.contains("重复")));
        assert!(c.findings.iter().any(|f| f.msg.contains("only_for")));
    }

    #[test]
    fn requires_a_root_variant() {
        let src = "\
[[variant]]
name = \"a\"
dir = \"a\"
";
        let doc = Doc::parse(src).unwrap();
        let c = BuildContract::parse(&doc);
        assert!(c.findings.iter().any(|f| f.msg.contains("根目录")));
    }
}
