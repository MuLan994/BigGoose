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
    void CheckRunAssociation(string path) {
        const string issue="ERROR DXGI_ERROR_DEVICE_REMOVED 0x887A0005\n";
        File.WriteAllText(path,issue);
        VerifyLog(BuildRuntimeLog(true).Contains("Historical sample only"),"untracked startup explicitly historical");
        BeginLaunch();
        string failed=BuildRuntimeLog(true);
        VerifyLog(failed.Contains("No matching log")&&!failed.Contains("0x887A0005"),"failed launch cannot inherit old signals");
        var run=latestRun;
        run.pid=12345;run.endMs=run.startMs+12000;
        string header="Biggoose session "+run.startMs+"-12345";
        foreach(string rejected in new[]{"Biggoose session "+(run.startMs-1)+"-12345",
            "Biggoose session "+(run.endMs+1)+"-12345",header+"6",header+" trailing","ignored\n"+header}){
            File.WriteAllText(path,rejected+"\n"+issue);
            string excluded=BuildRuntimeLog(false);
            VerifyLog(excluded.Contains("无法与本次启动匹配")&&!excluded.Contains("图形设备错误")&&
                !excluded.Contains("0x887A0005"),"ignore mismatched time, process or header");
        }
        const string hitch="2026-12-15T16:08:38.270448Z  WARN larp_gpu::host: hitch: frame interval exceeded threshold ";
        const string memory="INFO larp_gpu::cardmem: card memory summary ";
        string sample=hitch+"dt_ms=503.1 gpu_wait_ms=0.5 thin_wait_ms=339.5 pso_wait_ms=0.1 frame_wait_ms=0.0 path=C:\\HiddenSession\n"+
            hitch+"dt_ms=131.1 thin_wait_ms=7.0\n"+memory+"card_mb=4800 budget_mb=6000 min_headroom_mb=360\n"+
            memory+"card_mb=6150 budget_mb=6000 budget_samples=900 at_budget_samples=45 min_headroom_mb=-150 window_refused=7 user=HiddenZ\n"+
            memory+"card_mb=9999 budget_mb=0\n"+issue;
        File.WriteAllText(path,header+"\r\n"+hitch+"dt_ms=999.9\n"+new string('y',700000)+"\n"+sample,new UTF8Encoding(true));
        string report=BuildRuntimeLog(true);
        VerifyLog(report.Contains("Matched launch | run="+run.label)&&report.Contains("0x887A0005")&&
            !report.Contains(header)&&!report.Contains("Hidden"),"matched run without raw session marker");
        VerifyLog(report.Contains("Hitch reports 2 | longest interval 503.1 ms")&&
            report.Contains("Waits for that interval (may overlap) | thin_wait_ms=339.5 | gpu_wait_ms=0.5"),"slowest recent hitch with matching waits");
        string summary=report.Split('\n').Single(line=>line.StartsWith("Latest VRAM window"));
        VerifyLog(summary.Contains("card_mb=6150")&&summary.Contains("min_headroom_mb=-150")&&
            summary.Contains("window_refused=7")&&!summary.Contains("4800"),"recent valid VRAM window with signed headroom");
        string zh=BuildRuntimeLog(false);
        VerifyLog(zh.Contains("已匹配本次启动")&&zh.Contains("最长间隔 503.1 ms")&&zh.Contains("最近显存窗口"),"Chinese summary");
        VerifyLog(report.Contains("45/900 samples reached the VRAM budget")&&zh.Contains("45/900 个采样达到显存预算")&&
            !report.Contains("Lower Base FPS cap"),"only evidence-backed recommendations in the newest block");
        BeginLaunch();
        string next=BuildRuntimeLog(true);
        VerifyLog(!next.Contains("0x887A0005")&&!next.Contains("Checks to try"),"next attempt invalidates previous run and advice");
        var clean=new RuntimeWindow();
        clean.Observe("WARN user: "+hitch+"dt_ms=99999.0");
        clean.Observe(hitch+"dt_ms=80x");
        clean.Observe(memory+"card_mb=12 budget_mb=0");
        var check=new StringBuilder();clean.Append(check,true);
        VerifyLog(check.Length==0,"skip fake, malformed and empty samples");
    }
    void CheckCrashAndCache(string path){
        BeginLaunch();
        var run=latestRun;
        var cmd=new System.Diagnostics.ProcessStartInfo();
        cmd.EnvironmentVariables["LARP_FRAME_GENERATION"]="2x";
        run.Bind(cmd);
        VerifyLog(run.hadFg==true&&cmd.EnvironmentVariables["BIGGOOSE_RUN_ID"]==run.label,"anonymous child correlation");
        run.pid=3210;run.endMs=run.startMs+95000;run.exitCode="0x887A0005";
        string head="Biggoose session "+run.startMs+"-3210\nBiggoose run "+run.label+"\n";
        VerifyLog(run.Matches(head)&&!run.Matches(head.Replace(run.label,"bad-id"))&&
            !run.Matches(head.Split('\n')[0]+"\n")&&RunTrace.HistoricalLabel(head)==run.label,"bound ID and exact two-line header");
        const string make="INFO larp_gpu::pipeline::make: ";
        const string workers="host pipeline workers: ";
        const string pipeline="pipelines: ";
        const string boot="INFO larp_gpu::pipeline::blobs: pipeline blobs: cache scope scope=\"windows\"\n"+
            "INFO larp_gpu::dlssfg: AMD FSR interpolation: requesting first context deferred_frames=2\n"+
            make+workers+"started workers=6 while_held=6 ceiling=12 logical=12\n"+
            make+workers+"recovered one startup slot workers=9 ceiling=12 headroom_mb=7381\n"+
            "WARN larp_gpu::pipeline::make: "+workers+"low Windows memory headroom, throttling bulk compile avail_commit_mb=1519 avail_phys_mb=3384 workers=1\n"+
            "WARN larp_gpu::pipeline::make: "+pipeline+"no progress for 30 seconds waiting=60464\n"+
            "INFO larp_gpu::pipeline::blobs: "+pipeline+"startup cache reuse checkpoint=\"startup\" shader_hits=5961 shader_misses=0 loaded_with_blob=5851 made_without=0 no_entry=0 damaged=0 refused=0 write_failed=0 user=HiddenMarker\n"+
            make+pipeline+"startup queue drained, switching to steady workers made=96492 skipped_with_blob=90632 manifest_skipped=90504 preload_ram_skipped=15828\n"+
            make+pipeline+"startup summary gate_ms=9401 active_ms=6401 finished=102 loaded=43 compiled=50 skipped=9 shader_hits=71 shader_misses=2 translation_ms=2053 driver_ms=3301\n";
        Func<long,string> stamp=ago=>DateTimeOffset.FromUnixTimeMilliseconds(run.endMs-ago)
            .UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'",System.Globalization.CultureInfo.InvariantCulture)+"  ";
        const string hitch="WARN larp_gpu::host: hitch: frame interval exceeded threshold dt_ms=";
        const string crash="larp: host GPU failure: a host command list did not reset (设备已经暂停 (0x887A0005)); device removed: GPU 不响应 (0x887A0006); no GPU diagnostics requested. HiddenRaw";
        File.WriteAllText(path,head+new string('x',90000)+"\n"+boot+new string('y',710000)+"\n"+
            stamp(60001)+hitch+"900\n"+stamp(60000)+hitch+"110.5\n"+stamp(-2)+hitch+"990\n"+
            stamp(14000)+"INFO larp_gpu::cardmem: card memory summary card_mb=2708 budget_mb=7379 committed_mb=10839 pc_ram_free_mb=3384 pc_commit_free_mb=10686\n"+
            stamp(100)+"WARN larp_gpu::host::cardwait: card wait ended what=\"the relay\" ms=17507\n"+crash+"\n");
        string file=Path.Combine(Root,"data","7952987A","crashes.log");
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        Func<long,int,string> mark=(when,pid)=>"unix time "+when+", process "+pid+"\n";
        long ended=run.endMs/1000;
        const string bad="larp: unhandled exception 0xDEADBEEF at HiddenAddress\n";
        string stale=mark(run.startMs/1000-1,3210)+bad+mark(ended,3211)+bad+
            mark(ended+1,3210)+bad+"unix time "+mark(ended,3210)+bad;
        File.WriteAllText(file,new string('x',150000)+"\n"+mark(ended,3210)+crash+"\n  title said: "+bad+stale);
        string report=BuildRuntimeLog(true);
        foreach(string expected in new[]{"Process exit | run="+run.label+" | 0x887A0005","DXGI_ERROR_DEVICE_HUNG (0x887A0006)",
            "Command list reset failed","DRED was off","Driver cache scope | windows","deferred_frames=2","workers=6","headroom_mb=7381","avail_commit_mb=1519",
            "no progress for 30 s","loaded_with_blob=5851","manifest_skipped=90504","gate_ms=9401","pc_commit_free_mb=10686",
            "Memory sample age at exit | 14000 ms","Longest completed GPU wait | 17507 ms","Hitch reports 1 | longest interval 110.5"})
            VerifyLog(report.Contains(expected),expected);
        VerifyLog(!report.Contains("Hidden")&&!report.Contains("0xDEADBEEF")&&!report.Contains("process 3210"),"no unmatched fault or private text");
        File.WriteAllText(file,mark(ended,3210)+"larp: host GPU failure: host GPU device removed after 13 submissions sent ahead of 209 lists; page fault at GPU address 0xDEAD1234; recently freed allocations it lay in: Hidden (heap); a list stopped at command 41 of 188 (op 6 Dispatch); device removed: GPU (0x887A0006)\n"+
            mark(ended,3210)+"larp: unhandled exception 0xc0000005 at HiddenModule\n");
        report=BuildRuntimeLog(false);
        VerifyLog(report.Contains("DRED 记录到 GPU 页面错误")&&report.Contains("近期释放")&&report.Contains("0xc0000005")&&
            report.Contains("submissions=13 | lists=209")&&report.Contains("done=41 | count=188")&&!report.Contains("Hidden")&&!report.Contains("0xDEAD1234"),"bounded localized DRED and same-run multi-thread records");
        File.WriteAllText(file,mark(ended,3210)+crash.Replace("no GPU diagnostics requested.","DRED page fault; recently freed allocations it lay in: none;")+"\n");
        report=BuildRuntimeLog(true);
        VerifyLog(report.Contains("DRED recorded a GPU page fault")&&!report.Contains("DRED also lists"),"minimal fault path without freed allocations");
        File.WriteAllText(file,stale);
        VerifyLog(!BuildRuntimeLog(true).Contains("Matched crash records"),"stale PID, time and interleaved records ignored");
        File.WriteAllText(file,mark(ended,3210)+crash);
        run.exitCode="0x00000000";
        VerifyLog(!BuildRuntimeLog(true).Contains("Matched crash records"),"successful child ignores crash file");
        latestRun=null;
        report=BuildRuntimeLog(true);
        VerifyLog(report.Contains("Historical sample only. No launch tracked in this instance. | run="+run.label)&&
            !report.Contains("Matched crash records"),"historical label survives without attributing an exit");
    }
    static string PerformanceSample(bool en,params string[] lines){
        var sample=new RuntimeWindow();
        foreach(string line in lines)sample.Observe(line);
        var output=new StringBuilder();sample.Append(output,en);
        return output.ToString();
    }
    static void CheckPerformanceAdvice(){
        const string stage="INFO larp_gpu::pipeline::make: pipelines: startup summary gate_ms=9401 active_ms=6401 finished=102 loaded=43 compiled=50 skipped=9 shader_hits=71 shader_misses=2 translation_ms=2053 driver_ms=3301";
        const string submit="INFO larp_gpu::list::thin: deferred lists: submission time on the calling thread total_us=42000 inline_us=20000 sleep_us=11000 timeouts=1 lists=51";
        var details=new RuntimeWindow();
        details.ObserveDetails(stage+" path=Hidden",false);
        details.ObserveDetails(submit.Replace("42000","76000"),false);
        details.ObserveDetails(submit+" owner=Hidden",true);
        details.ObserveDetails(submit.Replace("42000","74000")+" total_us=1",true);
        details.ObserveDetails(submit.Replace("42000","35000"),true);
        var parsed=new StringBuilder();details.Append(parsed,false);
        VerifyLog(parsed.ToString().Contains("gate_ms=9401")&&parsed.ToString().Contains("total_us=42000")&&
            !parsed.ToString().Contains("Hidden"),"disjoint startup and slow submission samples");
        const string hitch="WARN larp_gpu::host: hitch: frame interval exceeded threshold dt_ms=100.0 ";
        const string gpu=hitch+"gpu_wait_ms=50 thin_wait_ms=0 frame_wait_ms=0 pso_wait_ms=0 user=Hidden";
        const string pso=hitch+"gpu_wait_ms=0 thin_wait_ms=0 frame_wait_ms=0 pso_wait_ms=65";
        const string thin=hitch+"gpu_wait_ms=2 thin_wait_ms=60 frame_wait_ms=0 pso_wait_ms=1";
        string report=PerformanceSample(true,gpu,gpu,pso,thin,gpu);
        VerifyLog(report.Contains("3/5 intervals")&&report.Contains("Lower Render quality")&&
            !report.Contains("Hidden")&&!report.Contains("Lower Base FPS cap"),"narrow GPU recommendation without user fields");
        VerifyLog(PerformanceSample(false,gpu,gpu,gpu).Contains("「渲染质量」")&&
            PerformanceSample(false,pso,pso,pso).Contains("保留缓存")&&
            PerformanceSample(true,pso,pso,pso).Contains("Keep the cache")&&
            PerformanceSample(false,thin,thin,thin).Contains("命令列表提交耗时")&&
            PerformanceSample(true,thin,thin,thin).Contains("Lower Base FPS cap"),"localized checks for each repeat wait");
        VerifyLog(!PerformanceSample(true,gpu,gpu).Contains("Checks to try")&&
            !PerformanceSample(true,gpu,gpu,gpu,pso,pso,pso).Contains("Checks to try"),"insufficient or split evidence");
        foreach(string skip in new[]{
            gpu.Replace("100.0","99.9"),gpu.Replace("=50","=49.9"),gpu.Replace("=50","=101"),
            gpu.Replace("thin_wait_ms=0","thin_wait_ms=55"),gpu.Replace("frame_wait_ms=0","frame_wait_ms=70"),
            gpu.Replace("frame_wait_ms=0",""),gpu+" pso_wait_ms=33","WARN user: "+gpu
        })VerifyLog(!PerformanceSample(true,skip,skip,skip).Contains("Checks to try"),"reject weak, overlapping or malformed waits");
        const string mem="INFO larp_gpu::cardmem: card memory summary card_mb=5900 budget_mb=6000 window_refused=31 ";
        const string skipPresent="WARN larp_gpu::streamline: Streamline: [streamline][warn][tid:Hidden]dlfgPresent.cpp:1563[presentFrame] Out of order frame - will skip the present.";
        const string draws="INFO larp_gpu::host: 35.4 fps, 28.2 ms/frame (7.4 ms preparing), 3156 draws/frame; dropped per frame: 0 without a host pipeline (0 being made), 0 indirect executions";
        var clip=new RuntimeWindow(new DateTimeOffset(2026,1,1,0,1,0,TimeSpan.Zero).ToUnixTimeMilliseconds());
        const string stamp="2026-01-01T00:00:00.000000Z  ";
        foreach(string line in new[]{skipPresent,skipPresent.Replace("Out of order frame","Couldn't lock the mutex on sync present"),
            "INFO user: "+skipPresent,skipPresent+" Hidden",draws,draws.Replace("0 without","3 without").Replace("0 indirect","1 indirect"),
            "INFO user: "+draws,mem,mem.Replace("5900","6000"),mem.Replace("5900","6498")})clip.Observe(stamp+line);
        clip.Observe("2025-12-31T23:59:59.999000Z  "+skipPresent);
        clip.Observe("2026-01-01T00:01:00.001000Z  "+draws);
        clip.Observe(skipPresent);
        foreach(bool en in new[]{true,false}){
            var result=new StringBuilder();clip.Append(result,en);
            string stats=result.ToString();
            VerifyLog(stats.Contains("out_of_order=1 | sync_lock=1")&&stats.Contains("missing_pipeline=1/2 | indirect=1/2")&&
                stats.Contains("1/3 | peak_excess_mb=498")&&!stats.Contains("Hidden"),"object flicker evidence respects window, source and privacy");
        }
        VerifyLog(PerformanceSample(false,skipPresent).Contains("跳过显示警告")&&
            PerformanceSample(true,draws).Contains("missing_pipeline=0/1"),"standalone present or drop sample");
        const string pressure=mem+"budget_samples=60 at_budget_samples=3 min_headroom_mb=0";
        VerifyLog(PerformanceSample(true,pressure).Contains("Texture distance, all")&&
            PerformanceSample(false,pressure).Contains("纹理显示距离（全部）"),"at-budget test at threshold");
        foreach(string newer in new[]{
            mem,pressure.Replace("=60 ","=59 "),pressure.Replace("=3 ","=2 "),pressure.Replace("=3 ","=61 "),
            pressure.Replace("=3 ","=3.1 "),pressure.Replace("headroom_mb=0","headroom_mb=1")
        })VerifyLog(!PerformanceSample(true,pressure,newer).Contains("Checks to try"),"avoid stale, weak or inconsistent budget advice");
    }
    internal static void RunLogChecks() {
        CheckPerformanceAdvice();
        var disks=new Report();
        int queries=0;
        CheckFreeSpace(disks,@"D:\Launcher",@"c:\User",@"C:\Windows",drive=>{
            queries++;return drive[0]=='D'?21L<<30:(20L<<30)-1;
        });
        VerifyLog(queries==2 && disks.freeGiB==21 && disks.systemFreeGiB==19.9 && disks.profileFreeGiB==-1,"deduplicate volumes, don't round 19.99 up");
        CheckFreeSpace(disks,@"D:\Launcher",@"E:\Profile",@"d:\Win",drive=>{
            if(drive[0]=='E')throw new UnauthorizedAccessException();
            return 0;
        });
        VerifyLog(disks.freeGiB==0&&disks.systemFreeGiB<0&&disks.profileFreeGiB<0,"unavailable volume is advisory");
        var signals=new LogSignals();
        var result=new StringBuilder();
        signals.Observe("larp: first-chance exception 0xC0000005 at Hidden",true);
        signals.Observe("WARN user quoted unhandled exception 0xC0000409 at Hidden",true);
        signals.Observe("INFO 0x887A0005",false);
        signals.Append(result,true);
        VerifyLog(result.Length==0,"do not diagnose quoted exceptions or an informational event");
        signals.Observe("larp: unhandled exception 0xC0000005 at Hidden",true);
        signals.Observe("unhandled exception 0x80000003 at Hidden",true);
        signals.Observe("ERROR archive (os error 1450)",true);
        signals.Append(result,true);
        VerifyLog(result.ToString().Contains("0x80000003")&&!result.ToString().Contains("Hidden")&&
            !result.ToString().Contains("0xC0000005")&&result.ToString().Contains("(1450)")&&
            !result.ToString().Contains("commit limit"),"last header only, resources distinct from commit");
        Guid id;
        var folder=new DirectoryInfo(Root);
        if(!folder.Name.StartsWith("Biggoose-RunLog-",StringComparison.Ordinal)||
            !Guid.TryParseExact(folder.Name.Substring("Biggoose-RunLog-".Length),"N",out id)||
            Directory.Exists(Path.Combine(Root,"config"))||Directory.Exists(Path.Combine(Root,"logs")))
            throw new InvalidOperationException("Run only in a fresh isolated test directory.");
        VerifyLog(Links["bilibili"]=="https://space.bilibili.com/696998029","Bilibili link");
        VerifyLog(FormatSystemCommit(true,3211264,8388608,4096).EndsWith(
            "used 12.25 GiB | limit 32.00 GiB | headroom 19.75 GiB",StringComparison.Ordinal),"commit pages to GiB");
        VerifyLog(FormatSystemCommit(false,196608,196608,65536).EndsWith(
            "已提交 12.00 GiB | 上限 12.00 GiB | 余量 0.00 GiB",StringComparison.Ordinal),"commit at limit");
        VerifyLog(FormatSystemCommit(true,0,0,0).EndsWith("unavailable",StringComparison.Ordinal)&&
            FormatSystemCommit(false,2,1,4096).EndsWith("无法读取",StringComparison.Ordinal)&&
            FormatSystemCommit(true,1,2,0).EndsWith("unavailable",StringComparison.Ordinal),"missing or inconsistent commit data");
        using(var launcher=new Launcher()){
            string empty=launcher.BuildRuntimeLog(true);
            VerifyLog(empty.Contains("Biggoose 2.1")&&empty.Contains("GPU (DXGI)")&&empty.Contains("No last.log yet.")&&empty.Contains("None recorded."),"missing log");
            VerifyLog(empty.Contains("System commit at export (crash-time usage unknown) | used ")&&
                empty.Contains(" GiB | limit ")&&empty.Contains(" GiB | headroom "),"live system commit in English report");
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
            File.WriteAllText(ConfigPath,"[display]\nupscaler = dlss\nresolution = 1920x1080 ; HiddenA\n"+
                "[frame]\nbase_fps=30\ngenerator=HiddenB\n[paths]\ngame_dir=C:\\Users\\HiddenC\\Games\n"+
                "[private]\nurl=https://HiddenD.example\n",new UTF8Encoding(true));
            var amd=new Adapter("AMD Radeon RX 6700 XT",0x1002,12UL<<30);
            string projection=ShareConfig(true,amd);
            VerifyLog(projection.Contains("display.upscaler=dlss")&&projection.Contains("Temporary GPU overrides")&&
                projection.Contains("display.upscaler=fsr")&&!projection.Contains("Hidden")&&
                ShareConfig(false,amd).Contains("当前显卡临时替代项")&&!ShareConfig(true,null).Contains("Temporary GPU"),
                "diagnostics distinguish saved settings and temporary GPU changes");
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
            VerifyLog(saved.Contains("系统提交内存（导出时快照，崩溃时用量未知） | 已提交 ")&&saved.Contains(" GiB | 上限 ")&&
                saved.Contains(" GiB | 余量 "),"live system commit in exported file");
            bool refused=false;
            try{launcher.SaveRuntimeLog(path,true);}catch(IOException){refused=true;}
            VerifyLog(refused&&File.ReadAllText(path)==start+tail,"source intact");
            File.WriteAllText(path,start+new string('x',100000)+"\nERROR middle-not-read\n"+new string('x',2000000)+"ERROR HiddenBoundary\n"+tail);
            string large=launcher.BuildRuntimeLog(false);
            VerifyLog(!large.Contains("Hidden")&&!large.Contains("middle-not-read")&&large.Contains("64 KiB")&&large.Contains("近期运行记录")&&
                large.Contains("0x887A0005")&&large.Contains("entries=1721"),"bounded split with partial lines");
            File.WriteAllText(path,"larp: Windows commit limit reached while committing 100 bytes\nlarp: host GPU failure: DXGI_ERROR_DEVICE_HUNG\n");
            string details=launcher.BuildRuntimeLog(false);
            VerifyLog(details.Contains("检查页面文件")&&details.Contains("图形设备错误"),"runtime failure headings");
            File.WriteAllText(path,"INFO previous driver error 0x887A0005\n2026-12-15T12:13:14Z DEBUG retry code 0x800705AF\n");
            VerifyLog(!launcher.BuildRuntimeLog(true).Contains("[Signals in sampled last.log]"),"no diagnosis from info-level HRESULTs");
            File.WriteAllText(path,String.Concat(Enumerable.Repeat("ERROR pipeline "+new string('测',600)+"\n",500)));
            int bytes=Encoding.UTF8.GetByteCount(launcher.BuildRuntimeLog(true));
            VerifyLog(bytes<192*1024,"bounded output");
            launcher.CheckRunAssociation(path);
            launcher.CheckCrashAndCache(path);
            Console.WriteLine("PASS: isolated runtime log checks, stress report {0} UTF-8 bytes",bytes);
        }
    }
}
internal static class RunLogTest {
    [STAThread] static void Main(){Application.EnableVisualStyles();Launcher.RunLogChecks();}
}
