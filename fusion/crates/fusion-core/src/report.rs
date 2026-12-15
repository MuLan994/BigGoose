//! 诊断报告：把"群友贴回来这一段就能定位问题"做成一个函数。
//!
//! 设计原则：
//!   - **一个人一块 fenced code block**，可以直接粘进 issue / 群聊，不用打包
//!   - 路径一律脱敏（家目录、用户名）
//!   - 退出码自动翻译成人话 + 处置步骤
//!   - 日志只带尾部 N 行，避免几万行糊脸

use crate::logfmt::Ring;
use crate::registry::Registry;

pub const MAX_LOG_LINES: usize = 120;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum HardwareField {
    Gpu,
    VramGb,
    Driver,
    Cpu,
    RamGb,
    Os,
    PageFileMb,
}

impl HardwareField {
    pub fn label(self) -> &'static str {
        match self {
            HardwareField::Gpu => "gpu",
            HardwareField::VramGb => "vram_gb",
            HardwareField::Driver => "driver",
            HardwareField::Cpu => "cpu",
            HardwareField::RamGb => "ram_gb",
            HardwareField::Os => "os",
            HardwareField::PageFileMb => "pagefile_mb",
        }
    }
}

#[derive(Debug, Clone, Default)]
pub struct Hardware {
    pub gpu: String,
    pub vram_gb: u32,
    pub driver: String,
    pub cpu: String,
    pub ram_gb: u32,
    pub os: String,
    pub pagefile_mb: u32,
}

impl Hardware {
    pub fn lines(&self) -> Vec<String> {
        vec![
            format!("{}={}", HardwareField::Gpu.label(), self.gpu),
            format!("{}={}", HardwareField::VramGb.label(), self.vram_gb),
            format!("{}={}", HardwareField::Driver.label(), self.driver),
            format!("{}={}", HardwareField::Cpu.label(), self.cpu),
            format!("{}={}", HardwareField::RamGb.label(), self.ram_gb),
            format!("{}={}", HardwareField::Os.label(), self.os),
            format!("{}={}", HardwareField::PageFileMb.label(), self.pagefile_mb),
        ]
    }
}

