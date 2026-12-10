//! Optional host gamepad button remapping from the existing `controls.ini`.
//! Inspired by victory-bogdy's padmap; the mapping is read once at startup.
//! The F10 menu sees physical buttons, and the keyboard is merged afterward.

use std::collections::HashMap;
use std::sync::OnceLock;

use super::{
    A, B, DOWN, LEFT, LEFT_SHOULDER, LEFT_STICK, MENU, PADS, PadState, RIGHT, RIGHT_SHOULDER,
    RIGHT_STICK, UP, VIEW, X, Y,
};

const BUTTONS: [(&str, u32); 14] = [
    ("a", A),
    ("b", B),
    ("x", X),
    ("y", Y),
    ("lb", LEFT_SHOULDER),
    ("rb", RIGHT_SHOULDER),
    ("ls", LEFT_STICK),
    ("rs", RIGHT_STICK),
    ("view", VIEW),
    ("menu", MENU),
    ("up", UP),
    ("down", DOWN),
    ("left", LEFT),
    ("right", RIGHT),
];
const ALL: u32 = A
    | B
    | X
    | Y
    | LEFT_SHOULDER
    | RIGHT_SHOULDER
    | LEFT_STICK
    | RIGHT_STICK
    | VIEW
    | MENU
    | UP
    | DOWN
    | LEFT
    | RIGHT;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
struct PadMap([usize; BUTTONS.len()]);

impl PadMap {
    const IDENTITY: Self = Self([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13]);

    fn from_entries(entries: &HashMap<String, String>) -> Self {
        let mut map = Self::IDENTITY;
        for (i, (name, _)) in BUTTONS.iter().enumerate() {
            let key = format!("pad_{name}");
            let Some(value) = entries.get(&key) else {
                continue;
            };
            match button_index(value) {
                Some(target) => map.0[i] = target,
                None => tracing::warn!(key, value, "unknown gamepad button remap; ignored"),
            }
        }
        map
    }

    fn apply(self, buttons: u32) -> u32 {
        if self == Self::IDENTITY {
            return buttons;
        }
        BUTTONS
            .iter()
            .enumerate()
            .filter(|(_, (_, bit))| buttons & bit != 0)
            .fold(buttons & !ALL, |out, (i, _)| out | BUTTONS[self.0[i]].1)
    }
}

fn button_index(value: &str) -> Option<usize> {
    let name = value.trim().to_ascii_lowercase().replace(['-', ' '], "_");
    let canonical = match name.as_str() {
        "cross" => "a",
        "circle" => "b",
        "square" => "x",
        "triangle" => "y",
        "l1" | "left_shoulder" => "lb",
        "r1" | "right_shoulder" => "rb",
        "l3" | "left_stick" => "ls",
        "r3" | "right_stick" => "rs",
        "back" | "select" | "share" => "view",
        "start" | "options" => "menu",
        "dpad_up" => "up",
        "dpad_down" => "down",
        "dpad_left" => "left",
        "dpad_right" => "right",
        _ => name.as_str(),
    };
    BUTTONS.iter().position(|(button, _)| *button == canonical)
}

pub(super) fn apply(pads: &mut [Option<PadState>; PADS]) {
    static MAP: OnceLock<PadMap> = OnceLock::new();
    let map = *MAP.get_or_init(|| PadMap::from_entries(&super::mouse::pad_remap_entries()));
    if map == PadMap::IDENTITY {
        return;
    }
    for pad in pads.iter_mut().flatten() {
        pad.buttons = map.apply(pad.buttons);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn default_preserves_every_button_and_unknown_bits() {
        assert_eq!(
            PadMap::from_entries(&HashMap::new()).apply(ALL | 0x8000_0000),
            ALL | 0x8000_0000
        );
    }

    #[test]
    fn swaps_two_buttons_and_keeps_unmapped_buttons() {
        let entries = HashMap::from([
            ("pad_a".to_owned(), "circle".to_owned()),
            ("pad_b".to_owned(), "cross".to_owned()),
        ]);
        let map = PadMap::from_entries(&entries);
        assert_eq!(map.apply(A), B);
        assert_eq!(map.apply(B), A);
        assert_eq!(map.apply(A | UP), B | UP);
        assert_eq!(map.apply(A | B | MENU), A | B | MENU);
    }

    #[test]
    fn unknown_mapping_is_ignored() {
        let entries = HashMap::from([("pad_a".to_owned(), "not-a-button".to_owned())]);
        assert_eq!(PadMap::from_entries(&entries), PadMap::IDENTITY);
    }
}
