//! Discrete AMD Navi generations by PCI device ID, adapted from larp-amd.

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum AmdGen {
    Rdna1,
    Rdna2,
    Rdna3,
    Rdna4,
}

pub(crate) fn generation(device_id: u32) -> Option<AmdGen> {
    match device_id {
        0x7310..=0x737f => Some(AmdGen::Rdna1),
        0x73a0..=0x73ff | 0x7420..=0x743f => Some(AmdGen::Rdna2),
        0x7440..=0x749f => Some(AmdGen::Rdna3),
        0x7500..=0x75ff => Some(AmdGen::Rdna4),
        _ => None,
    }
}

/// Unknown IDs keep the earlier driver capability rule.
pub(crate) fn rdna2_workarounds(generation: Option<AmdGen>, byte_offset_views: bool) -> bool {
    match generation {
        Some(AmdGen::Rdna2) => true,
        Some(AmdGen::Rdna3 | AmdGen::Rdna4) => false,
        Some(AmdGen::Rdna1) | None => !byte_offset_views,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn cards_and_unknown_ids() {
        assert_eq!(generation(0x7550), Some(AmdGen::Rdna4));
        assert_eq!(generation(0x747e), Some(AmdGen::Rdna3));
        assert_eq!(generation(0x73df), Some(AmdGen::Rdna2));
        assert_eq!(generation(0x731f), Some(AmdGen::Rdna1));
        assert_eq!(generation(0x15bf), None);
    }

    #[test]
    fn old_rdna4_driver_is_not_rdna2() {
        assert!(!rdna2_workarounds(generation(0x7550), false));
        assert!(rdna2_workarounds(generation(0x73df), true));
        assert!(rdna2_workarounds(None, false));
        assert!(!rdna2_workarounds(None, true));
    }
}
