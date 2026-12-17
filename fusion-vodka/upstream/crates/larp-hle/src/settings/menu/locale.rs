//! F10 display strings. Base translations from Fusion vendor/larp/locales/zh-CN.json.
//! Keep lookup by stable settings key, independent of game values and INI syntax.
use larp_gpu::overlay::locale::{char_width, chinese};

fn setting(key: &str) -> Option<(&'static str, &'static str)> {
    Some(match key {
        "resolution" => (
            "分辨率",
            "游戏渲染输出尺寸：包含窗口、后台缓冲区及按输出缩放的渲染目标。",
        ),
        "display_mode" => (
            "窗口模式",
            "无边框模式铺满显示器。窗口模式支持拖动。游戏中可按 Alt+Enter 切换。",
        ),
        "hdr" => (
            "HDR10 输出",
            "在 Windows 已开启 HDR 模式的显示器上以 HDR10 输出画面；此时游戏会生成自己的 HDR 画面。关闭则为 SDR 画面。",
        ),
        "frame_rate" => ("帧率上限", "游戏目标每秒帧数：决定请求的帧间隔与游戏时钟最小步长。"),
        "upscaler" => (
            "超分辨率",
            "选择游戏默认时使用 TAAU。切换到 DLSS、FSR 或 XeSS 可调整内部渲染比例。",
        ),
        "upscaler_mode" => (
            "超分模式",
            "DLSS 原生模式使用 DLAA。输出为 1080p 时，质量模式的内部渲染分辨率为 720p。",
        ),
        "upscaler_sharpening" => (
            "超分锐化",
            "调整超分锐化强度。DLSS 可用 RCAS 或 CAS，FSR 使用自身的 RCAS。",
        ),
        "upscaler_sharpener" => ("DLSS 锐化滤镜", "选择 AMD RCAS 或 CAS 滤镜锐化 DLSS 输出。可即时切换。"),
        "ray_reconstruction" => ("光线重建", "用 DLSS 对反射和阴影降噪。需要 nvngx_dlssd.dll。"),
        "neural_rendering" => (
            "神经渲染 (DLSS 5)",
            "实验性神经渲染。需要 Windows、超分辨率及相应运行库。默认关闭。",
        ),
        "neural_rendering_scale" => (
            "神经渲染分辨率",
            "调低模型处理分辨率可以减少 GPU 负载，也会损失细节。显示分辨率保持不变。",
        ),
        "frame_generation" => (
            "帧生成",
            "在游戏渲染帧之间插帧。支持的倍率取决于帧生成器、显卡和驱动。需要开启超分。",
        ),
        "frame_generator" => (
            "帧生成器",
            "可切换 DLSS、FSR、MVFG 或 GooseFG。FSR 和 GooseFG 支持 2x，其他倍率取决于显卡和驱动。",
        ),
        "reflex" => (
            "NVIDIA Reflex",
            "驱动尽量延迟每帧游戏逻辑以降低手柄延迟；增强模式还会锁定显卡高频。仅限 NVIDIA 显卡。",
        ),
        "frame_warp" => (
            "Reflex 2 帧重投影",
            "显示前按最新视角校正画面。需 RTX、超分和 nvngx_latewarp.dll。请关闭帧生成或使用 DLSS 帧生成。",
        ),
        "frame_warp_reach" => (
            "重投影角度上限",
            "限制每帧可校正的角度。默认 1.9 度，调高可能使画面边缘模糊。第三人称、驾驶或低帧率时实际角度会降低。",
        ),
        "rain_fix" => (
            "雨效修复",
            "默认沿用启动器设置。开启或关闭后立即生效，任务和过场动画仍使用原有天气。",
        ),
        "texture_detail" => (
            "纹理细节",
            "将流式纹理整体降低 1 或 2 级：每降 1 级可节省约四分之三的近景显存占用，适合显存吃紧时使用（见 F9 面板显存）。",
        ),
        "depth_of_field" => ("景深", "控制镜头焦点以外的模糊效果。"),
        "first_person" => (
            "第一人称视角",
            "以角色视角观看，步行和驾驶时均可（游戏自带但没有按键可开启）。也可按 F7 切换。仅限游戏版本 1.0.2.1。",
        ),
        "first_person_fov" => ("第一人称视野", "16:9 下的第一人称基础水平视角。仍可使用变焦。"),
        "vignette" => (
            "暗角",
            "实验性功能。关闭后移除画面四角的暗角，可能轻微增加最终渲染开销。",
        ),
        "aim_vignette" => (
            "瞄准暗角",
            "实验性功能。关闭后会移除瞄准或快速移动时的暗角，同时保持曝光。",
        ),
        "dark_edges" => (
            "画面暗边",
            "实验性功能。关闭后会移除画面暗边。如果出现方块，请重新开启。",
        ),
        "heat_haze" => ("热浪扭曲", "关闭后跳过热浪扭曲，保留天空和大气效果。"),
        "draw_scale" => (
            "物体与草地绘制距离",
            "降低物体和草地细节距离。低于 100% 时会更早剔除小物件，减少 CPU 绘制调用。",
        ),
        "crowd_density" => ("行人密度", "实时调整环境行人与场景人群的生成密度，范围为 0% 到 150%。"),
        "traffic_density" => ("车流密度", "实时调整道路车辆及停放车辆的生成密度，范围为 0% 到 150%。"),
        "scaling_mode" => (
            "渲染比例 (游戏)",
            "游戏自身渲染尺寸相对输出尺寸的比例；开启 DLSS 或 FSR 时由超分接管。",
        ),
        "taa" => (
            "时间性抗锯齿",
            "游戏的时间性抗锯齿：0 为关闭，大于 0 为开启（游戏默认 1）。",
        ),
        "motion_blur" => ("动态模糊", "游戏自带动态模糊。"),
        "motion_blur_limit" => ("动态模糊上限", "最长模糊距离，限制动态模糊的最大长度（游戏默认 16）。"),
        "motion_blur_scale" => ("动态模糊强度", "动态模糊强度，长度乘数（游戏默认 1）。"),
        "gamma" => ("伽马值", "画面伽马值，游戏默认 15 对应 2.4（gamma x 0.0533 + 1.6）。"),
        "sync_interval" => ("垂直同步间隔", "每帧等待屏幕刷新的次数；仅在帧率上限为 0 时生效。"),
        "panel_scale" => ("性能面板大小", "调整 F9 性能面板的显示大小。"),
        "perf_alerts" => ("性能提醒", "自动模式仅在内存或显存不足、管线编译积压时提醒。常显模式持续显示性能分析。按 F11 隐藏提醒。"),
        "left_stick_sensitivity" => ("左摇杆灵敏度", "低于 100% 时，即使推到底，移动和转向也会变慢。"),
        "right_stick_sensitivity" => ("右摇杆灵敏度", "低于 100% 时，即使推到底，镜头转动也会变慢。"),
        "left_stick_curve" => ("左摇杆响应曲线", "二次曲线让小幅移动更细腻，推到底时保留最大输入。"),
        "right_stick_curve" => ("右摇杆响应曲线", "二次曲线让小幅转动镜头更细腻，推到底时保留最大输入。"),
        "hdr_peak_brightness" => ("HDR 峰值亮度", "按显示器的峰值亮度设置最亮高光，游戏默认 1000 尼特。"),
        "hdr_black_level" => ("HDR 黑位", "数值越低，暗部越深。游戏默认值为 50。"),
        "hdr_brightness" => ("HDR 亮度", "调整整体亮度，高光不超过峰值。游戏默认值为 50。"),
        "hdr_paper_white" => ("HDR 界面亮度", "调整游戏菜单、HUD 和 F9、F10 面板亮度，默认 150 尼特。"),
        "desired_fps" => ("期望帧率", "游戏在上限之外保留的目标帧率，未发现读取方。"),
        "directional_shadow_quality" => ("太阳阴影品质", "太阳阴影品质。"),
        "global_illumination_quality" => ("全局光照品质", "全局光照品质。"),
        "graphics_quality_preset" => ("画质预设", "游戏画质预设编号，未发现读取方。"),
        "lighting_quality" => ("光照品质", "光照品质。"),
        "local_shadow_quality" => ("局部阴影品质", "局部光源阴影品质。"),
        "mirror_quality" => ("镜面反射品质", "镜面反射品质。"),
        "particle_quality" => ("粒子品质", "粒子效果品质。"),
        "reflection_quality" => ("反射品质", "反射品质。"),
        "subsurface_scatter_quality" => ("次表面散射", "次表面散射品质（皮肤等材质）。"),
        "tessellation" => ("曲面细分", "曲面细分级别。"),
        "texture_quality" => ("纹理品质", "纹理品质，未发现读取方。"),
        "volumetrics_quality" => ("体积效果质量", "调整体积效果质量。此选项在本机的实际效果尚未验证。"),
        "water_quality" => ("水面品质", "水面品质。"),
        "async_compute_enabled" => ("异步计算", "允许游戏在异步计算队列上执行任务。"),
        "alpha_transmission" => ("薄表面透光", "光线穿透薄表面（树叶、布料）的品质。"),
        "bvh_quality" => ("光追结构品质", "光线追踪加速结构的品质。"),
        "damage_models_enabled" => ("损毁模型", "载具和物体的损毁模型。"),
        "decal_quality" => ("贴花品质", "贴花品质。"),
        "decoration_resolution_shift" => (
            "装饰物分辨率偏移",
            "调整装饰物分辨率偏移。此选项在本机的实际效果尚未验证。",
        ),
        "deepsurface_quality" => ("深层地表品质", "深层地表（雪地、泥泞、沙地变形）的品质。"),
        "directional_screen_space_shadow_quality" => ("太阳屏幕阴影", "太阳屏幕空间阴影的品质。"),
        "fur_display_quality" => ("毛发显示品质", "毛发显示品质。"),
        "grass_lod" => ("草地细节距离", "草地细节的距离缩放。"),
        "hair_gpu_memory_budget" => ("毛发显存预算", "显卡上的毛发显存预算。"),
        "hair_simulation_quality" => ("毛发模拟品质", "毛发物理模拟品质。"),
        "lod_scale" => ("模型细节距离", "调整场景物体的细节显示距离。"),
        "tex_lod_scale_global" => (
            "纹理距离 (全部)",
            "调整纹理距离 (全部)。此选项在本机的实际效果尚未验证。",
        ),
        "tex_lod_scale_mat_high" => (
            "纹理距离 (高精度材质)",
            "调整纹理距离 (高精度材质)。此选项在本机的实际效果尚未验证。",
        ),
        "tex_lod_scale_mat_med" => (
            "纹理距离 (中精度材质)",
            "调整纹理距离 (中精度材质)。此选项在本机的实际效果尚未验证。",
        ),
        "tex_lod_scale_mat_low" => (
            "纹理距离 (低精度材质)",
            "调整纹理距离 (低精度材质)。此选项在本机的实际效果尚未验证。",
        ),
        "tex_lod_scale_buildings" => (
            "纹理距离 (建筑)",
            "调整纹理距离 (建筑)。此选项在本机的实际效果尚未验证。",
        ),
        "tex_lod_scale_objects" => (
            "纹理距离 (物体)",
            "调整纹理距离 (物体)。此选项在本机的实际效果尚未验证。",
        ),
        "tex_lod_scale_hd" => (
            "纹理距离 (高清)",
            "调整纹理距离 (高清)。此选项在本机的实际效果尚未验证。",
        ),
        "tex_lod_scale_orphan_hd" => (
            "纹理距离 (独立高清)",
            "调整纹理距离 (独立高清)。此选项在本机的实际效果尚未验证。",
        ),
        "tex_lod_scale_lod" => ("纹理距离 (LOD)", "调整纹理距离 (LOD)。此选项在本机的实际效果尚未验证。"),
        "tex_lod_scale_slod1" => (
            "纹理距离 (SLOD 1)",
            "调整纹理距离 (SLOD 1)。此选项在本机的实际效果尚未验证。",
        ),
        "tex_lod_scale_slod2" => (
            "纹理距离 (SLOD 2)",
            "调整纹理距离 (SLOD 2)。此选项在本机的实际效果尚未验证。",
        ),
        "tex_lod_scale_slod3" => (
            "纹理距离 (SLOD 3)",
            "调整纹理距离 (SLOD 3)。此选项在本机的实际效果尚未验证。",
        ),
        "tex_lod_scale_slod4" => (
            "纹理距离 (SLOD 4)",
            "调整纹理距离 (SLOD 4)。此选项在本机的实际效果尚未验证。",
        ),
        "small_cull_threshold" => ("小物体剔除阈值", "小于此尺寸的小物体将不会被绘制。"),
        "max_tex_upgrades_per_frame" => (
            "每帧纹理升级上限",
            "调整每帧纹理升级上限。此选项在本机的实际效果尚未验证。",
        ),
        "texture_streaming_quality" => ("纹理流式加载", "纹理流式加载品质。"),
        "lens_flares_screen_res_div_exponent" => ("镜头光晕分辨率", "镜头光晕分辨率，按屏幕的 2 的幂次缩放。"),
        "ped_max_texture_quality" => (
            "行人纹理质量上限",
            "调整行人纹理质量上限。此选项在本机的实际效果尚未验证。",
        ),
        "ped_prop_max_texture_quality" => (
            "行人配饰纹理质量上限",
            "调整行人配饰纹理质量上限。此选项在本机的实际效果尚未验证。",
        ),
        "pom_quality" => ("视差遮蔽品质", "视差遮蔽贴图品质。"),
        "rt_directional_shadows" => ("光追太阳阴影", "太阳光线追踪阴影。"),
        "rt_local_shadows" => ("光追局部阴影", "局部光源的光线追踪阴影。"),
        "rt_lod_light_shadows" => ("光追远景灯光", "远景灯光的光线追踪阴影。"),
        "rt_dynamic_shadows" => ("光追动态阴影", "移动物体的光线追踪阴影。"),
        "shadow_alpha_shadow_quality" => ("半透明阴影品质", "半透明表面的阴影品质。"),
        "shadow_alpha_tinted_shadows" => ("半透明染色阴影", "半透明表面的染色阴影。"),
        "shadow_grass_shadows" => ("草地阴影", "草地阴影品质。"),
        "shadow_long_shadows" => ("长阴影", "长距离阴影。"),
        "shadow_particle_shadows" => ("粒子阴影", "粒子阴影。"),
        "shadow_soft_shadows" => ("软阴影", "柔和阴影。"),
        "sharpen_intensity" => ("锐化强度 (高级)", "高级设置中的第二锐化强度，未发现读取方。"),
        "ssro_sample_count" => ("屏幕空间采样", "屏幕空间反射与遮蔽的采样数。"),
        "transfer_queues_enabled" => ("传输队列", "允许游戏使用传输队列。"),
        "tree_quality" => ("树木品质", "树木品质。"),
        "tree_tessellation_enabled" => ("树木曲面细分", "树木曲面细分。"),
        "imposter_quality" => ("远景替代体品质", "远景平面替代体（Imposter）的品质。"),
        "vehicle_lod_bias" => ("载具细节偏移", "载具细节偏移。"),
        "vehicle_max_texture_quality" => (
            "载具纹理质量上限",
            "调整载具纹理质量上限。此选项在本机的实际效果尚未验证。",
        ),
        "vehicle_hd_count" => ("高精度载具数", "同时保持高精度模型的载具数量。"),
        "volumetrics_lighting_quality" => ("体积光照品质", "体积效果光照品质。"),
        "volumetrics_raymarch_resolution_unclamped" => ("体积全分辨率", "以未限制分辨率执行体积光线步进。"),
        "water_lighting_quality" => ("水面光照品质", "水面光照品质。"),
        "water_reflection_res_x" => ("水面反射宽度", "水面反射宽度。"),
        "water_reflection_res_y" => ("水面反射高度", "水面反射高度。"),
        "water_reflection_ssr" => ("水面屏幕反射", "水面屏幕空间反射。"),
        "water_simulation_quality" => ("水体模拟品质", "水体模拟品质。"),
        "water_surface_wave_sim_quality" => ("水面波浪模拟", "水面波浪模拟品质。"),
        "water_tessellation_quality" => ("水面曲面细分", "水面曲面细分。"),
        "weapon_max_texture_quality" => (
            "装备纹理质量上限",
            "调整装备纹理质量上限。此选项在本机的实际效果尚未验证。",
        ),
        "world_height_shadow_quality" => ("高度图阴影品质", "世界高度图阴影品质。"),
        "map_msaa" => ("地图抗锯齿", "地图多重采样抗锯齿。"),
        "vrs_enabled" => ("可变速率着色", "可变速率着色（VRS）。"),
        "timecycle_quality" => ("昼夜效果品质", "昼夜时间循环效果品质。"),
        "manual_mip_bias" => ("手动 MIP 偏移", "调整手动 MIP 偏移。此选项在本机的实际效果尚未验证。"),
        _ => return None,
    })
}

