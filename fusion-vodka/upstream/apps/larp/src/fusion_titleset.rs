//! 把 fusion 配置里的 `[title]` 段写进**游戏自己的设置文件**。
//!
//! 为什么要有它：室外掉帧是显卡算不过来，而降内部渲染分辨率会把画面糊掉。
//! 游戏自己的设置里有一批**直接省 GPU**的开关（阴影、反射、体积雾、屏幕空间采样），
//! 那些改动不降低渲染分辨率，只是少算几件事——画面锐度不受影响。
//!
//! 层的 F10 菜单能改这些，但一次只能在大厅里点一次；写在配置里就能一键切换。
//!
//! 写入时机：**在层读设置之前**（`fusion/start.rs` 里 `settings::load` 之前）。
//! 文件格式是普通 ini，我们只改指定键的行，其余（注释、其它键）原样保留。

use std::path::Path;

/// 把 `overrides` 写进 `path`。文件不存在时新建（带一段说明）。
///
/// 返回实际写入的条数。
pub fn apply(path: &Path, overrides: &[(String, String)]) -> Result<usize, String> {
    if overrides.is_empty() {
        return Ok(0);
    }
    let mut text = match std::fs::read_to_string(path) {
        Ok(text) => text,
        Err(e) if e.kind() == std::io::ErrorKind::NotFound => String::from(
            "; 由 Goose 创建：这里的键对应游戏自己的图形设置。\n; default = 用游戏自己的值。\n",
        ),
        Err(e) => return Err(format!("读不到设置文件 {}：{e}", path.display())),
    };
    if !text.ends_with('\n') {
        text.push('\n');
    }

    let mut lines: Vec<String> = text.lines().map(str::to_string).collect();
    let mut written = 0usize;

    'next: for (key, value) in overrides {
        for line in &mut lines {
            let trimmed = line.trim_start();
            // 跳过注释与分段
            if trimmed.starts_with(';') || trimmed.starts_with('#') || trimmed.starts_with('[') {
                continue;
            }
            let Some((name, _)) = trimmed.split_once('=') else { continue };
            if name.trim().eq_ignore_ascii_case(key) {
                *line = format!("{key} = {value}");
                written += 1;
                continue 'next;
            }
        }
        // 文件里没有这个键：追加到最后
        lines.push(format!("{key} = {value}"));
        written += 1;
    }

    let mut out = lines.join("\n");
    out.push('\n');
    std::fs::write(path, out).map_err(|e| format!("写不进设置文件 {}：{e}", path.display()))?;
    Ok(written)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn temp(name: &str) -> std::path::PathBuf {
        let dir = std::env::temp_dir().join(format!("goose-titleset-{}-{name}", std::process::id()));
        std::fs::create_dir_all(&dir).unwrap();
        dir.join("settings.ini")
    }

    #[test]
    fn an_existing_key_is_replaced_and_comments_survive() {
        let path = temp("replace");
        std::fs::write(
            &path,
            "; 注释要保留\n[picture]\n\n; 太阳阴影\ndirectional_shadow_quality = default\nother = default\n",
        )
        .unwrap();
        let written = apply(&path, &[("directional_shadow_quality".into(), "low".into())]).unwrap();
        let text = std::fs::read_to_string(&path).unwrap();
        assert_eq!(written, 1);
        assert!(text.contains("; 注释要保留"), "{text}");
        assert!(text.contains("directional_shadow_quality = low"), "{text}");
        assert!(text.contains("other = default"), "{text}");
        assert!(!text.contains("directional_shadow_quality = default"), "{text}");
    }

    #[test]
    fn a_key_that_is_missing_is_appended() {
        let path = temp("append");
        std::fs::write(&path, "[picture]\nfoo = default\n").unwrap();
        apply(&path, &[("reflection_quality".into(), "low".into())]).unwrap();
        let text = std::fs::read_to_string(&path).unwrap();
        assert!(text.contains("reflection_quality = low"), "{text}");
    }

    #[test]
    fn keys_are_matched_without_case() {
        let path = temp("case");
        std::fs::write(&path, "Reflection_Quality = default\n").unwrap();
        apply(&path, &[("reflection_quality".into(), "medium".into())]).unwrap();
        let text = std::fs::read_to_string(&path).unwrap();
        assert!(text.contains("reflection_quality = medium"), "{text}");
        assert_eq!(text.matches("reflection_quality").count(), 1, "不能重复追加：{text}");
    }

    #[test]
    fn a_missing_file_is_created_and_written() {
        let path = temp("create");
        let _ = std::fs::remove_file(&path);
        apply(&path, &[("volumetrics_quality".into(), "low".into())]).unwrap();
        let text = std::fs::read_to_string(&path).unwrap();
        assert!(text.contains("volumetrics_quality = low"), "{text}");
    }

    #[test]
    fn nothing_to_do_writes_nothing() {
        let path = temp("empty");
        assert_eq!(apply(&path, &[]).unwrap(), 0);
        assert!(!path.exists());
    }
}
