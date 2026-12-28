using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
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
[assembly: System.Reflection.AssemblyVersion("2.5.2.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.5.2.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("2.5.2")]

// Install the resolver before the CLR compiles any code that touches the browser.
// Normal installations use launcher/ via the EXE config. A renamed executable
// can lose that probing path even when all the files are present.
internal static class LauncherEntry {
    [STAThread]
    static void Main() {
        InstallBrowserFallback();
        Launcher.RunDesktop();
    }

    internal static void InstallBrowserFallback() {
        AppDomain.CurrentDomain.AssemblyResolve += ResolveBrowser;
    }

    static readonly Lazy<Assembly> Forms = new Lazy<Assembly>(()=>Embedded("Microsoft.Web.WebView2.WinForms"));
    static readonly Lazy<Assembly> Core = new Lazy<Assembly>(()=>Embedded("Microsoft.Web.WebView2.Core"));
    static Assembly Embedded(string name) {
        using(var source=typeof(LauncherEntry).Assembly.GetManifestResourceStream(name+".dll")){
            if(source==null)return null;
            using(var stream=new MemoryStream()){
                source.CopyTo(stream);
                return Assembly.Load(stream.ToArray());
            }
        }
    }
    internal static Assembly ResolveBrowser(object sender,ResolveEventArgs args) {
        // Exact build references only. Do not probe the current directory or
        // substitute a browser assembly for another version or signing token.
        foreach(var reference in typeof(LauncherEntry).Assembly.GetReferencedAssemblies()){
            if(!String.Equals(reference.FullName,args.Name,StringComparison.OrdinalIgnoreCase))continue;
            if(reference.Name=="Microsoft.Web.WebView2.WinForms")return Forms.Value;
            if(reference.Name=="Microsoft.Web.WebView2.Core")return Core.Value;
        }
        return null;
    }
}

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
        {"frame.generator", new[]{"default","fsr","dlss","mvfg","xess","goosefg"}},
        {"frame.generation", new[]{"default","off","2x","3x","4x","5x","6x"}},
        {"perf.quad_variant_wait", new[]{"off","on"}},
        {"display.upscaler", new[]{"dlss","fsr","xess","off"}},
        {"display.sharpening", new[]{"0","0.1","0.2","0.3","0.4","0.5","0.6","0.7","0.8","0.9","1"}},
        {"display.mode", new[]{"native","ultra quality","quality","balanced","performance","ultra performance"}},
        {"display.resolution", new[]{"1280x720","1280x800","1664x936","1680x1050","1920x1080","1920x1200","2560x1080","2560x1440","2560x1600","3440x1440","3840x1600","3840x2160","3840x2400","5120x1440","5120x2160"}}
    };
    static readonly Regex Setting = new Regex(@"^(\s*([\w]+)\s*=\s*)([^;#\r\n]*?)([ \t]*(?:[;#].*)?)$");
    WebView2 view;
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly Adapter adapter = Adapter.Probe();
    readonly SystemInfo systemInfo=new SystemInfo();
    Process child;
    string activity = "";
    bool preparing;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static void RunDesktop() {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using (var mutex = new System.Threading.Mutex(true, @"Local\FusionLauncher-" + InstallId, out first)) {
            if (first) {
                if(!BeginUpdateSession())return;
                // An unattended update probe must never wait on a modal dialog.
                if(probeId==null && !CheckOverlay(null))return;
                Application.Run(new Launcher());
            }
            else MessageBox.Show("启动器窗口已打开。","Biggoose 2.5.2");
        }
    }
    static bool overlayAccepted;
    static bool GamePlusRunning() {
        try {
            int session;
            using(var self=Process.GetCurrentProcess())session=self.SessionId;
            foreach(var name in new[]{"GamePP","GPPPlatform"}) {
                bool found=false;
                foreach(var process in Process.GetProcessesByName(name)) {
                    using(process) {
                        try { if(process.SessionId==session)found=true; }
                        catch(InvalidOperationException){} // exited during enumeration
                        catch(System.ComponentModel.Win32Exception){}
                    }
                }
                if(found)return true;
            }
        }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        return false;
    }
    // Run before the Launcher constructor probes DXGI or creates a browser.
    static bool CheckOverlay(Launcher owner) {
        if(overlayAccepted||!GamePlusRunning())return true;
        bool en=(owner==null?ReadLaunchSettings():owner.launchSettings).language=="en";
        using(var dialog=new Form()){
            dialog.Text=en?"BigGoose · Game++ detected":"BigGoose · 检测到游戏加加";
            dialog.StartPosition=owner==null?FormStartPosition.CenterScreen:FormStartPosition.CenterParent;
            dialog.FormBorderStyle=FormBorderStyle.FixedDialog;
            dialog.MaximizeBox=dialog.MinimizeBox=false;
            dialog.AutoScaleMode=AutoScaleMode.Dpi;
            dialog.AutoScaleDimensions=new SizeF(96,96);
            dialog.ClientSize=new Size(490,190);
            dialog.Font=SystemFonts.MessageBoxFont;
            var message=new Label{Left=20,Top=18,Width=450,Height=115,Text=en?
                "The Game++ overlay (GPP64.dll) can freeze or crash BigGoose.\r\n\r\nExit Game++ from the system tray. BigGoose will continue automatically. Closing its window may leave it running.":
                "游戏加加的监控组件（GPP64.dll）可能导致启动器卡死或闪退。\r\n\r\n请右键点击任务栏托盘中的游戏加加图标，选择退出。只关窗口可能仍会在后台运行。退出后将自动继续。"};
            var skip=new Button{Left=184,Top=141,Width=160,Height=34,Text=en?"Continue anyway":"仍然启动（仅本次）",DialogResult=DialogResult.Ignore};
            var cancel=new Button{Left=354,Top=141,Width=114,Height=34,Text=en?"Cancel":"取消",DialogResult=DialogResult.Cancel};
            dialog.Controls.AddRange(new Control[]{message,skip,cancel});
            dialog.CancelButton=cancel;
            dialog.ActiveControl=cancel;
            using(var poll=new Timer{Interval=1000}){
                poll.Tick+=(s,e)=>{if(!GamePlusRunning())dialog.DialogResult=DialogResult.OK;};
                poll.Start();
                var result=dialog.ShowDialog(owner);
                overlayAccepted=result==DialogResult.Ignore;
                return overlayAccepted||result==DialogResult.OK;
            }
        }
    }
    public Launcher() {
        DownloadRegion.Mode=launchSettings.downloadRoute;
        Text = "Biggoose 2.5.2";
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor = Color.FromArgb(13,18,29);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.None;
        MaximizeBox=false;
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize=new Size(Math.Min(1200,area.Width-30),Math.Min(798,area.Height-28));
        FormClosing+=(s,e)=>{
            ++cacheRequest;
            if(addonJob!=null){e.Cancel=true;closeAfterAddon=true;addonJob.Cancel();return;}
            if(copying){e.Cancel=true;MessageBox.Show(this,"正在写入数据，完成后可关闭。","Biggoose");}
        };
        Shown += Init;
        if(probeId!=null)Enabled=false;
        FormClosed+=(s,e)=>{
            DropPreview();
            if(checkUpdate!=null)checkUpdate.Cancel();
            if(download!=null)download.Cancel();
        };
    }
    async Task OpenView(string data) {
        var env = await CoreWebView2Environment.CreateAsync(null,data);
        if(IsDisposed || Disposing) return;
        view = new WebView2 { Dock = DockStyle.Fill };
        Controls.Add(view);
        await view.EnsureCoreWebView2Async(env);
    }
    async void Init(object sender, EventArgs e) {
        // Keep this event handler free of WebView types. Dependency binding can
        // fail while compiling an async state machine, before its first try.
        try {
            foreach(string file in new[]{"WebView2Loader.dll","launcher/index.html","launcher/app.js"}){
                var info=new FileInfo(Path.Combine(Root,file));
                if(!info.Exists||info.Length==0)throw new FileNotFoundException("Missing or empty launcher file: "+file,file);
            }
            await InitBrowser();
        } catch(Exception ex) {
            if(IsDisposed || Disposing) return;
            if(probeId!=null){Close();return;}
            ShowBasicLauncher(ex);
        }
    }
    async Task InitBrowser() {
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
            Resize += WindowActivity;
        } catch {
            if(view!=null) { view.Dispose(); view=null; }
            throw;
        }
    }
    NativeDesk basic;
    void ShowBasicLauncher(Exception failure) {
        RecordIssue("WebView2",failure.Message+" (0x"+failure.HResult.ToString("X8")+")");
        FormBorderStyle=FormBorderStyle.Sizable;
        var bounds=Screen.FromControl(this).WorkingArea;
        using(var graphics=CreateGraphics()){
            float scale=graphics.DpiX/96f;
            MinimumSize=new Size(Math.Min(bounds.Width,420),Math.Min(bounds.Height,340));
            ClientSize=new Size(Math.Min(bounds.Width-24,(int)(810*scale)),Math.Min(bounds.Height-64,(int)(460*scale)));
        }
        CenterToScreen();
        basic=new NativeDesk(this,failure);
        Controls.Add(basic);
        basic.BeginChecks();
    }
    // The fallback is a view over the same INI, profile, driver and setup gates.
    // It never reads browser storage or enables third-party extensions.
    sealed class NativeDesk : FlowLayoutPanel {
        readonly Launcher host;
        readonly List<Action> translate=new List<Action>();
        readonly ComboBox model=new ComboBox(),fps=new ComboBox(),sr=new ComboBox(),rate=new ComboBox();
        readonly CheckBox trainer=new CheckBox();
        readonly Label status=new Label {AutoSize=true},game=new Label {AutoSize=true};
        readonly Button browse,check,play,heap,share;
        readonly FlowLayoutPanel options;
        readonly ToolTip directoryTip=new ToolTip();
        string revision,noticeEn="",noticeZh="",generator="";
        bool filling,waiting,running,verified;
        bool English {get{return host.launchSettings.language=="en";}}
        string L(string en,string zh){return English?en:zh;}
        void Bind(Control control,string en,string zh){
            translate.Add(()=>control.Text=L(en,zh));
        }
        FlowLayoutPanel Row(){
            var row=new FlowLayoutPanel {AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=new Padding(0,4,0,4)};
            Controls.Add(row);return row;
        }
        Button ActionButton(FlowLayoutPanel row,string id,string en,string zh){
            var b=new Button {Name=id,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlatStyle=FlatStyle.Flat,
                Padding=new Padding(9,4,9,4),BackColor=Color.FromArgb(37,53,80),ForeColor=Color.WhiteSmoke};
            b.FlatAppearance.BorderColor=Color.FromArgb(64,91,128);
            Bind(b,en,zh);row.Controls.Add(b);return b;
        }
        void Picker(ComboBox box,string id,string en,string zh){
            var cell=new FlowLayoutPanel {FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,
                AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(8),BackColor=Color.FromArgb(26,35,53)};
            var label=new Label {AutoSize=true,ForeColor=Color.LightSteelBlue};
            Bind(label,en,zh);translate.Add(()=>box.AccessibleName=label.Text);
            box.Name=id;box.Width=Font.Height*8;box.DropDownStyle=ComboBoxStyle.DropDownList;
            box.FlatStyle=FlatStyle.Flat;box.ForeColor=ForeColor;box.BackColor=Color.FromArgb(40,57,84);
            cell.Controls.Add(label);cell.Controls.Add(box);options.Controls.Add(cell);
        }
        void FitRows(){
            int width=Math.Max(160,ClientSize.Width-Padding.Horizontal-SystemInformation.VerticalScrollBarWidth-8);
            foreach(Control row in Controls)row.MaximumSize=new Size(width,0);
        }
        internal NativeDesk(Launcher owner,Exception failure){
            host=owner;
            Dock=DockStyle.Fill;FlowDirection=FlowDirection.TopDown;WrapContents=false;AutoScroll=true;
            ForeColor=Color.WhiteSmoke;Font=new Font("Segoe UI",10f);Padding=new Padding(Font.Height);
            var header=Row();
            var name=new Label {AutoSize=true,Text="Biggoose  2.5.2",Font=new Font(Font.FontFamily,14f,FontStyle.Bold),ForeColor=Color.LightSkyBlue,Margin=new Padding(3,6,16,2)};
            header.Controls.Add(name);
            var language=ActionButton(header,"language","简体中文","English");
            var cause=new Label {AutoSize=true,ForeColor=Color.LightSteelBlue};
            string code=" · WebView2  0x"+failure.HResult.ToString("X8");
            if(failure.GetType().Name=="WebView2RuntimeNotFoundException")
                Bind(cause,"Basic mode · Install or repair Microsoft Edge WebView2 Runtime."+code,
                     "简易模式 · 请安装或修复 Microsoft Edge WebView2 运行时。"+code);
            else if(failure is FileNotFoundException || failure is DllNotFoundException)
                Bind(cause,"Basic mode · Missing UI files. Extract the full package and keep the launcher folder."+code,
                     "简易模式 · 界面组件缺失，请完整解压安装包，保留 launcher 子目录。"+code);
            else Bind(cause,"Basic mode · Web interface unavailable"+code,"简易模式 · 网页界面未能加载"+code);
            Controls.Add(cause);
            var folder=Row();
            browse=ActionButton(folder,"directory","Choose game folder","选择游戏目录");
            game.Margin=new Padding(5,10,3,4);game.ForeColor=Color.LightSteelBlue;game.UseMnemonic=false;
            folder.Controls.Add(game);
            Disposed+=(s,e)=>directoryTip.Dispose();
            options=Row();
            Picker(model,"model","Console","主机机型");
            Picker(fps,"fps","Base FPS cap","基础帧率上限");
            Picker(sr,"sr","Upscaling","超分方式");
            Picker(rate,"rate","Frame generation","帧生成倍率");
            model.Items.AddRange(new[]{"Series S","Series X"});
            var preference=Row();
            trainer.AutoSize=true;trainer.Name="trainer";Bind(trainer,"WorldSmith · Single player","WorldSmith · 单人模组");
            preference.Controls.Add(trainer);
            var hint=new Label {AutoSize=true,ForeColor=Color.LightSteelBlue,Margin=new Padding(13,4,0,0)};
            Bind(hint,"Changes save automatically","选择后自动保存");preference.Controls.Add(hint);
            var tools=Row();
            var config=ActionButton(tools,"config","Open INI","打开 INI");
            share=ActionButton(tools,"share","Export graphics","导出画面");
            var log=ActionButton(tools,"log","Export log","导出运行日志");
            var footer=Row();
            check=ActionButton(footer,"check","Refresh and check","刷新并核验");
            heap=ActionButton(footer,"heap","Set 1024 MiB (admin)","设为 1024 MiB（需管理员权限）");
            heap.Visible=false;
            play=ActionButton(footer,"play","Play","启动游戏");
            play.BackColor=Color.FromArgb(255,185,142);play.ForeColor=Color.FromArgb(37,25,32);
            play.FlatAppearance.BorderSize=0;play.Enabled=false;
            status.Margin=new Padding(4,8,0,6);status.Name="status";Controls.Add(status);
            Resize+=(sender,e)=>FitRows();
            language.Click+=(sender,e)=>{
                try{
                    var p=host.launchSettings;
                    p.Save(p.model,p.trainer,English?"zh-CN":"en");
                    RefreshLabels();
                }catch(Exception ex){Failure(ex);}
            };
            config.Click+=(s,e)=>{try{host.OpenConfig();}catch(Exception ex){Failure(ex);}};
            log.Click+=(s,e)=>{try{host.ExportRuntimeLog(English);}catch(Exception ex){Failure(ex);}};
            share.Click+=(s,e)=>{try{host.ShareGraphics(true,English);}catch(Exception ex){Failure(ex);}};
            browse.Click+=async(s,e)=>{
                try{if(host.PickGameDirectory(revision,English))await Verify(false);}
                catch(Exception ex){Failure(ex);}
            };
            model.SelectedIndexChanged+=Changed;trainer.CheckedChanged+=Changed;
            fps.SelectedIndexChanged+=Changed;sr.SelectedIndexChanged+=Changed;rate.SelectedIndexChanged+=Changed;
            check.Click+=async(s,e)=>await Verify(false);
            play.Click+=async(s,e)=>await Verify(true);
            heap.Click+=async(s,e)=>{
                if(waiting||running||host.Busy()||host.adapter==null||!host.adapter.nvidia||!IsProcessorFeaturePresent(40))return;
                SetWaiting(true);host.changingHeap=true;
                Say("Checking the NVIDIA driver profile…","正在核对 NVIDIA 驱动设置…");
                try{await Task.Run(()=>{if(!HeapSufficient(DriverHeap("")))DriverHeap("1024");});}
                catch(Exception ex){Failure(ex);return;}
                finally{host.changingHeap=false;if(!IsDisposed)SetWaiting(false);}
                if(!IsDisposed)await Verify(false);
            };
            RefreshLabels();
        }
        void RefreshLabels(){
            foreach(var action in translate)action();
            if(rate.Tag!=null){
                filling=true;
                try{
                    int index=rate.SelectedIndex;
                    string[] keys=(string[])rate.Tag;
                    for(int i=0;i<keys.Length;i++)rate.Items[i]=RateCaption(keys[i]);
                    rate.SelectedIndex=index;
                }finally{filling=false;}
            }
            status.Text=L(noticeEn,noticeZh);FitRows();
        }
        string RateCaption(string v){
            if(v=="off")return L("Off","关闭");
            if(v=="default")return L("Game default","沿用游戏");
            string label=generator=="default"?L("Auto","自动"):generator=="goosefg"?"GooseFG":generator=="xess"?"XeSS":generator.ToUpperInvariant();
            return label+"  "+v.Replace('x','×');
        }
        void Say(string en,string zh,bool error=false){
            noticeEn=en;noticeZh=zh;
            status.ForeColor=error?Color.LightSalmon:Color.Aquamarine;status.Text=L(en,zh);
        }
        void Failure(Exception ex){
            if(IsDisposed)return;
            host.RecordIssue("native",ex.Message);verified=false;play.Enabled=false;
            Say("Action failed. Refresh and retry, or export the log. (0x"+ex.HResult.ToString("X8")+")",
                "操作失败，请刷新后重试或导出日志。"+ex.Message,true);
        }
        void SetWaiting(bool busy){
            waiting=busy;
            bool idle=!busy&&!running;
            options.Enabled=trainer.Enabled=share.Enabled=idle&&revision!=null;
            browse.Enabled=idle&&revision!=null&&Environment.GetEnvironmentVariable("LARP_GAME_DIR")==null;
            check.Enabled=heap.Enabled=idle;
            play.Enabled=idle&&verified;
        }
        static void SelectValue(ComboBox box,IEnumerable<string> choices,string selected,Func<string,string> caption){
            var keys=choices.ToArray();box.Tag=keys;
            box.Items.Clear();box.Items.AddRange(keys.Select(caption).ToArray());box.SelectedIndex=Array.IndexOf(keys,selected);
        }
        void LoadSettings(){
            revision=null;filling=true;
            try{
                var bytes=File.ReadAllBytes(ConfigPath);
                var values=GraphicsValues(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
                if(host.adapter!=null)host.adapter.ResolveGraphics(values);
                Func<string,string> get=key=>values.ContainsKey(key)?values[key]:"";
                // Long installation paths can occupy the entire small window.
                // Keep them available on hover, never in the summary or a screenshot.
                string dir=EffectiveDirectory();
                browse.Visible=Environment.GetEnvironmentVariable("LARP_GAME_DIR")==null;
                game.Text=(browse.Visible?"":"LARP_GAME_DIR   ·   ")+(GameFiles.HasExe(dir)?"":"…  ")+"game_scarlett_master.exe";
                directoryTip.SetToolTip(game,dir);
                model.SelectedIndex=host.launchSettings.model=="series-x"?1:0;trainer.Checked=host.launchSettings.trainer;
                SelectValue(fps,Choices["frame.base_fps"],get("frame.base_fps"),v=>v+" FPS");
                var srKeys=Choices["display.upscaler"].Where(v=>v!="dlss"||host.adapter==null||!host.adapter.dlssUnavailable);
                SelectValue(sr,srKeys,get("display.upscaler"),v=>v=="xess"?"XeSS":v=="off"?"TAAU":v.ToUpperInvariant());
                string gen=get("frame.generator"),limit=get("frame.generation");
                int cap=gen=="goosefg"||gen=="fsr"?2:gen=="dlss"?DlssCap(host.adapter,"stock"):
                    gen=="xess"?(host.adapter==null?2:host.adapter.xessMultiplier):6;
                var rates=Choices["frame.generation"].Where(v=>v=="off"||v==limit||v=="default"&&gen=="default"||v.EndsWith("x")&&v[0]-'0'<=cap);
                generator=gen;
                SelectValue(rate,rates,limit,RateCaption);
                rate.Enabled=get("display.upscaler")!="off";
                revision=Fingerprint(bytes);
            }finally{filling=false;}
        }
        async void Changed(object sender,EventArgs e){
            if(filling||waiting||running)return;
            try{
                if(sender==model||sender==trainer)host.launchSettings.Save(model.SelectedIndex==1?"series-x":"series-s",trainer.Checked);
                else {
                    var box=(ComboBox)sender;
                    string key=box==fps?"frame.base_fps":box==sr?"display.upscaler":"frame.generation";
                    string value=((string[])box.Tag)[box.SelectedIndex];
                    host.Save(new Dictionary<string,object>{{"revision",revision},{"changes",new Dictionary<string,object>{{key,value}}}});
                }
                await Verify(false);
            }catch(Exception ex){try{LoadSettings();}catch{}Failure(ex);}
        }
        internal async void BeginChecks(){await Verify(false);}
        internal void SessionEnded(){running=false;BeginChecks();}
        async Task Verify(bool launch){
            if(waiting||running||IsDisposed||launch&&!verified)return;
            verified=false;host.approvedDirectory=null;SetWaiting(true);
            try{
                if(host.Busy())throw new IOException("请先退出游戏。");
                string displayed=revision;
                LoadSettings();
                if(launch&&revision!=displayed)throw new IOException("配置已更改，请重新核验。");
                Say("1 / 2   Checking files, runtime and storage…","1 / 2   正在核验游戏文件、运行组件和存储…");
                var report=await host.InspectSetup("auto");
                if(IsDisposed)return;
                heap.Visible=!report.heapOk&&report.heapBytes>=0;
                if(!report.ready){
                    string reason=!report.gameOk?"Choose the folder containing game_scarlett_master.exe and all game files.":
                        !report.runtimeOk?"Check the installation, graphics options and INI. Export a log for details.":
                        !report.storageOk?"The settings, cache, saves and log folders must be writable.":
                        "NVIDIA shader heap requires at least 1024 MiB. Check your driver or set it as administrator.";
                    Say(reason,report.problem,true);return;
                }
                if(host.checkedRevision!=revision)throw new IOException("配置已更改，请重新核验。");
                string folder=EffectiveDirectory();
                if(host.scannedDirectory!=folder){
                    Say("2 / 2   Looking for saves and pipeline caches…","2 / 2   正在查找存档和管线缓存…");
                    await host.ScanForSetup(folder,GameFiles.Title(folder));
                    if(IsDisposed)return;
                }
                host.ConfirmSetup(revision,"auto");
                verified=true;
                if(launch){
                    if(!CheckOverlay(host))return;
                    host.BeginLaunch();
                    host.Launch("auto",trainer:host.launchSettings.trainer,report:report,model:host.launchSettings.model,language:host.launchSettings.language);
                    running=true;
                    Say("Game running · F9 stats / F10 settings","游戏运行中 · F9 性能显示 / F10 设置");
                }else Say("Ready · Files, runtime, storage and cache scan checked.","核验通过 · 游戏文件、运行组件、存储与缓存查找已确认。");
            }catch(Exception ex){Failure(ex);}
            finally{if(!IsDisposed)SetWaiting(false);}
        }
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
    // A profile copied from another provider may still request 3–6x.
    // Show and launch the same effective rate, retaining raw values in diagnostics.
    static bool ApplyGooseRate(Dictionary<string,string> values) {
        string backend,rate,upscale;
        if(!values.TryGetValue("frame.generator",out backend)||!String.Equals(backend,"goosefg",StringComparison.OrdinalIgnoreCase))return false;
        values["frame.generator"]="goosefg";
        if(!values.TryGetValue("frame.generation",out rate))return false;
        bool disabled=values.TryGetValue("display.upscaler",out upscale)&&String.Equals(upscale,"off",StringComparison.OrdinalIgnoreCase);
        values["frame.generation"]=!disabled&&Regex.IsMatch(rate,"^[2-6]x$",RegexOptions.IgnoreCase)?"2x":"off";
        return values["frame.generation"]!=rate;
    }
    static Dictionary<string,string> GraphicsValues(string content) {
        var values=Values(content);
        ApplyGooseRate(values);
        return values;
    }
    // Keep both launcher windows in sync without changing the game's configuration
    // revision or including personal preferences in the distribution.
    internal sealed class LaunchSettings {
        readonly string path;
        internal string model="series-s",language="en",downloadRoute="auto";
        internal bool trainer,ultimate;
        internal LaunchSettings(string file){
            path=file;
            try{
                if(!File.Exists(file)||new FileInfo(file).Length>1024)return;
                var prefs=Values(File.ReadAllText(file));
                string value;
                if(prefs.TryGetValue("launch.model",out value)&&value=="series-x")model=value;
                if(prefs.TryGetValue("launch.language",out value)&&value=="zh-CN")language=value;
                if(prefs.TryGetValue("launch.download_route",out value)&&DownloadRegion.Valid(value))downloadRoute=value;
                ultimate=prefs.TryGetValue("launch.ultimate",out value)&&value=="on";
                trainer=prefs.TryGetValue("launch.trainer",out value)&&value=="on";
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal void Save(string selected,bool enabled,string locale=null,bool? ownedUltimate=null,string route=null){
            if(selected!="series-s"&&selected!="series-x")throw new InvalidDataException("Invalid console model.");
            locale=locale??language;
            if(locale!="en"&&locale!="zh-CN")throw new InvalidDataException("Invalid language.");
            route=route??downloadRoute;
            if(!DownloadRegion.Valid(route))throw new InvalidDataException("Invalid download route.");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(tmp,"[launch]\r\nmodel="+selected+"\r\ntrainer="+(enabled?"on":"off")+"\r\nultimate="+((ownedUltimate??ultimate)?"on":"off")+"\r\nlanguage="+locale+"\r\ndownload_route="+route+"\r\n");
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
                model=selected;
                trainer=enabled;
                ultimate=ownedUltimate??ultimate;
                language=locale;
                downloadRoute=route;
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
    }
    static LaunchSettings ReadLaunchSettings(){
        return new LaunchSettings(Path.Combine(Root,"launcher-data",
            System.Security.Principal.WindowsIdentity.GetCurrent().User.Value,"launch.ini"));
    }
    readonly LaunchSettings launchSettings=ReadLaunchSettings();
    static string EffectiveDirectory() {
        string dir;
        Values(File.ReadAllText(ConfigPath)).TryGetValue("paths.game_dir",out dir);
        return Environment.GetEnvironmentVariable("LARP_GAME_DIR") ?? (dir ?? "").Trim('"');
    }
    object CurrentConfig(out string setupKey) {
        setupKey=null;
        string path=ConfigPath;
        if(!File.Exists(path)) return new {exists=false};
        var bytes=File.ReadAllBytes(path);
        var vals=GraphicsValues(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
        string dir;
        if(!vals.TryGetValue("paths.game_dir",out dir)) dir="";
        dir=Environment.GetEnvironmentVariable("LARP_GAME_DIR") ?? dir.Trim('"');
        setupKey=SetupKeyFor(dir);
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
    static string SetupKeyFor(string directory){return "2.0-guided|"+directory;}
    string SetupKey(){
        // The completed setup schema is shared by 2.0 through 2.5.
        return File.Exists(ConfigPath)?SetupKeyFor(EffectiveDirectory()):null;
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
        // Keep the displayed directory and its confirmation on one INI snapshot.
        // Explicit setup and launch checks always reopen the current file.
        string setupKey;
        var current=CurrentConfig(out setupKey);
        RunTrace run;
        lock(recentIssues)run=latestRun==null?null:latestRun.Snapshot();
        return new {
            consoleModel=launchSettings.model,trainerEnabled=launchSettings.trainer,ultimateEnabled=launchSettings.ultimate,
            downloadRoute=launchSettings.downloadRoute,chinaFirst=DownloadRegion.ChinaFirst,
            lastRun=run==null?null:run.label,lastExit=run==null?null:run.exitCode,lastHadFg=run==null?null:run.hadFg,
            graphicsFault=run==null?null:run.graphicsFault,gpuEvidence=run==null?null:run.gpuEvidence,commitFailure=run!=null&&run.commitFailure,
            adapter=adapter,hardware=systemInfo,screen=bounds.Width+" × "+bounds.Height,config=current,engine=File.Exists(Path.Combine(Root,"vodka.exe")),
            busy=Busy(),activity=activity,components=CheckedLibraries(),confirmed=approvedDirectory!=null&&approvedDirectory==setupKey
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
        public SystemInfo.MemoryRoom memory=SystemInfo.SampleMemory();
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
            var settings=GraphicsValues(File.ReadAllText(ConfigPath));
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
            ApplyOwnedUltimate(config,launchSettings.ultimate);
            if(config.EnvironmentVariables["LARP_MFG_UNLOCKER"]!=null){
                if(adapter==null||!adapter.mfgCompatible)throw new InvalidDataException("MFG 需要 RTX 20 / 30 / 40。");
                VerifyOptional("mfg/",1);
            }
            if(config.EnvironmentVariables["LARP_DLSS_INT8"]!=null){
                if(adapter==null||!adapter.int8Compatible)throw new InvalidDataException("INT8 需要 RTX 20 / 30。");
                VerifyOptional("dlss-int8/",9);
            }
            ApplyDeviceOptions(config,options);
            if(report.memory!=null)report.memory.Apply(config.EnvironmentVariables);
            config.Arguments="config";config.CreateNoWindow=true;
            config.RedirectStandardOutput=true;config.RedirectStandardError=true;
            using(var process=Process.Start(config)) {
                var output=process.StandardOutput.ReadToEndAsync();
                var error=process.StandardError.ReadToEndAsync();
                if(!process.WaitForExit(8000)) {
                    if(!process.HasExited)process.Kill();
                    throw new InvalidDataException("配置解析超时，请重试。");
                }
                if(process.ExitCode!=0 || !output.Result.Contains("Biggoose-2.5.2-") ||
                    (Choices["display.upscaler"].Contains(upscale) && !output.Result.Contains("LARP_UPSCALER="+upscale)))
                    throw new InvalidDataException("请检查内核版本与配置文件。"+error.Result.Trim().Split('\n').FirstOrDefault());
                var switches=new HashSet<string>(output.Result.Split('\n').Select(line=>line.Trim()),StringComparer.Ordinal);
                if(report.generator=="goosefg"&&(!switches.Contains("LARP_FRAME_GENERATOR=goosefg")||!switches.Contains("LARP_FRAME_GENERATION=2x")))
                    throw new InvalidDataException("启动参数核验失败 · GooseFG 2×");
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
                    var ended=run.Snapshot();
                    System.Threading.Tasks.Task.Run(()=>{
                        bool commit=CommitFailure(Path.Combine(Root,"logs","last.log"),ended);
                        var evidence=new CrashEvidence();
                        if(ended.exitCode!="0x00000000")
                            evidence.Read(Path.Combine(Root,"data","7952987A","crashes.log"),ended);
                        lock(recentIssues){
                            if(latestRun!=run)return;
                            run.gpuEvidence=evidence.Kind;
                            run.graphicsFault=evidence.GraphicsFault;
                            run.commitFailure=commit;
                        }
                    });
                    activity="";
                    if(basic!=null&&!basic.IsDisposed)basic.SessionEnded();
                    if(autoMinimized && WindowState==FormWindowState.Minimized)
                        WindowState=FormWindowState.Normal;
                    autoMinimized=false;
                    if(basic==null)PostBrowserMessage(new {@event="exit",exitCode=run.exitCode,lastRun=run.label,lastHadFg=run.hadFg});
                }));
            } catch(InvalidOperationException) {}
        };
        game.EnableRaisingEvents=true;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void PostBrowserMessage(object payload) {
        if(IsDisposed||Disposing||view==null||view.IsDisposed)return;
        string message=json.Serialize(payload);
        try {
            var core=view.CoreWebView2;
            if(core!=null)core.PostWebMessageAsJson(message);
        } catch(InvalidOperationException ex) { RecordIssue("WebView2",ex.Message); }
          catch(System.Runtime.InteropServices.COMException ex) { RecordIssue("WebView2",ex.Message); }
    }
    async void WindowActivity(object sender,EventArgs args) {
        var browser=view;
        if(browser==null||browser.IsDisposed||IsDisposed||Disposing)return;
        try {
            var core=browser.CoreWebView2;
            if(core==null)return;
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
        var previous=GraphicsValues(File.ReadAllText(GraphicsBackup));
        return previous.Where(p=>Choices.ContainsKey(p.Key)&&Choices[p.Key].Contains(p.Value))
            .ToDictionary(p=>p.Key,p=>p.Value);
    }
    bool Busy() {
        if(child!=null && !child.HasExited) return true;
        return RunningAt(Path.Combine(Root,"vodka.exe"));
    }
    static bool RunningAt(string executable){
        foreach(var p in Process.GetProcessesByName("vodka")) {
            using(p) { try {
                if(String.Equals(p.MainModule.FileName,executable,StringComparison.OrdinalIgnoreCase)) return true;
            } catch(System.ComponentModel.Win32Exception) {} catch(InvalidOperationException) {} }
        }
        return false;
    }
    // XStore accepts the user's declared console purchases. Keep other add-ons intact.
    internal static void ApplyOwnedUltimate(ProcessStartInfo cmd,bool enabled){
        if(!enabled)return;
        const string product="9PN4LLBR8RCH";
        string current=cmd.EnvironmentVariables["LARP_OWNED"]??"";
        if(!current.Split(',').Any(s=>String.Equals(s.Trim(),product,StringComparison.OrdinalIgnoreCase)))
            cmd.EnvironmentVariables["LARP_OWNED"]=String.IsNullOrWhiteSpace(current)?product:current+","+product;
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
            cmd.EnvironmentVariables["BIGGOOSE_TRAINER_LANG"]=cmd.EnvironmentVariables["BIGGOOSE_LANGUAGE"];
            if(Regex.IsMatch(trainerCorner,"^[0-3]$"))cmd.EnvironmentVariables["BIGGOOSE_TRAINER_CORNER"]=trainerCorner;
            if(trainerReset)cmd.EnvironmentVariables["BIGGOOSE_TRAINER_KEYS"]="reset";
        }
        cmd.EnvironmentVariables["LARP_PRELOAD"]="0";
        var active=GraphicsValues(File.ReadAllText(config));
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
        // Preview is opt-in. A parent shell must not select it for automatic profiles.
        if(String.Equals(cmd.EnvironmentVariables["LARP_FRAME_GENERATOR"],"goosefg",StringComparison.OrdinalIgnoreCase))
            cmd.EnvironmentVariables.Remove("LARP_FRAME_GENERATOR");
        if(!active.ContainsKey("frame.generation")&&active.TryGetValue("frame.generator",out provider)&&provider=="goosefg")
            active["frame.generation"]="off";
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
        cmd.EnvironmentVariables["LARP_MVFG_GHOST"]=cmd.EnvironmentVariables["LARP_FRAME_GENERATOR"]!="goosefg"&&Regex.IsMatch(ghost,"^(25|50|75|100)$")?ghost:"0";
        return cmd;
    }
    void Launch(string input,string workers="auto",string fsr="auto",string prefetch="auto",bool trainer=false,Report report=null,string ghost="0",string overlay="off",string trainerLanguage="",string trainerCorner="",bool trainerReset=false,string language="zh-CN",Dictionary<string,object> req=null,string model="series-s") {
        if(Busy()||changingHeap) throw new InvalidOperationException("游戏已在运行。");
        if(report==null)BeginLaunch(); // The WebView path starts tracking before its asynchronous check.
        if(approvedDirectory==null||approvedDirectory!=SetupKey())throw new InvalidOperationException("请先完成启动核验。");
        var check=report??CheckSetup(input);
        if(!check.ready) throw new InvalidDataException(check.problem);
        var cmd=LaunchCommand(input,workers,fsr,prefetch,trainer,ghost,overlay,trainerLanguage,trainerCorner,trainerReset,language,check.generator,check.extension,adapter,model);
        ApplyOwnedUltimate(cmd,launchSettings.ultimate);
        ghost=cmd.EnvironmentVariables["LARP_MVFG_GHOST"];
        ApplyDeviceOptions(cmd,req);
        if(req!=null)ApplySessionOptions(cmd,req);
        var memory=SystemInfo.SampleMemory();
        if(memory!=null){
            memory.Apply(cmd.EnvironmentVariables);
            RecordIssue("memory","free_ram_mb="+memory.physicalMiB+" free_commit_mb="+memory.commitMiB+
                " low_memory="+(cmd.EnvironmentVariables["BIGGOOSE_LOW_MEMORY"]=="1"?"1":"0"));
        }
        SyncModLanguage(language);
        EnsureDefaultBindings();
        // Both launchers use this path. Optional catalogs must never block game startup.
        try{
            int restored=EnsureTrainerCatalogs(Root,trainer);
            if(restored>0)RecordIssue("trainer","Restored local catalogs: "+restored);
        }catch(IOException ex){RecordIssue("trainer","Catalog repair failed: "+ex.Message);}
         catch(UnauthorizedAccessException ex){RecordIssue("trainer","Catalog access denied: "+ex.Message);}
        lock(recentIssues){
            latestRun.Bind(cmd);
        }
        if(child!=null) child.Dispose();
        transfer.PauseScan();
        child=Process.Start(cmd); activity="游戏运行中";WatchSession(child);
        RecordIssue("launch","Started | run="+latestRun.label+" | console="+model+" | generator="+check.generator+" | language="+language+" | workers="+workers+" | input="+input+" | fsr="+fsr+" | prefetch="+prefetch+" | overlay="+overlay+" | ghost="+ghost+" | trainer="+trainer+" | audioTiming="+(cmd.EnvironmentVariables["LARP_AUDIO_TIMING"]=="1"));
    }
    static void ApplySessionOptions(ProcessStartInfo cmd,Dictionary<string,object> req){
        var env=cmd.EnvironmentVariables;
        if(Read(req,"skipMods")=="on"){
            env["LARP_NO_MODS"]="1";
            env["BIGGOOSE_WORLDSMITH"]="0";
        }
        if(Read(req,"skipFg")=="on"){
            env["LARP_FRAME_GENERATION"]="off";
            env.Remove("LARP_XESS_FG");
            env.Remove("LARP_FRAME_GENERATOR");
        }
    }
    bool PickGameDirectory(string revision,bool en){
        if(copying)throw new IOException("正在复制数据。");
        if(Environment.GetEnvironmentVariable("LARP_GAME_DIR")!=null)throw new InvalidOperationException("游戏目录由环境变量 LARP_GAME_DIR 指定。");
        using(var dialog=new FolderBrowserDialog {Description=en?"Choose the folder containing game_scarlett_master.exe":"选择包含 game_scarlett_master.exe 的目录",ShowNewFolderButton=false,SelectedPath=EffectiveDirectory()}) {
            if(dialog.ShowDialog(this)!=DialogResult.OK)return false;
            if(!GameFiles.HasExe(dialog.SelectedPath))throw new InvalidDataException("所选目录缺少非空的游戏主程序。");
            if(dialog.SelectedPath.IndexOfAny(new[]{';','#'})>=0)throw new InvalidDataException("当前 INI 不支持目录名包含 ; 或 #。");
            Save(new Dictionary<string,object>{{"revision",revision},{"changes",new Dictionary<string,object>{{"paths.game_dir",dialog.SelectedPath}}}},true);
            if(approvedDirectory!=SetupKey())approvedDirectory=null;
            return true;
        }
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
        if(change.ContainsKey("frame.generator")||change.ContainsKey("frame.generation")){
            var settings=Values(Encoding.UTF8.GetString(original).TrimStart('\uFEFF'));
            foreach(var pair in change)settings[pair.Key]=(string)pair.Value;
            if(ApplyGooseRate(settings))change["frame.generation"]=settings["frame.generation"];
        }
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
                case "coopFolder":target=Path.Combine(Root,"launcher-data","Friendzone");break;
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
            if(updateExit)return;
            object data=null;
            switch(op) {
                case "updateCheck":
                    object manual;
                    data=await CheckForUpdate(req.TryGetValue("manual",out manual)&&Object.Equals(manual,true));break;
                case "updateDownload":data=await DownloadUpdate(Read(req,"mode")=="local");break;
                case "updateRoute":
                    launchSettings.Save(launchSettings.model,launchSettings.trainer,route:Read(req,"route"));
                    DownloadRegion.Mode=launchSettings.downloadRoute;
                    data=new {downloadRoute=launchSettings.downloadRoute,chinaFirst=DownloadRegion.ChinaFirst};
                    break;
                case "updateCancel":if(download!=null)download.Cancel();break;
                case "updateRelease":data=await OpenExternal("link","releases");break;
                case "updateInstall":data=InstallUpdate(Read(req,"language")=="en");break;
                case "updateHealthy":UpdateHealthy();break;
                case "open":
                    ++checkSerial;checkedRevision=null;
                    string remembered=Read(req,"remembered");
                    approvedDirectory=remembered==SetupKey()?remembered:null;
                    if(approvedDirectory!=null&&adapter!=null&&adapter.nvidia){
                        try{if(!HeapSufficient(await Task.Run(()=>DriverHeap(""))))approvedDirectory=null;}
                        catch(Exception ex){RecordIssue("heap",ex.Message);approvedDirectory=null;}
                    }
                    data=State();break;
                case "finishSetup":
                    ConfirmSetup(Read(req,"revision"),Read(req,"input"));
                    string chosenLocale=Read(req,"language");
                    if(chosenLocale!=launchSettings.language&&(chosenLocale=="en"||chosenLocale=="zh-CN")){
                        try{launchSettings.Save(launchSettings.model,launchSettings.trainer,chosenLocale);}
                        catch(Exception ex){RecordIssue("locale",ex.Message);}
                    }
                    break;
                case "state":data=State();break;
                case "saveLaunch":
                    launchSettings.Save(Read(req,"consoleModel"),Read(req,"trainer")=="on",
                        ownedUltimate:req.ContainsKey("ultimate")?(bool?)(Read(req,"ultimate")=="on"):null);
                    break;
                case "previousGraphics":data=PreviousGraphics();break;
                case "settingsSnapshot":data=SettingsSnapshot();break;
                case "readGraphicsShare":
                case "exportGraphicsShare":
                    await Task.Yield();
                    data=ShareGraphics(op=="exportGraphicsShare",Read(req,"language")=="en");break;
                case "restoreDefaults":data=RestoreSettings(req,true);break;
                case "restoreSnapshot":data=RestoreSettings(req,false);break;
                case "collapse":
                    if(child!=null && !child.HasExited){autoMinimized=true;WindowState=FormWindowState.Minimized;}
                    break;
                case "launch":
                    if(approvedDirectory==null||approvedDirectory!=SetupKey())throw new InvalidOperationException("请先完成启动核验。");
                    if(addonJob!=null||preparing||copying||Busy()) throw new InvalidOperationException("已有启动任务。");
                    preparing=true;
                    try {
                        // Leave the WebView callback before running a modal message loop.
                        await Task.Yield();
                        if(IsDisposed||Disposing)return;
                        if(!CheckOverlay(this))throw new OperationCanceledException(launchSettings.language=="en"?"Launch cancelled.":"已取消启动。");
                        BeginLaunch();
                        ++cacheRequest;
                        string input=Read(req,"input");
                        string revision=Fingerprint(File.ReadAllBytes(ConfigPath));
                        string selectedExtension=Read(req,"extension");
                        var report=await Task.Run(()=>CheckSetup(input,selectedExtension,req));
                        if(IsDisposed||Disposing)return;
                        if(revision!=Fingerprint(File.ReadAllBytes(ConfigPath))) throw new InvalidDataException("核验期间配置有变动，请重新启动。");
                        if(Read(req,"saveFirst")=="on"){
                            var title=GameFiles.Title(EffectiveDirectory());
                            copying=true;
                            try{await Task.Run(()=>transfer.BackupSaves(title));}
                            finally{copying=false;}
                            if(IsDisposed||Disposing)return;
                            if(revision!=Fingerprint(File.ReadAllBytes(ConfigPath)))throw new IOException("Settings changed during backup.");
                        }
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
                    PickGameDirectory(Read(req,"revision"),Read(req,"language")=="en");
                    data=State();break;
                case "minimize":WindowState=FormWindowState.Minimized;break;
                case "close":BeginInvoke(new Action(Close));break;
                case "drag":BeginInvoke(new Action(BeginDrag));break;
                case "bindings":data=Bindings();break;
                case "saveBindings":data=SaveBindings(req);break;
                case "link":case "logFolder":case "modsFolder":case "coopFolder":case "backups":
                    if(op=="coopFolder"&&!AddonLocked())SyncModLanguage(Read(req,"language"));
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
                case "backupSaves":case "listBackups":case "import":
                    if(searching||copying||preparing||Busy())throw new InvalidOperationException("请等待查找完成并退出游戏。");
                    ++cacheRequest;copying=true;
                    try{
                        string id=Read(req,"id"),active=GameFiles.Title(EffectiveDirectory());
                        if(op=="backupSaves")data=await Task.Run(()=>transfer.BackupSaves(active));
                        else if(op=="listBackups")data=await Task.Run(()=>transfer.ListBackups(active));
                        else data=await Task.Run(()=>transfer.Import(id,active));
                    }finally{copying=false;}
                    break;
                case "nrStatus":data=await NrStatus();break;
                case "prepareAddon":data=await PrepareAddon(req);break;
                case "cancelAddon":if(addonJob!=null)addonJob.Cancel();else DropPreview();break;
                case "installMods":data=await InstallMods(req);break;
                case "modKeySummaries":{
                    var groups=Read(req,"groups").Split(',');
                    if(groups.Length>9)throw new InvalidDataException("FORMAT");
                    data=await Task.Run(()=>ModKeys.Summaries(Root,groups));
                    break;
                }
                case "modBindings":data=new ModKeys(Root,Read(req,"group")).Edit();break;
                case "saveModBindings":{
                    string group=Read(req,"group");
                    if(AddonLocked()||Busy()||(group=="coop"&&RunningAt(Path.Combine(Root,"launcher-data","Friendzone","app","vodka.exe"))))
                        throw new IOException("BUSY");
                    object edits;
                    if(!req.TryGetValue("changes",out edits)||!(edits is Dictionary<string,object>))throw new InvalidDataException("FORMAT");
                    data=new ModKeys(Root,group).Edit(Read(req,"revision"),(Dictionary<string,object>)edits);
                    break;
                }
                case "trainerBindings":data=TrainerKeys.ReadOrSave(Root);break;
                case "saveTrainerBindings":{
                    if(preparing||copying||Busy())throw new IOException("BUSY");
                    int menu,action;
                    if(!Int32.TryParse(Read(req,"menu"),out menu)||!Int32.TryParse(Read(req,"action"),out action))
                        throw new InvalidDataException("KEYS");
                    data=TrainerKeys.ReadOrSave(Root,Read(req,"revision"),menu,action);
                    break;
                }
                case "modLocale":{
                    string locale=Read(req,"language");
                    if(locale!="zh-CN"&&locale!="en")throw new InvalidDataException("FORMAT");
                    if(launchSettings.language!=locale)launchSettings.Save(launchSettings.model,launchSettings.trainer,locale);
                    if(!AddonLocked())SyncModLanguage(locale);
                    break;
                }
                case "switchVise":
                    if(AddonLocked())throw new IOException("BUSY");
                    AddonFiles.SwitchVise(Root,Read(req,"enable")=="on");break;
                case "mods":{
                    if(!AddonLocked()&&AddonFiles.PendingPack(Root)){
                        addonJob=new System.Threading.CancellationTokenSource();
                        var packToken=addonJob.Token;
                        try{await Task.Run(()=>AddonFiles.InstallOffline(Root,packToken),packToken);}
                        finally{addonJob.Dispose();addonJob=null;if(closeAfterAddon&&!IsDisposed)BeginInvoke(new Action(Close));}
                    }
                    if(!AddonLocked())SyncModLanguage(Read(req,"language"));
                    data=ListMods();break;
                }
                case "toggleMod":ToggleMod(Read(req,"name"),Read(req,"host")=="vise");break;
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
                case "exportFeedback":data=ExportFeedback(Read(req,"language")=="en");break;
                case "edit":OpenConfig();break;
                default:throw new InvalidOperationException("未知操作。");
            }
            PostBrowserMessage(new {ticket=ticket,ok=true,data=data});
        } catch(Exception ex) {
            RecordIssue(op,ex.Message);
            PostBrowserMessage(new {ticket=ticket,ok=false,error=ex.Message});
        }
    }
}
