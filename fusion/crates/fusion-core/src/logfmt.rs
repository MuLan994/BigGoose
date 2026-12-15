//! 结构化日志。
//!
//! 目标是**可 grep、可机读、可被群友整段贴回来**。所以固定一条事件一行、
//! 字段固定顺序、不接受多行消息。
//!
//! 格式：
//! ```text
//! <ISO8601 毫秒> <LEVEL 5 宽> <target>: <msg> | k=v, k=v
//! ```
//! 例：
//! ```text
//! 2026-12-12T12:59:01.123Z INFO  gpu.pipeline: warm manifest reused | reused=104665, total=107356, elapsed_ms=70
//! ```
//! 约定：
//!   - `target` 用点分层级的名字（`gpu.pipeline`、`hle.xmem`、`shader.opt`）
//!   - `msg` 用一句话说清发生了什么，**不放数字**（数字全进字段）
//!   - 字段值不含空格；含空格的值用 `_` 替代
//!   - ` | ` 之后是字段区，没有字段就不写

use std::collections::VecDeque;

#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord)]
pub enum Level {
    Error,
    Warn,
    Info,
    Debug,
    Trace,
}

impl Level {
    pub fn as_str(self) -> &'static str {
        match self {
            Level::Error => "ERROR",
            Level::Warn => "WARN",
            Level::Info => "INFO",
            Level::Debug => "DEBUG",
            Level::Trace => "TRACE",
        }
    }

    pub fn parse(s: &str) -> Option<Self> {
        match s.trim().to_ascii_uppercase().as_str() {
            "ERROR" | "ERR" => Some(Level::Error),
            "WARN" | "WARNING" => Some(Level::Warn),
            "INFO" => Some(Level::Info),
            "DEBUG" => Some(Level::Debug),
            "TRACE" => Some(Level::Trace),
            _ => None,
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Event {
    pub ts: String,
    pub level: Level,
    pub target: String,
    pub msg: String,
    pub fields: Vec<(String, String)>,
}

impl Event {
    pub fn new(ts: impl Into<String>, level: Level, target: impl Into<String>, msg: impl Into<String>) -> Self {
        Self {
            ts: ts.into(),
            level,
            target: target.into(),
            msg: msg.into(),
            fields: Vec::new(),
        }
    }

    pub fn field(mut self, k: impl Into<String>, v: impl ToString) -> Self {
        self.fields.push((k.into(), v.to_string()));
        self
    }

    pub fn render(&self) -> String {
        let mut s = String::with_capacity(96);
        s.push_str(&self.ts);
        s.push(' ');
        s.push_str(&format!("{:<5}", self.level.as_str()));
        s.push(' ');
        s.push_str(&self.target);
        s.push_str(": ");
        s.push_str(&self.msg);
        if !self.fields.is_empty() {
            s.push_str(" | ");
            for (i, (k, v)) in self.fields.iter().enumerate() {
                if i > 0 {
                    s.push_str(", ");
                }
                s.push_str(k);
                s.push('=');
                s.push_str(&sanitize_value(v));
            }
        }
        s
    }

    /// 反过来解析一行。用于测试和"把群友贴回来的日志重新灌进分析脚本"。
    pub fn parse(line: &str) -> Option<Self> {
        let (head, field_part) = match line.rsplit_once(" | ") {
            Some((h, f)) => (h, Some(f)),
            None => (line, None),
        };

        let mut it = head.splitn(2, ' ');
        let ts = it.next()?.trim().to_string();
        if ts.is_empty() {
            return None;
        }
        let rest = it.next()?;
        let mut it2 = rest.splitn(2, ' ');
        let level = Level::parse(it2.next()?)?;
        let rest2 = it2.next()?.trim_start();
        let (target, msg) = rest2.split_once(": ")?;

        let mut fields = Vec::new();
        if let Some(fp) = field_part {
            for kv in fp.split(", ") {
                if let Some((k, v)) = kv.split_once('=') {
                    fields.push((k.trim().to_string(), v.trim().to_string()));
                }
            }
        }

        Some(Event {
            ts,
            level,
            target: target.trim().to_string(),
            msg: msg.trim().to_string(),
            fields,
        })
    }
}

fn sanitize_value(v: &str) -> String {
    // 值里不许出现空格和逗号，否则字段区无法解析。
    v.chars()
        .map(|c| if c == ' ' || c == ',' { '_' } else { c })
        .collect()
}

/// 崩溃时要把最后 N 条日志一起写进报告，靠这个环形缓冲。
#[derive(Debug)]
pub struct Ring {
    cap: usize,
    buf: VecDeque<Event>,
}

impl Ring {
    pub fn new(cap: usize) -> Self {
        Self { cap: cap.max(1), buf: VecDeque::new() }
    }

    pub fn push(&mut self, e: Event) {
        if self.buf.len() == self.cap {
            self.buf.pop_front();
        }
        self.buf.push_back(e);
    }

    pub fn tail(&self, n: usize) -> Vec<&Event> {
        let n = n.min(self.buf.len());
        self.buf.iter().skip(self.buf.len() - n).collect()
    }

    pub fn len(&self) -> usize {
        self.buf.len()
    }

    pub fn is_empty(&self) -> bool {
        self.buf.is_empty()
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn renders_fixed_shape() {
        let e = Event::new("2026-12-12T12:59:01.123Z", Level::Info, "gpu.pipeline", "warm manifest reused")
            .field("reused", 104665)
            .field("total", 107356)
            .field("elapsed_ms", 70);
        assert_eq!(
            e.render(),
            "2026-12-12T12:59:01.123Z INFO  gpu.pipeline: warm manifest reused | reused=104665, total=107356, elapsed_ms=70"
        );
    }

    #[test]
    fn round_trips() {
        let e = Event::new("2026-12-12T12:59:01.123Z", Level::Warn, "hle.xmem", "budget refused")
            .field("asked_mb", 4096)
            .field("left_mb", 812);
        let text = e.render();
        let back = Event::parse(&text).expect("must parse");
        assert_eq!(back.ts, e.ts);
        assert_eq!(back.level, e.level);
        assert_eq!(back.target, e.target);
        assert_eq!(back.msg, e.msg);
        assert_eq!(back.fields, e.fields);
    }

    #[test]
    fn parses_line_without_fields() {
        let e = Event::parse("2026-12-12T12:00:00.000Z ERROR gpu.device: device removed").unwrap();
        assert_eq!(e.level, Level::Error);
        assert_eq!(e.target, "gpu.device");
        assert_eq!(e.msg, "device removed");
        assert!(e.fields.is_empty());
    }

    #[test]
    fn message_may_contain_colons() {
        let e = Event::parse("T INFO  x: note: two parts").unwrap();
        assert_eq!(e.target, "x");
        assert_eq!(e.msg, "note: two parts");
    }

    #[test]
    fn ring_keeps_last_n() {
        let mut r = Ring::new(3);
        for i in 0..10 {
            r.push(Event::new("T", Level::Info, "t", format!("e{i}")));
        }
        let tail = r.tail(3);
        assert_eq!(tail.len(), 3);
        assert_eq!(tail[2].msg, "e9");
        assert_eq!(r.len(), 3);
    }

    #[test]
    fn values_with_spaces_are_sanitized() {
        let e = Event::new("T", Level::Info, "t", "m").field("path", "C:/a b/c");
        assert!(e.render().contains("path=C:/a_b/c"));
        assert!(Event::parse(&e.render()).is_some());
    }
}