pub(super) fn label(def: &larp_game::settings::Setting) -> &'static str {
    if chinese() {
        setting(def.key).map_or(def.label, |pair| pair.0)
    } else {
        def.label
    }
}

pub(super) fn help(def: &larp_game::settings::Setting) -> &'static str {
    if chinese() {
        setting(def.key).map_or(def.about, |pair| pair.1)
    } else {
        def.about
    }
}

pub(super) fn binding(key: &str, original: &'static str) -> &'static str {
    if !chinese() {
        return original;
    }
    match key {
        "MoveUp" => "前进 / 加速",
        "MoveDown" => "后退 / 刹车",
        "MoveLeft" => "左移 / 左转",
        "MoveRight" => "右移 / 右转",
        "Sprint" => "自动冲刺",
        "RT" => "射击 / 右扳机",
        "LT" => "瞄准 / 左扳机",
        "A" => "冲刺 / 确认 (A)",
        "B" => "换弹 / 返回 (B)",
        "X" => "跳跃 / 近战 (X)",
        "Y" => "上下车 (Y)",
        "LB" => "装备轮盘 (LB)",
        "RB" => "右肩键 (RB)",
        "LS" => "左摇杆按下 (LS)",
        "RS" => "右摇杆按下 (RS)",
        "Focus" => "专注",
        "Menu" => "菜单",
        "View" => "视图",
        "DpadUp" => "方向键上",
        "DpadDown" => "方向键下",
        "DpadLeft" => "方向键左",
        "DpadRight" => "方向键右",
        "Horn" => "鸣笛",
        "Handbrake" => "手刹",
        "AircraftYawLeft" => "向左偏航",
        "AircraftYawRight" => "向右偏航",
        "AircraftPitchForward" => "机头向下",
        "AircraftPitchBack" => "机头向上",
        "AircraftGear" => "起落架",
        "Headlights" => "车灯",
        "QuickThrow" => "快速投掷",
        "SwitchShoulder" => "切换肩侧",
        "Dive" => "潜水",
        "VehicleAim" => "载具内瞄准",
        "RightStickMouse" => "鼠标模拟右摇杆",
        "LookUp" => "向上看",
        "LookDown" => "向下看",
        "LookLeft" => "向左看",
        "LookRight" => "向右看",
        _ => original,
    }
}

fn translated(text: &str) -> Option<&'static str> {
    Some(match text {
        "1:1 native mouse sensitivity (rad/count). Hotkeys: [ / ] adjust live." => {
            "调整鼠标瞄准的原始灵敏度。用左右方括号实时调整。"
        }
        "Mouse-to-right-stick speed (used on weapon wheel and Alt RightStickMouse)." => {
            "调整鼠标模拟右摇杆的速度，影响轮盘等交互。"
        }
        "Invert vertical 1:1 mouse aiming." => "反转鼠标瞄准的垂直方向。",
        "Optional Auto-Sprint mode: tap (auto-tap A), holda (hold A), click/hold (LS for Standard FPS)." => {
            "选择自动冲刺使用的手柄按键及按住方式。"
        }
        "W/S gas/brake or throttle, Shift/Ctrl lean or pitch, Space handbrake/boat jump, Q/E yaw, G gear. F5 toggles." => {
            "W/S 控制油门与刹车，Shift/Ctrl 控制倾斜，空格控制手刹。F5 切换。"
        }
        "Vehicle follow camera: auto (1.5s mouse hold), off (never), or on (stock). F8 cycles live." => {
            "自动模式会在移动鼠标后暂停回正 1.5 秒。按 F8 循环切换。"
        }
        "Direct PC native controls: wheel weapon switch, H headlights, G quick-throw, X shoulder, Ctrl dive, RMB car aim." => {
            "启用原生键鼠操作，包括切换车灯、游泳时潜水及镜头切换。"
        }
        "Scroll wheel cycles weapons on foot and items inside Weapon Wheel (Map zoom and Menus unaffected)." => {
            "步行时可使用滚轮切换装备，不影响菜单操作和地图缩放。"
        }
        "Adapt on-foot keys to the controller layout. Turn off to send the buttons you mapped." => {
            "随手柄布局调整步行按键。关闭后直接使用已绑定的按键。"
        }
        "On-screen icon style: auto (PC key caps with bindings.ini), keys, xbox, or playstation." => {
            "选择键鼠、Xbox 或 PlayStation 按键提示，也可以自动选择。"
        }
        "Restore all default Mouse & Keyboard settings and bindings in bindings.ini." => {
            "恢复 bindings.ini 内的默认键鼠设置和按键绑定。"
        }
        "Picture" => "画面设置",
        "Experimental" => "实验选项",
        "Controls" => "键鼠控制",
        "Setting" => "选项",
        "Value" => "当前值",
        "Applies" => "生效时间",
        "F10  Menu" => "F10  菜单",
        "FG off" => "帧生成关闭",
        "Alerts dismissed with F11 for this session." => "本次游戏已用 F11 关闭提醒。",
        "Limiter bar hidden with F11; press it again to show." => "性能分析栏已隐藏，再按 F11 显示。",
        "F9  FPS" => "F9  性能显示",
        "Mark moment" => "标记现场",
        "Game Default (TAAU)" => "游戏默认 (TAAU)",
        "title" => "游戏默认",
        "No live options for this session. Press Esc to close." => "当前没有可即时调整的设置，按 Esc 关闭。",
        "Experimental options. Their effect may vary by system." => "这些设置可在游戏中调整，实际效果因设备而异。",
        "Live Mouse & Keyboard (set in-game Controls preset to Classic)." => "键鼠控制，请在游戏中选择经典控制预设。",
        "environment" => "启动时锁定",
        "now" => "即时生效",
        "now, resets" => "重建后生效",
        "next start" => "下次启动",
        "Takes effect at once." => "立即生效。",
        "Takes effect at once: the title makes its renderer's resources again." => "立即生效，游戏将重建渲染资源。",
        "No hooks for this build: the title's settings are not changed." => "当前游戏版本不支持修改此设置。",
        "Up/Down move   Left/Right page   A/Enter change   B/Esc close   F10 hide" => {
            "上下移动   左右翻页   A/Enter 修改   B/Esc 关闭   F10 隐藏"
        }
        "Left/Right choose   A/Enter set   B/Esc cancel" => "左右选择   A/Enter 确认   B/Esc 取消",
        "Left/Right adjust   Down reset   A/Enter save   B/Esc cancel" => {
            "左右调整   下键重置   A/Enter 保存   B/Esc 取消"
        }
        "Up/Down move  Left/Right tab  Enter edit/rebind  Esc close  F10 hide" => {
            "上下移动   左右翻页   Enter 修改或绑定   Esc 关闭   F10 隐藏"
        }
        "Press key or Mouse1-5   Esc cancel   Delete clear" => "按键或鼠标键 1-5   Esc 取消   Delete 清除",
        "Press any keyboard key or Mouse1..Mouse5 to bind. Esc cancels; Delete clears." => {
            "按下键盘按键或鼠标键 1 到 5 进行绑定。Esc 取消，Delete 清除。"
        }
        "Applies immediately and saves to bindings.ini. Hotkeys: F5 on-foot, F6 cursor, F8 auto-center, [/] sens." => {
            "立即生效并保存到 bindings.ini。F5 切换控制，F6 光标，F8 镜头回正，方括号调整灵敏度。"
        }
        "rebind" => "重新绑定",
        "listening" => "等待输入",
        "[Reset]" => "[重置]",
        "[ Press key... ]" => "[ 请按键 ]",
        "Aim sensitivity" => "瞄准灵敏度",
        "Stick sensitivity" => "摇杆灵敏度",
        "Invert Y" => "反转 Y 轴",
        "Sprint mode" => "冲刺模式",
        "Keyboard driving" => "键盘驾驶",
        "Vehicle auto-center" => "载具镜头自动回正",
        "Native PC actions" => "原生键鼠操作",
        "Wheel weapon switch" => "滚轮切换装备",
        "Automatic controller layout" => "自动适配手柄布局",
        "Button prompts" => "按键提示",
        "Reset controls to defaults" => "恢复默认控制",
        "press Enter" => "按 Enter",
        "Rebind cancelled." => "已取消绑定。",
        "Could not save settings.ini. Check file access and try again." => "无法保存 settings.ini，请检查写入权限。",
        "Game default" | "Game Default" | "default" => "游戏默认",
        "default (launcher)" => "沿用启动器",
        "Rain Fix unavailable. Requires the weather hook for build 1.0.2.1." => {
            "雨效修复不可用，需要 1.0.2.1 版游戏的天气接口。"
        }
        "nvngx_latewarp.dll not found. Check the dlss/ folder." => {
            "未找到 nvngx_latewarp.dll，请检查启动器的 dlss 目录。"
        }
        "NVIDIA Reflex 2 unavailable: NGX feature 15 failed (see log)" => {
            "Reflex 2 不可用，NGX 初始化失败，详见运行日志。"
        }
        "Paused: frame generation is on and LARP_FRAME_WARP_WITH_FG=0" => {
            "重投影已暂停，当前设置禁止与帧生成同时使用。"
        }
        "Paused: FSR/XeSS frame generation (use DLSS or turn it off)" => {
            "重投影已暂停，请关闭帧生成或切换到 DLSS 帧生成。"
        }
        "Paused: DLSS-G refused the distortion field (until resize)" => {
            "DLSS 帧生成拒绝了重投影，调整窗口大小后重试。"
        }
        "Paused: picture stretched to the window" => "画面拉伸至窗口时会暂停重投影。",
        "NVIDIA Reflex 2 (calibrating mouse...)" => "NVIDIA Reflex 2 正在校准鼠标。",
        "NVIDIA Reflex 2 ready (warps while the camera turns)" => "NVIDIA Reflex 2 已就绪，转动视角时生效。",
        "none" => "无",
        "windowed" => "窗口",
        "borderless" => "无边框",
        "auto (1.5s)" => "自动 (1.5 秒)",
        "tap" => "连按",
        "holda" => "按住 A",
        "click" => "按下左摇杆",
        "hold" => "按住左摇杆",
        "keys" => "键盘",
        "1 level down" => "降 1 级",
        "2 levels down" => "降 2 级",
        "auto" => "自动",
        "always" => "常显",
        "linear" => "线性",
        "quadratic" => "二次曲线",
        "balanced" => "平衡",
        "boost" => "增强",
        "custom" => "自定义",
        "full" => "完整",
        "high" => "高",
        "low" => "低",
        "medium" => "中",
        "native" => "原生",
        "off" => "关闭",
        "on" => "开启",
        "performance" => "性能",
        "quality" => "质量",
        "special" => "特殊",
        "ultra" => "超高",
        "ultra performance" => "超级性能",
        "ultra quality" => "超高质量",
        _ => return None,
    })
}

