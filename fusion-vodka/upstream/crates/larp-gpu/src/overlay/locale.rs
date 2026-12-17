//! Biggoose overlay language is fixed for the launched session. Game
//! settings and input bindings always retain their original stable keys.
use super::{Panel, Place};
use std::sync::OnceLock;

fn requested(value: Option<&str>) -> bool {
    value.is_some_and(|v| v.trim().eq_ignore_ascii_case("zh-CN"))
}

pub fn chinese() -> bool {
    static ZH: OnceLock<bool> = OnceLock::new();
    *ZH.get_or_init(|| {
        requested(std::env::var("BIGGOOSE_LANGUAGE").ok().as_deref())
            && super::font::rasterize_unicode('中', 24, 18).is_some()
    })
}

// Character grid shared with Fusion vendor/larp's overlay.
pub fn char_width(c: char) -> usize {
    let cp = c as u32;
    if matches!(
        cp,
        0x1100..=0x115F
            | 0x2E80..=0x303E
            | 0x3040..=0xA4CF
            | 0xAC00..=0xD7A3
            | 0xF900..=0xFAFF
            | 0xFE10..=0xFE6F
            | 0xFF00..=0xFF60
            | 0xFFE0..=0xFFE6
            | 0x20000..=0x2FFFD
    ) {
        2
    } else {
        1
    }
}

/// Total overlay column width of `text`.
pub fn display_width(text: &str) -> usize {
    text.chars().map(char_width).sum()
}

/// Fit a cell on the shared display grid without splitting CJK characters.
pub fn fit_cell(text: &mut String, room: usize) {
    if display_width(text) <= room { return; }
    let mut used = 0;
    let limit = room.saturating_sub(3);
    let end = text.char_indices().find_map(|(i, c)| {
        used += char_width(c);
        (used > limit).then_some(i)
    }).unwrap_or(text.len());
    text.truncate(end);
    text.push_str(&"..."[..room.min(3)]);
}

fn performance(text: &str) -> Option<String> {
    if let Some(generator) = text.strip_prefix("FG ") {
        if generator != "off" {
            return Some(format!("插帧 {generator}"));
        }
    }
    if let Some(rest) = text.strip_prefix("used ") {
        return Some(format!("已用 {}", rest.replace("  target ", "  目标 ")));
    }
    if let Some((now, queued)) = text
        .strip_suffix(" queued")
        .and_then(|v| v.split_once(" now, "))
    {
        return Some(format!("{now} 进行中 {queued} 排队"));
    }
    if let Some(size) = text.strip_suffix(" MB/frame") {
        return Some(format!("{size} MB/帧"));
    }
    Some(
        match text {
            "Base FPS" => "基础帧率",
            "Limiter" => "性能提示",
            "Over 50 ms" => "超过 50 ms",
            "Output" => "输出帧率",
            "Est. output" => "预估输出",
            "FG off" => "帧生成关闭",
            "Render" => "渲染",
            "Res" => "渲染",
            "1% low" => "1% 低帧",
            "0.1% low" => "0.1% 低帧",
            "longest" => "最长帧",
            "busiest thread" => "最忙线程",
            "RAM" => "内存",
            "VRAM" => "显存",
            "DXGI budget" => "显存预算",
            "shared" => "共享显存",
            "pipelines" => "管线数",
            "compiling" => "编译中",
            "streamed textures" => "流式纹理",
            "texture objects" => "纹理对象",
            "title memory copies" => "游戏内存拷贝",
            "fed graphics heap" => "图形提交堆",
            "geometry pieces" => "几何数据",
            "ray tracing" => "光线追踪",
            "bind scratch, tables" => "绑定与描述符表",
            "frame generation" => "帧生成",
            "sharpening" => "锐化",
            "ray reconstruction" => "光线重建",
            "upload, staging" => "上传与暂存",
            "read-backs" => "回读",
            "diagnostics" => "诊断",
            "alias pool, shared" => "别名池与共享",
            "heaps' free space" => "堆空闲空间",
            "named by no pool" => "未归属显存",
            "the smaller ones" => "其他内存池",
            "frame warp" => "帧重投影",
            "no latewarp DLL" => "缺少 latewarp DLL",
            "calibrating mouse" => "鼠标校准中",
            "NGX failed" => "NGX 异常",
            "off with FG (env)" => "帧生成时关闭",
            "FG unsupported" => "不支持帧生成",
            "field refused" => "视场参数被拒绝",
            "off: stretched" => "画面拉伸时关闭",
            "Reflex 2 ready" => "Reflex 2 就绪",
            "input age" => "输入时延",
            "warp gpu" => "重投影 GPU",
            _ => return None,
        }
        .into(),
    )
}

fn banner(text: &str) -> Option<String> {
    match text {
        "Reading the pipeline cache" => return Some("正在读取管线缓存".into()),
        "Compiling pipelines / Start locked" => return Some("正在编译渲染管线，完成后可开始".into()),
        "Finalizing startup" => return Some("正在确认管线加载完成".into()),
        "Ready / Press Start" => return Some("准备就绪，可以开始游戏".into()),
        "Preparing the game world" => return Some("正在加载游戏场景管线".into()),
        "Compiling pipelines" => return Some("正在编译渲染管线".into()),
        _ => {}
    }
    let (resource, rest) = text.strip_prefix("Low ")?.split_once(" - up to ")?;
    let slots = rest.split_whitespace().next()?;
    let resource = match resource {
        "Windows commit" => "系统提交余量",
        "available RAM" => "可用内存",
        _ => return None,
    };
    Some(format!("{resource}不足，最多 {slots} 个线程"))
}

pub(super) fn translate(panel: &mut Panel, place: Place) {
    for row in &mut panel.rows {
        for span in &mut row.spans {
            let text = match place {
                Place::Middle | Place::Marker | Place::Alert => return, // Localized before layout.
                Place::Corner => performance(&span.text),
                Place::Loading => banner(&span.text),
            };
            if let Some(text) = text {
                if span.column > 0
                    && span.column as usize + display_width(&span.text) == panel.columns as usize
                {
                    span.column = panel.columns.saturating_sub(display_width(&text) as u16);
                }
                span.text = text;
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn launcher_locale_is_opt_in_and_counts_full_width_characters() {
        for value in [None, Some("en"), Some("unknown")] {
            assert!(!requested(value));
        }
        assert!(requested(Some("zh-CN")));
        assert_eq!(display_width("渲染 30 fps"), 11);
        assert_eq!(display_width("\u{e000} Biggoose"), 10);
        assert_eq!(performance("pipelines").as_deref(), Some("管线数"));
        assert!(performance("DLSS").is_none());
        assert_eq!(
            banner("Compiling pipelines").as_deref(),
            Some("正在编译渲染管线")
        );
        assert!(
            banner("Low Windows commit - up to 2 workers")
                .unwrap()
                .contains("2 个线程")
        );
    }

    #[cfg(windows)]
    #[test]
    fn cached_chinese_glyph_is_visible() {
        let first = super::super::font::rasterize_unicode('中', 24, 18).unwrap();
        let second = super::super::font::rasterize_unicode('中', 24, 18).unwrap();
        assert_eq!(first.len(), 24 * 18);
        assert!(first.iter().any(|v| *v > 0));
        assert!(std::sync::Arc::ptr_eq(&first, &second));
    }
}
