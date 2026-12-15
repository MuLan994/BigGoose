//! 缓存落盘策略。
//!
//! 为什么需要它：管线缓存的实测体积是 **14–15 GB**（`Larp\cache` 14.8 GB、
//! `BigGoose\cache` 14.0 GB）。上游默认把它放在 `%LOCALAPPDATA%\larp\cache`，
//! 也就是系统盘——这不是"稍微占点空间"，是直接吃掉系统盘十几个 GB。
//!
//! 所以 fusion 不采用上游的默认值，而是自己选，并且遵守三条：
//!
//! 1. 用户显式配置的目录优先，但**放在系统盘要显式同意**
//! 2. 否则优先放在安装目录（便携），要求同盘剩余空间够
//! 3. 再否则选剩余空间最大的**非系统盘**
//! 4. 绝不静默落到系统盘；只有系统盘可选时要求 `allow_system_drive`
//!
//! 这一层是纯函数（盘符信息由调用方探测后传进来），所以能离线单测。

/// 一个可用卷。调用方负责探测，本模块不碰系统。
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Drive {
    /// 盘根，如 `C:\`、`D:\`。
    pub root: String,
    /// 剩余空间（GB）。
    pub free_gb: u64,
    /// 是否是系统盘。
    pub is_system: bool,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Where {
    /// 用户显式配置。
    Configured,
    /// 安装目录所在盘。
    InstallDir,
    /// 剩余空间最大的非系统盘。
    FreestNonSystem,
    /// 只有系统盘可用，且用户同意。
    SystemOptIn,
}

impl Where {
    pub fn as_str(self) -> &'static str {
        match self {
            Where::Configured => "configured",
            Where::InstallDir => "install-dir",
            Where::FreestNonSystem => "freest-non-system",
            Where::SystemOptIn => "system-opt-in",
        }
    }

    /// 给日志/报告用的一句话解释。玩家看到的应该是这个，不是枚举名。
    pub fn why(self) -> &'static str {
        match self {
            Where::Configured => "你在配置里指定的目录",
            Where::InstallDir => "放在安装目录旁边，卸载时一起清掉",
            Where::FreestNonSystem => "系统盘之外剩余空间最大的盘，避免吃掉系统盘",
            Where::SystemOptIn => "只有系统盘可选，且你同意放在系统盘",
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Choice {
    pub dir: String,
    pub from: Where,
    pub free_gb: u64,
    /// 需要提示用户的信息（不影响继续）。
    pub note: Option<String>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Policy {
    /// 缓存目录至少要有多少剩余空间（GB）。默认 25：一个 15 GB 的缓存加余量。
    pub min_free_gb: u64,
    /// 是否允许放在系统盘。
    pub allow_system_drive: bool,
    /// 非"安装目录"方案时，在盘根下建的目录名。
    pub subdir: String,
}

impl Default for Policy {
    fn default() -> Self {
        Self {
            min_free_gb: 25,
            allow_system_drive: false,
            subdir: "fusion-cache".to_string(),
        }
    }
}

/// 判断 `path` 落在哪个卷上（按盘符前缀，不区分大小写）。
pub fn drive_of<'a>(path: &str, drives: &'a [Drive]) -> Option<&'a Drive> {
    drives
        .iter()
        .find(|d| {
            let root = d.root.trim_end_matches(['\\', '/']).to_ascii_lowercase();
            let mut prefix = root.clone();
            prefix.push('\\');
            path.to_ascii_lowercase().starts_with(&prefix)
        })
}

fn join(root: &str, sub: &str) -> String {
    let root = root.trim_end_matches(['\\', '/']);
    format!("{root}\\{sub}")
}

/// 选出缓存目录。返回 `Err` 表示**没有可接受的位置**，调用方应当停下并告诉用户，
/// 而不是"退一步放系统盘"。
pub fn choose(
    configured: Option<&str>,
    install_dir: Option<&str>,
    drives: &[Drive],
    policy: &Policy,
) -> Result<Choice, String> {
    // 1) 用户显式配置优先。
    if let Some(dir) = configured.map(str::trim).filter(|d| !d.is_empty()) {
        let dir = dir.trim_matches('"').trim().to_string();
        let drive = drive_of(&dir, drives);
        match drive {
            None => {
                return Err(format!(
                    "配置里的缓存目录 `{dir}` 不在任何已知卷上（盘符写错了？）"
                ));
            }
            Some(d) if d.is_system && !policy.allow_system_drive => {
                return Err(format!(
                    "配置里的缓存目录 `{dir}` 在系统盘 {}，而管线缓存约 15 GB。\
                     请改到一个非系统盘，或把 `[cache] allow_system_drive` 设成 true 表示你接受。",
                    d.root
                ));
            }
            Some(d) => {
                let mut note = None;
                if d.free_gb < policy.min_free_gb {
                    note = Some(format!(
                        "该盘只剩 {} GB，低于建议的 {} GB；缓存写满会让标题掉纹理",
                        d.free_gb, policy.min_free_gb
                    ));
                }
                if d.is_system {
                    note = Some(match note {
                        Some(n) => format!("{n}；且它在系统盘 {}", d.root),
                        None => format!("它在系统盘 {}，已按你的设置放行", d.root),
                    });
                }
                return Ok(Choice {
                    dir,
                    from: Where::Configured,
                    free_gb: d.free_gb,
                    note,
                });
            }
        }
    }

    // 2) 安装目录所在盘（便携方案）。只有"非系统盘且空间够"才用；
    //    否则落到第 3 步，不是在原地勉强。
    if let Some(install) = install_dir.map(str::trim).filter(|d| !d.is_empty())
        && let Some(d) = drive_of(install, drives)
        && !d.is_system
        && d.free_gb >= policy.min_free_gb
    {
        return Ok(Choice {
            dir: join(install, "cache"),
            from: Where::InstallDir,
            free_gb: d.free_gb,
            note: None,
        });
    }

    // 3) 非系统盘里剩余空间最大的。
    let mut best: Option<&Drive> = None;
    for d in drives.iter().filter(|d| !d.is_system) {
        if d.free_gb < policy.min_free_gb {
            continue;
        }
        if best.is_none_or(|b| d.free_gb > b.free_gb) {
            best = Some(d);
        }
    }
    if let Some(d) = best {
        return Ok(Choice {
            dir: join(&d.root, &policy.subdir),
            from: Where::FreestNonSystem,
            free_gb: d.free_gb,
            note: Some(format!(
                "缓存放在 {} 的 `{}`（{} GB 可用）",
                d.root.trim_end_matches('\\'),
                policy.subdir,
                d.free_gb
            )),
        });
    }

    // 4) 只剩系统盘。
    if let Some(sys) = drives.iter().find(|d| d.is_system) {
        if policy.allow_system_drive {
            return Ok(Choice {
                dir: join(&sys.root, &policy.subdir),
                from: Where::SystemOptIn,
                free_gb: sys.free_gb,
                note: Some(format!(
                    "没有任何非系统盘满足 {} GB，已按你的设置放到系统盘 {}",
                    policy.min_free_gb, sys.root
                )),
            });
        }
        return Err(format!(
            "没有可用的非系统盘（需要 ≥ {} GB 可用）。系统盘 {} 剩余 {} GB，\
             管线缓存约 15 GB，不建议放这里。插一块盘，或把 `[cache] allow_system_drive` \
             设成 true 表示你接受。",
            policy.min_free_gb, sys.root, sys.free_gb
        ));
    }

    Err("没有探测到任何可用卷".to_string())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn drives() -> Vec<Drive> {
        vec![
            Drive { root: "C:\\".into(), free_gb: 155, is_system: true },
            Drive { root: "D:\\".into(), free_gb: 404, is_system: false },
            Drive { root: "E:\\".into(), free_gb: 215, is_system: false },
        ]
    }

    #[test]
    fn never_silently_uses_the_system_drive() {
        // 安装目录在 C 盘，D/E 都够 → 应选剩余最大的非系统盘
        let c = choose(None, Some("C:\\Program Files\\Fusion"), &drives(), &Policy::default())
            .unwrap();
        assert_eq!(c.from, Where::FreestNonSystem);
        assert!(c.dir.starts_with("D:\\"), "got {}", c.dir);
        assert_eq!(c.free_gb, 404);
    }

    #[test]
    fn prefers_the_install_drive_when_it_is_not_the_system_drive() {
        let c = choose(None, Some("E:\\Games\\Fusion"), &drives(), &Policy::default()).unwrap();
        assert_eq!(c.from, Where::InstallDir);
        assert_eq!(c.dir, "E:\\Games\\Fusion\\cache");
    }

    #[test]
    fn configured_dir_wins_but_is_rejected_on_the_system_drive() {
        let c = choose(Some("E:\\my-cache"), None, &drives(), &Policy::default()).unwrap();
        assert_eq!(c.from, Where::Configured);
        assert_eq!(c.dir, "E:\\my-cache");

        let err = choose(Some("C:\\cache"), None, &drives(), &Policy::default()).unwrap_err();
        assert!(err.contains("系统盘"), "{err}");
        assert!(err.contains("allow_system_drive"), "{err}");
    }

    #[test]
    fn system_drive_allowed_only_when_opted_in() {
        let only_c = vec![Drive { root: "C:\\".into(), free_gb: 155, is_system: true }];
        let err = choose(None, None, &only_c, &Policy::default()).unwrap_err();
        assert!(err.contains("没有可用的非系统盘"), "{err}");

        let policy = Policy { allow_system_drive: true, ..Policy::default() };
        let c = choose(None, None, &only_c, &policy).unwrap();
        assert_eq!(c.from, Where::SystemOptIn);
        assert_eq!(c.dir, "C:\\fusion-cache");
    }

    #[test]
    fn small_non_system_drive_is_skipped() {
        let d = vec![
            Drive { root: "C:\\".into(), free_gb: 155, is_system: true },
            Drive { root: "D:\\".into(), free_gb: 10, is_system: false },
            Drive { root: "E:\\".into(), free_gb: 80, is_system: false },
        ];
        let c = choose(None, None, &d, &Policy::default()).unwrap();
        assert_eq!(c.dir, "E:\\fusion-cache");
    }

    #[test]
    fn configured_dir_on_unknown_drive_is_an_error() {
        let err = choose(Some("Z:\\nope"), None, &drives(), &Policy::default()).unwrap_err();
        assert!(err.contains("不在任何已知卷"), "{err}");
    }

    #[test]
    fn low_space_on_a_configured_dir_is_only_a_note() {
        let d = vec![Drive { root: "D:\\".into(), free_gb: 5, is_system: false }];
        let c = choose(Some("D:\\c"), None, &d, &Policy::default()).unwrap();
        assert!(c.note.unwrap().contains("低于建议"));
    }

    #[test]
    fn drive_matching_is_case_insensitive_and_prefix_safe() {
        let d = drives();
        assert!(drive_of("d:\\x", &d).is_some());
        // `D:` 但不带反斜杠的兄弟目录不该误判
        assert!(drive_of("DX:\\x", &d).is_none());
    }
}
