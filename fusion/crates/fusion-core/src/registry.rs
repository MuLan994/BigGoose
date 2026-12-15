//! 替换着色器语料注册表。
//!
//! 这是融合方案里**唯一必须自有的资产层**，也是最大的雷区：
//! 五个 fork 各自都改过着色器，而替换是按**着色器哈希**匹配的。
//! 同一个 hash，两个 fork 可能各给一份不同的 DXIL——简单拷目录会静默覆盖，
//! 症状是画面对不上且无法归因。
//!
//! 所以这里做三件事：
//!   1. 每个条目必须带溯源（`fork` / `git_ref`）
//!   2. 同一 hash 的多份变体必须用 `gate` 显式门控，不许靠拷贝顺序
//!   3. 同一 hash + 同一 gate 出现两次 → 直接判错
//!
//! 为融合方案 B 预留的字段（现在只做记录与校验，不参与决策）：
//!   `upstream_pr` / `contributed_by` / `validated_on` / `status` / `notes`

use crate::ini::{Diag, Doc};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Severity {
    Error,
    Warning,
}

impl Severity {
    pub fn as_str(self) -> &'static str {
        match self {
            Severity::Error => "error",
            Severity::Warning => "warning",
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Finding {
    pub line: usize,
    pub severity: Severity,
    pub msg: String,
}

impl Finding {
    fn err(line: usize, msg: impl Into<String>) -> Self {
        Self { line, severity: Severity::Error, msg: msg.into() }
    }
    fn warn(line: usize, msg: impl Into<String>) -> Self {
        Self { line, severity: Severity::Warning, msg: msg.into() }
    }
}

/// 条件门控：这份变体在什么情况下生效。
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Gate {
    Any,
    Vendor(String),
    Prefix(String),
}

impl Gate {
    pub fn parse(s: &str) -> Result<Self, String> {
        let s = s.trim();
        if s.eq_ignore_ascii_case("any") || s.is_empty() {
            return Ok(Gate::Any);
        }
        if let Some(v) = s.strip_prefix("vendor:") {
            let v = v.trim();
            if v.is_empty() {
                return Err("`vendor:` 后面要写厂商名，如 vendor:amd".into());
            }
            return Ok(Gate::Vendor(v.to_ascii_lowercase()));
        }
        if let Some(p) = s.strip_prefix("prefix:") {
            let p = p.trim();
            if p.is_empty() {
                return Err("`prefix:` 后面要写前缀，如 prefix:intel".into());
            }
            return Ok(Gate::Prefix(p.to_ascii_lowercase()));
        }
        Err(format!("不认识的门控 `{s}`；只接受 any / vendor:<name> / prefix:<str>"))
    }

    pub fn as_str(&self) -> String {
        match self {
            Gate::Any => "any".to_string(),
            Gate::Vendor(v) => format!("vendor:{v}"),
            Gate::Prefix(p) => format!("prefix:{p}"),
        }
    }

    pub fn matches(&self, vendor: &str) -> bool {
        let v = vendor.to_ascii_lowercase();
        match self {
            Gate::Any => true,
            Gate::Vendor(x) => *x == v,
            Gate::Prefix(p) => v.starts_with(p.as_str()),
        }
    }

    /// 越具体越优先。解析同一 hash 的多个变体时用。
    pub fn specificity(&self) -> u8 {
        match self {
            Gate::Vendor(_) => 2,
            Gate::Prefix(_) => 1,
            Gate::Any => 0,
        }
    }
}

pub const KINDS: &[&str] = &["compute", "pixel", "vertex", "mesh", "amplification", "hull", "domain"];

/// 变体轴来自实测：Larp 包里 87 个源 → 176 个 dxil，
/// 分布为 `(root)` 87 + `heap-2097152` 87 + `nvidia-od` 2。
///
/// 也就是说**同一个 HLSL 源要编出两份**（默认着色器堆 / 2 MiB 堆），
/// 个别源还有厂商特例。这不是 wave32/wave64——那是翻译器的 lane 宽度，
/// 与已编译 DXIL 的变体无关，之前按 wave 划分是错的。
pub const VARIANTS: &[&str] = &["default", "heap-2097152", "nvidia-od"];
pub const STATUSES: &[&str] = &["stable", "experimental", "retired"];

/// 注册表允许出现的全部字段。
/// 新增字段请加在这里，否则会被当成拼写错误告警——这是 B 阶段扩展的入口。
pub const ALLOWED_KEYS: &[&str] = &[
    "hash",
    "kind",
    "source",
    "variants",
    "gate",
    "status",
    "notes",
    // 溯源（B 阶段必需）
    "fork",
    "git_ref",
    "upstream_pr",
    "contributed_by",
    "validated_on",
];

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ShaderEntry {
    pub hash: String,
    pub kind: String,
    pub source: String,
    /// 需要为本源编出的变体，取值见 [`VARIANTS`]。
    pub variants: Vec<String>,
    pub gate: Gate,
    pub status: String,
    pub fork: Option<String>,
    pub git_ref: Option<String>,
    pub upstream_pr: Option<String>,
    pub contributed_by: Option<String>,
    pub validated_on: Vec<String>,
    pub notes: Option<String>,
    pub line: usize,
}

impl ShaderEntry {
    pub fn is_stable(&self) -> bool {
        self.status == "stable"
    }

    pub fn is_retired(&self) -> bool {
        self.status == "retired"
    }
}

#[derive(Debug, Clone, Default)]
pub struct Registry {
    pub entries: Vec<ShaderEntry>,
    pub findings: Vec<Finding>,
}

fn is_lower_hex16(s: &str) -> bool {
    s.len() == 16 && s.bytes().all(|b| b.is_ascii_digit() || (b'a'..=b'f').contains(&b))
}

impl Registry {
    pub fn parse(src: &str) -> Result<Self, Vec<Diag>> {
        let doc = match Doc::parse(src) {
            Ok(d) => d,
            Err(e) => return Err(vec![e]),
        };
        let mut reg = Registry::default();

        for t in doc.tables("shader") {
            for (k, _, line) in &t.entries {
                if !ALLOWED_KEYS.contains(&k.as_str()) {
                    reg.findings.push(Finding::warn(
                        *line,
                        format!("未知字段 `{k}`。若是 B 阶段要用的，请加进 ALLOWED_KEYS；否则多半是拼错了"),
                    ));
                }
            }

            let hash = t.str_of("hash").unwrap_or("").trim().to_string();
            let kind = t.str_of("kind").unwrap_or("").trim().to_string();
            let source = t.str_of("source").unwrap_or("").trim().to_string();
            let variants = t.list_of("variants").unwrap_or_default();
            let status = t
                .str_of("status")
                .map(|s| s.trim().to_string())
                .unwrap_or_else(|| "stable".to_string());
            let gate_raw = t.str_of("gate").unwrap_or("any").trim().to_string();

            let gate = match Gate::parse(&gate_raw) {
                Ok(g) => g,
                Err(e) => {
                    reg.findings.push(Finding::err(t.line_of("gate"), e));
                    Gate::Any
                }
            };

            if hash.is_empty() {
                reg.findings.push(Finding::err(t.line, "缺少 `hash`"));
            } else if !is_lower_hex16(&hash) {
                reg.findings.push(Finding::err(
                    t.line_of("hash"),
                    format!("`hash` 必须是 16 位小写十六进制，这里给了 `{hash}`"),
                ));
            }

            if kind.is_empty() {
                reg.findings.push(Finding::err(t.line, "缺少 `kind`"));
            } else if !KINDS.contains(&kind.as_str()) {
                reg.findings.push(Finding::err(
                    t.line_of("kind"),
                    format!("`kind` 的 `{kind}` 不认识；只接受 {}", KINDS.join(" / ")),
                ));
            }

            if source.is_empty() {
                reg.findings.push(Finding::err(t.line, "缺少 `source`"));
            } else if !source.ends_with(".hlsl") {
                reg.findings.push(Finding::warn(
                    t.line_of("source"),
                    format!("`source` 不是 .hlsl：`{source}`。融合版要求语料源化，二进制黑盒无法多目标编译"),
                ));
            }

            if variants.is_empty() {
                reg.findings.push(Finding::err(
                    t.line,
                    "缺少 `variants`（至少要一个：default 或 heap-2097152）",
                ));
            }
            for v in &variants {
                if !VARIANTS.contains(&v.as_str()) {
                    reg.findings.push(Finding::err(
                        t.line_of("variants"),
                        format!("`variants` 里的 `{v}` 不认识；只接受 {}", VARIANTS.join(" / ")),
                    ));
                }
            }

            if !STATUSES.contains(&status.as_str()) {
                reg.findings.push(Finding::err(
                    t.line_of("status"),
                    format!("`status` 的 `{status}` 不认识；只接受 {}", STATUSES.join(" / ")),
                ));
            }

            let fork = t.str_of("fork").map(|s| s.trim().to_string());
            let git_ref = t.str_of("git_ref").map(|s| s.trim().to_string());

            if fork.is_none() {
                reg.findings.push(Finding::warn(
                    t.line,
                    "缺少 `fork`：没有溯源，以后上游更新时无法判断要不要跟",
                ));
            } else if git_ref.is_none() {
                reg.findings.push(Finding::warn(
                    t.line_of("fork"),
                    "有 `fork` 但缺 `git_ref`：定位不到具体版本",
                ));
            }

            reg.entries.push(ShaderEntry {
                hash,
                kind,
                source,
                variants,
                gate,
                status,
                fork,
                git_ref,
                upstream_pr: t.str_of("upstream_pr").map(|s| s.trim().to_string()),
                contributed_by: t.str_of("contributed_by").map(|s| s.trim().to_string()),
                validated_on: t.list_of("validated_on").unwrap_or_default(),
                notes: t.str_of("notes").map(|s| s.trim().to_string()),
                line: t.line,
            });
        }

        reg.check_duplicates();
        Ok(reg)
    }

    fn check_duplicates(&mut self) {
        let mut seen: Vec<(String, String, usize)> = Vec::new();
        for e in &self.entries {
            let key = (e.hash.clone(), e.gate.as_str());
            if let Some((_, _, first)) = seen.iter().find(|(h, g, _)| *h == key.0 && *g == key.1) {
                self.findings.push(Finding::err(
                    e.line,
                    format!(
                        "同一 hash `{}` 在门控 `{}` 下出现了第二次（首次在第 {first} 行）。\
                         要么合并，要么用 gate 区分——不许靠顺序覆盖",
                        e.hash,
                        e.gate.as_str()
                    ),
                ));
            } else {
                seen.push((key.0, key.1, e.line));
            }
        }
    }

    pub fn has_errors(&self) -> bool {
        self.findings.iter().any(|f| f.severity == Severity::Error)
    }

    pub fn errors(&self) -> impl Iterator<Item = &Finding> {
        self.findings.iter().filter(|f| f.severity == Severity::Error)
    }

    pub fn warnings(&self) -> impl Iterator<Item = &Finding> {
        self.findings.iter().filter(|f| f.severity == Severity::Warning)
    }

    /// 给定宿主厂商，解析出每个 hash 实际生效的那一份。
    /// 规则：vendor/prefix 门控优先于 any；同级按注册顺序取第一个已实现的。
    pub fn resolve(&self, vendor: &str) -> Vec<&ShaderEntry> {
        let mut out: Vec<&ShaderEntry> = Vec::new();
        let mut handled: Vec<&str> = Vec::new();

        for e in &self.entries {
            if e.is_retired() {
                continue;
            }
            if handled.contains(&e.hash.as_str()) {
                continue;
            }
            if !e.gate.matches(vendor) {
                continue;
            }
            let mut best = e;
            for other in &self.entries {
                if other.hash != e.hash || other.is_retired() || !other.gate.matches(vendor) {
                    continue;
                }
                if other.gate.specificity() > best.gate.specificity() {
                    best = other;
                }
            }
            handled.push(e.hash.as_str());
            out.push(best);
        }

        out.sort_by(|a, b| a.hash.cmp(&b.hash));
        out
    }

    /// 供日志与报告使用的稳定摘要。
    pub fn summary(&self) -> String {
        let active = self.resolve("nvidia").len();
        let mut by_kind: Vec<(String, usize)> = Vec::new();
        for e in &self.entries {
            match by_kind.iter_mut().find(|(k, _)| *k == e.kind) {
                Some((_, n)) => *n += 1,
                None => by_kind.push((e.kind.clone(), 1)),
            }
        }
        by_kind.sort();
        let kinds = by_kind
            .iter()
            .map(|(k, n)| format!("{k}={n}"))
            .collect::<Vec<_>>()
            .join(",");
        format!(
            "entries={} active_nvidia={} errors={} warnings={} kinds={}",
            self.entries.len(),
            active,
            self.errors().count(),
            self.warnings().count(),
            kinds
        )
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const OK: &str = "\
[[shader]]
hash = \"191ecaed66eea3b1\"
kind = \"compute\"
source = \"src/191ecaed66eea3b1.hlsl\"
variants = [\"default\", \"heap-2097152\"]
gate = \"any\"
fork = \"larpcity\"
git_ref = \"v1.3.1\"
";

    #[test]
    fn parses_a_minimal_entry() {
        let r = Registry::parse(OK).unwrap();
        assert_eq!(r.entries.len(), 1);
        assert!(!r.has_errors(), "findings: {:?}", r.findings);
        let e = &r.entries[0];
        assert_eq!(e.hash, "191ecaed66eea3b1");
        assert_eq!(e.status, "stable");
        assert_eq!(e.gate, Gate::Any);
        assert_eq!(e.variants, vec!["default", "heap-2097152"]);
    }

    #[test]
    fn rejects_unknown_variant() {
        let src = OK.replace("heap-2097152", "wave64");
        let r = Registry::parse(&src).unwrap();
        assert!(r.has_errors());
        assert!(r.errors().any(|f| f.msg.contains("wave64")));
    }

    #[test]
    fn duplicate_hash_same_gate_is_an_error() {
        let src = format!("{OK}{OK}");
        // 两个条目的源不同但 hash/gate 相同
        let src = src.replace(
            "source = \"src/191ecaed66eea3b1.hlsl\"",
            "source = \"src/other.hlsl\"",
        );
        let r = Registry::parse(&src).unwrap();
        assert!(r.has_errors());
        assert!(r.errors().any(|f| f.msg.contains("出现了第二次")));
    }

    #[test]
    fn same_hash_with_different_gate_is_allowed() {
        let mut src = OK.to_string();
        src.push_str(
            "\
[[shader]]
hash = \"191ecaed66eea3b1\"
kind = \"compute\"
source = \"src/191ecaed66eea3b1.amd-safe.hlsl\"
variants = [\"heap-2097152\"]
gate = \"vendor:amd\"
fork = \"larp-amd\"
git_ref = \"amd-4.6.1\"
",
        );
        let r = Registry::parse(&src).unwrap();
        assert!(!r.has_errors(), "findings: {:?}", r.findings);

        // nvidia 走 any，amd 走 vendor 门控
        let nv = r.resolve("nvidia");
        assert_eq!(nv.len(), 1);
        assert_eq!(nv[0].fork.as_deref(), Some("larpcity"));

        let amd = r.resolve("amd");
        assert_eq!(amd.len(), 1);
        assert_eq!(amd[0].fork.as_deref(), Some("larp-amd"));
    }

    #[test]
    fn unknown_field_only_warns_so_b_can_extend() {
        let mut src = OK.to_string();
        src.push_str("future_thing = \"x\"\n");
        let r = Registry::parse(&src).unwrap();
        assert!(!r.has_errors());
        assert!(r.warnings().any(|f| f.msg.contains("future_thing")));
    }

    #[test]
    fn missing_provenance_warns() {
        let src = OK
            .replace("fork = \"larpcity\"\n", "")
            .replace("git_ref = \"v1.3.1\"\n", "");
        let r = Registry::parse(&src).unwrap();
        assert!(!r.has_errors());
        assert!(r.warnings().any(|f| f.msg.contains("fork")));
    }

    #[test]
    fn rejects_bad_hash() {
        let src = OK.replace("191ecaed66eea3b1", "191ECAED66EEA3B1");
        let r = Registry::parse(&src).unwrap();
        assert!(r.has_errors());
        assert!(r.errors().any(|f| f.msg.contains("16 位小写十六进制")));
    }

    #[test]
    fn retired_entries_are_skipped() {
        let mut src = OK.to_string();
        src.push_str("status = \"retired\"\n");
        let r = Registry::parse(&src).unwrap();
        assert!(r.resolve("nvidia").is_empty());
    }
}
