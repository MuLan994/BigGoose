//! 极小 INI / TOML 子集解析器。
//!
//! 只接受本项目实际用到的语法，其余一律报错并给出行号。这是刻意的：
//! 上游那些层的配置文件一旦被静默误解析，症状是"设置没生效"而不是报错，
//! 排查成本极高。宁可在这里炸。
//!
//! 支持的语法：
//!   - 空行、以 `;` 或 `#` 开头的整行注释
//!   - `[section]` 普通表头
//!   - `[[array]]` 数组表头（用于 registry.toml）
//!   - `key = value`
//!   - value 为字符串（可带双引号）或 `[ "a", "b" ]` 形式的一维列表
//!   - 值行尾用 `;` 起注释（引号内的 `;` 不算）
//!
//! 不支持（会报错或原样保留）：转义、多行字符串、嵌套表、浮点特殊值。

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Diag {
    pub line: usize,
    pub msg: String,
}

impl Diag {
    pub fn new(line: usize, msg: impl Into<String>) -> Self {
        Self { line, msg: msg.into() }
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Value {
    Str(String),
    List(Vec<String>),
}

impl Value {
    pub fn as_str(&self) -> Option<&str> {
        match self {
            Value::Str(s) => Some(s.as_str()),
            Value::List(_) => None,
        }
    }

    pub fn as_list(&self) -> Option<&[String]> {
        match self {
            Value::List(v) => Some(v.as_slice()),
            Value::Str(_) => None,
        }
    }

    /// 列表退化为单值也接受：`targets = "wave32"` 等于 `targets = ["wave32"]`。
    pub fn to_list(&self) -> Vec<String> {
        match self {
            Value::List(v) => v.clone(),
            Value::Str(s) => vec![s.clone()],
        }
    }
}

#[derive(Debug, Clone)]
pub enum Item {
    Section { name: String, array: bool, line: usize },
    Key { key: String, value: Value, line: usize },
}

#[derive(Debug, Clone, Default)]
pub struct Doc {
    pub items: Vec<Item>,
}

impl Doc {
    pub fn parse(src: &str) -> Result<Self, Diag> {
        // 容忍 UTF-8 BOM。Windows 上的记事本、PowerShell 的 `Set-Content -Encoding UTF8`
        // 都会写 BOM，而 BOM 不是空白字符，不剥掉会让第一行永远解析失败。
        let src = src.strip_prefix('\u{feff}').unwrap_or(src);
        let mut items = Vec::new();
        for (idx, raw) in src.lines().enumerate() {
            let line = idx + 1;
            let t = raw.trim();
            if t.is_empty() || t.starts_with(';') || t.starts_with('#') {
                continue;
            }
            if let Some(rest) = t.strip_prefix("[[") {
                let inner = rest
                    .strip_suffix("]]")
                    .ok_or_else(|| Diag::new(line, "数组表头未闭合，应为 [[name]]"))?;
                let name = inner.trim();
                if name.is_empty() {
                    return Err(Diag::new(line, "数组表头名为空"));
                }
                items.push(Item::Section { name: name.to_string(), array: true, line });
                continue;
            }
            if let Some(rest) = t.strip_prefix('[') {
                let inner = rest
                    .strip_suffix(']')
                    .ok_or_else(|| Diag::new(line, "表头未闭合，应为 [name]"))?;
                let name = inner.trim();
                if name.is_empty() {
                    return Err(Diag::new(line, "表头名为空"));
                }
                items.push(Item::Section { name: name.to_string(), array: false, line });
                continue;
            }
            let (k, v) = t
                .split_once('=')
                .ok_or_else(|| Diag::new(line, "这一行既不是表头也不是 key = value"))?;
            let key = k.trim();
            if key.is_empty() {
                return Err(Diag::new(line, "键为空"));
            }
            let value = parse_value(v, line)?;
            items.push(Item::Key { key: key.to_string(), value, line });
        }
        Ok(Doc { items })
    }

    /// 某个普通 `[section]` 下的全部键值，按出现顺序。
    pub fn section(&self, want: &str) -> Vec<(String, Value, usize)> {
        let mut out = Vec::new();
        let mut cur = String::new();
        for it in &self.items {
            match it {
                Item::Section { name, .. } => cur = name.clone(),
                Item::Key { key, value, line } => {
                    if cur == want {
                        out.push((key.clone(), value.clone(), *line));
                    }
                }
            }
        }
        out
    }

    /// 顶层（任何表头之前）的全部键值。
    pub fn top_level(&self) -> Vec<(String, Value, usize)> {
        self.section("")
    }

    /// 某个 `[[array]]` 表头切出来的块。
    pub fn tables(&self, want: &str) -> Vec<Table> {
        let mut out: Vec<Table> = Vec::new();
        let mut cur: Option<Table> = None;
        for it in &self.items {
            match it {
                Item::Section { name, array, line } => {
                    if let Some(t) = cur.take() {
                        out.push(t);
                    }
                    if *array && name == want {
                        cur = Some(Table { line: *line, entries: Vec::new() });
                    }
                }
                Item::Key { key, value, line } => {
                    if let Some(t) = cur.as_mut() {
                        t.entries.push((key.clone(), value.clone(), *line));
                    }
                }
            }
        }
        if let Some(t) = cur.take() {
            out.push(t);
        }
        out
    }
}

#[derive(Debug, Clone)]
pub struct Table {
    pub line: usize,
    pub entries: Vec<(String, Value, usize)>,
}

impl Table {
    pub fn str_of(&self, key: &str) -> Option<&str> {
        self.entries
            .iter()
            .find(|(k, _, _)| k == key)
            .and_then(|(_, v, _)| v.as_str())
    }

    pub fn list_of(&self, key: &str) -> Option<Vec<String>> {
        self.entries
            .iter()
            .find(|(k, _, _)| k == key)
            .map(|(_, v, _)| v.to_list())
    }

    pub fn line_of(&self, key: &str) -> usize {
        self.entries
            .iter()
            .find(|(k, _, _)| k == key)
            .map(|(_, _, l)| *l)
            .unwrap_or(self.line)
    }
}

fn strip_comment(s: &str) -> &str {
    let mut in_quote = false;
    for (i, c) in s.char_indices() {
        match c {
            '"' => in_quote = !in_quote,
            ';' if !in_quote => return &s[..i],
            _ => {}
        }
    }
    s
}

fn unquote(s: &str) -> String {
    let t = s.trim();
    if t.len() >= 2 && t.starts_with('"') && t.ends_with('"') {
        t[1..t.len() - 1].to_string()
    } else {
        t.to_string()
    }
}

fn split_list(s: &str) -> Vec<&str> {
    let mut out = Vec::new();
    let mut in_quote = false;
    let mut start = 0usize;
    for (i, c) in s.char_indices() {
        match c {
            '"' => in_quote = !in_quote,
            ',' if !in_quote => {
                out.push(&s[start..i]);
                start = i + 1;
            }
            _ => {}
        }
    }
    out.push(&s[start..]);
    out.into_iter().filter(|p| !p.trim().is_empty()).collect()
}

fn parse_value(raw: &str, line: usize) -> Result<Value, Diag> {
    let s = strip_comment(raw).trim();
    if s.is_empty() {
        return Err(Diag::new(line, "值为空"));
    }
    if s.starts_with('[') {
        if !s.ends_with(']') {
            return Err(Diag::new(line, "列表未闭合，应为 [ ... ]"));
        }
        let inner = &s[1..s.len() - 1];
        let list: Vec<String> = split_list(inner).into_iter().map(unquote).collect();
        return Ok(Value::List(list));
    }
    Ok(Value::Str(unquote(s)))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_ini_sections_and_inline_comment() {
        let src = "\
; 注释
[display]
upscaler = dlss   ; 行尾注释
mode = \"ultra performance\"

[frame]
multiplier = 2x
";
        let d = Doc::parse(src).unwrap();
        let disp = d.section("display");
        assert_eq!(disp.len(), 2);
        assert_eq!(disp[0].1.as_str(), Some("dlss"));
        assert_eq!(disp[1].1.as_str(), Some("ultra performance"));
        let frame = d.section("frame");
        assert_eq!(frame[0].1.as_str(), Some("2x"));
    }

    #[test]
    fn semicolon_inside_quotes_is_not_a_comment() {
        let d = Doc::parse("[x]\npath = \"D:/a;b/c\"\n").unwrap();
        assert_eq!(d.section("x")[0].1.as_str(), Some("D:/a;b/c"));
    }

    #[test]
    fn parses_array_tables() {
        let src = "\
[[shader]]
hash = \"191ecaed66eea3b1\"
targets = [\"wave32\", \"wave64\"]

[[shader]]
hash = \"00000000000000aa\"
targets = [\"wave32\"]
";
        let d = Doc::parse(src).unwrap();
        let t = d.tables("shader");
        assert_eq!(t.len(), 2);
        assert_eq!(t[0].str_of("hash"), Some("191ecaed66eea3b1"));
        assert_eq!(t[0].list_of("targets").unwrap(), vec!["wave32", "wave64"]);
        assert_eq!(t[1].list_of("targets").unwrap(), vec!["wave32"]);
    }

    #[test]
    fn tolerates_utf8_bom() {
        // Set-Content -Encoding UTF8 / 记事本 都会带 BOM
        let d = Doc::parse("\u{feff}[display]\nupscaler = dlss\n").unwrap();
        assert_eq!(d.section("display")[0].1.as_str(), Some("dlss"));
    }

    #[test]
    fn reports_line_numbers() {
        let err = Doc::parse("[x]\nnonsense line\n").unwrap_err();
        assert_eq!(err.line, 2);
    }

    #[test]
    fn rejects_unclosed_list() {
        let err = Doc::parse("[x]\nk = [\"a\"\n").unwrap_err();
        assert_eq!(err.line, 2);
    }
}
