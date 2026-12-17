using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

internal sealed partial class Launcher {
    // The desktop editor and F10 share this file. The browser never supplies a path.
    static string AdvancedTitle(){
        var title=GameFiles.Title(EffectiveDirectory());
        if(!Regex.IsMatch(title??"", @"\A[0-9A-F]{8}\z") || title=="00000000")
            throw new InvalidDataException("TITLE");
        return title;
    }
    bool AdvancedLocked(){ return preparing || copying || Busy(); }
    // Only settings exposed by the desktop editor participate. Paths, bindings,
    // saves, update preferences, driver settings and unknown INI keys stay put.
    internal static readonly Dictionary<string,string> FactoryGraphics = new Dictionary<string,string>{
        {"display.resolution","1920x1080"},{"display.upscaler","fsr"},{"display.mode","balanced"},
        {"display.sharpening","0.3"},{"frame.base_fps","30"},{"frame.generator","default"},
        {"frame.generation","off"},{"frame.reflex","off"},{"memory.stream_percent","40"},
        {"memory.texture_detail","1 level down"},{"perf.quad_variant_wait","off"},{"title.object_detail_distance","1"}
    };
    // Portable profiles are flat data. Unlike the local undo snapshot, they
    // never carry trainer flags, DLL options, paths or game-specific INI data.
    const string GraphicsHeader="BigGoose graphics 1";
    internal const int GraphicsLimit=4096;
    internal static string EncodeGraphics(string model,Dictionary<string,string> values){
        if(model!="series-s"&&model!="series-x")throw new InvalidDataException("PROFILE");
        var text=new StringBuilder(GraphicsHeader+"\nmodel="+model+"\n");
        foreach(string key in FactoryGraphics.Keys.OrderBy(k=>k,StringComparer.Ordinal)){
            string v;
            if(!values.TryGetValue(key,out v)||!Choices[key].Contains(v))throw new InvalidDataException("PROFILE");
            text.Append(key).Append('=').Append(v).Append('\n');
        }
        return text.ToString();
    }
    internal static Dictionary<string,string> DecodeGraphics(byte[] bytes,out string model){
        if(bytes.Length>GraphicsLimit||bytes.Any(b=>b>127))throw new InvalidDataException("PROFILE");
        var lines=Encoding.ASCII.GetString(bytes).Replace("\r\n","\n").TrimEnd('\n').Split('\n');
        if(lines.Length!=FactoryGraphics.Count+2||lines[0]!=GraphicsHeader||
           (lines[1]!="model=series-s"&&lines[1]!="model=series-x"))throw new InvalidDataException("PROFILE");
        model=lines[1].Substring(6);
        var graphics=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(string line in lines.Skip(2)){
            string[] pair=line.Split('=');
            if(pair.Length!=2||!FactoryGraphics.ContainsKey(pair[0])||graphics.ContainsKey(pair[0])||
               !Choices[pair[0]].Contains(pair[1]))throw new InvalidDataException("PROFILE");
            graphics.Add(pair[0],pair[1]);
        }
        return graphics;
    }
    internal static byte[] ReadGraphicsFile(string path){
        if(!String.Equals(Path.GetExtension(path),".bgpreset",StringComparison.OrdinalIgnoreCase)||
           (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("PROFILE");
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(stream.Length>GraphicsLimit)throw new InvalidDataException("PROFILE");
            using(var input=new BinaryReader(stream))return input.ReadBytes(GraphicsLimit+1);
        }
    }
    object ShareGraphics(bool export,bool en){
        if(AdvancedLocked()||changingHeap)throw new IOException("BUSY");
        const string filter="Biggoose (*.bgpreset)|*.bgpreset";
        if(export){
            using(var dialog=new System.Windows.Forms.SaveFileDialog {
                Title=en?"Export current graphics":"导出当前画面设置",Filter=filter,
                FileName="Biggoose.bgpreset",DefaultExt="bgpreset",AddExtension=true,
                OverwritePrompt=true,RestoreDirectory=true
            }){
                if(dialog.ShowDialog(this)!=System.Windows.Forms.DialogResult.OK)return false;
                string path=dialog.FileName;
                if(!String.Equals(Path.GetExtension(path),".bgpreset",StringComparison.OrdinalIgnoreCase)||
                   (File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0))
                    throw new InvalidDataException("PROFILE");
                var values=GraphicsValues(File.ReadAllText(ConfigPath));
                if(adapter!=null)adapter.ResolveGraphics(values);
                var text=EncodeGraphics(launchSettings.model,values);
                string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    File.WriteAllText(temp,text,Encoding.ASCII);
                    if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
                }finally{if(File.Exists(temp))File.Delete(temp);}
                return true;
            }
        }
        using(var dialog=new System.Windows.Forms.OpenFileDialog {
            Title=en?"Preview graphics profile":"预览画面配置",Filter=filter,
            CheckFileExists=true,RestoreDirectory=true,Multiselect=false
        }){
            if(dialog.ShowDialog(this)!=System.Windows.Forms.DialogResult.OK)return null;
            string model;
            var graphics=DecodeGraphics(ReadGraphicsFile(dialog.FileName),out model);
            return new {model=model,graphics=graphics};
        }
    }
    AdvancedFile SettingsFile(){
        string title;
        try{title=AdvancedTitle();}catch(InvalidDataException ex){if(ex.Message=="TITLE")return null;throw;}
        return new AdvancedFile(Root,title);
    }
    object SettingsSnapshot(){
        if(AdvancedLocked()||changingHeap)throw new IOException("BUSY");
        var bytes=File.ReadAllBytes(ConfigPath);
        var values=Values(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
        var file=SettingsFile();
        return new {
            revision=Fingerprint(bytes), advancedRevision=file==null?"":file.Revision,
            title=file==null?"":file.Title, model=launchSettings.model, trainer=launchSettings.trainer,
            graphics=values.Where(p=>Choices.ContainsKey(p.Key)&&Choices[p.Key].Contains(p.Value)).ToDictionary(p=>p.Key,p=>p.Value),
            advanced=file==null?new Dictionary<string,string>():file.Values()
        };
    }
    static Dictionary<string,object> RestoreAdvanced(Dictionary<string,string> current,Dictionary<string,object> targets){
        var patch=new Dictionary<string,object>();
        foreach(var f in AdvancedFile.Fields){
            object wanted;string previous;
            if(!targets.TryGetValue(f.key,out wanted))wanted="default";
            if(!current.TryGetValue(f.key,out previous))previous="default";
            if(!Object.Equals(previous,wanted))patch[f.key]=wanted;
        }
        return patch;
    }
    object RestoreSettings(Dictionary<string,object> req,bool defaults){
        if(AdvancedLocked()||changingHeap)throw new IOException("BUSY");
        var revision=Read(req,"revision");
        var bytes=File.ReadAllBytes(ConfigPath);
        var file=SettingsFile();
        if(revision!=Fingerprint(bytes)||Read(req,"advancedRevision")!=(file==null?"":file.Revision)
            ||Read(req,"title")!=(file==null?"":file.Title))throw new IOException("STALE");
        var values=Values(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
        var graphics=defaults?FactoryGraphics.ToDictionary(p=>p.Key,p=>(object)p.Value):req["graphics"] as Dictionary<string,object>;
        var advanced=defaults?new Dictionary<string,object>():req["advanced"] as Dictionary<string,object>;
        if(graphics==null||advanced==null)throw new InvalidDataException("VALUE");
        var patch=new Dictionary<string,object>();
        foreach(var p in graphics){
            string old;
            if(!Choices.ContainsKey(p.Key)||!Choices[p.Key].Contains(p.Value as string))throw new InvalidDataException("VALUE");
            if(values.TryGetValue(p.Key,out old)&&old!=(string)p.Value)patch[p.Key]=p.Value;
        }
        var model=defaults?"series-s":Read(req,"model");
        bool trainer=!defaults&&Read(req,"trainerState")=="on";
        string previousModel=launchSettings.model;bool previousTrainer=launchSettings.trainer;
        var before=file==null?null:file.Values();
        bool changedLaunch=false, changedAdvanced=false;
        try{
            if(model!=previousModel||trainer!=previousTrainer){
                launchSettings.Save(model,trainer);changedLaunch=true;
            }
            if(file!=null){
                var delta=RestoreAdvanced(before,advanced);
                if(delta.Count!=0){
                    file.Commit(file.Revision,delta,()=>AdvancedLocked()||AdvancedTitle()!=file.Title);
                    changedAdvanced=true;
                }
            }
            if(patch.Count!=0)
                Save(new Dictionary<string,object>{{"revision",revision},{"changes",patch}});
        }catch{
            try{
                if(changedAdvanced){
                    var reverse=RestoreAdvanced(file.Values(),before.ToDictionary(p=>p.Key,p=>(object)p.Value));
                    if(reverse.Count>0)file.Commit(file.Revision,reverse,()=>AdvancedLocked());
                }
            }finally{if(changedLaunch)launchSettings.Save(previousModel,previousTrainer);}
            throw;
        }
        ++checkSerial;checkedRevision=null;
        return State();
    }
    object ReadAdvanced(){
        var file=new AdvancedFile(Root,AdvancedTitle());
        return new {definitions=AdvancedFile.Fields, values=file.Values(), revision=file.Revision, locked=AdvancedLocked()};
    }
    object SaveAdvanced(Dictionary<string,object> req){
        if(AdvancedLocked())throw new InvalidOperationException("BUSY");
        object raw;
        if(!req.TryGetValue("changes",out raw))throw new InvalidDataException("VALUE");
        var file=new AdvancedFile(Root,AdvancedTitle());
        file.Commit(Read(req,"revision"),raw as Dictionary<string,object>,()=>AdvancedLocked() || AdvancedTitle()!=file.Title);
        return new {values=file.Values(), revision=file.Revision};
    }

