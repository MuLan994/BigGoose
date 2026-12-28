using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal sealed partial class Launcher {
    internal async Task CheckNativeDesk(){
        // No browser or fake launch. Exercise the same native view and verification gates.
        Shown-=Init;ShowInTaskbar=false;Opacity=0;
        string dir=Environment.GetEnvironmentVariable("LARP_GAME_DIR");
        string model=launchSettings.model,lang=launchSettings.language;
        bool trainer=launchSettings.trainer;
        byte[] before=File.ReadAllBytes(ConfigPath);
        try{
            Environment.SetEnvironmentVariable("LARP_GAME_DIR",Root);
            Show();ShowBasicLauncher(new InvalidOperationException("WebView2 test"));
            Func<string,Control> find=id=>basic.Controls.Find(id,true).Single();
            Func<Task> wait=async()=>{
                for(int i=0;i<420&&!find("check").Enabled;i++)await Task.Delay(100);
                if(!find("check").Enabled)throw new Exception("Native check timed out");
            };
            if(find("play").Enabled)throw new Exception("Native setup was skipped");
            await wait();
            if(find("play").Enabled||approvedDirectory!=null||find("directory").Enabled||find("directory").Visible)
                throw new Exception("Native invalid folder accepted");
            Environment.SetEnvironmentVariable("LARP_GAME_DIR",dir);
            ((Button)find("check")).PerformClick();
            if(find("play").Enabled||find("fps").Enabled)throw new Exception("Native controls unlocked too early: "+find("status").Text+" check="+find("check").Enabled+" play="+find("play").Enabled);
            await wait();
            if(!find("play").Enabled||approvedDirectory!=SetupKey()||scannedDirectory!=dir)
                throw new Exception("Native validation: "+find("status").Text);
            var fps=(ComboBox)find("fps");
            int next=fps.SelectedIndex==0?1:0;
            fps.SelectedIndex=next;
            if(find("play").Enabled)throw new Exception("Native configuration change left stale approval");
            await wait();
            if(!find("play").Enabled||Values(File.ReadAllText(ConfigPath))["frame.base_fps"]!=((string[])fps.Tag)[next])
                throw new Exception("Native FPS not persisted");
            foreach(string locale in new[]{"en","zh-CN"}){
                if(launchSettings.language!=locale)((Button)find("language")).PerformClick();
                if(find("play").Text!=(locale=="en"?"Play":"启动游戏")||
                   !((ComboBox)find("rate")).Items.Contains(locale=="en"?"Off":"关闭"))throw new Exception("Native locale "+locale);
                foreach(int width in new[]{870,445}){
                    ClientSize=new System.Drawing.Size(width,560);
                    await Task.Delay(100);
                    if(basic.HorizontalScroll.Visible||!find("log").Enabled||!find("share").Enabled)
                        throw new Exception("Native layout "+locale+" "+width+" "+basic.DisplayRectangle);
                    using(var bitmap=new System.Drawing.Bitmap(ClientSize.Width,ClientSize.Height)){
                        basic.DrawToBitmap(bitmap,basic.ClientRectangle);
                        bitmap.Save(Path.Combine(Root,"native-"+locale+"-"+width+".png"),System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
            }
            basic.Scale(new System.Drawing.SizeF(1.5f,1.5f));
            ClientSize=new System.Drawing.Size(760,550);
            await Task.Delay(100);
            if(basic.HorizontalScroll.Visible||!find("play").Enabled)throw new Exception("Native scaled layout");
            string edited=File.ReadAllText(ConfigPath)+"\r\n; externally updated\r\n";
            File.WriteAllText(ConfigPath,edited);
            fps.SelectedIndex=next==0?1:0;
            await wait();
            if(find("play").Enabled||File.ReadAllText(ConfigPath)!=edited)throw new Exception("Native stale write");
            Console.WriteLine("Native: first run, invalid folder, scan gate, auto-save, locales, layout and stale write OK");
        }finally{
            Close();
            Environment.SetEnvironmentVariable("LARP_GAME_DIR",dir);
            launchSettings.Save(model,trainer,lang);
            File.WriteAllBytes(ConfigPath,before);
        }
    }
    internal void AssertGenerator(string rate,string provider=null){
        var report=CheckSetup("auto");
        var env=LaunchCommand(resolvedGenerator:report.generator,ghost:"75").EnvironmentVariables;
        if(!report.ready||env["LARP_FRAME_GENERATION"]!=rate||env["LARP_FRAME_GENERATOR"]!=report.generator)throw new Exception("Native generator translation");
        if(provider!=null&&provider!=report.generator)throw new Exception("Unexpected generator");
        if(provider=="goosefg"&&(env["LARP_MVFG_GHOST"]!="0"||env["LARP_XESS_FG"]!=null))throw new Exception("Other FG settings leaked into GooseFG");
    }
    internal string TestReport(){return BuildRuntimeLog(true);}
    internal int openedLinks,openedFolders,openedConfigs;
    internal void ExerciseShell(){
        openBrowser=uri=>{
            if(uri.Scheme!="https"||!Links.ContainsValue(uri.OriginalString))
                throw new Exception("Untrusted browser dispatch");
            ++openedLinks;
            return Task.FromResult(true);
        };
        openExternal=info=>{
            if(info.UseShellExecute)throw new Exception("Unexpected shell activation");
            if(info.FileName==Path.Combine(Environment.SystemDirectory,"notepad.exe")){
                if(info.Arguments!="\""+ConfigPath+"\"")throw new Exception("Unexpected configuration file");
                ++openedConfigs;
            }else{
                if(info.FileName!=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")||
                    !new[]{"logs","migration-backups","mods"}.Any(dir=>info.Arguments=="\""+Path.Combine(Root,dir)+"\""))
                    throw new Exception("Unexpected folder");
                ++openedFolders;
            }
        };
    }
    internal void DeclineLink(){openBrowser=uri=>Task.FromResult(false);}
    internal void FailShell(){
        openBrowser=uri=>{throw new System.ComponentModel.Win32Exception(5);};
        openExternal=info=>{throw new System.ComponentModel.Win32Exception(5);};
    }
    internal void StartFixture(){
        child=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Application.ExecutablePath,"--fixture-process"){UseShellExecute=false,CreateNoWindow=true});
        WatchSession(child);
    }
}

// Compile with /main:WebViewChecks in a disposable build-temp deployment only.
internal static class WebViewChecks {
    static int result=1;
    [STAThread]
    static int Main(string[] args) {
        var root=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        if(!root.EndsWith(@"\build-temp\bg2-test",StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Requires the isolated test distribution");
        if(args.Contains("--fixture-process")){System.Threading.Thread.Sleep(5500);return 0;}
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",Path.Combine(root,"test-webview"));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using(var form=new Launcher()) {
            form.ShowInTaskbar=false;
            form.Opacity=0;
            form.Shown+=async (sender,eventArgs)=>{
                try {
                    WebView2 web=null;
                    for(int i=0;i<100;i++) {
                        await Task.Delay(200);
                        web=form.Controls.OfType<WebView2>().FirstOrDefault();
                        if(web!=null && web.CoreWebView2!=null && await web.ExecuteScriptAsync("typeof loaded==='boolean'&&loaded")=="true") break;
                    }
                    if(web==null || web.CoreWebView2==null) throw new Exception(String.Join(" ",form.Controls.OfType<FlowLayoutPanel>().SelectMany(p=>p.Controls.OfType<Label>()).Select(c=>c.Text)));
                    Func<string,Task> check=async script=>{
                        await web.ExecuteScriptAsync("window.checkResult=null;(async()=>{"+script+"})().then(v=>window.checkResult='OK '+JSON.stringify(v),e=>window.checkResult='FAIL '+e.message);");
                        for(int i=0;i<300;i++) {
                            await Task.Delay(100);
                            string message=await web.ExecuteScriptAsync("window.checkResult");
                            if(message=="null") continue;
                            if(!message.StartsWith("\"OK ")) throw new Exception(message+" in "+script);
                            Console.WriteLine(message);
                            return;
                        }
                        throw new Exception("Timed out: "+script);
                    };
                    Func<string,Task> capture=async name=>{
                        await Task.Delay(400);
                        using(var file=File.Create(Path.Combine(root,name+".png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
                    };
                    if (Launcher.LaunchCommand().EnvironmentVariables["BIGGOOSE_WORLDSMITH"]!="0"
                        || Launcher.LaunchCommand(trainer:true).EnvironmentVariables["BIGGOOSE_WORLDSMITH"]!="1")
                        throw new Exception("Trainer opt-in broken");
                    var shadow=Launcher.LaunchCommand();
                    if(shadow.Arguments!="run --execute --console series-s"||shadow.EnvironmentVariables["LARP_PERF_OVERLAY"]!="off")
                        throw new Exception("Default console or FPS overlay");
                    foreach(string size in new[]{"mini","full","off","","unexpected"}){
                        var choice=Launcher.LaunchCommand(model:"series-x",overlay:size);
                        if(choice.Arguments!="run --execute --console series-x"||
                           choice.EnvironmentVariables["LARP_PERF_OVERLAY"]!=(size=="mini"||size=="full"?size:"off"))
                            throw new Exception("Explicit console or FPS overlay");
                    }
                    try{Launcher.LaunchCommand(model:"series-x --other");throw new Exception("Invalid model accepted");}
                    catch(InvalidDataException){}
                    var alerts=Launcher.AdvancedFile.Fields.Single(f=>f.key=="perf_alerts");
                    if(alerts.Parse("0")!="off"||alerts.Parse("1")!="auto"||alerts.Parse("2")!="always"||alerts.Parse("3")!=null||
                       Launcher.AdvancedFile.Fields.Single(f=>f.key=="left_stick_sensitivity").Parse("1.75")!="175%")
                        throw new Exception("Numeric setting aliases");
                    var profileValues=Launcher.FactoryGraphics.ToDictionary(p=>p.Key,p=>p.Value);
                    profileValues["paths.game_dir"]="PRIVATE";
                    profileValues["trainer"]="on";
                    var profileText=Launcher.EncodeGraphics("series-x",profileValues);
                    string profileModel;
                    var decodedProfile=Launcher.DecodeGraphics(System.Text.Encoding.ASCII.GetBytes(profileText),out profileModel);
                    if(profileModel!="series-x"||profileText.Contains("PRIVATE")||profileText.Contains("trainer")||
                       decodedProfile.Count!=12||Launcher.FactoryGraphics.Any(p=>decodedProfile[p.Key]!=p.Value))
                        throw new Exception("Portable graphics allowlist");
                    foreach(var corrupt in new[]{profileText.Replace("frame.reflex=off","trainer=on"),
                        profileText.Replace("frame.reflex=off","frame.generator=default"),
                        profileText.Replace("frame.generator=default","frame.generator=library.dll"),
                        profileText.Replace("series-x","series-x --other"),profileText+new string('x',4097)}){
                        try{Launcher.DecodeGraphics(System.Text.Encoding.ASCII.GetBytes(corrupt),out profileModel);throw new Exception("Invalid graphics accepted");}
                        catch(InvalidDataException){}
                    }
                    var keyRoot=Path.Combine(root,"keys-fixture");
                    var keyFile=Path.Combine(keyRoot,"data","settings.txt");
                    var keys=Launcher.TrainerKeys.ReadOrSave(keyRoot);
                    if(keys.menu!=4||keys.action!=3||File.Exists(keyFile))throw new Exception("WorldSmith defaults");
                    Launcher.TrainerKeys.ReadOrSave(keyRoot,keys.revision,6,8);
                    if(File.ReadAllText(keyFile)!="key_open=75\nkey_act=77\n")throw new Exception("WorldSmith virtual key encoding");
                    File.WriteAllText(keyFile,"lang=zh-CN\r\nkey_open=75\r\nkey_act=77\r\nother=keep");
                    keys=Launcher.TrainerKeys.ReadOrSave(keyRoot);
                    if(keys.menu!=6||keys.action!=8)throw new Exception("WorldSmith reload");
                    try{Launcher.TrainerKeys.ReadOrSave(keyRoot,keys.revision,6,6);throw new Exception("Duplicate key accepted");}
                    catch(InvalidDataException ex){if(ex.Message!="KEYS")throw;}
                    Launcher.TrainerKeys.ReadOrSave(keyRoot,keys.revision,4,3);
                    try{Launcher.TrainerKeys.ReadOrSave(keyRoot,keys.revision,1,12);throw new Exception("Stale key write");}
                    catch(IOException ex){if(ex.Message!="STALE")throw;}
                    if(File.ReadAllText(keyFile)!="lang=zh-CN\r\nkey_open=73\r\nkey_act=72\r\nother=keep")throw new Exception("WorldSmith settings preservation");
                    var path=Path.Combine(root,"launch-choice-test.ini");
                    var savedChoice=new Launcher.LaunchSettings(path);
                    if(savedChoice.downloadRoute!="auto"||!DownloadRegion.PreferGitee("auto","CN")||
                       DownloadRegion.PreferGitee("auto","HK")||DownloadRegion.PreferGitee("auto","US")||
                       DownloadRegion.PreferGitee("auto",null)||DownloadRegion.PreferGitee("github","CN")||
                       !DownloadRegion.PreferGitee("gitee","US"))throw new Exception("Download region selection");
                    if(savedChoice.trainer||savedChoice.ultimate||savedChoice.model!="series-s")throw new Exception("Unexpected first run preference");
                    savedChoice.Save("series-x",true,ownedUltimate:true,route:"gitee");
                    savedChoice.Save("series-x",true,"zh-CN");
                    try{savedChoice.Save("series-x",true,route:"https://example.com");throw new Exception("Custom source accepted");}
                    catch(InvalidDataException){}
                    for(int i=0;i<2;i++){
                        var again=new Launcher.LaunchSettings(path);
                        if(again.downloadRoute!="gitee")throw new Exception("Download preference lost");
                        var repeated=Launcher.LaunchCommand(model:again.model,trainer:again.trainer);
                        if(!again.ultimate)throw new Exception("Owned DLC preference lost");
                        repeated.EnvironmentVariables["LARP_OWNED"]="OTHER";
                        Launcher.ApplyOwnedUltimate(repeated,false);
                        if(repeated.EnvironmentVariables["LARP_OWNED"]!="OTHER")throw new Exception("Disabled DLC changed external preferences");
                        Launcher.ApplyOwnedUltimate(repeated,again.ultimate);
                        Launcher.ApplyOwnedUltimate(repeated,again.ultimate);
                        if(repeated.EnvironmentVariables["LARP_OWNED"]!="OTHER,9PN4LLBR8RCH")throw new Exception("DLC list merge");
                        if(!repeated.Arguments.EndsWith("series-x")||repeated.EnvironmentVariables["BIGGOOSE_WORLDSMITH"]!="1")
                            throw new Exception("Trainer or console preference lost");
                    }
                    savedChoice.Save("series-s",false,ownedUltimate:false);
                    if(new Launcher.LaunchSettings(path).ultimate)throw new Exception("DLC preference did not reset");
                    if(new Launcher.LaunchSettings(path).trainer)throw new Exception("Trainer toggle off lost");
                    File.WriteAllText(path,"[launch]\nmodel=wrong\ntrainer=unknown\ndownload_route=unknown\n");
                    var invalid=new Launcher.LaunchSettings(path);
                    if(invalid.downloadRoute!="auto")throw new Exception("Corrupt download preference");
                    if(invalid.trainer||invalid.model!="series-s")throw new Exception("Corrupt options");
                    var additions=new System.Collections.Generic.Dictionary<string,object>{{"shadowSync","serial"},{"motionGuard","off"}};
                    var payload=new System.Collections.Generic.Dictionary<string,object>{{"deviceOptions",additions}};
                    Launcher.ApplyDeviceOptions(shadow,payload);
                    if(shadow.EnvironmentVariables["LARP_LIGHTING_SPLIT"]!="0"||shadow.EnvironmentVariables["LARP_P11_SPLIT"]!="0"||
                       shadow.EnvironmentVariables["LARP_FG_PAUSE_SPEED"]!="0")throw new Exception("Lighting override or motion guard");
                    additions["shadowSync"]="full"; additions["motionGuard"]="adaptive";
                    var sync=Launcher.LaunchCommand();
                    Launcher.ApplyDeviceOptions(sync,payload);
                    if(sync.EnvironmentVariables["LARP_LIGHTING_3WAY_SYNC"]!="full"||sync.EnvironmentVariables["LARP_FG_PAUSE_SPEED"]!="10")
                        throw new Exception("Full sync and adaptive interpolation");
                    var render=Launcher.LaunchCommand();
                    var switches=new[]{"LARP_PINGPONG_EXCHANGE","LARP_PROMOTE_BINDINGS","LARP_LIGHTING_SPLIT","LARP_P11_SPLIT"};
                    foreach(string key in switches)render.EnvironmentVariables[key]="1";
                    additions["reflectionFix"]="safe"; additions["shoreFix"]="safe";
                    additions["shadowSync"]="serial"; additions["urgentReads"]="on";
                    Launcher.ApplyDeviceOptions(render,payload);
                    foreach(string key in switches)if(render.EnvironmentVariables[key]!="0")throw new Exception("Missing "+key);
                    if(render.EnvironmentVariables["BIGGOOSE_URGENT_READS"]!="1")throw new Exception("Urgent reads");
                    additions["reflectionFix"]="original"; additions["shoreFix"]="targeted";
                    additions["shadowSync"]="parallel"; additions["urgentReads"]="off";
                    Launcher.ApplyDeviceOptions(render,payload);
                    foreach(string key in switches)if(render.EnvironmentVariables[key]!=null)throw new Exception("Stale "+key);
                    if(render.EnvironmentVariables["BIGGOOSE_REFLECTIONS"]!="original"||render.EnvironmentVariables["BIGGOOSE_URGENT_READS"]!="0")
                        throw new Exception("Cannot restore original render path");
                    additions["motionGuard"]="1000";
                    try{Launcher.ApplyDeviceOptions(sync,payload);throw new Exception("Unchecked speed");}catch(InvalidDataException){}
                    if(Launcher.LaunchCommand(trainer:true,language:"zh-CN",trainerLanguage:"en").EnvironmentVariables["BIGGOOSE_TRAINER_LANG"]!="zh-CN")throw new Exception("stale trainer locale");
                    var prefs=Launcher.LaunchCommand(trainer:true,language:"en",trainerCorner:"3",trainerReset:true).EnvironmentVariables;
                    if(prefs["BIGGOOSE_TRAINER_LANG"]!="en" || prefs["BIGGOOSE_TRAINER_CORNER"]!="3" || prefs["BIGGOOSE_TRAINER_KEYS"]!="reset"
                       || Launcher.LaunchCommand(trainer:false,trainerLanguage:"en").EnvironmentVariables["BIGGOOSE_TRAINER_LANG"]!=null)
                        throw new Exception("Trainer preferences");
                    Func<Task> reload=async ()=>{
                        await web.ExecuteScriptAsync("window.resetPending=true");
                        web.Reload();
                        for(int i=0;i<100;i++){
                            await Task.Delay(160);
                            if(await web.ExecuteScriptAsync("!window.resetPending && typeof loaded==='boolean'&&loaded")=="true")return;
                        }
                        throw new Exception("Failed to reload UI");
                    };
                    // Keep real GitHub checks off across reloads. The synthetic
                    // responses below never download or execute an update.
                    await web.ExecuteScriptAsync("localStorage.removeItem(languageKey);localStorage.removeItem(setupKey);localStorage.setItem(preference('daily-updates'),'off')");
                    await reload();
                    await check(@"if($('trainer-enabled').checked||$('presets')||state.profiles||$('components'))throw Error('legacy profiles or trainer default');
                      if(!$('welcome').open||$('setup').open||checking)throw Error('language first');
                      const d=$('welcome');
                      if(d.dispatchEvent(new Event('cancel',{cancelable:true})))throw Error('Esc allowed in language step');
                      await closeSheet(d);show('display');$('search').click();
                      if(!d.open||page!=='home'||$('palette').open||!$('launch').disabled)throw Error('welcome bypass');
                      return 'language required';");
                    await capture("welcome");
                    await check(@"tracks.get($('first-language')).children[1].click();$('next').click();
                      const d=$('setup');
                      if(!scanBusy||!checking||!$('finish').disabled||d.dispatchEvent(new Event('cancel',{cancelable:true})))throw Error('check not locked');
                      for(const key of ['transfer','display','home'])show(key);
                      await closeSheet(d);await $('finish').onclick();
                      if(!d.open||!needsSetup||page!=='home'||localStorage.getItem(setupKey))throw Error('premature confirmation');
                      if([...d.querySelectorAll('[data-dismiss],[data-go]')].some(b=>!b.hidden))throw Error('exposed bypass');
                      let refused=false;
                      try{await call('finishSetup',{revision:formRevision,input:$('input-mode').value});}catch{refused=true;}
                      if(!refused)throw Error('native guard');
                      while(checking)await new Promise(r=>setTimeout(r,80));
                      if(!scanBusy&&!scanDone)throw Error('missing first-run scan');if(language!=='en'||savedLanguage()!=='en'||!d.open||!audit?.ready)throw Error(JSON.stringify(audit));
                      if(scanBusy&&(!$('finish').disabled||canFinish()))throw Error('search still running');
                      return [$('progress').textContent,$('check-runtime-msg').textContent];");
                    await capture("setup-en");
                    await reload();
                    await check(@"if(language!=='en'||!$('setup').open||$('welcome').open)throw Error('resume language');
                      while(checking)await new Promise(r=>setTimeout(r,50));return 'English restored before confirmation';");
                    await check(@"$('back-language').click();tracks.get($('first-language')).children[0].click();$('next').click();
                      if(savedLanguage()!=='zh-CN'||!$('setup').open)throw Error('back to language');
                      while(checking||scanBusy||rescan) await new Promise(r=>setTimeout(r,100));
                      if(!audit?.ready||$('finish').disabled)throw Error(JSON.stringify(audit)||$('progress').textContent);
                      return [$('progress').textContent,audit.game];");
                    await capture("setup");
                    await check(@"const original=call;
                      try{
                       for(const reply of [null,{stopped:true,items:[]},{stopped:false},new Error('scan interrupted')]){
                        call=(op,extra)=>{if(op!=='scan')return original(op,extra);if(reply instanceof Error)throw reply;return reply;};
                        await findSources();await $('finish').onclick();
                        if(scanDone||canFinish()||!$('finish').disabled||!needsSetup||!$('setup').open||localStorage.getItem(setupKey))throw Error('interrupted scan accepted');
                       }
                       let unblock;call=(op,extra)=>op==='scan'?new Promise(r=>unblock=r):original(op,extra);
                       const wait=findSources();await $('finish').onclick();
                       if(!$('finish').disabled||!needsSetup||!scanBusy)throw Error('retry allowed early');
                       unblock({items:[],stopped:false,partial:false,title:true,visited:20});await wait;
                       if(!canFinish()||$('finish').disabled)throw Error('new install needs no old data');
                       for(const field of ['runtimeOk','gameOk','storageOk']){
                        const ok=audit;audit={...ok,ready:false,[field]:false};home();
                        if(!$('finish').disabled||canFinish())throw Error('check failed open '+field);
                        if(field==='runtimeOk'){
                         $('fix-config').click();if(!$('repair-panel').contains($('graphics')))throw Error('no repair form');
                         showRepair(false);
                        }
                        audit=ok;home();
                       }
                       if(state.adapter.nvidia){
                        const old=audit;
                        if(!old.heapOk||old.heapBytes<1073741824||$('heap-row').hidden)throw Error('heap status');
                        audit={...old,heapBytes:0,heapOk:false,ready:false};home();
                        if(canFinish()||!$('finish').disabled)throw Error('undersized heap bypass');
                        let requested=0;
                        call=(op,extra)=>{if(op==='heap'){requested++;return null;}return original(op,extra);};
                        await setHeap('1024');if(requested!==1||heapPending||!audit.ready)throw Error('UAC cancellation handling');
                       }
                       let refused=false;
                       try{await original('finishSetup',{revision:'changed',input:$('input-mode').value});}catch{refused=true;}
                       if(!refused)throw Error('native stale config accepted');
                       return 'cancel, stop, malformed, failure, retry, empty results, stale revision and recovery';
                      }finally{call=original;}");

                    await check(@"const original=call,toggle=$('update-auto');let count=0;
                      if(toggle.checked)throw Error('update preference lost');
                      call=async(op,arg)=>{
                        if(op!=='updateCheck')return original(op,arg);
                        if(needsSetup||arg.manual)throw Error('early update check');
                        count++;return {status:'available',current:'2.1.0.7',version:'2.1.1',size:12582912,notes:{zh:'发现更新',en:'Ready'}};
                      };
                      try{
                        toggle.click();
                        await $('finish').onclick();if(needsSetup||page!=='home'||localStorage.getItem(setupKey)!==pKey())throw Error('setup completion');
                        if($('launch').disabled)throw Error('launch unavailable');
                        await launcherUpdates.automatic();
                        if(count!==1||$('update-sheet').open||!$('launcher-updates').classList.contains('has-update'))throw Error('silent update check');
                        return [state.adapter?.name,$('target-fps').textContent];
                      }finally{call=original;if(toggle.checked)toggle.click();}");
                    await reload();
                    await check(@"if($('setup').open||$('welcome').open||needsSetup)throw Error('onboarding repeated');
                      if(['quality','distance','generation','texture','stream','ghost','workers','base'].some(id=>!$(id+'-range'))||tracks.has($('generator'))||$('save')||$('save-keys')||$('heap-apply')||$('review'))throw Error('selector threshold');
                      if(state.adapter?.dlssMultiplier===0&&!$('generator').querySelector('[value=dlss]').disabled)throw Error('DLSS gating');
                      return 'remembered setup and selector threshold';");
                    await check(@"const original=call,sheet=$('update-sheet'),prior=state,lang=language;
                      let reply='current',download='failed',installs=0,downloads=0,cancel,opened=0,checks=0;
                      const local={zh:'本版说明',en:'Installed build notes'},next={zh:'更新说明\n<em>纯文本</em>',en:'<img src=x> Plain release notes'};
                      const picker=tracks.get($('update-language')).children;
                      let notes=local;
                      const expectNotes=text=>{
                        const field=$('update-notes');
                        if($('update-changes').hidden!==!text||field.textContent!==text||field.children.length)throw Error('update notes '+language+' '+sheet.dataset.stage);
                      };
                      call=async(op,arg)=>{
                        if(op==='updateCheck'){
                          if(!arg?.manual)throw Error('opt-out ignored');
                          checks++;
                          if(reply==='offline')throw Error('offline');
                          return {status:reply,current:'2.1.0.7',version:'2.1.1',size:12582912,notes,body:'Ignored GitHub text'};
                        }
                        if(op==='updateDownload'){downloads++;if(download==='wait')return new Promise(r=>cancel=r);return {status:download};}
                        if(op==='updateCancel'){cancel({status:'cancelled'});return;}
                        if(op==='updateInstall'){installs++;return {status:'busy'};}
                        if(op==='updateRelease'){opened++;return {opened:true};}
                        return original(op,arg);
                      };
                      try{
                        if($('update-auto').checked||!commandList().some(x=>x.alias.includes('release')))throw Error('update command or preference');
                        setLanguage('zh-CN',false);
                        await $('launcher-updates').onclick();
                        if(!sheet.open||sheet.dataset.stage!=='current'||!$('update-download').hidden)throw Error('installed build');
                        expectNotes(local.zh);
                        picker[1].click();expectNotes(local.en);
                        if(checks!==1||$('language').value!=='en'||savedLanguage()!=='en')throw Error('language preference mismatch');
                        reply='offline';await $('update-check').onclick();
                        if(sheet.dataset.stage!=='offline'||$('launch').disabled)throw Error('offline launch');
                        expectNotes('');
                        notes={zh:next.zh};
                        reply='manual';await $('update-check').onclick();await $('update-release').onclick();
                        if(!$('update-download').hidden||opened!==1)throw Error('release page only');
                        expectNotes('');picker[0].click();expectNotes(next.zh);
                        reply='available';
                        for(const missing of ['Legacy GitHub body',null,{en:next.en},{zh:42},{zh:'  '}]){
                         notes=missing;await $('update-check').onclick();expectNotes('');
                        }
                        notes=next;
                        const requested=$('update-check').onclick(),before=checks;
                        picker[1].click();picker[0].click();picker[1].click();await requested;expectNotes(next.en);
                        setLanguage('zh-CN',false);expectNotes(next.zh);
                        if($('update-language').value!=='zh-CN')throw Error('update picker out of sync');
                        picker[1].click();expectNotes(next.en);
                        if(checks!==before||downloads||$('update-download').hidden||
                           !$('update-version').textContent.includes('12.0 MiB')||!$('update-title').textContent.includes('Launcher'))throw Error('update offer');
                        await $('update-download').onclick();
                        if(sheet.dataset.stage!=='failed'||!$('update-install').hidden)throw Error('failed verification');
                        download='wait';const pending=$('update-download').onclick();
                        await closeSheet(sheet);await $('launcher-updates').onclick();
                        if($('update-progress').hidden||$('update-cancel').hidden)throw Error('background download');
                        picker[0].click();expectNotes(next.zh);
                        await $('update-cancel').onclick();await pending;
                        if(sheet.dataset.stage!=='cancelled'||!$('update-install').hidden)throw Error('cancellation');
                        download='ready';await $('update-download').onclick();state={...prior,busy:true};home();await $('update-install').onclick();
                        if(!$('update-install').disabled||installs||downloads!==3)throw Error('install while busy');
                        state=prior;home();await $('update-install').onclick();
                        if(installs!==1||sheet.dataset.stage!=='busy')throw Error('explicit install');
                        return 'updates offline, manual, current, localized notes, missing language, text safety, retry, cancel, busy and restart confirmation';
                      }finally{sheet.close();state=prior;call=original;setLanguage(lang,true);}");
                    await reload();
                    // Use the real serialized installed notes without depending on
                    // the current public release, then switch the open panel.
                    var installed=new UpdateFeed.Result(new Version(System.Diagnostics.FileVersionInfo.GetVersionInfo(
                        Application.ExecutablePath).FileVersion),"current"){notes=UpdateFeed.InstalledNotes()};
                    var notePayload=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(installed);
                    await check("const installed="+notePayload+@";
                      const original=call;
                      try{
                        setLanguage('zh-CN',false);
                        call=async(op,arg)=>op==='updateCheck'?installed:original(op,arg);
                        await $('launcher-updates').onclick();
                        if(!$('update-sheet').open||$('update-notes').textContent!==installed.notes.zh.trim())throw Error('embedded Chinese');
                        return 'embedded Chinese release notes';
                      }finally{call=original;}");
                    await capture("update-zh");
                    await check("const installed="+notePayload+@";
                      setLanguage('en',false);
                      if($('update-notes').textContent!==installed.notes.en.trim()||$('update-changes').hidden)throw Error('embedded English');
                      return 'embedded English release notes';");
                    await capture("update-en");
                    await check(@"$('update-sheet').close();setLanguage(savedLanguage(),false);return 'restored language';");
                    await check(@"const k=await call('trainerBindings');
                      if(k.menu!==4||k.action!==3||!k.revision)throw Error('trainer key defaults');
                      const changed=await call('saveTrainerBindings',{menu:'6',action:'8',revision:k.revision});
                      if(changed.menu!==6||changed.action!==8)throw Error('trainer keys');
                      await call('saveTrainerBindings',{menu:'4',action:'3',revision:changed.revision});
                      const fp=await call('modBindings',{group:'wsfp'});
                      await call('saveModBindings',{group:'wsfp',revision:fp.revision,changes:{key_fp:'F8'}});
                      const summary=await call('modKeySummaries',{groups:'wsfp,invalid,pocket'});
                      if(summary.wsfp.values[0]!=='F8'||summary.invalid||summary.pocket.values.length!==17)throw Error('mod summaries');
                      const savedFp=await call('modBindings',{group:'wsfp'});
                      await call('saveModBindings',{group:'wsfp',revision:savedFp.revision,changes:{key_fp:'F5'}});
                      await addons.loadKeys();
                      return 'WorldSmith default keys, change, reload and reset';");
                    await check(@"const model=$('console-model'),selector=tracks.get(model);
                      if(model.value!=='series-s'||!selector||selector.children.length!==2||$('overlay').value!=='off'||$('trainer-enabled').checked)throw Error('launch defaults');
                      const base=graphicsFit(fitInputs()).estimate;
                      selector.children[1].click();$('trainer-enabled').click();
                      $('overlay').value='mini';$('overlay').onchange();
                      const saved=await call('state');
                      if(!saved.trainerEnabled||saved.consoleModel!=='series-x'||renderOptions().consoleModel!=='series-x'||!allowsNative())throw Error('model selection');
                      if(graphicsFit(fitInputs()).estimate!==base+30||$('quality-note').textContent.includes('DLAA'))throw Error('Series X cost or FSR message');
                      if(!commandList().some(x=>x.alias.includes('Series X')))throw Error('missing search');
                      return 'Series X, budget and trainer saved';");
                    await capture("series-x");
                    await reload();
                    await check(@"if(!$('trainer-enabled').checked||$('trainer-dot').hidden||$('console-model').value!=='series-x'||$('overlay').value!=='mini')throw Error('options not restored');
                      const original=call,events=[];
                      try{
                        call=async(op,extra)=>{if(op==='launch'){events.push(extra.trainer);return state;}if(op!=='collapse')return original(op,extra);};
                        await operate('launch');await operate('launch');
                      }finally{call=original;}
                      if(events.join(',')!=='on,on'||!$('trainer-enabled').checked)throw Error('trainer disabled after launch');
                      $('trainer-enabled').click();tracks.get($('console-model')).children[0].click();
                      $('overlay').value='off';$('overlay').onchange();
                      const saved=await call('state');
                      if(saved.trainerEnabled||saved.consoleModel!=='series-s'||allowsNative())throw Error('Series S restore');
                      return 'two launches retain the enabled single-player mod';");
                    await reload();
                    await check(@"if($('trainer-enabled').checked||$('console-model').value!=='series-s'||$('overlay').value!=='off')throw Error('saved off not restored');
                      return 'explicit disable persists';");
                    await check(@"await loadAdvanced();
                      const saved=await call('advanced'),box=$('fullscreen'),old=saved.values.display_mode||'default';
                      const collapse=$('collapse').checked;
                      if(box.disabled||box.indeterminate||box.checked!==(old!=='windowed'))throw Error('fullscreen initial');
                      if(box.checked)box.click();else{box.click();box.click();}
                      if(!await flushAdvanced()||(await call('advanced')).values.display_mode!=='windowed')throw Error('windowed persistence');
                      box.click();box.click();box.click();
                      if(!await flushAdvanced()||(await call('advanced')).values.display_mode!=='borderless'||$('collapse').checked!==collapse)throw Error('fullscreen persistence');
                      show('display');await loadAdvanced();
                      const group=$('adv-group-display');if(!group.open)group.querySelector('summary').click();
                      const mode=$('adv-display_mode');
                      if(mode.value!=='borderless')throw Error('advanced sync');
                      for(const v of ['windowed','default',old]){
                        mode.value=v;mode.onchange();if(!await flushAdvanced()||box.checked!==(v!=='windowed'))throw Error('reverse sync '+v);
                      }
                      if(group.open)group.querySelector('summary').click();
                      show('home');await loadAdvanced();
                      if(((await call('advanced')).values.display_mode||'default')!==old)throw Error('mode restoration');
                      const busy=state.busy;state.busy=true;advancedEditor.syncMode();
                      if(!box.disabled)throw Error('fullscreen should be read-only while playing');
                      state.busy=busy;advancedEditor.syncMode();
                      return 'Fullscreen, windowed, fast changes, advanced and busy state';");
                    await capture("home");
                    await check(@"const original=call,prior=state,lang=language,key=preference('dismissed-gpu-run');
                      const oldDismissed=dismissedGpuRun,stored=localStorage.getItem(key),writes=[];
                      const fixture={...prior,lastRun:'aaaa111111',lastHadFg:true,config:{...prior.config,gpuFallback:true,
                        values:{...prior.config.values,'frame.generation':'2x','frame.generator':'fsr','display.upscaler':'fsr','display.mode':'native'}}};
                      let exports=0;
                      call=async(op,args)=>{
                        if(op==='exportLog'){exports++;return false;}
                        if(op==='save'){writes.push(args.changes);Object.assign(fixture.config.values,args.changes);}
                        if(op==='save'||op==='state')return {...fixture};
                        return original(op,args);
                      };
                      const panel=$('gpu-recovery'),fg=$('recovery-fg'),dred=$('recovery-dred');
                      renderDeviceOptions();
                      const picker=$('device-gpuCrashDiagnostics'),old=picker.value;
                      try{
                        dismissedGpuRun='';state={...fixture};fillForm();home();
                        for(const code of [null,'0x00000000','0xC0000005','0x887A00050']){
                          fixture.lastExit=code;await refresh();if(!panel.hidden)throw Error('unrelated exit');
                        }
                        for(const code of ['0x887A0005','0x887A0006','0x887A0007','0x887A0020']){
                          fixture.lastExit=code;await refresh();
                          if(panel.hidden||!panel.innerText.includes(code)||fg.hidden||writes.length)throw Error('missing or automatic recovery '+code);
                        }
                        if(!fg.textContent.includes('关闭'))throw Error('Chinese recovery');
                        setLanguage('en',false);
                        if(!fg.textContent.includes('Turn off')||panel.scrollWidth>panel.clientWidth)throw Error('English recovery');
                        await $('recovery-export').onclick();
                        if(exports!==1||$('export-log').disabled)throw Error('export');
                        picker.value='on';picker.onchange();if(!dred.hidden)throw Error('full diagnostic downgrade');
                        picker.value='off';picker.onchange();dred.click();
                        if(!dred.hidden||readDeviceOptions().gpuCrashDiagnostics!=='hw'||writes.length)throw Error('basic diagnostics');
                        await fg.onclick();
                        if(writes.length!==1||Object.keys(writes[0]).join()!=='frame.generation'||value('frame.generation')!=='off'||!fg.hidden)
                          throw Error('changed unrelated settings');
                        $('recovery-dismiss').click();home();
                        if(!panel.hidden||localStorage.getItem(key)!==fixture.lastRun)throw Error('dismissal not saved');
                        fixture.lastRun='bbbb222222';fixture.lastHadFg=false;await refresh();
                        if(panel.hidden||!fg.hidden)throw Error('repeat failure or FG already off');
                        state.busy=true;home();if(!panel.hidden)throw Error('recovery shown while running');
                        return 'GPU exits, opt-in recovery, diagnostics, export and per-run dismissal';
                      }finally{
                        call=original;state=prior;dismissedGpuRun=oldDismissed;
                        if(stored===null)localStorage.removeItem(key);else localStorage.setItem(key,stored);
                        const restore=$('device-gpuCrashDiagnostics');restore.value=old;restore.onchange();
                        fillForm();setLanguage(lang,false);home();
                      }");
                    await check(@"const original=state.adapter;
                      const before=Object.fromEntries(Object.keys(fields).map(id=>[id,$(id).value]));
                      if(!original)return 'No adapter';
                      $('resolution').value='3840x2160';$('generator').value='fsr';setRates('2x');
                      $('upscaler').value='fsr';$('quality').value='balanced';
                      if(!await persistGraphics())throw Error('could not set VRAM fixture');
                      state.adapter={...original,gib:8,budgetGiB:6.8};home();
                      if($('fit-apply').hidden||$('fit-apply').disabled||$('memory-fit').dataset.risk!=='over')throw Error('budget not visible');
                      await applyMemoryFit();
                      if(value('frame.generation')!=='off'||value('display.resolution')!=='3840x2160')throw Error('VRAM reduction');
                      await restoreGraphics();
                      if(value('frame.generation')!=='2x'||value('display.resolution')!=='3840x2160')throw Error('VRAM undo');
                      state.adapter=original;
                      for(const [id,v] of Object.entries(before))if(id!=='generation')$(id).value=v;
                      setRates(before.generation,true);
                      if(!await persistGraphics())throw Error('VRAM fixture restore');
                      show('home');return 'reversible VRAM recommendation';");
                    await check(@"window.snapshot75=Object.fromEntries(Object.keys(fields).map(id=>[id,$(id).value]));
                      if($('resolution').options.length!==15||$('upscaler').options.length!==4)throw Error('preset count');
                      for(const [m,s] of [['quality','1280 × 720'],['balanced','1120 × 624'],['performance','960 × 544'],['ultra performance','640 × 368'],['ultra quality','1472 × 832']]){
                        if(pictureSize('xess',m,'1920x1080')!==s)throw Error('grid '+m);
                      }
                      $('resolution').value='1920x1200';$('base').value='20';
                      $('generator').value='fsr';setRates('2x');$('quality').value='native';
                      $('upscaler').value='xess';await $('upscaler').onchange();
                      const r=await call('check',{input:'auto'});
                      if(!r.runtimeOk||value('display.mode')!=='quality'||value('display.upscaler')!=='xess'||value('frame.generation')!=='2x')throw Error('XeSS SR '+r.runtime);
                      return 'XeSS SR + FSR FG and native fallback, 16:10, 20 FPS and tile alignment';");
                    var srFile=Path.Combine(root,"xess","libxess.dll");
                    File.Move(srFile,srFile+".qa");
                    try{
                        await check(@"const r=await call('check',{input:'auto'});if(r.runtimeOk||!r.runtime.includes('libxess.dll'))throw Error('missing SR accepted');
                          tracks.get($('upscaler')).children[3].click();await graphicsWrite;
                          const s=await call('check',{input:'auto'});
                          if(!s.runtimeOk||value('display.upscaler')!=='off'||value('frame.generation')!=='off'||!$('quality-range').disabled||!$('generation').disabled||!$('generator').disabled||!$('render-summary').textContent.includes('TAAU'))throw Error('TAAU '+s.runtime);
                          return 'TAAU works without XeSS SR and turns off FG';");
                        await capture("taau");
                    }finally{File.Move(srFile+".qa",srFile);}
                    await check(@"$('upscaler').value='xess';await $('upscaler').onchange();if($('generation').value!=='off'||$('quality-range').disabled)throw Error('re-enable');
                       if(state.adapter.mfgCompatible&&state.components.mfg.ready){
                         $('dlss-addon').value='mfg';await $('dlss-addon').onchange();
                         $('generator').value='dlss';setRates('2x');await persistGraphics();
                         const r=await call('check',{input:'auto'});
                         if(!r.runtimeOk||maxGeneration('dlss')!==4||value('frame.generator')!=='dlss')throw Error('MFG path '+r.runtime);
                       }
                       $('resolution').value='1920x1080';$('base').value='30';await persistGraphics();
                       return 'MFG setup without loading third-party DLLs';");
                    if(await web.ExecuteScriptAsync("$('dlss-addon').value==='mfg'")=="true"){
                        var envMfg=Launcher.LaunchCommand(extension:"mfg").EnvironmentVariables;
                        var envInt=Launcher.LaunchCommand(extension:"m-int8").EnvironmentVariables;
                        if(!File.Exists(envMfg["LARP_MFG_UNLOCKER"])||envMfg["LARP_DLSS_INT8"]!=null||envInt["LARP_MFG_UNLOCKER"]!=null||envInt["LARP_DLSS_INT8_FG"]!="1"||envInt["LARP_DLSS_INT8"]!="m-int8")throw new Exception("extension command");
                        await capture("xess-mfg");
                    }
                    await check(@"$('dlss-addon').value='stock';await $('dlss-addon').onchange();
                       for(const [id,v] of Object.entries(window.snapshot75))if(id!=='generation')$(id).value=v;
                       setRates(window.snapshot75.generation,true);await persistGraphics();
                       if(value('display.upscaler')!==window.snapshot75.upscaler)throw Error('restore');
                       show('display');await loadAdvanced();
                       if(!$('adv-status')||document.querySelectorAll('#advanced details').length!==10)throw Error('advanced missing '+$('adv-status')?.textContent);
                       if($('device-options').querySelectorAll('select').length!==21||!$('device-shadowSync')||!$('device-motionGuard')||!$('device-urgentReads')||!$('device-lowMemory'))throw Error('missing launch preferences');
                       const audio=$('device-audioTiming'),prior=audio.value;
                       try{
                        for(const mode of ['on','off','']){
                         audio.value=mode;audio.onchange();
                         if((readDeviceOptions().audioTiming||'')!==mode)throw Error('audio timing override');
                        }
                       }finally{audio.value=prior;audio.onchange();}
                       const search=$('adv-search');search.value='frame_warp';search.oninput();
                       if(!$('adv-frame_warp')||!$('adv-frame_warp_reach'))throw Error('advanced search');
                       search.value='';search.oninput();
                       return 'advanced panel present';");
                    await capture("graphics");
                    await check(@"const keys={hdr_peak_brightness:'2500',hdr_black_level:'45',hdr_brightness:'75',hdr_paper_white:'203',
                         perf_alerts:'always',left_stick_sensitivity:'175%',left_stick_curve:'quadratic',
                         right_stick_sensitivity:'60%',right_stick_curve:'linear'};
                       const original=(await call('advanced')).values;
                       for(const name of ['display','sticks']){
                         const group=$('adv-group-'+name);
                         if(!group.open)group.querySelector('summary').click();
                       }
                       try{
                         for(const [k,v] of Object.entries(keys)){
                           const sel=$('adv-'+k),range=$(sel.id+'-range'),index=Array.from(sel.options).findIndex(o=>o.value===v);
                           if(index<0)throw Error('missing '+k+' choice '+v);
                           if(k==='perf_alerts'||k.endsWith('_curve'))tracks.get(sel).children[index].click();
                           else{if(!range)throw Error('missing slider '+k);range.value=index;range.onchange();}
                         }
                         if(!await flushAdvanced())throw Error('advanced write');
                         const saved=(await call('advanced')).values;
                         for(const [k,v] of Object.entries(keys))if(saved[k]!==v)throw Error('advanced mismatch '+k);
                       }finally{
                         for(const k of Object.keys(keys)){
                           const sel=$('adv-'+k);sel.value=original[k]||'default';sel.onchange();
                         }
                         if(!await flushAdvanced())throw Error('restore advanced settings');
                         await loadAdvanced();
                         for(const name of ['display','sticks']){
                           const group=$('adv-group-'+name);
                           if(group.open)group.querySelector('summary').click();
                         }
                       }
                       return 'HDR, alerts and controller sticks through native settings.ini';");
                    await check(@"const key=preference('prefetch'),old=localStorage.getItem(key),picker=$('prefetch'),current=picker.value;
                       try{
                         for(const [mode,match] of [['off','启动可能更久'],['auto','保留基础管线和阴影']]){
                           picker.value=mode;picker.onchange();
                           if(localStorage.getItem(key)!==mode||!$('prefetch-help').textContent.includes(match))
                             throw Error('pipeline policy '+mode+' '+$('prefetch-help').textContent);
                         }
                       }finally{
                         picker.value=current;picker.onchange();
                         if(old===null)localStorage.removeItem(key);else localStorage.setItem(key,old);
                       }
                       return 'pipeline selection and auto-save';");
                    await check(@"$('adv-group-render').querySelector('summary').click();$('advanced').scrollIntoView({block:'start'});return 'reconstruction';");
                    await capture("advanced");
                    await check(@"$('adv-group-render').querySelector('summary').click();$('device-options').querySelector('details').open=true;$('device-options').scrollIntoView({block:'start'});return 'host';");
                    await capture("devices");
                    await check(@"const history=$('settings-history'),key=preference('history-v1'),oldHistory=localStorage.getItem(key);
                       const baseline=await call('settingsSnapshot'),folder=config().directory,lang=language;
                       const run=async id=>{
                         const button=$(id);
                         if(!button||button.disabled||button.hidden)throw Error('unavailable '+id);
                         await button.onclick();
                       };
                       const verify=async defaults=>{
                         const saved=await call('settingsSnapshot'),fresh=await call('state'),options=renderOptions();
                         const model=defaults?'series-s':'series-x',base=defaults?'30':'40',memory=defaults?'':'on';
                         const mode=defaults?'default':'windowed',overlay=defaults?'off':'mini';
                         if(!folder||config().directory!==folder||fresh.config.directory!==folder||language!==lang||saved.title!==baseline.title)
                           throw Error('reset changed the game directory, title or language');
                         if(saved.model!==model||fresh.consoleModel!==model||options.consoleModel!==model||
                            saved.trainer!==!defaults||$('trainer-enabled').checked!==!defaults||$('overlay').value!==overlay)
                           throw Error('launch state after '+(defaults?'reset':'undo'));
                         if((options.deviceOptions.lowMemory||'')!==memory||$('device-lowMemory').value!==memory)
                           throw Error('low memory after '+(defaults?'reset':'undo'));
                         if(saved.graphics['frame.base_fps']!==base||$('base').value!==base||
                            (saved.advanced.display_mode||'default')!==mode||advancedEditor.setting('display_mode')!==mode||
                            $('fullscreen').checked!==defaults)throw Error('graphics after '+(defaults?'reset':'undo'));
                       };
                       for(let i=0;i<51;i++){
                         $('settings-name').value='saved-'+i;
                         await run('capture-settings');
                       }
                       const recent=JSON.parse(localStorage.getItem(key));
                       if(recent.length!==50||history.options.length!==50||recent[0].name!=='saved-50'||recent[49].name!=='saved-1')
                         throw Error('latest 50 settings snapshots');
                       $('settings-name').value='1080p custom';
                       await run('capture-settings');
                       const original=history.options[0]?.value;
                       if(!original||!history.options[0].textContent.startsWith('1080p custom'))throw Error('missing named snapshot');
                       $('settings-name').value='工作室';await run('rename-settings');
                       if(!history.options[0].textContent.startsWith('工作室'))throw Error('renaming snapshot');
                       try{
                         $('console-model').value='series-x';$('trainer-enabled').checked=true;await $('console-model').onchange();
                         $('device-lowMemory').value='on';$('device-lowMemory').onchange();
                         $('overlay').value='mini';$('overlay').onchange();
                         $('base').value='40';if(!await persistGraphics())throw Error('configure base FPS');
                         $('fullscreen').checked=false;$('fullscreen').onchange();
                         if(!await flushAdvanced())throw Error('configure display mode');
                         await verify(false);
                         const realCall=call;
                         try{
                           // Substitute only the native file picker. All writes go through the real bridge.
                           call=async(op,payload)=>op==='readGraphicsShare'?{model:'series-s',graphics:{
                             ...(await realCall('settingsSnapshot')).graphics,'frame.base_fps':'30','display.upscaler':'fsr',
                             'display.mode':'balanced','frame.generator':'default','frame.generation':'off'}}:realCall(op,payload);
                           await run('import-graphics');
                           if(!$('graphics-preview').open||!$('share-diff').children.length)throw Error('no import preview');
                           await verify(false);
                           await run('apply-graphics');
                           const imported=await realCall('settingsSnapshot');
                           if(imported.model!=='series-s'||imported.graphics['frame.base_fps']!=='30'||!imported.trainer||
                              imported.advanced.display_mode!=='windowed'||$('overlay').value!=='mini'||config().directory!==folder)
                             throw Error('graphics import boundaries');
                           await run('undo-settings');await verify(false);
                         }finally{call=realCall;}
                         await run('reset-settings');await verify(true);
                         if(history.hidden||!history.value||history.value===original||history.selectedIndex!==0||$('settings-actions').querySelector('.segments'))throw Error('missing automatic undo snapshot');
                         await run('undo-settings');await verify(false);
                       }finally{
                         history.value=original;await run('undo-settings');
                         if(oldHistory===null)localStorage.removeItem(key);else localStorage.setItem(key,oldHistory);
                       }
                       return 'defaults and undo restore launch, low RAM and graphics while preserving game folder';");
                    await reload();
                    await check(@"show('display');await loadAdvanced();return 'reload original settings history';");
                    await check(@"const checkOptions=extra=>call('check',{input:'auto',...extra});
                       const ok=await checkOptions({workers:'8',fsr:'3.1',prefetch:'lazy'});
                       if(!ok.runtimeOk)throw Error(ok.runtime);
                       for(const invalid of [{workers:'98'},{prefetch:'invalid'},{fsr:'5.9'}]){
                         if((await checkOptions(invalid)).runtimeOk)throw Error('unchecked '+JSON.stringify(invalid));
                       }
                       return 'preflight uses the selected recording, FSR and pipeline options';");
                    await check(@"const change=(name,v)=>{const s=$('device-'+name);s.value=v;s.onchange();};
                       const inspect=()=>call('check',{input:'auto'});
                       const before=await inspect();
                       if(!before.runtimeOk||!before.reflectionSafe)throw Error('missing default reflection fix '+before.runtime);
                       change('reflectionFix','original');change('shoreFix','targeted');change('shadowSync','parallel');
                       $('apply-lighting-fix').click();
                       const enabled=await inspect();
                       if(!enabled.runtimeOk||!enabled.reflectionSafe||!enabled.shoreSafe||!enabled.serialLighting)
                         throw Error('incomplete bundle '+JSON.stringify(enabled));
                       $('undo-lighting-fix').click();
                       const restored=await inspect();
                       if(!restored.runtimeOk||restored.reflectionSafe||restored.shoreSafe||restored.serialLighting)
                         throw Error('restore failed');
                       for(const name of ['reflectionFix','shoreFix','shadowSync'])change(name,'');
                       return 'render defaults, bundle and original cache keys';");
                    await check(@"show('home');return page;");

                    await check(@"for(const lang of ['zh-CN','en']){
                       setLanguage(lang,true);
                       const q=$('quality-range'),width=q.getBoundingClientRect().width,original=value('display.mode');
                       if(q.step!=='any'||width<40)throw Error('no continuous slider');
                       // FSR ends at Ultra Quality (4). Supported DLSS modes can also reach Native (5).
                       const max=Number(q.max);
                       if(![4,5].includes(max))throw Error('unexpected quality range '+max);
                       for(const v of [0.04,0.17,1.25,1.92,2.55,3.46,3.98,max-0.1,max-0.6,2.81,0.88]){
                        q.value=v;q.oninput();syncControls();
                        if(Math.abs(q.valueAsNumber-v)>0.001||Math.abs(q.getBoundingClientRect().width-width)>0.5||value('display.mode')!==original)throw Error('drag jump '+lang+' '+v);
                       }
                       q.onpointercancel();
                       if(rangeOrder.quality[q.valueAsNumber]!==original)throw Error('cancel failed');
                      }
                      setLanguage('zh-CN',true);
                      const q=$('quality-range');window.beforeDrag=value('display.mode');
                      q.value=3.79;q.oninput();q.onchange();await graphicsWrite;
                      if(value('display.mode')!=='ultra quality'||q.value!=='4')throw Error('snap failed');
                      sessionStorage.setItem('beforeDrag',window.beforeDrag);
                      return 'stable bilingual continuous drag, reversal, cancel, snap and save';");
                    await reload();
                    await check(@"const q=$('quality-range');if(value('display.mode')!=='ultra quality'||q.value!=='4')throw Error('not persisted');
                      q.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowLeft',cancelable:true}));await graphicsWrite;
                      if(value('display.mode')!=='quality')throw Error('keyboard step');
                      q.value=rangeOrder.quality.indexOf(sessionStorage.getItem('beforeDrag'));q.onchange();await graphicsWrite;
                      sessionStorage.removeItem('beforeDrag');return 'slider persistence + keyboard';");

                    await check(@"$('search').click();if(!$('palette').open)throw Error('palette');
                      $('query').value='帧';$('query').oninput();
                      if($('results').children.length<2)throw Error('search');
                      return 'search';");
                    await capture("palette");
                    await check(@"$('query').value='2048';$('query').oninput();$('query').onkeydown({key:'Enter',preventDefault(){}});
                      if(state.adapter.nvidia&&!$('setup').open)throw Error('heap is not in checks');while(checking)await new Promise(r=>setTimeout(r,50));show('home');
                      while(heapPending)await new Promise(r=>setTimeout(r,50));return 'search navigation';");
                    if(Launcher.HeapSufficient(1073741823L)||Launcher.HeapSufficient(0)||!Launcher.HeapSufficient(1073741824L)||!Launcher.HeapSufficient(1610612736L))throw new Exception("heap threshold");
                    var hidden=Launcher.LaunchCommand(language:"en");
                    var safe=hidden.EnvironmentVariables;
                    if(!hidden.CreateNoWindow||hidden.UseShellExecute||safe["BIGGOOSE_BACKGROUND"]!="1"||safe["BIGGOOSE_LANGUAGE"]!="en"||Launcher.LaunchCommand().EnvironmentVariables["BIGGOOSE_LANGUAGE"]!="zh-CN")throw new Exception("Window, language or pipeline trace flags");
                    if(safe["BIGGOOSE_FRAME_TRACE"]!=null)throw new Exception("Frame sampling enabled");
                    await check(@"tracks.get($('language')).children[1].click();if($('heading').textContent!=='Home')throw Error('English');
                      const leftovers=[];
                      for(const p of Object.keys(pages)){
                        show(p);await new Promise(r=>setTimeout(r,220));
                        const walker=document.createTreeWalker(document.querySelector('main'),NodeFilter.SHOW_TEXT);
                        while(walker.nextNode()){
                          const n=walker.currentNode;
                          if(n.parentElement.offsetWidth&& !n.parentElement.closest('pre,#log-rows,#key-file,#save-list small,#cache-list small,#mods-list small')&&/[\u4e00-\u9fa5]/.test(n.data))leftovers.push(n.data);
                        }
                      }
                      show('display');
                      if(leftovers.length)throw Error('translation '+leftovers.join('/'));
                      if(tracks.get($('reflex')).children[0].textContent!=='Off')throw Error('English switch');
                      return 'All pages in English';");
                    await capture("display-en");
                    await check(@"show('home');if(!$('fullscreen').parentElement.textContent.includes('Start fullscreen'))throw Error('fullscreen translation');return $('export-log').textContent;");
                    await capture("home-en");
                    await check(@"show('display');return page;");
                    await check(@"tracks.get($('language')).children[0].click();if($('heading').textContent!=='画面与性能')throw Error('restore Chinese');show('home');return language;");
                    if(form.FormBorderStyle!=FormBorderStyle.None || form.MaximizeBox)throw new Exception("window chrome");
                    await check(@"if($('warm')||document.querySelector('nav [data-page=setup]')||!$('audit'))throw Error('legacy actions');
                      $('audit').click();if(!$('setup').open)throw Error('audit click');
                      while(checking)await new Promise(r=>setTimeout(r,50));$('finish').click();
                      document.querySelector('[data-page=keymap]').click();for(let i=0;i<100&&!$('keys').querySelector('[name=MoveUp]');i++)await new Promise(r=>setTimeout(r,50));
                      if(page!=='keymap'||!$('keys').childElementCount||!keyData.defaults.A.includes('Space')||!keyData.defaults.Y.includes('E'))throw Error('no keyboard editor '+$('message').textContent);
                      return $('keys').childElementCount;");
                    await capture("bindings");
                    await check(@"const input=$('keys').querySelector('[name=MoveUp]'),saved=input.value;
                      input.value='F12';input.oninput();await new Promise(r=>setTimeout(r,550));await bindingWrite;if(keyData.keys.MoveUp!=='F12')throw Error($('key-status').textContent);show('home');
                      show('keymap');while(!keyData)await new Promise(r=>setTimeout(r,40));if(keyData.keys.MoveUp!=='F12')throw Error('binding save');
                      $('keys').querySelector('[name=MoveUp]').value=saved;show('display');await bindingWrite;await new Promise(r=>setTimeout(r,50));if(page!=='display'||keyData.keys.MoveUp!==saved)throw Error('page exit save');
                      for(const [key,rate] of [['mvfg','6x'],['xess','2x'],['fsr','2x']]){
                       $('generator').value=key;setRates(rate);updateActions();
                       if($('generation').value!==rate||!$('generation-range'))throw Error('rate '+key);
                       await persistGraphics();
                       if(value('frame.generator')!==key||value('frame.generation')!==rate)throw Error('selection '+key);
                       const report=await call('check',{input:'auto'});if(!report.runtimeOk)throw Error(report.runtime);
                      }
                      $('generator').value='default';setRates('default');updateActions();await persistGraphics();show('home');
                      return 'bindings + 6x MVFG, XeSS, FSR runtime config';");
                    await check(@"show('transfer');while(scanBusy)await new Promise(r=>setTimeout(r,100));if(!scanDone)throw Error($('scan-status').textContent);
                      return [$('scan-status').textContent,sources.length];");
                    await check(@"while(measuring)await new Promise(r=>setTimeout(r,50));
                      if(!usageById.get('')||$('cache-local').querySelectorAll('.usage-legend strong').length!==4)throw Error('usage breakdown');
                      if(cacheSize(321849738)!=='306.94 MiB'||cacheSize(1073741824)!=='1.00 GiB')throw Error('usage units');
                      for(const row of $('cache-list').querySelectorAll('.lib'))if(!row.textContent.includes('可合并')||!row.textContent.includes('缓存合计'))throw Error('incomplete usage');
                      return ['cache usage',usageById.size,vodkaSites.length];");
                    await capture("transfer");
                    await check(@"$('cache-list').scrollIntoView({block:'center'});return 'mergeable records';");
                    await capture("transfer-pipelines");
                    await check(@"show('home');return 'home';");

                    form.ClientSize=new System.Drawing.Size(720,530);
                    await Task.Delay(200);
                    await check(@"for(const name of Object.keys(pages)){
                       show(name);if(document.documentElement.scrollWidth>innerWidth||$('canvas').scrollWidth>$('canvas').clientWidth)throw Error('overflow '+name);
                      }
                      show('home');const orig=state.adapter;state.adapter={name:'Radeon test',upscaler:'fsr',dlssMultiplier:0,gib:8};home();
                      if(value('display.upscaler')==='dlss'){
                       $('gpu-action').click();await graphicsWrite;if(value('display.upscaler')!=='fsr')throw Error('Radeon switch');$('upscaler').value='dlss';await $('upscaler').onchange();
                      }
                      state.adapter=orig;fillForm();home();return 'compact layout + Radeon simulation';");
                    await check(@"show('home');return page;");
                    await capture("compact");
                    // Exercise real WebView layout, including heights below the normal launch size.
                    foreach(var size in new[]{new System.Drawing.Size(480,520),new System.Drawing.Size(640,480),
                        new System.Drawing.Size(800,575),new System.Drawing.Size(900,640),new System.Drawing.Size(1024,650),
                        new System.Drawing.Size(1366,740),new System.Drawing.Size(1600,855)}){
                        form.ClientSize=size;
                        await Task.Delay(120);
                        await check(@"const errors=[];
                          const test=(el,msg)=>{if(el&&el.clientWidth>0&&el.scrollWidth>el.clientWidth+2)errors.push(msg+' '+el.clientWidth+'+'+(el.scrollWidth-el.clientWidth))};
                          for(const code of ['zh-CN','en']){
                           setLanguage(code,false);
                           for(const name of Object.keys(pages)){
                            show(name);
                            await new Promise(r=>setTimeout(r,name==='keymap'?140:35));
                            if(name==='display'){
                              await loadAdvanced();
                              for(const group of document.querySelectorAll('#advanced details'))if(!group.open)group.querySelector('summary').click();
                              for(const group of document.querySelectorAll('#device-options details'))group.open=true;
                              if(document.querySelectorAll('#advanced select').length!==117)throw Error('incomplete advanced controls');
                            }
                            if(name==='keymap'&&$('key-preferences'))$('key-preferences').open=true;
                            const p=code+' '+name+' ';
                            test(document.documentElement,p+'document');test($('canvas'),p+'main');test(document.querySelector('aside'),p+'sidebar');
                            for(const el of document.querySelectorAll('.step-range,.step-range output,.page:not([hidden]) .panel,.hero,.fields,.binding-filters,.binding-row,.binding-head,.console-tools,#log-output,.console-bottom,.log-line,.adv-row,.device-group,.adv-body,#key-preferences,header,.game-links,.system-overview,.sheet-actions,.actionbar,aside nav button'))
                             test(el,p+el.className+' '+el.tagName);
                            if(getComputedStyle($('canvas')).scrollbarWidth!=='none')errors.push('scrollbar');
                            const header=document.querySelector('header').getBoundingClientRect(), close=$('close-window').getBoundingClientRect();
                            if(close.right>innerWidth||header.bottom>innerHeight)errors.push(p+'window buttons clipped');
                           }
                           show('setup');while(checking)await new Promise(r=>setTimeout(r,40));
                           test($('setup').querySelector('.sheet-body'),code+' sheet');
                           for(const el of $('setup').querySelectorAll('.system-overview,.check,.sheet-actions'))test(el,code+' '+el.className);
                           await closeSheet($('setup'));
                           const original=call,sheet=$('update-sheet');
                           call=async(op,arg)=>op==='updateCheck'?
                            {status:'available',current:'2.1.0.7',version:'2.1.1',size:12582912,notes:{zh:'更'.repeat(900),en:'x'.repeat(900)}}:original(op,arg);
                           try{
                            await $('launcher-updates').onclick();
                            if(!sheet.open||sheet.dataset.stage!=='available'||$('update-changes').hidden||$('update-notes').textContent.length!==900)throw Error('update sheet');
                            for(const el of sheet.querySelectorAll('.sheet-title,.sheet-body,.sheet-actions,#update-card,#update-notes'))test(el,code+' updates '+(el.id||el.className));
                            if(sheet.querySelector('.sheet-actions').getBoundingClientRect().bottom>innerHeight)errors.push(code+' update actions clipped');
                           }finally{call=original;sheet.close();}
                          }
                          setLanguage('zh-CN',true);show('home');
                          if(errors.length)throw Error(innerWidth+'x'+innerHeight+' '+[...new Set(errors)].slice(0,6).join(', '));
                          return 'layout '+innerWidth+'x'+innerHeight+' all pages zh-CN + en';");
                        if(size.Width==640)await capture("small");
                    }
                    form.ClientSize=new System.Drawing.Size(1200,798);
                    await check(@"show('display');while(heapPending)await new Promise(r=>setTimeout(r,100));return $('heap-current').textContent;");
                    await capture("display");
                    await check(@"if(!$('setup').contains($('heap-row'))||$('display').contains($('heap-row')))throw Error('heap location');
                      if(state.adapter?.nvidia){
                        let rejected=false;try{await call('heap',{mb:'4096'});}catch{rejected=true;}
                        if(!rejected)throw Error('invalid heap accepted');
                      }
                      $('sl-row').scrollIntoView({block:'center'});
                      return 'driver read and invalid request rejection';");
                    await capture("graphics-bottom");
                    await check(@"show('display');$('generator').value='mvfg';setRates('6x');updateActions();
                      if(!$('generation-range')||$('generation-range').max!=='5'||!$('launch').offsetWidth)throw Error('MVFG range');
                      return 'MVFG range and launch button';");
                    await capture("mvfg");
                    await check(@"fillForm();return 'restore';");
                    await check(@"const saved={texture:$('texture').value,reflex:$('reflex').value};
                      const gpu=state.adapter;
                      for(const max of [2,6]){
                       state.adapter={...gpu,dlssMultiplier:max};$('generator').value='dlss';setRates('2x');updateActions();
                       if($('generation').options.length!==max||Number($('generation-range').max)!==max-1)throw Error('DLSS '+max);
                      }
                      state.adapter={...gpu,nvidia:false,xessMultiplier:4,dlssMultiplier:0};
                      $('generator').value='xess';setRates('4x');updateActions();
                      if($('generation').value!=='4x'||!tracks.has($('generation')))throw Error('Intel Arc slider');
                      state.adapter=gpu;
                      const rate=$('generation');$('generator').value='default';setRates('default');updateActions();
                      const fg=$('generation-range');
                      for(const n of [2,6,3,2,6]){
                       fg.value=n-0.08;fg.oninput();fg.onchange();await graphicsWrite;
                       if(rate.value!==n+'x'||fg.valueAsNumber!==n||fg.max!=='6'||value('frame.generator')!=='default')throw Error('automatic slider jumped');
                       const r=await call('check',{input:'auto'});
                       if(!r.ready||r.generator!==automaticGenerator(n))throw Error('auto backend '+JSON.stringify(r));
                      }
                      window.autoTestSaved=saved;return 'saved auto with stable 2x through 6x track';");
                    form.AssertGenerator("6x");
                    await check(@"const saved=window.autoTestSaved,rate=$('generation');
                      $('generator').value='fsr';await $('generator').onchange();
                      if(rate.value!=='2x'||!tracks.has(rate))throw Error('stale 6x');
                      $('generator').value='mvfg';await $('generator').onchange();
                      if(!rate.hidden||rate.options.length!==6)throw Error('slider');
                      $('generator').value='default';await $('generator').onchange();
                      fillForm();
                      tracks.get($('reflex')).children[2].click();const slider=$('texture-range');slider.value='0';slider.oninput();slider.onchange();
                      await persistGraphics();
                      if(value('memory.texture_detail')!=='2 levels down'||value('frame.reflex')!=='boost')throw Error('tuning write');
                      const report=await call('check',{input:'auto'});
                      if(!report.ready)throw Error(report.problem);
                      for(const [id,v] of Object.entries(saved))$(id).value=v;
                      updateActions();await persistGraphics();return 'rate switching + texture and Reflex round trip';");
                    var optional=Path.Combine(root,"xess","libxess_fg.dll");
                    File.Move(optional,optional+".test");
                    try {
                        await check(@"await refresh();const r=await call('check',{input:'auto'});
                          if(!r.ready||state.components.xess.ready||!$('generator').querySelector('[value=xess]').disabled)throw Error('optional library gate');
                          return 'unused XeSS missing still ready';");
                        await check(@"$('generator').value='mvfg';setRates('6x');await persistGraphics();
                          $('generator').value='goosefg';await $('generator').onchange();await refresh();
                          if(value('frame.generator')!=='goosefg'||value('frame.generation')!=='2x'||!$('ghost-row').hidden||
                             $('generation-range').max!=='1'||Array.from($('generation').options,o=>o.value).join()!=='off,2x')
                            throw Error('GooseFG selection or rate');
                          return 'GooseFG capped at 2x without XeSS FG';");
                        form.AssertGenerator("2x","goosefg");
                        await check(@"$('generator').value='default';await $('generator').onchange();
                          return 'restored automatic generator';");
                    }finally{File.Move(optional+".test",optional);}
                    var sdl=Path.Combine(root,"SDL3.dll");
                    File.Move(sdl,sdl+".test");
                    try {
                        await check(@"const a=await call('check',{input:'auto'}),s=await call('check',{input:'sdl'});
                          if(!a.ready||s.runtimeOk||!s.runtime.includes('SDL3.dll'))throw Error('SDL gate');
                          return 'SDL required only for explicit SDL';");
                    }finally{File.Move(sdl+".test",sdl);}
                    await check(@"await refresh();const times=[];for(let i=0;i<7;i++){
                       const start=performance.now(),r=await call('check',{input:'auto'});
                       if(!r.ready)throw Error(r.problem);times.push(Math.round(performance.now()-start));
                      }return {checks_ms:times, median_ms:times.slice().sort((a,b)=>a-b)[3]};");
                    await check(@"const original=$('distance').value;
                      const next=original==='0.75'?'1':'0.75';
                      const bar=$('distance-range');bar.value=rangeOrder.distance.indexOf(next);bar.oninput();
                      if(value('title.object_detail_distance')!==original)throw Error('drag preview wrote early');
                      bar.onchange();await graphicsWrite;
                      if(value('title.object_detail_distance')!==next)throw Error('auto save failed');
                      await restoreGraphics();if(value('title.object_detail_distance')!==original)throw Error('restore not saved');
                      const q=$('quality-range'),base=$('base-range'),oldQ=q.value,oldBase=base.value;
                      for(const x of [q,base]){x.value='0';x.oninput();x.onchange();x.value=x.max;x.oninput();x.onchange();}
                      await graphicsWrite;
                      if(value('display.mode')!==rangeOrder.quality[Number(q.max)]||value('frame.base_fps')!=='60')throw Error('rapid changes');
                      q.value=oldQ;q.onchange();base.value=oldBase;base.onchange();await graphicsWrite;
                      if(Object.keys(changes()).length||$('launch').disabled)throw Error('save queue');
                      return 'auto save, restore and rapid changes passed';");
                    var modFolder=Directory.CreateDirectory(Path.Combine(root,"mods")).FullName;
                    var dummy=Path.Combine(modFolder,"test-"+Guid.NewGuid().ToString("N")+".asi");
                    File.WriteAllText(dummy,"fixture");
                    try{
                        await check(@"const entries=await call('mods'),file=entries.items.find(x=>x.name.startsWith('test-'));
                        if(!file)throw Error('no mod');
                        await call('toggleMod',{name:file.name});
                        const after=await call('mods');if(!after.items.some(x=>x.name===file.name+'.disabled'))throw Error('disable');
                        await call('toggleMod',{name:file.name+'.disabled'});return 'mod off and on';");
                    }finally{File.Delete(dummy);File.Delete(dummy+".disabled");}
                    await check(@"let refused=false;try{await call('link',{name:'invalid'});}catch{refused=true;}
                        if(!refused)throw Error('link allowlist');await call('minimize');return 'minimize';");
                    if(form.WindowState!=FormWindowState.Minimized)throw new Exception("minimize command");
                    form.WindowState=FormWindowState.Normal;
                    await Task.Delay(200);
                    string fileName=File.ReadAllLines(Path.Combine(root,"launcher","shader-bindings.txt"))[0]+".tuavs";
                    string target=Path.Combine(root,"shader-replace",fileName);
                    string held=target+".test";
                    byte[] correct=File.ReadAllBytes(target);
                    try {
                        File.WriteAllBytes(target,correct.Concat(new byte[]{1}).ToArray());
                        await check(@"const r=await call('check',{input:'auto'});if(r.runtimeOk)throw Error('modified sidecar accepted');return 'hash mismatch rejected';");
                    } finally {File.WriteAllBytes(target,correct);}
                    File.Move(target,held);
                    try {
                        await check(@"await refresh();show('setup');while(checking) await new Promise(r=>setTimeout(r,80));
                            if(audit?.ready||!$('finish').disabled||audit?.runtimeOk)throw Error('missing sidecar');return audit.runtime;");
                    } finally { File.Move(held,target); }
                    await check(@"await refresh();while(checking) await new Promise(r=>setTimeout(r,80));
                     if(!audit?.ready)throw Error('binding recovery');await closeSheet($('setup'));if($('setup').open)throw Error('manual recheck cannot close');show('trainer');
                     $('trainer-enabled').click();if($('trainer-dot').hidden)throw Error('trainer indicator');return 'bindings restored and trainer opt-in';");
                    await capture("trainer");
                    await check(@"for(const id of ['one-run','resources','raw-log','samples','perf-save-a','metrics','bindings','trainer-label','audit-label'])if($(id))throw Error('test surface '+id);
                      if(!$('export-log').onclick||!$('setup-log').onclick||commandList().some(x=>x.alias.includes('benchmark')))throw Error('log entry');
                      const links=Array.from(document.querySelectorAll('aside [data-link],#home .hero [data-link]'),b=>b.dataset.link).sort().join(' ');
                      if(links!=='baidu bilibili douyin quark')throw Error(links);
                      const callOriginal=call;let exports=0;
                      try{
                        call=async op=>{if(op!=='exportLog')throw Error(op);exports++;return true;};
                        await $('export-log').onclick(new Event('click'));
                        let feedback=0;
                        call=async op=>{if(op!=='exportFeedback'||!$('export-log').disabled)throw Error(op);feedback++;return false;};
                        await $('export-feedback').onclick();
                        if(feedback!==1||$('export-feedback').disabled)throw Error('feedback cancel');
                      }
                      finally{call=callOriginal;}
                      if(exports!==1||$('export-log').disabled)throw Error('export click');
                      return 'links, native export dispatch, no test surfaces';");
                    string runlog=Path.Combine(Directory.CreateDirectory(Path.Combine(root,"logs")).FullName,"last.log");
                    byte[] originalStats=File.Exists(runlog)?File.ReadAllBytes(runlog):null;
                    try{
                        File.WriteAllText(runlog,"");
                        await check(@"show('logs');while(readingStats)await new Promise(r=>setTimeout(r,20));
                         if($('stat-fps').textContent!=='—'||$('stat-empty').hidden)throw Error('empty report');return 'empty report';");
                        var sample=new System.Text.StringBuilder("ERROR redaction-test C:\\Users\\HiddenUser\\do-not-show\n");
                        for(int i=0;i<64;i++){
                            sample.AppendLine("times between presents over 150 frames: shortest 29.1 ms, median 33.4, 95th percentile 36.5, 99th 41.2, longest 45.9; total interval 5000000 us");
                            sample.AppendLine((29+i%3)+".0 fps, 33.3 ms/frame (0.2 ms preparing), 4231 draws/frame; dropped per frame: 0 without a host pipeline (0 being made)");
                        }
                        sample.AppendLine("card memory summary card_mb=5632 budget_mb=6912");
                        File.WriteAllText(runlog,sample.ToString());
                        await check(@"await readStats();const same=await call('stats',{stamp:statsData.stamp});
                        if(!same.unchanged||statsData.fps.length!==60||statsData.p95!==36.5||statsData.pending!==0||$('stat-fps').textContent!=='29.0 FPS'||$('stat-memory').textContent!=='5.50 GiB'||JSON.stringify(statsData).includes('HiddenUser')||$('logs').querySelector('pre'))throw Error('counters '+JSON.stringify(statsData));
                        const initial=statsData;
                        try{
                          statsData={...initial,used:8694,budget:7289};paintStats();
                          if(!$('stat-note').textContent.includes('1405 MiB')||!$('stat-memory').classList.contains('over-budget'))throw Error('over budget');
                          statsData={...initial,used:8694,budget:0};paintStats();
                          if($('stat-note').textContent.includes('1405')||$('stat-memory').classList.contains('over-budget'))throw Error('stale warning');
                        }finally{statsData=initial;paintStats();}
                        return 'bounded FPS and memory trend, VRAM pressure and no raw text';");
                        File.WriteAllText(runlog,"2026-12-15T08:12:44Z WARN larp_gpu::host: Hitch REPORT [abc.+] 断行\n2026-12-15T08:12:45Z ERROR larp_gpu::pipeline: shader [abc.+] <img src=x>\n2026-12-15T08:12:46Z INFO larp_gpu::host: frame complete\n");
                        await check(@"show('logs');const wait=ms=>new Promise(r=>setTimeout(r,ms));
                           const buttons=$('log-filters').children,out=$('log-rows'),q=$('log-search');
                           for(let i=0;i<60&&!out.textContent.includes('REPORT');i++)await wait(100);
                           if(!out.textContent.includes('REPORT')||out.querySelector('img')||!out.textContent.includes('<img src=x>'))throw Error('safe log rows');
                           if(!Number(buttons[1].lastChild.textContent)||!Number(buttons[2].lastChild.textContent)||!Number(buttons[3].lastChild.textContent))throw Error('missing categories');
                           buttons[4].click();q.value='[aBc.+]';q.oninput();await wait(200);
                           if(out.children.length!==2||out.querySelectorAll('mark').length!==2||!out.querySelector('.warn')||!out.querySelector('.error'))throw Error('filter and severity');
                           const before=call,ops=[];
                           try{
                            call=async(op,extra)=>{if(!['logCopy','copyDiagnostic','logFolder'].includes(op))return before(op,extra);
                             if(op==='logCopy'&&(!extra.text.includes('REPORT')||extra.text.includes('frame complete')))throw Error('wrong rows copied');ops.push(op);return true};
                            for(const name of ['log-copy','copy-diagnostic','log-folder'])await $(name).onclick({currentTarget:$(name)});
                           }finally{call=before}
                           if(ops.join()!=='logCopy,copyDiagnostic,logFolder')throw Error('log dispatch '+ops.join());
                           q.value='';q.oninput();buttons[0].click();await wait(200);$('log-clear').click();
                           if(out.childElementCount||!$('log-clear').disabled)throw Error('clear view');
                           return 'live filters, literal search, safe markup, counts, copy and clear';");
                        if(!File.ReadAllText(runlog).Contains("REPORT"))throw new Exception("Clear deleted real entries");
                        File.AppendAllText(runlog,"2026-12-15T08:13:01Z INFO larp_gpu::host: added-after-clear\n");
                        await check(@"const out=$('log-rows');for(let i=0;i<60&&!out.textContent.includes('added-after-clear');i++)await new Promise(r=>setTimeout(r,100));
                           if(!out.textContent.includes('added-after-clear')||out.textContent.includes('REPORT'))throw Error('incremental tail');
                           return 'new entries after clear, no historical replay';");
                        var example=Path.GetFullPath(Path.Combine(root,@"..\..\dist\logs\last.log"));
                        if(File.Exists(example)&&new FileInfo(example).Length<8*1024*1024){
                           File.Copy(example,runlog,true);
                           await check(@"$('trainer-enabled').checked=false;home();$('message').hidden=true;
                             await readStats(true);await new Promise(r=>setTimeout(r,2900));$('log-filters').lastElementChild.click();
                             if(innerHeight>=760&&innerWidth>=1100&&$('log-clear').getBoundingClientRect().bottom>document.querySelector('footer').getBoundingClientRect().top)throw Error('log controls clipped');
                             if($('log-rows').textContent.includes('Biggoose timing v1'))throw Error('test samples visible');
                             return 'last recorded session';");
                           await capture("logs-problems");
                           await check(@"$('log-filters').firstElementChild.click();return 'all';");
                           await capture("log-console");
                           await check(@"$('log-metrics').open=true;await new Promise(r=>setTimeout(r,120));
                               if(!$('trend').clientWidth)throw Error('trend chart hidden');
                               $('log-metrics').open=false;return 'live performance details';");
                        }
                    }finally{if(originalStats==null)File.Delete(runlog);else File.WriteAllBytes(runlog,originalStats);}
                    await check(@"await readStats(true);return $('stat-fps').textContent;");
                    await capture("logs");
                    if(args.Contains("--timing-probe")){
                        // Developer-only instrumentation in an isolated fixture.
                        var cmd=Launcher.LaunchCommand();
                        cmd.EnvironmentVariables["BIGGOOSE_FRAME_TRACE"]="1";
                        cmd.EnvironmentVariables["LARP_LOG"]="info";
                        cmd.FileName=Path.GetFullPath(Path.Combine(root,@"..\timing-probe\target\debug\timing-probe.exe"));
                        cmd.EnvironmentVariables.Remove("LARP_LOG_FILE");
                        cmd.Arguments="";
                        string fixture=Path.Combine(Directory.CreateDirectory(Path.Combine(root,"logs")).FullName,"last.log");
                        byte[] initial=File.Exists(fixture)?File.ReadAllBytes(fixture):null;
                        try{
                            using(var child=System.Diagnostics.Process.Start(cmd)){
                                if(!child.WaitForExit(10000)||child.ExitCode!=0)throw new Exception("Timing probe failed");
                            }
                            if(!File.ReadAllText(fixture).Contains("Biggoose timing v1"))throw new Exception("Developer probe");
                            if(form.TestReport().Contains("Biggoose timing v1")||form.TestReport().Contains("Biggoose pacing v1"))throw new Exception("Raw samples included in export");
                        }finally{if(initial==null)File.Delete(fixture);else File.WriteAllBytes(fixture,initial);}
                    }
                    if(!args.Contains("--launch")){
                        form.ExerciseShell();
                        await check(@"$('message').hidden=true;await $('edit').onclick();
                          if(!$('message').hidden)throw Error('configuration notification');
                          return 'direct configuration open';");
                        if(form.openedConfigs!=1)throw new Exception("Configuration not opened exactly once");
                        form.StartFixture();
                        await check(@"await refresh();if(!state.busy)throw Error('child not active');
                          show('home');$('message').hidden=true;
                          const msg=$('message');
                          for(const b of document.querySelectorAll('[data-link]')){
                           if(b.disabled)throw Error('link disabled');
                           if(b.closest('.author-links')){
                             const r=b.getBoundingClientRect();
                             const hit=document.elementFromPoint(r.x+r.width/2,r.y+r.height/2);
                             if(!hit||hit.closest('button')!==b)throw Error('author button covered: '+b.dataset.link);
                             hit.click();
                             for(let i=0;i<100&&b.disabled;i++)await new Promise(done=>setTimeout(done,10));
                             if(msg.hidden||!msg.querySelector('button')||b.disabled||document.querySelector('dialog[open]'))
                               throw Error('author link copy or focus');
                             msg.hidden=true;
                           }else{
                             await b.onclick();
                             if(!msg.hidden||b.disabled)throw Error('link prompt or disabled button');
                           }
                          }
                          let blocked=false;
                          try{await call('link',{name:'https://example.invalid/'});}catch{blocked=true;}
                          if(!blocked)throw Error('arbitrary URL allowed');
                          show('logs');await $('log-folder').onclick({currentTarget:$('log-folder')});
                          show('trainer');await $('mods-folder').onclick();
                          show('transfer');await $('backups').onclick();
                          if(!$('message').hidden)throw Error('folder prompt');
                          if($('scan').disabled||$('browse').disabled||$('transfer-access').hidden)throw Error('read-only search unavailable');
                          if([...document.querySelectorAll('.lib .secondary')].some(b=>b.closest('#save-list,#cache-list')&&!b.disabled))throw Error('import active');
                          if(!$('launch').disabled||!state.busy)throw Error('launch gate');
                          show('home');return 'game active: links and folders available, imports locked';");
                        // Four links on Home and two mirrored on the setup sheet.
                        if(form.openedLinks!=6||form.openedFolders!=3)throw new Exception("Unexpected shell dispatch counts "+form.openedLinks+"/"+form.openedFolders);
                        form.DeclineLink();
                        await check(@"const link=document.querySelector('[data-link=douyin]');
                           await link.onclick();
                           if(!$('message').textContent.includes('HTTPS')||!$('message').querySelector('button')||link.disabled)throw Error('declined activation');
                           return 'browser declined activation: copy available';");
                        form.FailShell();
                        await check(@"const link=document.querySelector('[data-link=bilibili]');
                           await link.onclick();
                           if(!$('message').textContent.includes('Win32 5')||!$('message').querySelector('button')||link.disabled)throw Error('link failure');
                           await $('log-folder').onclick({currentTarget:$('log-folder')});
                           if(!$('message').textContent.includes('Win32 5')||!$('message').querySelector('button')||$('log-folder').disabled)throw Error('folder failure');
                           return 'access denied includes error and copy fallback';");
                        await web.ExecuteScriptAsync("call('collapse');void 0");
                        await Task.Delay(550);
                        if(form.WindowState!=FormWindowState.Minimized)throw new Exception("No auto-minimize");
                        Console.WriteLine("WebView suspended = "+web.CoreWebView2.IsSuspended);
                        for(int i=0; i<80&&form.WindowState==FormWindowState.Minimized;i++)await Task.Delay(100);
                        await Task.Delay(200);
                        if(form.WindowState!=FormWindowState.Normal||web.CoreWebView2.IsSuspended||!web.Visible)
                            throw new Exception("Browser did not resume");
                        await check("await refresh();if(state.busy)throw Error('exited process');return 'restored after isolated process exit';");
                    }
                    if(!args.Contains("--launch")){
                        using(var fallback=new Launcher())await fallback.CheckNativeDesk();
                    }
                    if(args.Contains("--launch")) {
                        await check(@"show('home');$('prefetch').value='lazy';$('prefetch').onchange();await operate('launch');
                         if(!state.busy||$('trainer-enabled').checked)throw Error($('message').textContent);
                         return state.activity;");
                    }
                    result=0;
                } catch(Exception e) {Console.Error.WriteLine(e);}
                finally {form.Close();}
            };
            Application.Run(form);
        }
        return result;
    }
}
