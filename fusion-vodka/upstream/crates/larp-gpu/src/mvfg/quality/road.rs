//! Chase-camera holdout. The road moves 44 px left and 24 px down per
//! pair. Foreground motion is relative to the camera. A's backward vector
//! describes the preceding interval; B's describes this interval. The
//! vehicle just accelerated or braked at A, so A is a bad predictor.
//! Only A and B reach the GPU. All masks are from the CPU geometry.
use super::{Area, CUT, HUD, Rgb, SIZE, WHOLE, mae};

const CAR: f32 = 0.12;
const PERSON: f32 = 0.08;
const LAMP: Rgb = [255, 32, 19];

#[derive(Clone, Copy)]
pub(super) enum Case {
    Follow,
    Accelerate,
    Brake,
    Missing,
    Countersteer,
}

impl Case {
    pub(super) const ALL: [Self; 5] = [
        Self::Follow, Self::Accelerate, Self::Brake, Self::Missing, Self::Countersteer,
    ];

    fn name(self) -> &'static str {
        match self {
            Self::Follow => "follow",
            Self::Accelerate => "accelerate",
            Self::Brake => "brake",
            Self::Missing => "missing",
            Self::Countersteer => "countersteer",
        }
    }

    // (old interval, current interval) displacement for the car and pedestrian.
    fn motion(self) -> [[i32; 2]; 2] {
        match self {
            Self::Follow => [[4, 4], [12, 12]],
            Self::Accelerate => [[0, 24], [2, 16]],
            Self::Brake => [[32, 2], [22, 4]],
            Self::Missing => [[12, 12], [14, 14]],
            // Steering reverses the projected direction. Both midpoint
            // displacements end between motion texels at half resolution.
            Self::Countersteer => [[22, -14], [16, -10]],
        }
    }

    pub(super) fn draw(self, step: i32, mut paint: impl FnMut(Area, Rgb, Option<(f32, [i32; 2])>)) {
        if step == 3 {
            paint(WHOLE, CUT, Some((0.01, [0, 0])));
            return;
        }
        paint(WHOLE, [52, 57, 63], Some((0.003, [44, -24])));
        // Lane dividers and transverse seams share the road's optical flow.
        for row in -1..5 {
            let y = 30 * row + step * 12;
            let mut stripe = |x: i32, w: i32, h: i32, color| {
                let [l, r] = [x, x + w].map(|v| v.clamp(0, 256));
                let [t, b] = [y, y + h].map(|v| v.clamp(0, 144));
                if l < r && t < b {
                    paint([l, t, r, b], color, None);
                }
            };
            stripe(0, 256, 2, [26, 31, 34]);
            for col in 0..6 {
                let x = col * 54 - step * 22;
                stripe(x, 6, 18, [224, 219, 187]);
                stripe(x + 16, 2, 26, [83, 89, 91]);
            }
        }

        let [[old, dx], [old_p, dx_p]] = self.motion();
        let x = 132 + (step - 1) * dx / 2;
        let actor = 40 + (step - 1) * dx_p / 2;
        let lost = matches!(self, Self::Missing) && step == 2;
        let back = if step == 0 { -old } else { -dx };
        let mut car = |l, t, r, b, rgb, edge| {
            let mv = if lost && edge { 0 } else { back };
            paint([x + l, t, x + r, b], rgb, Some((CAR, [mv, 0])));
        };
        car(-33, 49, 33, 78, [28, 48, 74], true);
        car(-28, 53, 28, 74, [88, 134, 162], false);
        car(-42, 94, -28, 121, [14, 16, 18], true);
        car(28, 94, 42, 121, [14, 16, 18], true);
        car(-47, 76, 47, 113, [19, 38, 62], true);
        car(-43, 76, 43, 107, [40, 79, 146], false);
        car(-46, 82, -24, 89, LAMP, true);
        car(24, 82, 46, 89, LAMP, true);
        car(-45, 84, -27, 86, [255, 173, 102], true);
        car(27, 84, 45, 86, [255, 173, 102], true);
        car(-13, 90, 13, 99, [229, 222, 195], false);
        car(-45, 104, 45, 107, [168, 186, 205], false);

        // Odd-width limbs put the actual contour between half-grid samples.
        // A zero vector on B simulates guides missing only on these edges.
        let jacket = [218, 121, 39];
        for (l, t, r, b, rgb, edge) in [
            (-5, 28, 5, 41, [208, 158, 123], false),
            (-8, 41, 8, 73, jacket, false),
            (-11, 43, -8, 77, jacket, true),
            (8, 44, 11, 74, jacket, true),
            (-7, 73, -2, 103, [15, 19, 28], true),
            (2, 73, 7, 103, [15, 19, 28], true),
        ] {
            let mv = if step == 0 {
                -old_p
            } else if edge && lost {
                0
            } else {
                -dx_p
            };
            paint([actor + l, t, actor + r, b], rgb, Some((PERSON, [mv, 0])));
        }
    }

    pub(super) fn reference(self, step: i32) -> (Vec<Rgb>, Vec<f32>) {
        let mut colors = vec![[0; 3]; (SIZE[0] * SIZE[1]) as usize];
        let mut layers = vec![0.; colors.len()];
        let mut fill = |[l, t, r, b]: Area, color, z: Option<f32>| {
            for y in t..b {
                let row = y * SIZE[0] as i32;
                let range = (row + l) as usize..(row + r) as usize;
                colors[range.clone()].fill(color);
                if let Some(depth) = z {
                    layers[range].fill(depth);
                }
            }
        };
        self.draw(step, |area, color, surface| {
            fill(area, color, surface.map(|(z, _)| z))
        });
        if step == 1 {
            fill(HUD, [255; 3], None);
        }
        (colors, layers)
    }

    pub(super) fn report(self, backend: &str, scale: i32, depth_scale: i32, got: &[Rgb]) {
        let (a, prior) = self.reference(0);
        let (mid, layer) = self.reference(1);
        let (b, next) = self.reference(2);
        let name = self.name();
        let width = SIZE[0] as usize;
        let boundary = |i: usize, z| {
            let x = i % width;
            x > 0
                && x + 1 < width
                && i >= width
                && i + width < layer.len()
                && [i - 1, i + 1, i - width, i + width]
                    .iter()
                    .any(|&j| (layer[i] == z) != (layer[j] == z))
        };
        // Trail masks exclude the true midpoint silhouette. Also include
        // the displaced old prediction, especially the overshoot on braking.
        let trail = |i: usize, z, old: i32| {
            let shift = old as usize / 2;
            layer[i] != z
                && (prior[i] == z || next[i] == z || (i % width >= shift && prior[i - shift] == z))
        };
        let [[car_old, _], [person_old, _]] = self.motion();
        let metric = |select: &dyn Fn(usize) -> bool| {
            let mut sum = 0u64;
            let mut n = 0u64;
            for i in 0..mid.len() {
                if select(i) {
                    for c in 0..3 {
                        sum += u64::from(mid[i][c].abs_diff(got[i][c]));
                    }
                    n += 3;
                }
            }
            assert!(n > 0, "empty {name} metric");
            sum as f64 / n as f64
        };
        if backend.starts_with("goosefg") && scale == 2 {
            assert!(
                metric(&|i| boundary(i, CAR)) < 7.0,
                "{name}: car silhouette"
            );
            assert!(
                metric(&|i| boundary(i, PERSON)) < 17.0,
                "{name}: person silhouette"
            );
            assert!(
                metric(&|i| mid[i] == LAMP) < 6.0,
                "{name}: light duplication"
            );
            assert!(
                metric(&|i| trail(i, CAR, car_old)) < 4.0,
                "{name}: tail trail"
            );
            assert!(
                metric(&|i| trail(i, PERSON, person_old)) < 8.0,
                "{name}: limb trail"
            );
            // Half-cell rounding can leave one full column of old colour
            // on the wrong side. Whole-frame error barely notices this.
            match self {
                Self::Brake => assert!(
                    metric(&|i| trail(i, CAR, car_old)) < 0.35,
                    "{name}: stale tail on braking"
                ),
                Self::Missing => assert!(
                    metric(&|i| boundary(i, PERSON)) < 4.0
                        && metric(&|i| trail(i, PERSON, person_old)) < 1.5,
                    "{name}: stale limb at a missing motion edge"
                ),
                Self::Countersteer => assert!(
                    metric(&|i| boundary(i, CAR)) < 3.0
                        && metric(&|i| boundary(i, PERSON)) < 2.2,
                    "{name}: reversed silhouettes"
                ),
                Self::Accelerate | Self::Follow => {}
            }
        }
        if backend.starts_with("goosefg") && scale == 1 && depth_scale == 2 {
            assert!(
                metric(&|i| boundary(i, CAR)) < 2.5,
                "{name}: half-depth guide erased a full-resolution contour"
            );
        }
        println!(
            "FG_ROAD scenario={name} backend={backend} guide_scale=1/{scale} depth_scale=1/{depth_scale} rgb_mae={:.3} tail={:.3} lamps={:.3} tail_edge={:.3} outline={:.3} trail={:.3} human_trail={:.3} hold_mae={:.3}",
            mae(got, &mid, WHOLE),
            metric(&|i| layer[i] == CAR && (76..113).contains(&(i / width))),
            metric(&|i| mid[i] == LAMP),
            metric(&|i| boundary(i, CAR)),
            metric(&|i| boundary(i, PERSON)),
            metric(&|i| trail(i, CAR, car_old)),
            metric(&|i| trail(i, PERSON, person_old)),
            mae(&b, &mid, WHOLE),
        );
        if let Some(dir) = std::env::var_os("GOOSEFG_TEST_OUTPUT") {
            let dir = std::path::Path::new(&dir);
            std::fs::create_dir_all(dir).unwrap();
            let prefix = format!("road-{name}-mv{scale}-z{depth_scale}");
            for (label, image) in [
                (backend, got),
                ("before", &a[..]),
                ("reference", &mid[..]),
                ("after", &b[..]),
            ] {
                std::fs::write(
                    dir.join(format!("{prefix}-{label}.rgb")),
                    image.as_flattened(),
                )
                .unwrap();
            }
        }
    }
}

#[test]
fn goosefg_road_midpoints_match_camera_geometry() {
    for case in Case::ALL {
        let (mid, layer) = case.reference(1);
        let at = |x: usize, y: usize| y * SIZE[0] as usize + x;
        assert_eq!(mid[at(90, 82)], LAMP);
        assert_eq!(layer[at(29, 51)], PERSON);
        assert_eq!(layer[at(28, 51)], 0.003);
        for step in [0, 2] {
            let (frame, _) = case.reference(step);
            assert!(mae(&frame, &mid, WHOLE) > 0.);
        }
    }
}
