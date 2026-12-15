using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
internal sealed partial class Launcher {
    internal static int Bench(string[] args) {
        if(!Root.EndsWith(@"\build-temp\bg2-test",StringComparison.OrdinalIgnoreCase))return 2;
        Application.EnableVisualStyles();
        using(var test=new Launcher()){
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
