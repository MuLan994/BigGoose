//! Manual, synthetic layout fixtures. Run only via the ignored unit tests.
//! The preview never reads the game's frame buffer or the user's files.
use super::*;

pub(super) fn save(panel: &Panel, look: Look, name: &str, chinese: bool) {
    let picture = raster(panel, look);
    let mut raw = Vec::new();
    for row in picture.pixels.chunks_exact(picture.width as usize) {
        raw.push(0);
        raw.extend_from_slice(row.as_flattened());
    }
    let mut png = b"\x89PNG\r\n\x1a\n".to_vec();
    let mut chunk = |tag: &[u8; 4], data: &[u8]| {
        png.extend((data.len() as u32).to_be_bytes());
        let at = png.len();
        png.extend(tag);
        png.extend(data);
        png.extend(zlib_rs::crc32::crc32(0, &png[at..]).to_be_bytes());
    };
    let mut header = picture.width.to_be_bytes().to_vec();
    header.extend(picture.height.to_be_bytes());
    header.extend([8, 2, 0, 0, 0]);
    chunk(b"IHDR", &header);
    let mut buf = vec![0u8; zlib_rs::compress_bound(raw.len())];
    let (compressed, result) = zlib_rs::compress_slice(&mut buf, &raw, zlib_rs::DeflateConfig::new(3));
    assert_eq!(result, zlib_rs::ReturnCode::Ok);
    chunk(b"IDAT", compressed);
    chunk(b"IEND", &[]);
    let lang = if chinese { "zh" } else { "en" };
    let path = std::env::temp_dir().join(format!("Biggoose-{}-{name}-{lang}.png", std::process::id()));
    std::fs::write(&path, png).unwrap();
    println!("Synthetic overlay preview {}", path.display());
}

#[test]
#[ignore = "writes synthetic PNG previews to the temporary directory"]
fn biggoose_preview_f10() {
    for zh in [false, true] {
        let tr = |en, cn| if zh { cn } else { en };
        let span = |column, text: &str, tone| Span { column, text: text.to_owned(), tone };
        let plain = |spans| Row { band: Band::Plain, spans };
        let rule = || Row { band: Band::Rule, spans: vec![] };
        let rows = vec![
            Row { band: Band::Navigation { rail: 16, active: 3, first: 0, shown: 6, total: 6 }, spans: vec![
                span(1, "\u{e000} Biggoose", Tone::Heading),
                span(18, tr("Picture", "画面设置"), Tone::Heading),
                span(39, "GooseFG  2x", Tone::Value),
                span(55, tr("GPU 92% busy", "GPU 负载 92%"), Tone::Value),
                span(82, "3 / 6", Tone::Now),
            ] },
            plain(vec![
                span(1, tr("F10  Menu", "F10  菜单"), Tone::Dim),
                span(18, tr("Setting", "选项"), Tone::Dim),
                span(50, tr("Value", "当前值"), Tone::Dim),
                span(76, tr("Applies", "生效时间"), Tone::Dim),
            ]),
            rule(),
            plain(vec![span(2, tr("Picture", "画面设置"), Tone::Value), span(18, tr("Upscaler", "超分方式"), Tone::Text), span(50, "DLSS", Tone::Value)]),
            plain(vec![span(18, tr("Quality", "渲染质量"), Tone::Text), span(50, tr("Balanced", "均衡"), Tone::Value)]),
            Row { band: Band::Selected, spans: vec![
                span(2, tr("Experimental", "实验选项"), Tone::Dim),
                span(18, tr("Frame generator", "帧生成器"), Tone::Heading),
                span(50, "GooseFG", Tone::Value),
                span(76, tr("now", "即时生效"), Tone::Now),
            ] },
            plain(vec![span(18, tr("Frame generation", "帧生成"), Tone::Text), span(50, "2x", Tone::Value)]),
            plain(vec![span(2, tr("Controls", "键鼠控制"), Tone::Dim), span(18, tr("Panel scale", "性能面板缩放"), Tone::Text), span(50, "100%", Tone::Value)]),
            Row { band: Band::Slider { selected: false, start: 50, end: 73, mark: 38500 }, spans: vec![
                span(18, tr("First person FOV", "第一人称视野"), Tone::Text), span(37, "90", Tone::Value),
                span(76, tr("[Reset]", "[重置]"), Tone::Text),
            ] },
            rule(),
            plain(vec![span(1, tr("F9  FPS", "F9  性能显示"), Tone::Value), span(17, tr("Choose DLSS, FSR, MVFG or GooseFG. FSR and GooseFG support 2x. Other rates", "可切换 DLSS、FSR、MVFG 或 GooseFG。FSR 和 GooseFG 支持 2x，其他倍率取决于"), Tone::Text)]),
            plain(vec![span(1, "Ctrl + F12", Tone::Value), span(17, tr("depend on the GPU and driver.", "显卡和驱动。"), Tone::Text)]),
            plain(vec![span(1, tr("Mark moment", "标记现场"), Tone::Dim)]),
            rule(),
            plain(vec![span(1, "Esc / B", Tone::Text), span(17, tr("Up/Down move   Left/Right page   A/Enter change   B/Esc close   F10 hide", "上下移动   左右翻页   A/Enter 修改   B/Esc 关闭   F10 隐藏"), Tone::Dim)]),
        ];
        let panel = Panel { columns: 92, rows };
        save(&panel, menu_look(&panel, 1920, 1080).unwrap(), "F10", zh);
    }
}
