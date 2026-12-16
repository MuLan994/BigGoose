using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: System.Reflection.AssemblyTitle("Biggoose")]
[assembly: System.Reflection.AssemblyProduct("Biggoose")]
[assembly: System.Reflection.AssemblyVersion("2.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.1.0.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("2.1")]

internal sealed partial class Launcher : Form {
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
    static readonly string Ui = Path.Combine(Root,"launcher");
    static readonly string ConfigPath = Path.Combine(Root,"config","fusion.ini");
    static readonly Uri Home = new Uri(Path.Combine(Ui, "index.html"));
    static readonly string InstallId = Fingerprint(Encoding.UTF8.GetBytes(Root.ToUpperInvariant())).Substring(0,20);
    const int ResourceBusy = unchecked((int)0x800700AA);
    static readonly Dictionary<string,string[]> Choices = new Dictionary<string,string[]> {
        {"title.object_detail_distance",new[]{"1","0.85","0.75","0.6"}},
        {"memory.stream_percent",new[]{"30","35","40","45","50"}},
        {"memory.texture_detail",new[]{"full","1 level down","2 levels down"}},
        {"frame.reflex",new[]{"off","on","boost"}},
        {"frame.base_fps", new[]{"20","30","40","60"}},
        {"frame.generator", new[]{"default","fsr","dlss","mvfg","xess"}},
        {"frame.generation", new[]{"default","off","2x","3x","4x","5x","6x"}},
        {"perf.quad_variant_wait", new[]{"off","on"}},
        {"display.upscaler", new[]{"dlss","fsr","xess","off"}},
        {"display.sharpening", new[]{"0","0.1","0.2","0.3","0.4","0.5","0.6","0.7","0.8","0.9","1"}},
        {"display.mode", new[]{"native","ultra quality","quality","balanced","performance","ultra performance"}},
        {"display.resolution", new[]{"1280x720","1280x800","1664x936","1680x1050","1920x1080","1920x1200","2560x1440","2560x1600","3440x1440","3840x2160","3840x2400"}}
    };
    static readonly Regex Setting = new Regex(@"^(\s*([\w]+)\s*=\s*)([^;#\r\n]*?)([ \t]*(?:[;#].*)?)$");
    WebView2 view;
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly Adapter adapter = Adapter.Probe();
    readonly SystemInfo systemInfo=new SystemInfo();
    Process child;
    string activity = "";
    bool preparing;

    [STAThread]
    static void Main() {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using (var mutex = new System.Threading.Mutex(true, @"Local\FusionLauncher-" + InstallId, out first)) {
            if (first) Application.Run(new Launcher());
            else MessageBox.Show("启动器窗口已打开。","Biggoose 2.1");
        }
    }
    public Launcher() {
        Text = "Biggoose 2.1";
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor = Color.FromArgb(13,18,29);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.None;
        MaximizeBox=false;
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize=new Size(Math.Min(1200,area.Width-30),Math.Min(798,area.Height-28));
        FormClosing+=(s,e)=>{ ++cacheRequest; if(copying){ e.Cancel=true; MessageBox.Show(this,"正在写入数据，完成后可关闭。","Biggoose"); } };
        Shown += Init;
        Resize += WindowActivity;
    }
    async Task OpenView(string data) {
        var env = await CoreWebView2Environment.CreateAsync(null,data);
        if(IsDisposed || Disposing) return;
        view = new WebView2 { Dock = DockStyle.Fill };
        Controls.Add(view);
        await view.EnsureCoreWebView2Async(env);
    }
    async void Init(object sender, EventArgs e) {
        try {
            string data=Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER");
            bool custom=!String.IsNullOrEmpty(data), retried=false, alternate=false;
            if(!custom) data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FusionVodka",InstallId,"WebView2");
            while(!IsDisposed && !Disposing) {
                bool pause=false;
                try {
                    if(!custom) Directory.CreateDirectory(data);
                    await OpenView(data);
                    break;
                } catch(Exception ex) {
                    if(IsDisposed || Disposing) return;
                    if(view!=null) { view.Dispose(); view=null; }
                    if(ex.HResult==ResourceBusy && !retried) {
                        retried=true; pause=true;
                    } else if(!custom && !alternate && (ex.HResult==ResourceBusy ||
                              ex.HResult==unchecked((int)0x80070005) || ex.HResult==unchecked((int)0x8000FFFF))) {
                        alternate=true;
                        string account=System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
                        data=Path.Combine(Root,"launcher-data",account,"WebView2");
                    } else throw;
                }
                if(pause) await Task.Delay(1000);
            }
            if(IsDisposed || Disposing) return;
            var core = view.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled=false;
            core.Settings.AreBrowserAcceleratorKeysEnabled=false;
            core.Settings.IsZoomControlEnabled=false;
            core.NavigationStarting += (s,a) => { if (!Home.Equals(new Uri(a.Uri))) a.Cancel = true; };
            core.NewWindowRequested += (s,a) => a.Handled = true;
            core.WebMessageReceived += Receive;
            view.Source = Home;
        } catch (Exception ex) {
            if(IsDisposed || Disposing) return;
            if(view!=null) { view.Dispose(); view=null; }
            ShowBasicLauncher(ex);
        }
    }
    void ShowBasicLauncher(Exception failure) {
        FormBorderStyle=FormBorderStyle.FixedSingle;
        var panel=new FlowLayoutPanel { Dock=DockStyle.Fill, FlowDirection=FlowDirection.TopDown,
            WrapContents=false, AutoScroll=true, Padding=new Padding(32), ForeColor=Color.WhiteSmoke };
        Controls.Add(panel);
        panel.Controls.Add(new Label {Text="Biggoose 2.1",AutoSize=true,Font=new Font(Font.FontFamily,20)});
        panel.Controls.Add(new Label {Text="简易启动台    ·    WebView2 初始化失败（0x"+failure.HResult.ToString("X8")+"）",AutoSize=true});
        var trainer=new CheckBox {Text="单人游戏 · 启用 WorldSmith（F4） · worldsmith by worldsmithh",AutoSize=true,Checked=launchSettings.trainer};
        panel.Controls.Add(trainer);
        panel.Controls.Add(new Label {Text="主机档位",AutoSize=true});
        var model=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Width=250,AccessibleName="主机档位"};
        model.Items.AddRange(new[]{"Series S","Series X"});
        model.SelectedIndex=launchSettings.model=="series-x"?1:0;
        panel.Controls.Add(model);
        panel.Controls.Add(new Label {Text="基础帧率上限",AutoSize=true,Margin=new Padding(3,18,3,3)});
        var fps=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Width=250,AccessibleName="基础帧率上限"};
        panel.Controls.Add(fps);
        var actions=new FlowLayoutPanel {AutoSize=true,Margin=new Padding(0,18,0,12)};
        panel.Controls.Add(actions);
        var status=new Label {AutoSize=true,MaximumSize=new Size(600,0)};
        panel.Controls.Add(status);
        EventHandler remember=(s,e)=>{
            try{launchSettings.Save(model.SelectedIndex==1?"series-x":"series-s",trainer.Checked);}
            catch(Exception ex){status.Text="无法保存启动选项。"+ex.Message;}
        };
        model.SelectedIndexChanged+=remember;
        trainer.CheckedChanged+=remember;
        string revision="";
        Action reload=()=>{
            try {
                var bytes=File.ReadAllBytes(ConfigPath);
                var vals=Values(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
                string current;
                vals.TryGetValue("frame.base_fps",out current);
                fps.Items.Clear();fps.Items.AddRange(Choices["frame.base_fps"]);
                if(current!=null && !fps.Items.Contains(current)) fps.Items.Add(current);
                fps.SelectedItem=current;
                revision=Fingerprint(bytes);
                status.Text=GameFiles.HasExe(EffectiveDirectory())?"可启动":"请打开 INI 检查游戏目录。";
            } catch(Exception ex) { revision="";fps.Items.Clear();status.Text=ex.Message; }
        };
        Action<string,Action> button=(label,action)=>{
            var b=new Button {Text=label,AutoSize=true,ForeColor=Color.Black,UseVisualStyleBackColor=true};
            b.Click+=(s,e)=>{try{action();}catch(Exception ex){status.Text=ex.Message;}};
            actions.Controls.Add(b);
        };
        button("保存帧率",()=>{
            if(fps.SelectedItem==null) throw new InvalidDataException("请先选择基础帧率。");
            Save(new Dictionary<string,object>{{"revision",revision},{"changes",new Dictionary<string,object>{{"frame.base_fps",fps.SelectedItem}}}});
            reload();status.Text="基础帧率已保存。";
        });
        button("打开 INI",OpenConfig);
        button("刷新配置",reload);
        RecordIssue("WebView2",failure.Message+" (0x"+failure.HResult.ToString("X8")+")");
        button("导出运行日志",()=>ExportRuntimeLog(false));
        if(adapter!=null&&adapter.nvidia)button("设置 1024 MiB（需管理员权限）",()=>{
            if(!HeapSufficient(DriverHeap("")))DriverHeap("1024");
            status.Text="着色器堆已达标，请重新核验。";
        });
        var checkButton=new Button { Text="重新核验",AutoSize=true,ForeColor=Color.Black,UseVisualStyleBackColor=true };
        var playButton=new Button { Text="启动游戏",Enabled=false,AutoSize=true,ForeColor=Color.Black,UseVisualStyleBackColor=true };
        actions.Controls.Add(checkButton);actions.Controls.Add(playButton);
        checkButton.Click+=async (sender,args)=>{
            playButton.Enabled=false;actions.Enabled=false;fps.Enabled=false;
            status.Text="正在核验文件、运行组件并查找旧存档和管线…";
            try{
                var report=await InspectSetup("auto");
                if(IsDisposed||Disposing)return;
                if(report.ready){
                    string game=EffectiveDirectory();
                    await ScanForSetup(game,GameFiles.Title(game));
                    if(IsDisposed||Disposing)return;
                    ConfirmSetup(checkedRevision,"auto");
                    playButton.Enabled=true;
                }
                status.Text=report.game+"  "+report.runtime+"  "+report.storage+"  "+report.heapError;
            }catch(Exception ex){RecordIssue("check",ex.Message);status.Text=ex.Message;}
            finally{if(!IsDisposed){actions.Enabled=true;fps.Enabled=true;}}
        };
        playButton.Click+=(sender,args)=>{
            try{Launch("auto",trainer:trainer.Checked,model:model.SelectedIndex==1?"series-x":"series-s");status.Text=activity;}
            catch(Exception ex){RecordIssue("launch",ex.Message);status.Text=ex.Message;}
        };
        reload();checkButton.PerformClick();
    }
    static string Fingerprint(byte[] bytes) {
        using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
    }
    static string Read(Dictionary<string,object> req, string key) {
        object v;
        return req.TryGetValue(key,out v) ? v as string ?? "" : "";
    }
    // Visit active entries and keep the existing comments, line endings and encoding marker.
    static string Visit(string ini, Func<string,Match,string> visit) {
        string section="";
        return Regex.Replace(ini,@"[^\r\n]+", m => {
            var head=Regex.Match(m.Value,@"^\s*\[([\w]+)\]");
            if(head.Success) section=head.Groups[1].Value.ToLowerInvariant();
            var kv=Setting.Match(m.Value);
            return kv.Success ? visit(section+"."+kv.Groups[2].Value.ToLowerInvariant(),kv) : m.Value;
        });
    }
    static Dictionary<string,string> Values(string content) {
        var values=new Dictionary<string,string>();
        Visit(content,(key,m)=>{values[key]=m.Groups[3].Value.Trim();return m.Value;});
        return values;
    }
    // Keep both launcher windows in sync without changing the game's configuration
    // revision or including personal preferences in the distribution.
    internal sealed class LaunchSettings {
        readonly string path;
        internal string model="series-s";
        internal bool trainer;
        internal LaunchSettings(string file){
            path=file;
            try{
                if(!File.Exists(file)||new FileInfo(file).Length>1024)return;
                var prefs=Values(File.ReadAllText(file));
                string value;
                if(prefs.TryGetValue("launch.model",out value)&&value=="series-x")model=value;
                trainer=prefs.TryGetValue("launch.trainer",out value)&&value=="on";
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal void Save(string selected,bool enabled){
            if(selected!="series-s"&&selected!="series-x")throw new InvalidDataException("Invalid console model.");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(tmp,"[launch]\r\nmodel="+selected+"\r\ntrainer="+(enabled?"on":"off")+"\r\n");
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
                model=selected;
                trainer=enabled;
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
    }
    readonly LaunchSettings launchSettings=new LaunchSettings(Path.Combine(Root,"launcher-data",
        System.Security.Principal.WindowsIdentity.GetCurrent().User.Value,"launch.ini"));
    static string EffectiveDirectory() {
        string dir;
        Values(File.ReadAllText(ConfigPath)).TryGetValue("paths.game_dir",out dir);
        return Environment.GetEnvironmentVariable("LARP_GAME_DIR") ?? (dir ?? "").Trim('"');
    }
    object CurrentConfig() {
        string path=ConfigPath;
        if(!File.Exists(path)) return new {exists=false};
        var bytes=File.ReadAllBytes(path);
        var vals=Values(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
        string dir;
        if(!vals.TryGetValue("paths.game_dir",out dir)) dir="";
        dir=Environment.GetEnvironmentVariable("LARP_GAME_DIR") ?? dir.Trim('"');
        vals.Remove("paths.game_dir");
        bool gpuFallback=adapter!=null&&adapter.ResolveGraphics(vals);
        return new {exists=true, values=vals, gpuFallback=gpuFallback, file="fusion.ini", revision=Fingerprint(bytes), directory=dir, game=GameFiles.HasExe(dir), directoryOverridden=Environment.GetEnvironmentVariable("LARP_GAME_DIR")!=null};
    }
    sealed class Library {
        public bool ready { get; set; }
        public string[] missing { get; set; }
    }
    static Library Component(string folder, params string[] names) {
        var missing=names.Where(n=>{var f=new FileInfo(Path.Combine(Root,folder,n));return !f.Exists || f.Length==0;}).ToArray();
        return new Library {ready=missing.Length==0, missing=missing};
    }
    static Dictionary<string,Library> Libraries() {
        var bindings=Tuning.MissingBindings(Root);
        return new Dictionary<string,Library>{
                {"d3d",Component("D3D12","D3D12Core.dll")},
                {"bindings",new Library {ready=bindings.Length==0, missing=bindings}},
                {"dlss",Component("dlss","nvngx_dlss.dll")},
                {"fsr",Component("fsr","amd_fidelityfx_loader_dx12.dll","amd_fidelityfx_upscaler_dx12.dll")},
                {"sdl",Component("","SDL3.dll")},
                {"streamline",Component("streamline","sl.interposer.dll","sl.common.dll","sl.dlss_g.dll","sl.reflex.dll","sl.pcl.dll","nvngx_dlssg.dll")},
                {"mfg",Component("mfg","MFGUnlocker.dll")},
                {"int8",Component("dlss-int8","dlssg_sm86.dll")},
                {"nr",Component("dlss","nvngx_dlssnr.dll")},
                {"openNR",Component("dlss-nr-compat","nvngx_dlssnr.dll")},
                {"rr",Component("dlss","nvngx_dlssd.dll")},
                {"warp",Component("dlss","nvngx_latewarp.dll")},
                {"xessSR",Component("xess","libxess.dll")},
                {"xess",Component("xess","libxess_fg.dll","libxell.dll")},
                {"fg",Component("fsr","amd_fidelityfx_loader_dx12.dll","amd_fidelityfx_upscaler_dx12.dll","amd_fidelityfx_framegeneration_dx12.dll")}
        };
    }
    // Save the successful check only for the exact settings that were inspected.
    // A WebView reload may reuse a scan, but cannot revive a superseded check.
    int checkSerial;
    string approvedDirectory,checkedRevision,checkedInput,scannedDirectory;
    string SetupKey(){
        // The completed setup schema is shared by 2.0 and 2.1.
        return File.Exists(ConfigPath)?"2.0-guided|"+EffectiveDirectory():null;
    }
    async Task<Report> InspectSetup(string input,string extension="stock",Dictionary<string,object> options=null) {
        int ticket=++checkSerial;
        checkedRevision=null;
        string revision=File.Exists(ConfigPath)?Fingerprint(File.ReadAllBytes(ConfigPath)):null;
        var report=await Task.Run(()=>CheckSetup(input,extension,options));
        if(ticket==checkSerial && report.ready && revision!=null && revision==Fingerprint(File.ReadAllBytes(ConfigPath))){
            checkedRevision=revision;checkedInput=input;
        }
        return report;
    }
    async Task<object> ScanForSetup(string game,string title) {
        scannedDirectory=null;
        var result=await Task.Run(()=>transfer.Scan(title,null,game));
        if(!transfer.Stopped)scannedDirectory=game;
        return result;
    }
    void ConfirmSetup(string revision,string input) {
        if(searching||copying||changingHeap||preparing||checkedRevision==null||
           revision!=checkedRevision||input!=checkedInput||scannedDirectory!=EffectiveDirectory()||
           revision!=Fingerprint(File.ReadAllBytes(ConfigPath)))throw new InvalidOperationException("请先完成启动核验。");
        approvedDirectory=SetupKey();
    }
    object State() {
        var bounds=Screen.FromControl(this).Bounds;
        RunTrace run;
        lock(recentIssues)run=latestRun==null?null:latestRun.Snapshot();
        return new {
            consoleModel=launchSettings.model,trainerEnabled=launchSettings.trainer,
            lastRun=run==null?null:run.label,lastExit=run==null?null:run.exitCode,lastHadFg=run==null?null:run.hadFg,
            adapter=adapter,hardware=systemInfo,screen=bounds.Width+" × "+bounds.Height,config=CurrentConfig(),engine=File.Exists(Path.Combine(Root,"vodka.exe")),
            busy=Busy(),activity=activity,components=Libraries(),confirmed=approvedDirectory!=null&&approvedDirectory==SetupKey()
        };
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool IsProcessorFeaturePresent(uint feature);

    // Only query or set the profile belonging to this exact bundled executable.
    internal static bool HeapSufficient(long bytes){return bytes>=1073741824L;}
    static long DriverHeap(string mb,bool packageVerified=false) {
        bool change=!String.IsNullOrEmpty(mb);
        if(change && mb!="1024" && mb!="2048")throw new InvalidDataException("Invalid shader heap size.");
        if(change||!packageVerified)CheckPackage();
        var cmd=new ProcessStartInfo(Path.Combine(Root,"vodka.exe"),change?"nv-heap --mb "+mb:"nv-heap");
        cmd.WorkingDirectory=Root;
        cmd.UseShellExecute=change;
        cmd.CreateNoWindow=true;
        cmd.WindowStyle=ProcessWindowStyle.Hidden;
        if(change)cmd.Verb="runas";
        else cmd.RedirectStandardOutput=true;
        using(var p=Process.Start(cmd)){
            var output=change?null:p.StandardOutput.ReadToEndAsync();
            if(!p.WaitForExit(12000))throw new IOException("NVIDIA 驱动配置查询超时。");
            if(p.ExitCode!=0)throw new IOException("无法访问 NVIDIA 驱动配置。");
            if(!change){
                var match=Regex.Match(output.Result,@"(?m)^BIGGOOSE_HEAP_BYTES=(\d+)\s*$");
                if(!match.Success)throw new InvalidDataException("无法读取着色器堆设置。");
                uint bytes;
                if(!UInt32.TryParse(match.Groups[1].Value,out bytes))throw new InvalidDataException("无法读取着色器堆设置。");
                return bytes;
            }
        }
        // Verify the persisted profile in a fresh, non-elevated session.
        long actual=DriverHeap("");
        if(actual!=Int64.Parse(mb)*1048576L)throw new IOException("驱动未保存所选容量。");
        return actual;
    }
    bool changingHeap;
    Task<object> sourceSearch;
    volatile int cacheRequest;
    string searchGame;
    sealed class Report {
        public double freeGiB=-1, profileFreeGiB=-1, systemFreeGiB=-1;
        public double budgetGiB;
        public long heapBytes=-1;
        public bool heapOk=true;
        public string heapError="";
        public string game="",runtime="",storage="",problem="",generator="",extension="stock";
        public bool ready,gameOk,runtimeOk,storageOk;
        public bool reflectionSafe,shoreSafe,serialLighting;
    }
    static readonly string[] ExtensionsAllowed={"stock","mfg","auto-precision","auto-performance","m-int8","m-perf","l-int8","l-perf"};
    static void VerifyOptional(string prefix,int expected) {
        byte[] manifest=File.ReadAllBytes(Path.Combine(Ui,"optional.sha256"));
        if(Fingerprint(manifest)!="A473CB8475AA4A323F0E36EF014CB69859F0D8C25725F8D31CACA5B3DC8C5BA0")
            throw new InvalidDataException("组件清单已变动，请恢复安装包。");
        int found=0;
        foreach(string row in Encoding.UTF8.GetString(manifest).Split('\n')){
            if(!row.StartsWith(prefix,StringComparison.Ordinal))continue;
            var pair=row.TrimEnd('\r').Split('|');
            using(var f=File.OpenRead(Path.Combine(Root,pair[0])))
            using(var sha=SHA256.Create()){
                if(BitConverter.ToString(sha.ComputeHash(f)).Replace("-","")!=pair[1])
                    throw new InvalidDataException("组件校验失败 · "+pair[0]);
            }
            found++;
        }
        if(found!=expected)throw new InvalidDataException("组件清单缺失 · "+prefix);
    }
    static void ApplyDlssExtension(ProcessStartInfo cmd,string option,string upscale,string rate){
        // Do not inherit an unsolicited extension from an unrelated shell.
        var env=cmd.EnvironmentVariables;
        foreach(string k in new[]{"LARP_MFG_UNLOCKER","LARP_DLSS_INT8","LARP_DLSS_INT8_DIR","LARP_DLSS_INT8_FG","LARP_LATEWARP_PATH"})env.Remove(k);
        if(upscale=="off"||String.IsNullOrEmpty(option)||option=="stock")return;
        if(!ExtensionsAllowed.Contains(option))throw new InvalidDataException("DLSS 扩展选项无效。");
        bool dlssFg=env["LARP_FRAME_GENERATOR"]=="dlss"&&Regex.IsMatch(rate??"","^[2-4]x$");
        if(option=="mfg"){
            if(dlssFg)env["LARP_MFG_UNLOCKER"]=Path.Combine(Root,"mfg","MFGUnlocker.dll");
        } else if((upscale=="dlss"||dlssFg)&&String.IsNullOrEmpty(env["LARP_XESS_FG"])){
            env["LARP_DLSS_INT8"]=option;
            env["LARP_DLSS_INT8_DIR"]=Path.Combine(Root,"dlss-int8");
            env["LARP_DLSS_INT8_FG"]=dlssFg?"1":"0";
        }
    }
    internal static int DlssCap(Adapter gpu,string option) {
        if(gpu==null)return 0;
        if(option=="mfg"&&gpu.mfgCompatible)return 4;
        if(!String.IsNullOrEmpty(option)&&option!="mfg"&&option!="stock"&&gpu.int8Compatible)return 4;
        return gpu.dlssMultiplier;
    }
    string AutomaticGenerator(int rate,Dictionary<string,Library> libs,string extension) {
        if(libs["streamline"].ready&&DlssCap(adapter,extension)>=rate)return "dlss";
        if(libs["fg"].ready&&rate==2)return "fsr";
        if(libs["xess"].ready&&rate<=(adapter==null?2:adapter.xessMultiplier))return "xess";
        return "mvfg";
    }
    Report CheckSetup(string input,string extension="stock",Dictionary<string,object> options=null) {
        var report=new Report{extension=String.IsNullOrEmpty(extension)?"stock":extension};
        if(adapter!=null)report.budgetGiB=adapter.RefreshBudget();
        bool packageVerified=false;
        try {report.game=GameFiles.Inspect(EffectiveDirectory(),out report.gameOk);}
        catch(Exception ex){report.game="游戏目录检查失败 · "+ex.Message;}
        try {
            if(!IsProcessorFeaturePresent(40)) throw new InvalidDataException("内核需要 CPU 和系统支持 AVX2。");
            CheckPackage();packageVerified=true;
            var libs=Libraries();
            var required=new List<string>{"d3d","bindings"};
            var settings=Values(File.ReadAllText(ConfigPath));
            if(adapter!=null)adapter.ResolveGraphics(settings);
            Func<string,string> read=key=>settings.ContainsKey(key)?settings[key].ToLowerInvariant():"";
            string upscale=read("display.upscaler");
            if(upscale=="fsr" || upscale=="dlss") required.Add(upscale);
            if(upscale=="xess") required.Add("xessSR");
            if(input=="sdl")required.Add("sdl");
            if(Regex.IsMatch(read("frame.generation"),"^[2-6]x$")) {
                int rate=read("frame.generation")[0]-'0';
                string backend=read("frame.generator");
                if(backend=="default")backend=AutomaticGenerator(rate,libs,extension);
                report.generator=backend;
                if(backend=="xess")required.Add("xess");
                if((backend=="fsr"&&rate>2)||(backend=="xess"&&rate>(adapter==null?2:adapter.xessMultiplier))||
                    (backend=="dlss"&&(adapter==null||rate>DlssCap(adapter,extension))))
                    throw new InvalidDataException("当前显卡或帧生成器不支持此倍率，请调整画面设置。");
                if(backend=="fsr")required.Add("fg");
                if(backend=="dlss")required.Add("streamline");
            }
            var missing=required.SelectMany(k=>libs[k].missing).ToList();
            var engine=new FileInfo(Path.Combine(Root,"vodka.exe"));
            if(!engine.Exists || engine.Length==0)missing.Add("vodka.exe");
            if(missing.Count!=0)throw new InvalidDataException("缺少或为空 · "+String.Join("、",missing.Take(4)));
            // Validate the same INI with the actual runtime. Config does not touch the game or last.log.
            Func<string,string> option=key=>options==null?"auto":Read(options,key);
            var config=LaunchCommand(input,option("workers"),option("fsr"),option("prefetch"),
                resolvedGenerator:report.generator,extension:report.extension,gpu:adapter,
                model:options==null?launchSettings.model:Read(options,"consoleModel"));
            if(config.EnvironmentVariables["LARP_MFG_UNLOCKER"]!=null){
                if(adapter==null||!adapter.mfgCompatible)throw new InvalidDataException("MFG 需要 RTX 20 / 30 / 40。");
                VerifyOptional("mfg/",1);
            }
            if(config.EnvironmentVariables["LARP_DLSS_INT8"]!=null){
                if(adapter==null||!adapter.int8Compatible)throw new InvalidDataException("INT8 需要 RTX 20 / 30。");
                VerifyOptional("dlss-int8/",9);
            }
            ApplyDeviceOptions(config,options);
            config.Arguments="config";config.CreateNoWindow=true;
            config.RedirectStandardOutput=true;config.RedirectStandardError=true;
            using(var process=Process.Start(config)) {
                var output=process.StandardOutput.ReadToEndAsync();
                var error=process.StandardError.ReadToEndAsync();
                if(!process.WaitForExit(8000)) {
                    if(!process.HasExited)process.Kill();
                    throw new InvalidDataException("配置解析超时，请重试。");
                }
                if(process.ExitCode!=0 || !output.Result.Contains("Biggoose-2.1-") ||
                    (Choices["display.upscaler"].Contains(upscale) && !output.Result.Contains("LARP_UPSCALER="+upscale)))
                    throw new InvalidDataException("请检查内核版本与配置文件。"+error.Result.Trim().Split('\n').FirstOrDefault());
                var switches=new HashSet<string>(output.Result.Split('\n').Select(line=>line.Trim()),StringComparer.Ordinal);
                foreach(string key in new[]{"LARP_SUBRENDER_WORKERS","LARP_FSR_VERSION","LARP_LAZY_PIPELINES","LARP_WARM_SIBLINGS","LARP_CUT_PSO_PRELOAD"}){
                    var expected=config.EnvironmentVariables[key];
                    if(!String.IsNullOrEmpty(expected)&&!switches.Contains(key+"="+expected))
                        throw new InvalidDataException("启动参数核验失败 · "+key);
                }
                report.reflectionSafe=switches.Contains("LARP_PINGPONG_EXCHANGE=0");
                report.shoreSafe=switches.Contains("LARP_PROMOTE_BINDINGS=0");
                report.serialLighting=switches.Contains("LARP_LIGHTING_SPLIT=0")&&switches.Contains("LARP_P11_SPLIT=0");
            }
            report.runtimeOk=true;
            report.runtime="随包内核、着色器和当前运行组件已就绪";
        } catch(Exception ex){report.runtime=ex.Message;}
        try {
            foreach(var name in new[]{"config","cache","data","logs"}) {
                string dir=Directory.CreateDirectory(Path.Combine(Root,name)).FullName;
                using(var probe=new FileStream(Path.Combine(dir,".check-"+Guid.NewGuid().ToString("N")),FileMode.CreateNew,
                    FileAccess.Write,FileShare.None,4096,FileOptions.DeleteOnClose)) {probe.WriteByte(1);}
            }
            CheckFreeSpace(report, Root, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.SystemDirectory, drive=>new DriveInfo(drive).AvailableFreeSpace);
            report.storageOk=true;
            report.storage="配置、缓存、存档和日志目录均可写入";
        } catch(Exception ex){report.storage="写入检查失败 · "+ex.Message;}
        if(adapter!=null&&adapter.nvidia){
            report.heapOk=false;
            try{
                if(!packageVerified)throw new IOException("请先修复运行组件。");
                report.heapBytes=DriverHeap("",true);
                report.heapOk=HeapSufficient(report.heapBytes);
                if(!report.heapOk)report.heapError="请将 NVIDIA 着色器堆设为至少 1024 MiB。";
            }catch(Exception ex){report.heapError=ex.Message;}
        }
        report.ready=report.gameOk&&report.runtimeOk&&report.storageOk&&report.heapOk;
        report.problem=!report.gameOk?report.game:!report.runtimeOk?report.runtime:!report.storageOk?report.storage:report.heapError;
        RecordIssue("check","generator="+report.generator+" | heapBytes="+report.heapBytes+" "+report.heapError+" | "+(report.ready?"OK":"Failed")+" | "+report.game+" | "+report.runtime+" | "+report.storage+" | free GiB="+report.freeGiB+
            (report.profileFreeGiB>=0?" profile="+report.profileFreeGiB:"")+(report.systemFreeGiB>=0?" system="+report.systemFreeGiB:""));
        return report;
    }
    // DXCache and WebView data can live off the launcher's drive. These
    // readings are advisory, and must not turn a successful write probe red.
    static void CheckFreeSpace(Report report,string root,string profile,string system,Func<string,long> available) {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Func<string,double> free=dir=>{
            try {
                string drive=String.IsNullOrWhiteSpace(dir)?null:Path.GetPathRoot(dir);
                if(String.IsNullOrEmpty(drive)||drive.Length!=3||drive[1]!=':'||!seen.Add(drive))return -1;
                return Math.Floor(available(drive)*10.0/1073741824.0)/10.0;
            } catch(IOException) {} catch(UnauthorizedAccessException) {} catch(ArgumentException) {}
              catch(System.Security.SecurityException) {} catch(NotSupportedException) {}
            return -1;
        };
        report.freeGiB=free(root);
        report.systemFreeGiB=free(system);
        report.profileFreeGiB=free(profile);
    }
    // A session that we minimized is restored on child exit. If the user opens
    // the launcher early, future window placement is theirs again.
    bool autoMinimized;
    void WatchSession(Process game) {
        RunTrace run;
        lock(recentIssues){
            if(latestRun==null)latestRun=new RunTrace();
            run=latestRun;
            run.pid=game.Id;
        }
        game.Exited += (sender,args)=>{
            if(IsDisposed||Disposing||!IsHandleCreated)return;
            try {
                BeginInvoke(new Action(()=>{
                    if(child!=game || IsDisposed)return;
                    lock(recentIssues){
                        run.endMs=new DateTimeOffset(game.ExitTime).ToUnixTimeMilliseconds();
                        run.exitCode="0x"+game.ExitCode.ToString("X8");
                        RecordIssue("exit",run.exitCode+" | run="+run.label);
                    }
                    activity="";
                    if(autoMinimized && WindowState==FormWindowState.Minimized)
                        WindowState=FormWindowState.Normal;
                    autoMinimized=false;
                    if(view!=null && view.CoreWebView2!=null)
                        view.CoreWebView2.PostWebMessageAsJson(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(
                            new {@event="exit",exitCode=run.exitCode,lastRun=run.label,lastHadFg=run.hadFg}));
                }));
            } catch(InvalidOperationException) {}
        };
        game.EnableRaisingEvents=true;
    }
    async void WindowActivity(object sender,EventArgs args) {
        var browser=view;
        if(browser==null||browser.CoreWebView2==null||Disposing)return;
        var core=browser.CoreWebView2;
        try {
            if(WindowState==FormWindowState.Minimized){
                if(child==null||child.HasExited)return;
                browser.Visible=false;
                // A restore can race the asynchronous suspension.
                await core.TrySuspendAsync();
                if(IsDisposed||Disposing||view!=browser||WindowState==FormWindowState.Minimized)return;
            }
            autoMinimized=false;
            if(core.IsSuspended)core.Resume();
            browser.Visible=true;
        } catch(InvalidOperationException) { if(!browser.IsDisposed)browser.Visible=true; }
          catch(System.Runtime.InteropServices.COMException) { if(!browser.IsDisposed)browser.Visible=true; }
    }
    static readonly string GraphicsBackup=Path.Combine(Root,"config","previous-graphics.ini");
    static Dictionary<string,string> PreviousGraphics() {
        if(!File.Exists(GraphicsBackup))return new Dictionary<string,string>();
        var previous=Values(File.ReadAllText(GraphicsBackup));
        return previous.Where(p=>Choices.ContainsKey(p.Key)&&Choices[p.Key].Contains(p.Value))
            .ToDictionary(p=>p.Key,p=>p.Value);
    }
    bool Busy() {
        if(child!=null && !child.HasExited) return true;
        foreach(var p in Process.GetProcessesByName("vodka")) {
            using(p) { try {
                if(String.Equals(p.MainModule.FileName,Path.Combine(Root,"vodka.exe"),StringComparison.OrdinalIgnoreCase)) return true;
            } catch(System.ComponentModel.Win32Exception) {} catch(InvalidOperationException) {} }
        }
        return false;
    }
    internal static ProcessStartInfo LaunchCommand(string input="auto",string workers="auto",string fsr="auto",string prefetch="auto",bool trainer=false,string ghost="0",string overlay="off",string trainerLanguage="",string trainerCorner="",bool trainerReset=false,string language="zh-CN",string resolvedGenerator="",string extension="stock",Adapter gpu=null,string model="series-s") {
        string config=ConfigPath;
        if(!File.Exists(config)) throw new FileNotFoundException("找不到 config/fusion.ini。",config);
        if(String.IsNullOrEmpty(model))model="series-s";
        if(model!="series-s"&&model!="series-x")throw new InvalidDataException("Invalid console model.");
        var cmd=new ProcessStartInfo(Path.Combine(Root,"vodka.exe"),"run --execute --console "+model);
        cmd.WorkingDirectory=Root;cmd.UseShellExecute=false;cmd.CreateNoWindow=true;
        cmd.EnvironmentVariables["BIGGOOSE_BACKGROUND"]="1";
        cmd.EnvironmentVariables["BIGGOOSE_LANGUAGE"]=language=="en"?"en":"zh-CN";
        cmd.EnvironmentVariables["FUSION_CONFIG"]=config;
        if(input=="sdl" || input=="native") {
            if(input=="sdl" && !File.Exists(Path.Combine(Root,"SDL3.dll"))) throw new FileNotFoundException("SDL3.dll 缺失。");
            cmd.EnvironmentVariables["LARP_DUALSENSE"]=input=="sdl"?"auto":"native";
            cmd.EnvironmentVariables["LARP_DS_SDL"]=input=="sdl"?"1":"0";
        } else if(input!="auto" && input!="") throw new InvalidDataException("手柄模式无效。");
        Tuning.Apply(cmd.EnvironmentVariables,workers,fsr,prefetch);
        cmd.EnvironmentVariables["BIGGOOSE_WORLDSMITH"]=trainer?"1":"0";
        foreach(string key in new[]{"LANG","CORNER","KEYS"})cmd.EnvironmentVariables.Remove("BIGGOOSE_TRAINER_"+key);
        if(trainer) {
            if(trainerLanguage=="zh-CN"||trainerLanguage=="en")cmd.EnvironmentVariables["BIGGOOSE_TRAINER_LANG"]=trainerLanguage;
            if(Regex.IsMatch(trainerCorner,"^[0-3]$"))cmd.EnvironmentVariables["BIGGOOSE_TRAINER_CORNER"]=trainerCorner;
            if(trainerReset)cmd.EnvironmentVariables["BIGGOOSE_TRAINER_KEYS"]="reset";
        }
        cmd.EnvironmentVariables["LARP_PRELOAD"]="0";
        var active=Values(File.ReadAllText(config));
        // In a launcher child, an explicit selection in fusion.ini wins over
        // stale shell overrides. Let Fusion translate the preset to a scale.
        string upscale;
        if(active.TryGetValue("display.upscaler",out upscale)&&Choices["display.upscaler"].Contains(upscale)){
            cmd.EnvironmentVariables.Remove("LARP_UPSCALER");
            if(upscale=="xess")cmd.EnvironmentVariables["LARP_XESS_PATH"]=Path.Combine(Root,"xess");
        }
        var fromIni=new Dictionary<string,string>{
            {"display.mode","LARP_UPSCALER_SCALE"},{"display.resolution","LARP_RESOLUTION"},
            {"display.sharpening","LARP_SHARPENING"},{"frame.reflex","LARP_REFLEX"},
            {"frame.base_fps","LARP_FRAME_RATE"},{"memory.texture_detail","LARP_TEXTURE_DETAIL"}
        };
        foreach(var setting in fromIni){
            string option;
            if(active.TryGetValue(setting.Key,out option)&&Choices[setting.Key].Contains(option))
                cmd.EnvironmentVariables.Remove(setting.Value);
        }
        if(gpu!=null&&gpu.ResolveGraphics(active,cmd.EnvironmentVariables))
            active.TryGetValue("display.upscaler",out upscale);
        string provider,rate=null;
        if(upscale=="off"){
            cmd.EnvironmentVariables["LARP_FRAME_GENERATION"]="off";
            cmd.EnvironmentVariables.Remove("LARP_FRAME_GENERATOR");
            cmd.EnvironmentVariables.Remove("LARP_XESS_FG");
        } else if(active.TryGetValue("frame.generation",out rate)&&rate!="default"){
            cmd.EnvironmentVariables["LARP_FRAME_GENERATION"]=rate;
            cmd.EnvironmentVariables.Remove("LARP_XESS_FG");
            active.TryGetValue("frame.generator",out provider);
            if(provider=="default"&&resolvedGenerator!="")provider=resolvedGenerator;
            if(!String.IsNullOrEmpty(provider)&&provider!="default"){
                cmd.EnvironmentVariables["LARP_FRAME_GENERATOR"]=provider;
                if(provider=="xess"&&Regex.IsMatch(rate,"^[234]x$")){
                    cmd.EnvironmentVariables["LARP_XESS_PATH"]=Path.Combine(Root,"xess");
                    cmd.EnvironmentVariables["LARP_XESS_FG"]=rate.Substring(0,1);
                }
            }
        }
        ApplyDlssExtension(cmd,extension,upscale,rate);
        cmd.EnvironmentVariables["LARP_PERF_OVERLAY"]=overlay=="mini"||overlay=="full"?overlay:"off";
        cmd.EnvironmentVariables["LARP_MVFG_GHOST"]=Regex.IsMatch(ghost,"^(25|50|75|100)$")?ghost:"0";
        return cmd;
    }
    void Launch(string input,string workers="auto",string fsr="auto",string prefetch="auto",bool trainer=false,Report report=null,string ghost="0",string overlay="off",string trainerLanguage="",string trainerCorner="",bool trainerReset=false,string language="zh-CN",Dictionary<string,object> req=null,string model="series-s") {
        if(Busy()||changingHeap) throw new InvalidOperationException("游戏已在运行。");
        if(report==null)BeginLaunch(); // The WebView path starts tracking before its asynchronous check.
        if(approvedDirectory==null||approvedDirectory!=SetupKey())throw new InvalidOperationException("请先完成启动核验。");
        var check=report??CheckSetup(input);
        if(!check.ready) throw new InvalidDataException(check.problem);
        var cmd=LaunchCommand(input,workers,fsr,prefetch,trainer,ghost,overlay,trainerLanguage,trainerCorner,trainerReset,language,check.generator,check.extension,adapter,model);
        ApplyDeviceOptions(cmd,req);
        EnsureDefaultBindings();
        lock(recentIssues){
            latestRun.Bind(cmd);
        }
        if(child!=null) child.Dispose();
        transfer.PauseScan();
        child=Process.Start(cmd); activity="游戏运行中";WatchSession(child);
        RecordIssue("launch","Started | run="+latestRun.label+" | console="+model+" | generator="+check.generator+" | language="+language+" | workers="+workers+" | input="+input+" | fsr="+fsr+" | prefetch="+prefetch+" | overlay="+overlay+" | ghost="+ghost+" | trainer="+trainer);
    }
    void Save(Dictionary<string,object> req,bool pickedDirectory=false) {
        string path=ConfigPath;
        byte[] original=File.ReadAllBytes(path);
        if(Fingerprint(original)!=Read(req,"revision")) throw new IOException("配置已在窗口外修改。请刷新配置后重试。");
        var change=req["changes"] as Dictionary<string,object>;
        if(change==null || change.Count==0) throw new InvalidDataException("没有待保存的设置。");
        foreach(var pair in change) {
            if(pickedDirectory && pair.Key=="paths.game_dir") continue;
            if(!Choices.ContainsKey(pair.Key) || !Choices[pair.Key].Contains(pair.Value as string)) throw new InvalidDataException("画面选项无效。");
            if(adapter!=null&&adapter.dlssUnavailable&&(pair.Key=="display.upscaler"||pair.Key=="frame.generator")&&(string)pair.Value=="dlss")
                throw new InvalidDataException("当前显卡不支持 DLSS。");
        }
        if(!pickedDirectory && change.ContainsKey("display.upscaler") && (string)change["display.upscaler"]=="off")
            change["frame.generation"]="off";
        var seen=new HashSet<string>();
        var text=Visit(Encoding.UTF8.GetString(original).TrimStart('\uFEFF'),(key,m)=>{
            if(!change.ContainsKey(key)) return m.Value;
            seen.Add(key);return m.Groups[1].Value+(string)change[key]+m.Groups[4].Value;
        });
        if(seen.Count!=change.Count) throw new InvalidDataException("配置缺少相应字段，请用文本编辑器补充。");
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            bool bom=original.Length>=3 && original[0]==239 && original[1]==187 && original[2]==191;
            File.WriteAllText(temp,text,new UTF8Encoding(bom));
            if(Fingerprint(File.ReadAllBytes(path))!=Read(req,"revision")) throw new IOException("保存前配置发生变化，请刷新后重试。");
            File.Replace(temp,path,pickedDirectory?null:GraphicsBackup);
        } finally {if(File.Exists(temp)) File.Delete(temp);}
    }
    // Never accept a path, command line or URL from the browser. Leave the
    // WebView callback before asking the STA shell to activate another app.
    Action<ProcessStartInfo> openExternal = info=>{
        using(var launched=Process.Start(info)){}
    };
    // Use the user's HTTPS handler. A successful dispatch is not proof that
    // the browser showed a tab, so also return the allowlisted URL for copying.
    static async Task<bool> LaunchBrowser(Uri uri){
        return await Windows.System.Launcher.LaunchUriAsync(uri);
    }
    Func<Uri,Task<bool>> openBrowser=LaunchBrowser;
    void OpenConfig(){
        openExternal(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"notepad.exe"),"\""+ConfigPath+"\""){UseShellExecute=false});
    }
    async Task<object> OpenExternal(string op,string key){
        string target=null;
        bool link=op=="link";
        if(link){
            if(!Links.TryGetValue(key,out target))throw new InvalidDataException("链接不可用。");
        }else{
            switch(op){
                case "logFolder":target=Path.Combine(Root,"logs");break;
                case "backups":target=Path.Combine(Root,"migration-backups");break;
                case "modsFolder":target=ModsDir();break;
                default:throw new InvalidOperationException("未知操作。");
            }
        }
        await Task.Yield();
        if(IsDisposed||Disposing)return null;
        string stage="directory";
        try{
            if(!link&&!Directory.Exists(target))Directory.CreateDirectory(target);
            stage=link?"browser":"explorer";
            if(link){
                var uri=new Uri(target,UriKind.Absolute);
                if(uri.Scheme!=Uri.UriSchemeHttps)throw new InvalidDataException("链接不可用。");
                if(!await openBrowser(uri)){
                    RecordIssue(op,"browser | "+key+" | not activated");
                    return new {opened=false,target=target,code="HTTPS"};
                }
            }else{
                var shell=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                openExternal(new ProcessStartInfo(Path.Combine(shell,"explorer.exe"),"\""+target+"\""){UseShellExecute=false,WorkingDirectory=shell});
            }
            return new {opened=true,target=target};
        }catch(Exception ex){
            var win32=ex as System.ComponentModel.Win32Exception;
            string code=win32==null?"0x"+ex.HResult.ToString("X8"):"Win32 "+win32.NativeErrorCode;
            RecordIssue(op,stage+(link?" | "+key:"")+" | "+code+" | "+ex.GetType().Name);
            return new {opened=false,target=target,code=code};
        }
    }
    async void Receive(object sender,CoreWebView2WebMessageReceivedEventArgs e) {
        if(!Home.Equals(new Uri(e.Source))) return;
        string ticket="",op="";
        try {
            var req=json.Deserialize<Dictionary<string,object>>(e.WebMessageAsJson);
            ticket=Read(req,"ticket");op=Read(req,"op");
            object data=null;
            switch(op) {
                case "open":
                    ++checkSerial;checkedRevision=null;
                    string remembered=Read(req,"remembered");
                    approvedDirectory=remembered==SetupKey()?remembered:null;
                    if(approvedDirectory!=null&&adapter!=null&&adapter.nvidia){
                        try{if(!HeapSufficient(await Task.Run(()=>DriverHeap(""))))approvedDirectory=null;}
                        catch(Exception ex){RecordIssue("heap",ex.Message);approvedDirectory=null;}
                    }
                    data=State();break;
                case "finishSetup":ConfirmSetup(Read(req,"revision"),Read(req,"input"));break;
                case "state":data=State();break;
                case "saveLaunch":
                    launchSettings.Save(Read(req,"consoleModel"),Read(req,"trainer")=="on");
                    break;
                case "previousGraphics":data=PreviousGraphics();break;
                case "collapse":
                    if(child!=null && !child.HasExited){autoMinimized=true;WindowState=FormWindowState.Minimized;}
                    break;
                case "launch":
                    if(approvedDirectory==null||approvedDirectory!=SetupKey())throw new InvalidOperationException("请先完成启动核验。");
                    if(preparing||copying||Busy()) throw new InvalidOperationException("已有启动任务。");
                    BeginLaunch();
                    ++cacheRequest;
                    preparing=true;
                    try {
                        string input=Read(req,"input");
                        string revision=Fingerprint(File.ReadAllBytes(ConfigPath));
                        string selectedExtension=Read(req,"extension");
                        var report=await Task.Run(()=>CheckSetup(input,selectedExtension,req));
                        if(IsDisposed||Disposing)return;
                        if(revision!=Fingerprint(File.ReadAllBytes(ConfigPath))) throw new InvalidDataException("核验期间配置有变动，请重新启动。");
                        Launch(input,Read(req,"workers"),Read(req,"fsr"),Read(req,"prefetch"),Read(req,"trainer")=="on",report,Read(req,"ghost"),Read(req,"overlay"),Read(req,"trainerLanguage"),Read(req,"trainerCorner"),Read(req,"trainerKeys")=="reset",Read(req,"language"),req,Read(req,"consoleModel"));
                        data=State();
                    } finally {preparing=false;}
                    break;
                case "save":if(copying)throw new IOException("正在复制数据。"); Save(req);data=State();break;
                case "advanced":data=ReadAdvanced();break;
                case "saveAdvanced":data=SaveAdvanced(req);break;
                case "check":data=await InspectSetup(Read(req,"input"),Read(req,"extension"),req);break;
                case "heap":
                    if(adapter==null||!adapter.nvidia||!IsProcessorFeaturePresent(40))throw new IOException("NVIDIA profile unavailable.");
                    string mb=Read(req,"mb");
                    if(changingHeap||preparing||copying||(mb!=""&&Busy()))throw new IOException("请先退出游戏。");
                    if(mb!="" && mb!="1024" && mb!="2048")throw new InvalidDataException("Invalid shader heap size.");
                    if(mb!=""){++checkSerial;checkedRevision=null;}
                    changingHeap=true;
                    try {data=await Task.Run(()=>DriverHeap(mb));}
                    catch(System.ComponentModel.Win32Exception ex){if(ex.NativeErrorCode!=1223)throw;}
                    finally {changingHeap=false;}
                    break;
                case "directory":
                    if(copying)throw new IOException("正在复制数据。");
                    if(Environment.GetEnvironmentVariable("LARP_GAME_DIR")!=null) throw new InvalidOperationException("游戏目录由环境变量 LARP_GAME_DIR 指定。");
                    using(var dialog=new FolderBrowserDialog {Description=Read(req,"language")=="en"?"Choose the folder containing game_scarlett_master.exe":"选择包含 game_scarlett_master.exe 的目录",ShowNewFolderButton=false,SelectedPath=EffectiveDirectory()}) {
                        if(dialog.ShowDialog(this)==DialogResult.OK) {
                            if(!GameFiles.HasExe(dialog.SelectedPath)) throw new InvalidDataException("所选目录缺少非空的游戏主程序。");
                            if(dialog.SelectedPath.IndexOfAny(new[]{';','#'})>=0) throw new InvalidDataException("当前 INI 不支持目录名包含 ; 或 #。");
                            req["changes"]=new Dictionary<string,object>{{"paths.game_dir",dialog.SelectedPath}};
                            Save(req,true);
                            if(approvedDirectory!=SetupKey())approvedDirectory=null;
                        }
                    }
                    data=State();break;
                case "minimize":WindowState=FormWindowState.Minimized;break;
                case "close":BeginInvoke(new Action(Close));break;
                case "drag":BeginInvoke(new Action(BeginDrag));break;
                case "bindings":data=Bindings();break;
                case "saveBindings":data=SaveBindings(req);break;
                case "link":case "logFolder":case "modsFolder":case "backups":
                    data=await OpenExternal(op,Read(req,"name"));break;
                case "cancelUsage":++cacheRequest;break;
                case "cacheUsage":{
                    string location=Read(req,"id");
                    if(copying||preparing||(location!=""&&searching))throw new InvalidOperationException("缓存正在更新。");
                    int request=++cacheRequest;
                    var measure=transfer.PrepareCacheUsage(location,()=>request!=cacheRequest);
                    data=await Task.Run(measure);break;
                }
                case "scanProgress":data=transfer.Progress();break;
                case "scan":case "browse":
                    // Discovery is read-only. The separate import action still requires an idle game.
                    if(preparing)throw new InvalidOperationException("正在启动，请稍后查找数据。");
                    // A WebView reload must not schedule another full-disk walk.
                    if(op=="scan" && sourceSearch!=null && searchGame==EffectiveDirectory()) {
                        data=await sourceSearch;
                        break;
                    }
                    if(searching||copying)throw new InvalidOperationException("正在查找或复制，请稍候。");
                    ++cacheRequest;searching=true;
                    try{
                        string selected=null;
                        if(op=="browse"){
                            using(var dialog=new FolderBrowserDialog{Description=Read(req,"language")=="en"?"Select a previous installation, pipeline or save folder":"选择旧版目录、管线目录或存档目录",ShowNewFolderButton=false}){
                                if(dialog.ShowDialog(this)!=DialogResult.OK)break;
                                selected=dialog.SelectedPath;
                            }
                        }
                        string title=GameFiles.Title(EffectiveDirectory());
                        string scanGame=EffectiveDirectory();
                        if(op=="scan"){
                            searchGame=scanGame;
                            sourceSearch=ScanForSetup(scanGame,title);
                            data=await sourceSearch;
                        }else data=await Task.Run(()=>transfer.Scan(title,selected,scanGame));
                    }finally{searching=false;sourceSearch=null;searchGame=null;}
                    break;
                case "import":
                    if(searching||copying||preparing||Busy())throw new InvalidOperationException("请等待查找完成并退出游戏。");
                    ++cacheRequest;copying=true;
                    try{
                        string id=Read(req,"id"),active=GameFiles.Title(EffectiveDirectory());
                        data=await Task.Run(()=>transfer.Import(id,active));
                    }finally{copying=false;}
                    break;
                case "mods":data=ListMods();break;
                case "toggleMod":ToggleMod(Read(req,"name"));break;
                case "liveLog":
                    string nextLog=Read(req,"cursor");
                    data=await Task.Run(()=>ReadLiveLog(nextLog));break;
                case "copyDiagnostic":
                    bool englishLog=Read(req,"language")=="en";
                    string summary=await Task.Run(()=>BuildRuntimeLog(englishLog));
                    if(!IsDisposed&&!Disposing)Clipboard.SetText(summary,TextDataFormat.UnicodeText);
                    data=true;break;
                case "logCopy":
                    string excerpt=Read(req,"text");
                    if(excerpt.Length==0||excerpt.Length>900000)throw new InvalidDataException("Invalid selection.");
                    Clipboard.SetText(excerpt,TextDataFormat.UnicodeText);data=true;break;
                case "stats":data=await Task.Run(()=>RunStats(Read(req,"stamp")));break;
                case "exportLog":data=ExportRuntimeLog(Read(req,"language")=="en");break;
                case "edit":OpenConfig();break;
                default:throw new InvalidOperationException("未知操作。");
            }
            if(!IsDisposed && !Disposing) view.CoreWebView2.PostWebMessageAsJson(json.Serialize(new {ticket=ticket,ok=true,data=data}));
        } catch(Exception ex) {
            RecordIssue(op,ex.Message);
            if(!IsDisposed && !Disposing) view.CoreWebView2.PostWebMessageAsJson(json.Serialize(new {ticket=ticket,ok=false,error=ex.Message}));
        }
    }
}