pub(super) fn text(value: String) -> String {
    // Fit automatic selection plus edit chevrons in the 25-column value cell.
    // Explicit upscaler "off" has already become Game Default (TAAU) in Opt::text.
    if value == "default (DLSS where the card has it, else FSR)" {
        return if chinese() { "自动 (DLSS / FSR)" } else { "Auto (DLSS, then FSR)" }.into();
    }
    let brand = match value.as_str() {
        "dlss" => Some("DLSS"),
        "fsr" => Some("FSR"),
        "xess" => Some("XeSS"),
        "mvfg" => Some("MVFG"),
        "goosefg" => Some("GooseFG"),
        "rcas" => Some("RCAS"),
        "cas" => Some("CAS"),
        _ => None,
    };
    if let Some(name) = brand { return name.into(); }
    if !chinese() {
        return value;
    }
    if let Some(stats) = value.strip_prefix("NVIDIA Reflex 2 (NGX) | ") {
        return format!("Reflex 2 | {}", stats.replace("input age", "输入时长").replace(" deg", " 度"));
    }
    if let Some(angle) = value.strip_suffix(" deg") {
        return format!("{angle} 度");
    }
    if let Some(zh) = translated(&value) {
        return zh.into();
    }
    if let Some(inner) = value.strip_prefix("< ").and_then(|s| s.strip_suffix(" >")) {
        return format!("< {} >", text(inner.into()));
    }
    if let Some(inner) = value.strip_prefix("title (").and_then(|s| s.strip_suffix(')')) {
        return format!("游戏默认 ({})", text(inner.into()));
    }
    if let Some(inner) = value.strip_prefix("default (").and_then(|s| s.strip_suffix(')')) {
        return format!("默认 ({})", text(inner.into()));
    }
    if let Some(inner) = value
        .strip_prefix("Fixed by ")
        .and_then(|s| s.split_once(" in the environment"))
    {
        return format!("启动时已锁定 {}，配置文件中的值不生效。", inner.0);
    }
    if value.starts_with("Fixed by ") {
        return "此项由启动设置锁定，请在启动器中修改。".into();
    }
    if value.starts_with("Mouse & Keyboard inactive") || value.starts_with("Inactive: Mouse") {
        return "键鼠未启用，请检查 bindings.ini。".into();
    }
    if value.starts_with("Reset controls to defaults (") {
        return "已恢复默认键鼠设置。".into();
    }
    if value.starts_with("Could not save bindings.ini") {
        return "无法保存 bindings.ini，请检查文件写入权限。".into();
    }
    if value.starts_with("Could not reset bindings.ini") {
        return "无法重置 bindings.ini，请检查文件写入权限。".into();
    }
    if value.starts_with("Takes effect at the next start") {
        return "下次启动游戏时生效。".into();
    }
    if let Some(v) = value.strip_prefix("This run: ") {
        return format!("本次运行 {}", v.trim_end_matches('.'));
    }
    if let Some(v) = value.strip_prefix("File: ") {
        return format!("文件 {v}");
    }
    if let Some((v, _)) = value
        .strip_prefix("Default: ")
        .and_then(|s| s.split_once(". Applies immediately"))
    {
        return format!("默认按键 {v}。立即生效并保存到 bindings.ini。");
    }
    value
}