/// 已知退出码 → 人话 + 处置。只收录上游文档与 issue 里确认过的，不猜。
pub fn explain_exit(code: i32) -> Option<(&'static str, &'static [&'static str])> {
    match code {
        -2005270523 => Some((
            "GPU 设备移除（0x887A0005）",
            &[
                "确认没有用 NVIDIA Profile Inspector 给本 exe 建过自定配置",
                "提高 NVIDIA 着色器堆：larp.exe nv-profile --mb 1024（8–10 GB 卡）",
                "8 GB 卡改用 series-s 档，并确认 stream_budget 保持自动",
            ],
        )),
        -1073741819 => Some((
            "访问违例（0xC0000005）",
            &[
                "AMD 卡上若故障模块是 amdxc64.dll，清 cache 后重试",
                "记下崩溃地址，对照上游 troubleshooting 的偏移表",
            ],
        )),
        -1073740791 => Some((
            "WaterTarget: no host copy（0xC0000409）",
            &[
                "几乎总是选错显卡或显存不足",
                "在 Windows 设置 → 显示 → 图形 里把本 exe 设为高性能",
                "8 GB 卡不要手填 stream_budget",
            ],
        )),
        -2147483645 => Some((
            "断点异常（0x80000003）",
            &["多为已知地址上的断言，对照上游 troubleshooting 的偏移表定位"],
        )),
        -1073741515 => Some(("缺少 DLL（0xC0000135）", &["检查运行时依赖是否齐全"])),
        0 => Some(("正常退出", &[])),
        _ => None,
    }
}

/// 把家目录与用户名替换掉。报告要能公开贴。
pub fn redact(s: &str, home: &str) -> String {
    if home.is_empty() {
        return s.to_string();
    }
    let mut out = s.replace(home, "%USERPROFILE%");
    // Windows 路径大小写不敏感，再补一遍正斜杠与大小写变体。
    let alt = home.replace('\\', "/");
    if alt != home {
        out = out.replace(&alt, "%USERPROFILE%");
    }
    if let Some(user) = home.rsplit(['\\', '/']).next()
        && !user.is_empty()
        && user.len() < 32
    {
        out = out.replace(user, "%USER%");
    }
    out
}

#[derive(Debug, Clone, Default)]
pub struct ReportInput {
    pub fusion_version: String,
    pub game_build: String,
    pub profile_id: String,
    pub hardware: Hardware,
    pub config_lines: Vec<String>,
    pub shader: Option<String>,
    pub exit_code: Option<i32>,
    pub log_tail: Vec<String>,
    pub home: String,
}

/// 报告的元信息。单独成结构是为了让 [`ReportInput::from_parts`] 的参数保持可读。
#[derive(Debug, Clone, Default)]
pub struct Meta {
    pub fusion_version: String,
    pub game_build: String,
    pub profile_id: String,
    pub home: String,
}

impl ReportInput {
    pub fn from_parts(
        meta: Meta,
        hardware: Hardware,
        config_lines: Vec<String>,
        registry: &Registry,
        ring: &Ring,
        exit_code: Option<i32>,
    ) -> Self {
        Self {
            fusion_version: meta.fusion_version,
            game_build: meta.game_build,
            profile_id: meta.profile_id,
            hardware,
            config_lines,
            shader: Some(registry.summary()),
            exit_code,
            log_tail: ring
                .tail(MAX_LOG_LINES)
                .into_iter()
                .map(|e| e.render())
                .collect(),
            home: meta.home,
        }
    }

    pub fn render(&self) -> String {
        let mut s = String::new();
        s.push_str("```text\n");
        s.push_str("=== fusion 运行时报告 ===\n");
        s.push_str(&format!("version      {}\n", self.fusion_version));
        s.push_str(&format!("game_build   {}\n", self.game_build));
        s.push_str(&format!("profile      {}\n", self.profile_id));

        s.push_str("\n-- 硬件 --\n");
        for l in self.hardware.lines() {
            s.push_str(&l);
            s.push('\n');
        }

        s.push_str("\n-- 配置 --\n");
        if self.config_lines.is_empty() {
            s.push_str("(空)\n");
        } else {
            for l in &self.config_lines {
                s.push_str(l);
                s.push('\n');
            }
        }

        s.push_str("\n-- 着色器语料 --\n");
        s.push_str(self.shader.as_deref().unwrap_or("(未加载)"));
        s.push('\n');

        s.push_str("\n-- 退出 --\n");
        match self.exit_code {
            None => s.push_str("(尚未退出)\n"),
            Some(c) => {
                s.push_str(&format!("exit_code    {c}\n"));
                if let Some((what, steps)) = explain_exit(c) {
                    s.push_str(&format!("诊断         {what}\n"));
                    for (i, st) in steps.iter().enumerate() {
                        s.push_str(&format!("  {}. {st}\n", i + 1));
                    }
                } else {
                    s.push_str("诊断         (未知退出码，请连同日志一起反馈)\n");
                }
            }
        }

        s.push_str(&format!("\n-- 日志（最后 {} 行）--\n", self.log_tail.len()));
        if self.log_tail.is_empty() {
            s.push_str("(无)\n");
        } else {
            for l in &self.log_tail {
                s.push_str(l);
                s.push('\n');
            }
        }

        s.push_str("=== 报告结束 ===\n");
        s.push_str("```\n");
        redact(&s, &self.home)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::logfmt::{Event, Level};

    fn hw() -> Hardware {
        Hardware {
            gpu: "RTX 3060 Ti".into(),
            vram_gb: 8,
            driver: "32.0.16.1656".into(),
            cpu: "i5-12400F".into(),
            ram_gb: 32,
            os: "Windows 11".into(),
            pagefile_mb: 10240,
        }
    }

    #[test]
    fn renders_a_pasteable_block() {
        let mut ring = Ring::new(10);
        ring.push(Event::new("T", Level::Info, "gpu.device", "created").field("vram_gb", 8));
        let reg = Registry::default();
        let r = ReportInput::from_parts(
            Meta {
                fusion_version: "0.1.0".into(),
                game_build: "v1.0.2.1".into(),
                profile_id: "vram-8gb-1080p".into(),
                home: "C:\\Users\\TestUser".into(),
            },
            hw(),
            vec!["upscaler=dlss".into()],
            &reg,
            &ring,
            Some(-2005270523),
        );
        let out = r.render();
        assert!(out.starts_with("```text\n"));
        assert!(out.trim_end().ends_with("```"));
        assert!(out.contains("gpu=RTX 3060 Ti"));
        assert!(out.contains("vram_gb=8"));
        assert!(out.contains("GPU 设备移除"));
        assert!(out.contains("nv-profile --mb 1024"));
        assert!(out.contains("gpu.device: created"));
    }

    #[test]
    fn redacts_home_and_username() {
        let s = r"C:\Users\TestUser\AppData\Local\larp\cache\x.bin";
        let out = redact(s, r"C:\Users\TestUser");
        assert!(!out.contains("TestUser"));
        assert!(out.contains("%USERPROFILE%"));
    }

    #[test]
    fn unknown_exit_code_is_stated_not_guessed() {
        let r = ReportInput {
            exit_code: Some(12345),
            hardware: hw(),
            ..Default::default()
        };
        let out = r.render();
        assert!(out.contains("未知退出码"));
    }

    #[test]
    fn known_codes_all_explain() {
        for c in [0, -2005270523, -1073741819, -1073740791, -2147483645, -1073741515] {
            assert!(explain_exit(c).is_some(), "code {c} must be explained");
        }
        assert!(explain_exit(7).is_none());
    }
}