    internal sealed class AdvancedFile {
        // Snapshot of Vodka 926b76cb SETTINGS. The nine settings handled by
        // fusion.ini are excluded. Keep the UI choices and write allowlist together.
        internal sealed class Field {
            public string key, en, zh, hint, hintZh, group;
            public bool experimental;
            public string[] choices;
            public Field(string key,string group,bool experimental,string en,string zh,string choices,string hint,string hintZh){
                this.key=key;this.group=group;this.experimental=experimental;
                this.en=en;this.zh=zh;this.choices=choices.Split('|');this.hint=hint;this.hintZh=hintZh;
            }
            // Like the runtime, prefer labels to the legacy numeric representation.
            public string Parse(string input){
                if(input.Equals("default",StringComparison.OrdinalIgnoreCase))return "default";
                foreach(string label in choices)if(label.Equals(input,StringComparison.OrdinalIgnoreCase))return label;
                double number;
                if(!Double.TryParse(input,NumberStyles.Float,CultureInfo.InvariantCulture,out number))return null;
                for(int i=0;i<choices.Length;i++){
                    string token=choices[i]; double value;
                    if(!Double.TryParse(token.TrimEnd('%'),NumberStyles.Float,CultureInfo.InvariantCulture,out value))
                        // The menu lists auto, always, off. Numeric values are 1, 2, 0.
                        value=key=="display_mode"?1-i:key=="perf_alerts"?(i+1)%3:i;
                    if(token.EndsWith("%"))value/=100;
                    if(Math.Abs(value-number)<0.0001)return token;
                }
                return null;
            }
        }
        const string HdrLevels="0|5|10|15|20|25|30|35|40|45|50|55|60|65|70|75|80|85|90|95|100";
        const string StickScales="25%|50%|60%|70%|80%|90%|100%|110%|120%|130%|140%|150%|175%|200%";
        internal static readonly Field[] Fields={
            new Field("display_mode","display",false,"Window mode","窗口模式","borderless|windowed","Borderless fills the display. Windowed lets you move the window. Press Alt+Enter to switch in game.","无边框模式铺满显示器，窗口模式可自由移动。游戏内按 Alt+Enter 切换。"),
            new Field("hdr","display",false,"HDR10","HDR10","off|on","Turn on HDR in Windows for HDR10 output. Otherwise the game uses SDR.","HDR10 输出（BT.2020 PQ）。需要为显示器启用 Windows HDR，否则自动回退到 SDR。"),
            new Field("hdr_peak_brightness","display",false,"HDR peak brightness (nits)","HDR 峰值亮度（尼特）","400|500|600|700|800|900|1000|1100|1200|1300|1400|1500|1600|1700|1800|1900|2000|2500|3000|4000","Match the peak brightness of your HDR display. Game default is 1000 nits.","按显示器的峰值亮度设置。游戏默认 1000 尼特。"),
            new Field("hdr_black_level","display",false,"HDR black level","HDR 黑位",HdrLevels,"Lower for deeper blacks. Raise it if shadows lose detail. Default is 50.","降低可让黑色更深，暗部细节丢失时调高。默认 50。"),
            new Field("hdr_brightness","display",false,"HDR brightness","HDR 画面亮度",HdrLevels,"Adjust overall HDR brightness within the peak limit. Default is 50.","调整 HDR 画面整体亮度，高光受峰值亮度限制。默认 50。"),
            new Field("hdr_paper_white","display",false,"HDR interface brightness (nits)","HDR 界面亮度（尼特）","80|100|120|150|180|203|250|300|400|500","Controls HUD, menus and F9/F10 brightness in HDR. Default is 150 nits.","调整 HDR 下的游戏界面、菜单和 F9、F10 面板亮度。默认 150 尼特。"),
            new Field("upscaler_sharpener","render",false,"DLSS sharpener","DLSS 锐化滤镜","rcas|cas","DLSS can use AMD RCAS to reduce ringing and noise or AMD CAS to boost local contrast.","DLSS 可选 AMD RCAS 来抑制振铃和噪点，或 AMD CAS 来增强局部对比度。"),
            new Field("ray_reconstruction","render",false,"Ray Reconstruction","光线重建","off|on","Use DLSS to denoise ray-traced reflections and shadows. Requires nvngx_dlssd.dll. The title's spatial filters are configured at startup.","用 DLSS 对光线追踪反射和阴影降噪。需要 nvngx_dlssd.dll。游戏的空间滤镜在启动时配置。"),
            new Field("neural_rendering","render",false,"Neural Rendering (DLSS 5)","神经渲染（DLSS 5）","off|on","Requires native Windows, a supported NVIDIA GPU, the model runtime and upscaling.","需要原生 Windows、支持的 NVIDIA 显卡、相应模型和超分。缺少运行库时设置可能无效。"),
            new Field("neural_rendering_scale","render",false,"Neural Rendering resolution","神经渲染分辨率","100%|75%|50%|25%","Sets the model resolution. Lower settings reduce GPU work and fine detail. The display resolution stays the same.","降低模型分辨率可减少 GPU 工作量，也会减少细节，显示分辨率保持不变。"),
            new Field("frame_warp","render",false,"Reflex 2 Frame Warp","Reflex 2 帧变换","off|on","Requires RTX, nvngx_latewarp.dll and an upscaler. Use DLSS frame generation or turn frame generation off.","需 RTX、nvngx_latewarp.dll 和超分。请关闭帧生成或使用 DLSS 帧生成。"),
            new Field("frame_warp_reach","render",false,"Frame Warp reach","帧变换最大旋转角度","1.0|1.5|1.9|2.5|3.0|4.0","The default rotation limit is 1.9°. Higher limits may cause edge smearing.","默认 1.9°。更大的角度可能导致边缘拖影。"),
            new Field("depth_of_field","camera",false,"Depth of field","景深","off|on","Experimental. Turn off to keep both close and distant objects in focus.","实验功能。关闭后不使用景深模糊，画面始终清晰。"),
            new Field("first_person","camera",false,"First-person view","第一人称视角","off|on","Switches to the character's view on foot and while driving. F7 also toggles it. Game build 1.0.2.1 only.","步行和驾驶时使用角色视角，也可按 F7 切换。仅支持游戏版本 1.0.2.1。"),
            new Field("first_person_fov","camera",false,"First-person FOV","第一人称视野","70|71|72|73|74|75|76|77|78|79|80|81|82|83|84|85|86|87|88|89|90|91|92|93|94|95|96|97|98|99|100|101|102|103|104|105|106|107|108|109|110|111|112|113|114|115|116|117|118|119|120","Base horizontal field of view at 16:9. Zoom still works.","16:9 下的基础水平视野角度。仍可正常变焦。"),
            new Field("vignette","camera",false,"Vignette","暗角","off|on","Experimental. Turning off corner darkening may slow the final pass slightly.","实验功能。关闭后画面角落不再变暗，但最终渲染稍慢。"),
            new Field("aim_vignette","camera",false,"Aim and speed vignette","瞄准与高速移动暗角","off|on","Experimental on game build 1.0.2.1. Turn off to prevent vignette and exposure changes while aiming or moving quickly.","实验功能，仅支持游戏版本 1.0.2.1。关闭后瞄准或快速移动时没有额外暗角，曝光也不会随之变化。"),
            new Field("dark_edges","camera",false,"Dark screen edges","屏幕边缘暗化","off|on","Experimental. Turn off to remove edge darkening. Turn back on if square artifacts appear.","实验功能。关闭可去除边缘暗化。若出现方块伪影，请重新开启。"),
            new Field("heat_haze","camera",false,"Heat haze","热浪","off|on","Experimental. Turn off to remove heat shimmer while keeping sky and atmosphere effects.","实验功能。关闭后跳过热浪扭曲效果，但保留天空和大气效果。"),
            new Field("draw_scale","world",false,"Draw distance scale","绘制距离比例","20%|30%|40%|50%|60%|70%|80%|90%|100%|125%|150%","Scales object and grass detail distances and raises small-object culling below 100% to cut CPU draw calls live.","影响物体和草地，低于 100% 会加强小物体剔除。实验项中手动指定细节距离时可能覆盖此值。"),
            new Field("crowd_density","world",false,"Crowd density","行人密度","0%|10%|25%|40%|50%|65%|75%|85%|100%|125%|150%","Scales ambient pedestrian and scenario spawn density live (0% to 150%) to cut CPU AI and draw load (1.0.2.1).","调节行人和场景活动的生成密度，适用于游戏 1.0.2.1。"),
            new Field("traffic_density","world",false,"Traffic density","车流密度","0%|10%|25%|40%|50%|65%|75%|85%|100%|125%|150%","Scales road and parked vehicle spawn density live (0% to 150%) to cut CPU simulation and draw load (1.0.2.1).","调节行驶与停放的车辆密度，适用于游戏 1.0.2.1。"),
            new Field("scaling_mode","render",false,"Render scale (title's)","游戏渲染比例","1/1|1/2|2/3|3/4|4/5|5/6|7/8|9/10|11/12|14/15|29/30","Sets internal resolution relative to the output size when the game handles upscaling.","使用游戏自身的超分时，调节内部渲染分辨率相对于输出尺寸的比例。"),
            new Field("taa","render",false,"Temporal anti-aliasing","时域抗锯齿","0|1|2","Set to 0 to disable temporal anti-aliasing. The game default is 1.","游戏自带时域抗锯齿。0 为关闭，大于 0 为开启，游戏默认值为 1。"),
            new Field("motion_blur","camera",false,"Motion blur","动态模糊","off|on","The title's motion blur.","设置游戏自带的动态模糊。"),
            new Field("motion_blur_limit","camera",false,"Motion blur limit","动态模糊上限","4|8|12|16|24|32","Longest blur, the limit of the motion blur's length (the title's default is 16).","限制模糊轨迹的最大长度，游戏默认值为 16。"),
            new Field("motion_blur_scale","camera",false,"Motion blur scale","动态模糊强度","0.25|0.5|0.75|1|1.5|2","Strength of the motion blur, a factor on its length (the title's default is 1).","乘在模糊轨迹长度上的系数，游戏默认值为 1。"),
            new Field("gamma","display",false,"Gamma","伽马","0|1|2|3|4|5|6|7|8|9|10|11|12|13|14|15|16|17|18|19|20|21|22|23|24|25|26|27|28|29|30","The picture's gamma, 2.4 at the title's default of 15 (gamma x 0.0533 + 1.6).","调整画面的伽马。游戏默认设置为 15，对应伽马 2.4（设置值 × 0.0533 + 1.6）。"),
            new Field("sync_interval","display",false,"Sync interval","垂直同步间隔","1|2|3|4","Sets the refresh interval. It controls frame rate only when the cap is zero.","画面刷新间隔。仅当帧率上限为 0 时决定帧率。"),
            new Field("rain_fix","world",false,"Rain Fix override (F10)","覆盖降雨修复设置（F10）","off|on","Default follows the launch environment. Missions and cutscenes control their own weather.","默认继承启动环境。任务和过场动画仍按游戏脚本处理。"),
            new Field("panel_scale","display",false,"Performance overlay size","性能监控面板大小","75%|100%|125%|150%|200%","Resize the F9 performance overlay and its text. Large sizes shrink to fit the screen.","调整 F9 面板和文字尺寸，面板过大时自动缩小。"),
            new Field("perf_alerts","display",false,"Performance alerts","性能提醒","auto|always|off","Auto warns when VRAM, memory or shader compilation hurts FPS. Always shows the current limit. F11 hides alerts.","自动模式仅在显存、内存或着色器编译影响帧率时提醒。常显模式展示当前瓶颈。按 F11 隐藏。"),
            new Field("left_stick_sensitivity","sticks",false,"Left stick sensitivity","左摇杆灵敏度",StickScales,"Below 100%, a full push reduces movement and steering. Controller only.","低于 100% 时，推到底也会降低移动速度和转向幅度。仅影响手柄。"),
            new Field("left_stick_curve","sticks",false,"Left stick curve","左摇杆响应曲线","linear|quadratic","Quadratic softens small movements while retaining full travel.","二次曲线让小幅移动和转向更平缓，保留推到底的幅度。"),
            new Field("right_stick_sensitivity","sticks",false,"Right stick sensitivity","右摇杆灵敏度",StickScales,"Below 100%, a full push slows camera movement. Controller only.","低于 100% 时，推到底也会减慢镜头转动。仅影响手柄。"),
            new Field("right_stick_curve","sticks",false,"Right stick curve","右摇杆响应曲线","linear|quadratic","Quadratic slows fine camera adjustments while retaining full travel.","二次曲线方便微调镜头方向，保留推到底的幅度。"),
            new Field("desired_fps","effects",true,"Desired frame rate","目标帧率","30|40|60","No confirmed effect. Use the base frame-rate cap to limit FPS.","未确认游戏是否读取此值。请在常规设置中调整基础帧率上限。"),
            new Field("directional_shadow_quality","lighting",true,"Sun shadow quality","阳光阴影质量","low|medium|high|ultra","Quality of the sun's shadows.","调整太阳光产生的阴影质量。"),
            new Field("global_illumination_quality","lighting",true,"Global illumination quality","全局光照质量","low|medium|high|ultra","Quality of the global illumination.","调整全局光照质量。"),
            new Field("graphics_quality_preset","effects",true,"Graphics quality preset","画质预设","0|1|2|3","The game stores a preset number here. Its effect has not been confirmed.","游戏的图形预设编号，尚未发现读取此值的代码。"),
            new Field("lighting_quality","lighting",true,"Lighting quality","光照质量","low|medium|high|ultra","Quality of the lighting.","调整光照质量。"),
            new Field("local_shadow_quality","lighting",true,"Local shadow quality","局部阴影质量","low|medium|high|ultra","Quality of the shadows of local lights.","调整局部光源的阴影质量。"),
            new Field("mirror_quality","effects",true,"Mirror quality","镜子画质","low|medium|high|ultra","Quality of mirror reflections.","调整镜面反射质量。"),
            new Field("particle_quality","effects",true,"Particle quality","粒子质量","low|medium|high|ultra","Quality of particles.","调整粒子效果质量。"),
            new Field("reflection_quality","effects",true,"Reflection quality","反射质量","low|medium|high|ultra","Quality of reflections.","调整反射质量。"),
            new Field("subsurface_scatter_quality","effects",true,"Subsurface scattering","次表面散射","low|medium|high|ultra","Quality of subsurface scattering (skin and the like).","调整皮肤等材质的次表面散射质量。"),
            new Field("tessellation","effects",true,"Tessellation","曲面细分","low|medium|high|ultra","Tessellation level.","调整曲面细分级别。"),
            new Field("texture_quality","textures",true,"Texture quality","纹理质量","low|medium|high|ultra","The effect of this texture setting has not been confirmed.","纹理质量，尚未发现读取此值的代码。"),
            new Field("volumetrics_quality","effects",true,"Volumetrics quality","体积效果质量","low|medium|high|ultra","Quality of volumetric effects (fog, light shafts).","调整雾和光束等体积效果的质量。"),
            new Field("water_quality","water",true,"Water quality","水体质量","low|medium|high|ultra","Quality of water.","调整水面质量。"),
            new Field("async_compute_enabled","effects",true,"Asynchronous compute","异步计算","off|on","Lets the title run work on its asynchronous compute queue.","允许游戏在异步计算队列上运行任务。"),
            new Field("alpha_transmission","lighting",true,"Light through thin surfaces","薄面透光","low|medium|high|ultra","Quality of light through thin surfaces (leaves, cloth).","调整树叶、布料等薄表面的透光质量。"),
            new Field("bvh_quality","lighting",true,"Ray-tracing structure quality","光追结构质量","low|medium|high|ultra","Quality of the ray-tracing structures.","调整光线追踪加速结构的质量。"),
            new Field("damage_models_enabled","objects",true,"Damage models","损伤模型","off|on","Damage models of vehicles and objects.","车辆和物体的损坏模型。"),
            new Field("decal_quality","effects",true,"Decal quality","贴花质量","low|medium|high|ultra","Quality of decals.","调整贴花质量。"),
            new Field("decoration_resolution_shift","textures",true,"Decoration texture shift","装饰物纹理偏移","0|1|2|3","Resolution of decoration textures, as a power-of-two shift down.","装饰纹理的分辨率按 2 的幂降低。"),
            new Field("deepsurface_quality","effects",true,"Deep surface quality","深层表面质量","low|medium|high|ultra","Quality of deep surfaces (snow, mud, sand that deforms).","调整雪、泥和沙等可变形表面的质量。"),
            new Field("directional_screen_space_shadow_quality","lighting",true,"Sun screen-space shadows","屏幕空间阳光阴影","0|1|2|3","Quality of the sun's screen-space shadows.","调整太阳光的屏幕空间阴影质量。"),
            new Field("fur_display_quality","objects",true,"Fur display quality","毛皮渲染质量","low|medium|high|ultra","Quality of fur.","调整毛发的显示质量。"),
            new Field("grass_lod","objects",true,"Grass detail distance","草地细节显示距离","0.25|0.5|0.75|1|1.5|2|4","Distance scale of grass detail.","调整草地细节距离的缩放比例。"),
            new Field("hair_gpu_memory_budget","objects",true,"Hair memory budget","毛发内存预算","low|medium|high|ultra","Memory budget of hair on the card.","显卡上分配给头发的显存预算。"),
            new Field("hair_simulation_quality","objects",true,"Hair simulation quality","毛发模拟质量","low|medium|high|ultra","Quality of the hair simulation.","调整头发模拟质量。"),
            new Field("lod_scale","objects",true,"Object detail distance","物体细节显示距离","0.25|0.5|0.75|1|1.5|2|4","Distance scale of object detail.","调整物体细节距离的缩放比例。"),
            new Field("tex_lod_scale_global","textures",true,"Texture distance, all","纹理显示距离（全部）","0.25|0.5|0.75|1|1.5|2|4","Texture detail distance scale, all textures.","所有纹理的细节距离比例。"),
            new Field("tex_lod_scale_mat_high","textures",true,"Texture distance, high mat.","纹理显示距离（高品质材质）","0.0625|0.125|0.1875|0.25|0.375|0.5|1","Texture detail distance scale, high-detail materials.","高细节材质的纹理细节距离比例。"),
            new Field("tex_lod_scale_mat_med","textures",true,"Texture distance, medium mat.","纹理显示距离（中等品质材质）","0.125|0.25|0.375|0.5|0.75|1|2","Texture detail distance scale, medium-detail materials.","中等细节材质的纹理细节距离比例。"),
            new Field("tex_lod_scale_mat_low","textures",true,"Texture distance, low mat.","纹理显示距离（低品质材质）","0.25|0.5|0.75|1|1.5|2|4","Texture detail distance scale, low-detail materials.","低细节材质的纹理细节距离比例。"),
            new Field("tex_lod_scale_buildings","textures",true,"Texture distance, buildings","纹理显示距离（建筑）","0.25|0.5|0.75|1|1.5|2|4","Texture detail distance scale, buildings.","建筑的纹理细节距离比例。"),
            new Field("tex_lod_scale_objects","textures",true,"Texture distance, objects","纹理显示距离（物体）","0.25|0.5|0.75|1|1.5|2|4","Texture detail distance scale, objects.","物体的纹理细节距离比例。"),
            new Field("tex_lod_scale_hd","textures",true,"Texture distance, HD models","纹理显示距离（HD 模型）","0.25|0.5|0.75|1|1.5|2|4","Texture detail distance scale, high-detail models.","高细节模型的纹理细节距离比例。"),
            new Field("tex_lod_scale_orphan_hd","textures",true,"Texture distance, lone HD","纹理显示距离（独立 HD）","0.25|0.5|0.75|1|1.5|2|4","Texture detail distance scale, high-detail models without a parent.","没有父级的高细节模型的纹理细节距离比例。"),
            new Field("tex_lod_scale_lod","textures",true,"Texture distance, distant","纹理显示距离（远景）","0.5|1|1.5|2|3|4|8","Texture detail distance scale, distant models.","远景模型的纹理细节距离比例。"),
            new Field("tex_lod_scale_slod1","textures",true,"Texture distance, far 1","纹理显示距离（远距 1）","1|2|3|4|6|8|16","Texture detail distance scale, far models, level 1.","1 级远景模型的纹理细节距离比例。"),
            new Field("tex_lod_scale_slod2","textures",true,"Texture distance, far 2","纹理显示距离（远距 2）","2|4|6|8|12|16|32","Texture detail distance scale, far models, level 2.","2 级远景模型的纹理细节距离比例。"),
            new Field("tex_lod_scale_slod3","textures",true,"Texture distance, far 3","纹理显示距离（远距 3）","4|8|12|16|24|32|64","Texture detail distance scale, far models, level 3.","3 级远景模型的纹理细节距离比例。"),
            new Field("tex_lod_scale_slod4","textures",true,"Texture distance, far 4","纹理显示距离（远距 4）","8|16|24|32|48|64|128","Texture detail distance scale, far models, level 4.","4 级远景模型的纹理细节距离比例。"),
            new Field("small_cull_threshold","objects",true,"Small object cull size","小物体剔除尺寸阈值","0|0.5|1|2|4","Size under which small objects are not drawn.","不绘制小于此尺寸的物体。"),
            new Field("max_tex_upgrades_per_frame","textures",true,"Texture upgrades a frame","每帧升级的纹理数","1|2|5|10|20|40","Texture detail upgrades the streamer makes a frame at most.","每帧允许提升纹理细节的次数上限。"),
            new Field("texture_streaming_quality","textures",true,"Texture streaming quality","纹理流送质量","low|medium|high|ultra","Quality of texture streaming.","调整流送纹理的质量。"),
            new Field("lens_flares_screen_res_div_exponent","effects",true,"Lens flare resolution shift","镜头光晕分辨率偏移","0|1|2|3|4","Resolution of lens flares, as a power-of-two division of the screen.","镜头光晕的分辨率按屏幕分辨率的 2 的幂次降低。"),
            new Field("ped_max_texture_quality","objects",true,"People texture limit","角色纹理上限","low|medium|high|ultra","Highest texture quality of people.","人物的最高纹理质量。"),
            new Field("ped_prop_max_texture_quality","objects",true,"People props texture limit","角色道具纹理上限","low|medium|high|ultra","Highest texture quality of people's props.","人物配饰的最高纹理质量。"),
            new Field("pom_quality","effects",true,"Parallax occlusion quality","视差遮蔽质量","low|medium|high|ultra","Quality of parallax occlusion mapping.","调整视差遮蔽贴图的质量。"),
            new Field("rt_directional_shadows","lighting",true,"Ray-traced sun shadows","光追阳光阴影","low|medium|high|ultra","Ray-traced shadows of the sun.","光线追踪生成的太阳阴影。"),
            new Field("rt_local_shadows","lighting",true,"Ray-traced local shadows","光追局部阴影","low|medium|high|ultra","Ray-traced shadows of local lights.","光线追踪生成的局部光源阴影。"),
            new Field("rt_lod_light_shadows","lighting",true,"Ray-traced distant lights","光追远处灯光","off|on","Ray-traced shadows of distant lights.","光线追踪生成的远距离光源阴影。"),
            new Field("rt_dynamic_shadows","lighting",true,"Ray-traced moving shadows","光追动态阴影","off|on","Ray-traced shadows of moving objects.","光线追踪生成的移动物体阴影。"),
            new Field("shadow_alpha_shadow_quality","lighting",true,"See-through shadow quality","透明物体阴影质量","low|medium|high|ultra","Quality of shadows of see-through surfaces.","调整半透明表面投射的阴影质量。"),
            new Field("shadow_alpha_tinted_shadows","lighting",true,"Tinted see-through shadows","透明物体彩色阴影","off|on","Tinted shadows of see-through surfaces.","半透明表面投射的带色阴影。"),
            new Field("shadow_grass_shadows","lighting",true,"Grass shadows","草地阴影","low|medium|high|ultra","Quality of grass shadows.","调整草地阴影质量。"),
            new Field("shadow_long_shadows","lighting",true,"Long shadows","长阴影","off|on","Long shadows.","启用拉长的阴影。"),
            new Field("shadow_particle_shadows","lighting",true,"Particle shadows","粒子阴影","off|on","Shadows of particles.","粒子投射的阴影。"),
            new Field("shadow_soft_shadows","lighting",true,"Soft shadows","柔和阴影","low|medium|high|ultra","Soft shadows.","调整软阴影效果。"),
            new Field("sharpen_intensity","effects",true,"Sharpening strength (adv.)","锐化强度（高级）","0|0.25|0.5|0.75|1|1.25|1.5|2","The effect of this secondary sharpening setting has not been confirmed.","高级设置中的另一项锐化强度，尚未发现读取此值的代码。"),
            new Field("ssro_sample_count","lighting",true,"Screen-space samples","屏幕空间采样数","1|2|4|8","Samples of the screen-space reflection and occlusion.","屏幕空间反射和遮蔽的采样数。"),
            new Field("transfer_queues_enabled","effects",true,"Transfer queues","传输队列","off|on","Lets the title use its transfer queues.","允许游戏使用传输队列。"),
            new Field("tree_quality","objects",true,"Tree quality","树木质量","low|medium|high|ultra","Quality of trees.","调整树木质量。"),
            new Field("tree_tessellation_enabled","objects",true,"Tree tessellation","树木曲面细分","off|on","Tessellation of trees.","对树木进行曲面细分。"),
            new Field("imposter_quality","objects",true,"Imposter quality","远景替身贴图质量","low|medium|high|ultra","Quality of imposters (flat stand-ins for distant objects).","调整用于代替远景物体的平面模型的质量。"),
            new Field("vehicle_lod_bias","objects",true,"Vehicle detail bias","载具细节级别偏移","-1|-0.5|0|0.5|1","Detail bias of vehicles.","调整载具的细节级别偏差。"),
            new Field("vehicle_max_texture_quality","objects",true,"Vehicle texture limit","载具纹理上限","low|medium|high|ultra","Highest texture quality of vehicles.","载具的最高纹理质量。"),
            new Field("vehicle_hd_count","objects",true,"High-detail vehicles","高细节载具","0|1|2|3|4|6|8","Vehicles in high detail at once.","可同时以高细节渲染的载具数量。"),
            new Field("volumetrics_lighting_quality","effects",true,"Volumetric lighting quality","体积光质量","low|medium|high|ultra","Quality of the lighting of volumetric effects.","调整体积效果的光照质量。"),
            new Field("volumetrics_raymarch_resolution_unclamped","effects",true,"Volumetric full resolution","全分辨率体积效果","off|on","Ray marching of volumetric effects at an unclamped resolution.","体积效果的光线步进不限制分辨率。"),
            new Field("water_lighting_quality","water",true,"Water lighting quality","水面光照质量","low|medium|high|ultra","Quality of the lighting of water.","调整水面的光照质量。"),
            new Field("water_reflection_res_x","water",true,"Water reflection width","水面反射宽度","256|512|1024|2048","Width of the water reflection.","水面反射的渲染宽度。"),
            new Field("water_reflection_res_y","water",true,"Water reflection height","水面反射高度","128|256|512|1024","Height of the water reflection.","水面反射的渲染高度。"),
            new Field("water_reflection_ssr","water",true,"Water screen-space reflection","水面屏幕空间反射","off|on","Screen-space reflections on water.","在水面上使用屏幕空间反射。"),
            new Field("water_simulation_quality","water",true,"Water simulation quality","水体模拟质量","low|medium|high|ultra","Quality of the water simulation.","调整水面模拟质量。"),
            new Field("water_surface_wave_sim_quality","water",true,"Water wave simulation","水波模拟","low|medium|high|ultra","Quality of the water surface wave simulation.","调整水面波浪的模拟质量。"),
            new Field("water_tessellation_quality","water",true,"Water tessellation","水面曲面细分","low|medium|high|ultra","Tessellation of water.","调整水面的曲面细分质量。"),
            new Field("weapon_max_texture_quality","objects",true,"Weapon texture limit","武器纹理上限","low|medium|high|ultra","Highest texture quality of weapons.","武器的最高纹理质量。"),
            new Field("world_height_shadow_quality","lighting",true,"Height-map shadow quality","高度图阴影质量","0|1|2|3","Quality of the world height-map shadows.","调整场景高度图阴影的质量。"),
            new Field("map_msaa","effects",true,"Map multisampling","地图多重采样","off|on","Multisampling of the map.","对地图进行多重采样。"),
            new Field("vrs_enabled","effects",true,"Variable-rate shading","可变速率着色","off|on","Variable-rate shading.","启用可变速率着色。"),
            new Field("timecycle_quality","effects",true,"Time-of-day quality","时段变化效果质量","low|medium|high|ultra","Quality of the time-of-day effects.","调整随时段变化的画面效果的质量。"),
            new Field("manual_mip_bias","textures",true,"Texture level bias","纹理级别偏移","-2|-1|-0.5|0|0.5|1","Texture level bias added by hand (below 0 sharper, above 0 blurrier).","手动设置纹理级别偏差。负值更清晰，正值更模糊。"),
        };
        static readonly Dictionary<string,Field> ByKey=Fields.ToDictionary(x=>x.key,StringComparer.Ordinal);
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        const int Limit=1024*1024;
        readonly string root,dir,path;
        public readonly string Title;
        public string Revision {get;private set;}
        bool exists,bom;
        string text;
        public AdvancedFile(string root,string title){
            if(!Regex.IsMatch(title??"", @"\A[0-9A-F]{8}\z") || title=="00000000")throw new InvalidDataException("TITLE");
            Title=title;this.root=root;dir=Path.Combine(root,"data",title);path=Path.Combine(dir,"settings.ini");
            EnsureLocal();
            exists=File.Exists(path);
            byte[] bytes=exists?ReadBytes():new byte[0];
            bom=bytes.Take(3).SequenceEqual(Encoding.UTF8.GetPreamble());
            text=Utf8.GetString(bytes,bom?3:0,bytes.Length-(bom?3:0));
            if(text.IndexOf('\0')>=0)throw new InvalidDataException("ENCODING");
            Revision=Stamp(bytes,exists);
        }
        byte[] ReadBytes(){
            if(new FileInfo(path).Length>Limit)throw new InvalidDataException("SIZE");
            return File.ReadAllBytes(path);
        }
        string Stamp(byte[] bytes,bool present){return Title+"|"+(present?Fingerprint(bytes):"-");}
        static void RejectLink(string p){
            try{
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("LINK");
            }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
        void EnsureLocal(){
            RejectLink(Path.Combine(root,"data"));RejectLink(dir);RejectLink(path);
            if(Directory.Exists(path))throw new InvalidDataException("PATH");
        }
        public Dictionary<string,string> Values(){
            var values=new Dictionary<string,string>();
            Visit(text,(sectionKey,m)=>{
                var key=m.Groups[2].Value;
                Field field;
                if(ByKey.TryGetValue(key,out field)){
                    string value=field.Parse(m.Groups[3].Value.Trim());
                    if(value!=null)values[key]=value;
                }
                return m.Value;
            });
            return values;
        }
        string WithChanges(Dictionary<string,object> changes){
            if(changes==null||changes.Count==0)throw new InvalidDataException("VALUE");
            foreach(var pair in changes){
                Field def;string target=pair.Value as string;
                if(!ByKey.TryGetValue(pair.Key,out def)||(target!="default"&&!def.choices.Contains(target)))
                    throw new InvalidDataException("VALUE");
            }
            // F10 resolves a key globally and uses the last entry. Keep all other
            // bytes, including comments, mixed line endings and extension keys.
            var lines=Regex.Split(text,@"(?<=\n)").ToList();
            var last=new Dictionary<string,int>();
            for(int i=0;i<lines.Count;i++){
                var match=Setting.Match(lines[i].TrimEnd('\r','\n'));
                if(match.Success)last[match.Groups[2].Value]=i;
            }
            foreach(var pair in changes){
                int i;if(!last.TryGetValue(pair.Key,out i))continue;
                var line=lines[i];
                var part=Setting.Match(line.TrimEnd('\r','\n')).Groups[3];
                lines[i]=line.Substring(0,part.Index)+(string)pair.Value+line.Substring(part.Index+part.Length);
            }
            string nl=text.Contains("\r\n")?"\r\n":"\n";
            foreach(bool experimental in new[]{false,true}){
                var extra=Fields.Where(f=>f.experimental==experimental && changes.ContainsKey(f.key) && !last.ContainsKey(f.key) && (string)changes[f.key]!="default")
                                .Select(f=>f.key+" = "+changes[f.key]+nl).ToList();
                if(extra.Count==0)continue;
                string head=experimental?"[untested]":"[picture]";
                int start=lines.FindIndex(s=>s.Trim()==head);
                int at=start<0?-1:lines.FindIndex(start+1,s=>s.TrimStart().StartsWith("["));
                if(at<0)at=lines.Count;
                if(start<0)extra.Insert(0,head+nl);
                string previous=at>0?lines[at-1]:"";
                if(previous.Length>0&&!previous.EndsWith("\n"))extra.Insert(0,nl);
                lines.InsertRange(at,extra);
            }
            return String.Concat(lines);
        }
        internal void Commit(string expected, Dictionary<string,object> changes,Func<bool> locked){
            if(Revision!=expected)throw new IOException("STALE");
            string next=WithChanges(changes);
            if(text==next){
                EnsureLocal();
                if(exists!=File.Exists(path) || (exists&&Stamp(ReadBytes(),true)!=expected))throw new IOException("STALE");
                return;
            }
            byte[] bytes=Utf8.GetBytes((bom?"\uFEFF":"")+next);
            if(bytes.Length>Limit)throw new InvalidDataException("SIZE");
            EnsureLocal();
            Directory.CreateDirectory(dir);
            EnsureLocal();
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            using(var gate=new FileStream(path+".biggoose.lock",FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){
                try{
                    using(var writer=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        writer.Write(bytes,0,bytes.Length);writer.Flush(true);
                    }
                    if(locked())throw new IOException("BUSY");
                    EnsureLocal();
                    if(exists!=File.Exists(path) || (exists&&Stamp(ReadBytes(),true)!=expected))throw new IOException("STALE");
                    if(exists)File.Replace(temp,path,null);
                    else File.Move(temp,path);
                    text=next;exists=true;Revision=Stamp(bytes,true);
                }finally{if(File.Exists(temp))File.Delete(temp);}
            }
        }
    }
}