pub(super) fn wrap(text: &str, width: usize) -> Vec<String> {
    let mut lines = vec![String::new()];
    let mut used = 0;
    for c in text.chars() {
        let w = char_width(c);
        if used + w > width {
            lines.push(String::new());
            used = 0;
        }
        if used == 0 && c == ' ' {
            continue;
        }
        lines.last_mut().unwrap().push(c);
        used += w;
    }
    lines
}

#[cfg(test)]
mod tests {
    use super::*;
    use larp_gpu::overlay::locale::display_width;
    #[test]
    fn automatic_selection_and_upscaler_labels_fit_while_editing() {
        let automatic = text("default (DLSS where the card has it, else FSR)".into());
        assert!(display_width(&automatic) + 4 <= 25);
        assert!(automatic.contains("DLSS") && automatic.contains("FSR"));
        assert_eq!(text("xess".into()), "XeSS");
        assert_eq!(translated("off"), Some("关闭"));
        assert_eq!(translated("Game Default (TAAU)"), Some("游戏默认 (TAAU)"));
    }
    #[test]
    fn all_chinese_options_fit_the_display_grid() {
        for def in larp_game::settings::SETTINGS {
            let (label, about) = setting(def.key).expect(def.key);
            assert!(display_width(label) < 32, "{label}");
            let lines = wrap(about, 74);
            assert!(
                lines.len() <= 2 && lines.iter().all(|s| display_width(s) <= 74),
                "{}",
                def.key
            );
        }
        assert_eq!(wrap("帧率 FPS", 4), ["帧率", "FPS"]);
        assert!(translated("unrecognized").is_none());
    }
}
