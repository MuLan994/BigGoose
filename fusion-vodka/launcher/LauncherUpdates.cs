using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Launcher {
    static string UpdateFolder {get{return Path.Combine(Root,".biggoose-update");}}
    static string UpdateBackup {get{return Path.Combine(UpdateFolder,"backup");}}
    static Version CurrentBuild { get {return new Version(FileVersionInfo.GetVersionInfo(Application.ExecutablePath).FileVersion);} }
    static string probeId;
    bool updateChecking,updateExit;
    UpdateTrust availableUpdate,readyUpdate;
    CancellationTokenSource download,checkUpdate;
    static void StartWorker(string action,bool english){
        UpdateTrust.CheckDirectory(UpdateFolder);
        var file=Path.Combine(UpdateFolder,"BigGoose.Update.exe");
        if(UpdateTransaction.Exists(file,false))File.Delete(file);
        using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("BigGoose.Update.exe"))
        using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            resource.CopyTo(output);
            output.Flush(true);
        }
        // Deny writes/deletion between comparing the helper and creating it.
        using(var helper=File.OpenRead(file))
        using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("BigGoose.Update.exe")){
            if(UpdateTrust.Digest(helper)!=UpdateTrust.Digest(resource))throw new InvalidDataException("Unexpected update helper");
            using(var self=Process.GetCurrentProcess())
            using(var started=Process.Start(new ProcessStartInfo(file,action+" "+self.Id+(english?" en":" zh")){
                WorkingDirectory=UpdateFolder,UseShellExecute=false
            }))if(started==null)throw new IOException("Could not start the updater");
        }
    }

    // Detect interrupted installation before opening the local WebView. Only a
    // probe launched by a live worker may start while the journal is pending.
    static bool BeginUpdateSession(){
        string token=Environment.GetEnvironmentVariable("BIGGOOSE_UPDATE_PROBE");
        Environment.SetEnvironmentVariable("BIGGOOSE_UPDATE_PROBE",null);
        if(!Directory.Exists(UpdateFolder))return true;
        try{
            Guid id;
            if(Guid.TryParseExact(token,"N",out id)&&UpdateTransaction.Pending(UpdateBackup)){
                using(EventWaitHandle.OpenExisting(@"Local\BigGooseReady-"+token)){}
                probeId=token;
                return true;
            }
            string gate=Path.Combine(UpdateFolder,"updating.lock");
            if(File.Exists(gate))using(File.Open(gate,FileMode.Open,FileAccess.Read,FileShare.None)){}
            if(!UpdateTransaction.Pending(UpdateBackup))return true;
            StartWorker("recover",true);
        }catch(Exception){
            MessageBox.Show("An update is in progress or needs recovery. Close the game and try again.\n更新正在进行或等待恢复，请退出游戏后重试。","Biggoose");
        }
        return false;
    }
    void UpdateHealthy(){
        if(probeId==null)return;
        try{
            using(var ready=EventWaitHandle.OpenExisting(@"Local\BigGooseReady-"+probeId))
            using(var done=EventWaitHandle.OpenExisting(@"Local\BigGooseCommit-"+probeId)){
                ready.Set();
                if(!done.WaitOne(10000))throw new IOException("Update commit timed out");
            }
            probeId=null;
            Enabled=true;
        }catch(Exception){BeginInvoke(new Action(Close));}
    }

    async Task<object> CheckForUpdate(bool manual){
        var build=CurrentBuild;
        if(updateChecking||download!=null||readyUpdate!=null)return new UpdateFeed.Result(build,"skipped");
        // The UI tests exercise a local simulated feed, never the public one.
        if(!manual&&Path.GetFileName(Application.ExecutablePath)!="Biggoose.exe")
            return new UpdateFeed.Result(build,"skipped");
        string local=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FusionVodka",InstallId,"release-"+build+".check");
        updateChecking=true;
        availableUpdate=null;
        try{
            var last=File.GetLastWriteTimeUtc(local);
            var age=DateTime.UtcNow-last;
            if(!manual&&age>=TimeSpan.Zero&&age<TimeSpan.FromDays(1))return new UpdateFeed.Result(build,"skipped");
            checkUpdate=new CancellationTokenSource(TimeSpan.FromSeconds(26));
            var token=checkUpdate.Token;
            var result=await Task.Run(()=>UpdateFeed.CheckRelease(build,token,manual));
            availableUpdate=result.candidate;
            StampCheck(local,DateTime.UtcNow);
            return result;
        }catch(Exception ex){
            StampCheck(local,DateTime.UtcNow.AddHours(-23));
            RecordIssue("update","check | "+ex.GetType().Name);
            return new UpdateFeed.Result(build,"offline");
        }finally{
            updateChecking=false;
            if(checkUpdate!=null)checkUpdate.Dispose();
            checkUpdate=null;
        }
    }
    static void StampCheck(string file,DateTime when){
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            if(!File.Exists(file))using(File.Open(file,FileMode.CreateNew)){}
            File.SetLastWriteTimeUtc(file,when);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    async Task<object> DownloadUpdate(bool import){
        var candidate=availableUpdate;
        if((candidate==null&&!import)||download!=null||updateChecking||readyUpdate!=null||addonJob!=null)return new {status="failed"};
        download=new CancellationTokenSource();
        try{
            string local=null;
            if(import)using(var picker=new OpenFileDialog{Filter="BigGoose (*.zip)|*.zip",RestoreDirectory=true}){
                if(picker.ShowDialog(this)!=DialogResult.OK)return new {status="dismissed"};
                local=picker.FileName;
            }
            // Progress may already be queued when the window starts closing.
            var notify=new Progress<int>(value=>
                PostBrowserMessage(new {@event="updateProgress",percent=value})) as IProgress<int>;
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(download.Token)){
                deadline.CancelAfter(TimeSpan.FromHours(4));
                await Task.Run(()=>{
                    if(UpdateTransaction.Pending(UpdateBackup))throw new IOException("Pending update");
                    Directory.CreateDirectory(UpdateFolder);
                    if(local!=null)candidate=UpdateFeed.Import(local,candidate,CurrentBuild,UpdateFolder,deadline.Token,notify.Report);
                    else UpdateFeed.Download(candidate,UpdateFolder,deadline.Token,notify.Report);
                });
            }
            if(download.IsCancellationRequested)return new {status="cancelled"};
            readyUpdate=candidate;
            return new {status="ready",version=candidate.Build.ToString(),size=candidate.Size};
        }catch(Exception ex){
            if(download.IsCancellationRequested)return new {status="cancelled"};
            RecordIssue("update","download | "+ex.GetType().Name);
            return new {status="failed"};
        }finally{download.Dispose();download=null;}
    }
    object InstallUpdate(bool english){
        if(readyUpdate==null||download!=null||updateExit||probeId!=null)return new {status="failed"};
        if(addonJob!=null||preparing||copying||changingHeap||Busy()||searching)return new {status="busy"};
        try{
            if(UpdateTransaction.Pending(UpdateBackup))throw new IOException("Recovery required");
            // A reply from the WebView never selects a filename, URL or binary.
            StartWorker("install",english);
            updateExit=true;
            Enabled=false;
            BeginInvoke(new Action(Close));
            return new {status="installing"};
        }catch(Exception ex){
            RecordIssue("update","handoff | "+ex.GetType().Name);
            return new {status="failed"};
        }
    }
}
