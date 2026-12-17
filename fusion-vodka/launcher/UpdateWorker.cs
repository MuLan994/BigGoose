using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

// Embedded in the launcher. This helper has no network access and accepts
// neither a program path nor a download location from the command line.
internal static class UpdateWorker {
    static readonly string Work=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
    static readonly string Root=Path.GetDirectoryName(Work);
    static readonly string Backup=Path.Combine(Work,"backup");
    static readonly string Stage=Path.Combine(Work,"stage");
    static readonly string App=Path.Combine(Root,"Biggoose.exe");
    static bool en;
    static void Tell(string zh,string english){
#if UPDATE_TEST
        Console.WriteLine(en?english:zh);
#else
        MessageBox.Show(en?english:zh,"Biggoose",MessageBoxButtons.OK,MessageBoxIcon.Information);
#endif
    }
    static void CleanTree(string folder){
        if(!UpdateTransaction.Exists(folder,true))return;
        foreach(var file in Directory.GetFiles(folder)){
            UpdateTrust.CheckFile(file);
            File.Delete(file);
        }
        foreach(var sub in Directory.GetDirectories(folder))CleanTree(sub);
        Directory.Delete(folder);
    }
    static void Cleanup(){
        if(UpdateTransaction.Pending(Backup))throw new IOException("Recovery required");
        if(UpdateTransaction.Exists(Backup,true)){
            if(!UpdateTransaction.Exists(Path.Combine(Backup,"committed"),false)&&
               !UpdateTransaction.Exists(Path.Combine(Backup,"rolledback"),false)&&
               Directory.GetFileSystemEntries(Backup).Length!=0&&
               !(Directory.GetFileSystemEntries(Backup).Length==1&&UpdateTransaction.Exists(Path.Combine(Backup,"journal.tmp"),false)))
                throw new IOException("Unrecognized backup");
            CleanTree(Backup);
        }
        CleanTree(Stage);
    }
    static Process Start(string token){
        var start=new ProcessStartInfo(App){WorkingDirectory=Root,UseShellExecute=false};
        if(token!=null)start.EnvironmentVariables["BIGGOOSE_UPDATE_PROBE"]=token;
        else start.EnvironmentVariables.Remove("BIGGOOSE_UPDATE_PROBE");
        return Process.Start(start);
    }
    static void Install(){
        Cleanup();
        var version=new Version(FileVersionInfo.GetVersionInfo(App).FileVersion);
        var update=UpdateTrust.Verify(UpdateTrust.Read(Path.Combine(Work,"update.json"),4096),
            UpdateTrust.Read(Path.Combine(Work,"update.json.sig"),384),version,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var before=UpdateTrust.Inventory(Root);
        var after=update.Stage(Path.Combine(Work,"package.zip"),Stage);
        UpdateTransaction.Apply(Root,Stage,Backup,before,after);
        var id=Guid.NewGuid().ToString("N");
        using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\BigGooseReady-"+id))
        using(var committed=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\BigGooseCommit-"+id))
        using(var probe=Start(id)){
            var limit=Stopwatch.StartNew();
            while(!probe.HasExited&&limit.Elapsed.TotalSeconds<60){
                if(!ready.WaitOne(250))continue;
                if(probe.HasExited)break;
                UpdateTransaction.Commit(Backup);
                committed.Set();
                return;
            }
            // Only stop the just-created, still disabled startup probe.
            if(!probe.HasExited){
                probe.CloseMainWindow();
                if(!probe.WaitForExit(5000)){probe.Kill();probe.WaitForExit(5000);}
            }
            throw new IOException("Startup health check failed");
        }
    }
    static bool GameActive(){
        foreach(var process in Process.GetProcessesByName("vodka"))using(process){
            try {
                if(String.Equals(process.MainModule.FileName,Path.Combine(Root,"vodka.exe"),StringComparison.OrdinalIgnoreCase))return true;
            } catch(InvalidOperationException){} catch(System.ComponentModel.Win32Exception){return true;}
        }
        return false;
    }
    [STAThread]
    internal static int Main(string[] args){
        int pid;
        if(!String.Equals(Path.GetFileName(Work),".biggoose-update",StringComparison.Ordinal)||
           args.Length!=3||!Int32.TryParse(args[1],out pid)||pid<=0||(args[0]!="install"&&args[0]!="recover"))return 2;
        en=args[2]=="en";
        bool restart=false;
        try{
            UpdateTrust.CheckDirectory(Work);
            string gate=Path.Combine(Work,"updating.lock");
            if(UpdateTransaction.Exists(gate,false))UpdateTrust.CheckFile(gate);
            using(var locked=new FileStream(gate,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
                try{
                    using(var parent=Process.GetProcessById(pid)){
                        // The launcher may exit while MainModule is being read.
                        // Never ignore a failure while the process is still alive.
                        if(!parent.HasExited){
                            try{
                                var module=parent.MainModule;
                                if(module==null||!String.Equals(module.FileName,App,StringComparison.OrdinalIgnoreCase))
                                    throw new IOException("Unexpected launcher process");
                            }catch(InvalidOperationException){if(!parent.HasExited)throw;}
                             catch(System.ComponentModel.Win32Exception){if(!parent.HasExited)throw;}
                             catch(IOException){if(!parent.HasExited)throw;}
                            if(!parent.WaitForExit(30000))throw new IOException("Launcher still running");
                        }
                    }
                }catch(ArgumentException){} // parent already exited
                if(GameActive())throw new IOException("Game still running");
                if(args[0]=="recover"){
                    UpdateTransaction.Rollback(Root,Backup);
                    restart=true;
                } else {
                    try{Install();}
                    catch(Exception){
                        UpdateTransaction.Rollback(Root,Backup);
                        restart=true;
                    }
                }
                if(!UpdateTransaction.Pending(Backup)){
                    try{
                        Cleanup();
                        foreach(string name in new[]{"update.json","update.json.sig","package.zip"}){
                            string p=Path.Combine(Work,name);
                            if(UpdateTransaction.Exists(p,false))File.Delete(p);
                        }
                    }catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }
            if(restart){
                Tell("更新未完成，已保留原版本。请检查文件是否被修改或占用。","Update did not complete. The previous version is intact. Check for modified or locked files.");
                using(Start(null)){}
                return 1;
            }
            return 0;
        }catch(Exception){
            Tell("请退出游戏和启动器后重试。请保留更新目录和备份。","Close the game and launcher, then retry. Keep the update folder and backup.");
            return 2;
        }
    }
}
