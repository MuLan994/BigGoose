using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
internal sealed partial class Launcher {
    internal static int Bench(string[] args) {
        if(!Root.EndsWith(@"\build-temp\bg2-test",StringComparison.OrdinalIgnoreCase))return 2;
        Application.EnableVisualStyles();
        using(var test=new Launcher()){
            if(args.Length==1&&args[0]=="--refresh"){
                test.approvedDirectory=test.SetupKey();
                if(test.approvedDirectory==null)throw new InvalidDataException("Missing fixture INI");
                // Simulate the already tracked child. Avoid process enumeration
                // while timing repeated bridge snapshots, without starting a game.
                using(test.child=Process.GetCurrentProcess()){
                    for(int sample=0;sample<10;sample++){
                        var timer=Stopwatch.StartNew();
                        for(int i=0;i<100;i++)GC.KeepAlive(test.State());
                        timer.Stop();
                        if(sample!=0)Console.WriteLine("{0:F3}",timer.Elapsed.TotalMilliseconds/100);
                    }
                    test.child=null;
                }
                return 0;
            }
            // No visible window, no user profile or game launch. Use identical staged assets.
            for(int i=0;i<8;i++){
                var watch=Stopwatch.StartNew();
                CheckPackage();
                double package=watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                var status=test.CheckSetup("auto");
                watch.Stop();
                if(!status.ready)throw new InvalidDataException(status.problem);
                if(i>0)Console.WriteLine("{0:F3}|{1:F3}",package,watch.Elapsed.TotalMilliseconds);
            }
        }
        return 0;
    }
}
internal static class Cost {
    [STAThread] static int Main(string[] args){return Launcher.Bench(args);}
}
