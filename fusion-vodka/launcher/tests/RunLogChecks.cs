using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

// Linked with the production sources. Never show the launcher, call CheckSetup,
// start a child, alter the real installation or automate a SaveFileDialog.
internal sealed partial class Launcher {
    static void VerifyLog(bool condition,string name) {
        if(!condition)throw new InvalidOperationException("Run log check failed: "+name);
    }
    internal static void RunLogChecks() {
        Guid id;
        var folder=new DirectoryInfo(Root);
        if(!folder.Name.StartsWith("Biggoose-RunLog-",StringComparison.Ordinal)||
            !Guid.TryParseExact(folder.Name.Substring("Biggoose-RunLog-".Length),"N",out id)||
            Directory.Exists(Path.Combine(Root,"config"))||Directory.Exists(Path.Combine(Root,"logs")))
            throw new InvalidOperationException("Run only in a fresh isolated test directory.");
        VerifyLog(Links["bilibili"]=="https://space.bilibili.com/696998029","Bilibili link");
        using(var launcher=new Launcher()){
            string empty=launcher.BuildRuntimeLog(true);
            VerifyLog(empty.Contains("Biggoose 2.0")&&empty.Contains("GPU (DXGI)")&&empty.Contains("No last.log yet.")&&empty.Contains("None recorded."),"missing log");
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
            File.WriteAllText(ConfigPath,"[display]\nupscaler = dlss\nresolution = 1920x1080 ; HiddenA\n"+
                "[frame]\nbase_fps=30\ngenerator=HiddenB\n[paths]\ngame_dir=C:\\Users\\HiddenC\\Games\n"+
                "[private]\nurl=https://HiddenD.example\n",new UTF8Encoding(true));
            launcher.RecordIssue("check","old-check");
            launcher.RecordIssue("check",@"game=ok runtime=failed storage=ok C:\Users\HiddenE\Saved Games");
            for(int i=1;i<=14;i++)launcher.RecordIssue("launch","issue-"+i+"!");
            launcher.RecordIssue("startup","HRESULT=0x80070005 error "+Environment.UserName+" HiddenF");
            launcher.RecordIssue("control","error "+Environment.MachineName+" HiddenPC");
            launcher.RecordIssue("WebView2",@"Failed to open C:\Users\Hidden\Profile (0x800700AA)");
            string path=Path.Combine(Root,"logs","last.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,"");
            VerifyLog(launcher.BuildRuntimeLog(false).Contains("日志为空"),"empty file");
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Write,FileShare.None)) {
                string report=launcher.BuildRuntimeLog(true);
                VerifyLog(report.Contains("busy or unreadable")&&report.Contains("issue-14!")&&report.Contains("runtime=failed"),"exclusive lock");
            }
            string start="Biggoose session HiddenG\nFusion / Vodka Biggoose-2.0-vodka-0.7.3 | profile C:\\HiddenH\\config\n"+
                " LARP_FRAME_RATE=30\n LARP_LAZY_PIPELINES=1\n LARP_GAME_DIR=D:/HiddenI\n LARP_RESOLUTION=HiddenJ\n"+
                "build   Series X 1.0.2.1 (HiddenHash)\nINFO larp_gpu::host: selected hardware adapter name=\"Example GPU\"\n"+
                "INFO larp_gpu::pipeline: warm manifest loaded entries=1721\n"+
                "WARN bad cache D:\\HiddenK directory\\cache\nERROR could not open \\\\HiddenL\\server\n"+
                "ERROR failed under /home/HiddenM/data\nERROR website https://HiddenN.example?code=HiddenN\n"+
                "WARN Authorization: Bearer HiddenO\nERROR access_token=HiddenP\nERROR password='HiddenQ'\n"+
                "ERROR user=HiddenR\nERROR api_key=HiddenS\nWARN HiddenT@example.net\nWARN cookie=HiddenU\n"+
                "ERROR authentication 192.168.1.22 HiddenV\nERROR path file:///C:/HiddenW\n"+
                "ERROR [2001:db8::7] HiddenIPv6\nWARN profile=HiddenProfile\nERROR signature=HiddenSig\n"+
                "WARN jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.HiddenZ\n";
            string tail="INFO Biggoose timing v1 batch=1 part=1/1 startup=1 us=[HiddenX]\n"+
                "INFO larp_gpu::samples: Biggoose pacing v1 ms=5012 startup=1 mvfg=0\n"+
                "INFO larp_gpu::host: 30.0 fps, 33.3 ms/frame, 1 draws/frame; dropped 0 without a host pipeline (85741 being made)\n"+
                "WARN larp_gpu::host: hitch: frame interval dt_ms=120.1\n"+
                "INFO larp_gpu::pipeline: startup queue drained\nERROR DXGI_ERROR_DEVICE_REMOVED 0x887A0005\n";
            File.WriteAllText(path,start+tail);
            using(var writer=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){
                string shared=launcher.BuildRuntimeLog(true);
                VerifyLog(!shared.Contains("Hidden")&&!shared.Contains("192.168.")&&!shared.Contains("old-check")&&!shared.Contains("issue-1!")&&!shared.Contains("jwt ey"),"privacy and bounds");
                foreach(string expected in new[]{"Runtime Biggoose-2.0-vodka-0.7.3","Example GPU","display.upscaler=dlss","display.resolution=1920x1080",
                    "frame.base_fps=30","LARP_LAZY_PIPELINES=1","[Pipelines]","entries=1721","startup queue drained","85741 being made",
                    "Series X 1.0.2.1","HRESULT=0x80070005","0x800700AA","0x887A0005","dt_ms=120.1","[redacted]","runtime=failed"})
                    VerifyLog(shared.Contains(expected),expected);
                VerifyLog(!shared.Contains("paths.game_dir")&&!shared.Contains("timing v1")&&!shared.Contains("pacing v1"),"no arbitrary config or per-frame trace");
            }
            string exported=Path.Combine(Root,"Biggoose-Export.txt");
            launcher.SaveRuntimeLog(exported,false);
            string saved=File.ReadAllText(exported);
            VerifyLog(saved.Contains("近期运行记录")&&saved.Contains("0x887A0005")&&!saved.Contains("Hidden"),"exported file");
            bool refused=false;
            try{launcher.SaveRuntimeLog(path,true);}catch(IOException){refused=true;}
            VerifyLog(refused&&File.ReadAllText(path)==start+tail,"source intact");
            File.WriteAllText(path,start+new string('x',100000)+"\nERROR middle-not-read\n"+new string('x',2000000)+"ERROR HiddenBoundary\n"+tail);
            string large=launcher.BuildRuntimeLog(false);
            VerifyLog(!large.Contains("Hidden")&&!large.Contains("middle-not-read")&&large.Contains("64 KiB")&&large.Contains("近期运行记录")&&
                large.Contains("0x887A0005")&&large.Contains("entries=1721"),"bounded split with partial lines");
            File.WriteAllText(path,String.Concat(Enumerable.Repeat("ERROR pipeline "+new string('测',600)+"\n",500)));
            int bytes=Encoding.UTF8.GetByteCount(launcher.BuildRuntimeLog(true));
            VerifyLog(bytes<192*1024,"bounded output");
            Console.WriteLine("PASS: isolated runtime log checks, stress report {0} UTF-8 bytes",bytes);
        }
    }
}
internal static class RunLogTest {
    [STAThread] static void Main(){Application.EnableVisualStyles();Launcher.RunLogChecks();}
}
