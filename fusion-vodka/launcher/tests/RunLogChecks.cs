using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;

// Linked with the production sources. Never show the launcher, call CheckSetup,
// start a child, alter the real installation or automate a SaveFileDialog.
internal sealed partial class Launcher {
    static void VerifyLog(bool condition,string name) {
        if(!condition)throw new InvalidOperationException("Run log check failed: "+name);
    }
    static void CheckFeedbackZip() {
        VerifyLog(FeedbackSize(3840,2160)&&!FeedbackSize(0,800)&&!FeedbackSize(8193,1)&&
            !FeedbackSize(8192,4096),"feedback dimensions");
        VerifyLog(!LocalFeedbackFile(@"\\example.invalid\share\photo.jpg")&&!LocalFeedbackFile("relative.png"),"local only");
        bool refused=false;
        try{using(var fake=new MemoryStream(Encoding.ASCII.GetBytes("not-an-image")))FeedbackImage(fake).Dispose();}
        catch(InvalidDataException){refused=true;}
        VerifyLog(refused,"reject other formats");
        string path=Path.Combine(Root,"feedback.zip");
        string report="脱敏日志\n"+ShareLine(@"ERROR path=C:\Hidden\private.jpg");
        const string secret="PRIVATE-EXIF-DESCRIPTION";
        using(var source=new System.Drawing.Bitmap(32,18))
        using(var image=new MemoryStream()) {
            using(var graphics=System.Drawing.Graphics.FromImage(source))graphics.Clear(System.Drawing.Color.Teal);
            source.Save(image,System.Drawing.Imaging.ImageFormat.Png);
            image.Position=0;
            using(var clean=FeedbackImage(image)){
                VerifyLog(clean.GetPixel(15,9).ToArgb()==System.Drawing.Color.Teal.ToArgb(),"PNG preview");
                try{SaveFeedbackZip(path+".txt",report,clean);}catch(IOException){}
                VerifyLog(!File.Exists(path+".txt"),"non-ZIP refusal");
            }
            image.SetLength(0);image.Position=0;
            source.Save(image,System.Drawing.Imaging.ImageFormat.Jpeg);
            // A synthetic APP1/TIFF ImageDescription. Never inspect a player image.
            var marker=Encoding.ASCII.GetBytes(secret+"\0");
            var exif=new byte[]{255,225,0,(byte)(34+marker.Length),69,120,105,102,0,0,73,73,42,0,8,0,0,0,
                1,0,14,1,2,0,(byte)marker.Length,0,0,0,26,0,0,0,0,0,0,0};
            var jpeg=image.ToArray();
            using(var tagged=new MemoryStream(jpeg.Take(2).Concat(exif).Concat(marker).Concat(jpeg.Skip(2)).ToArray()))
            using(var clean=FeedbackImage(tagged)){
                VerifyLog(clean.Width==32&&clean.Height==18,"JPEG preview");
                SaveFeedbackZip(path,report,clean);
            }
        }
        using(var file=File.OpenRead(path))
        using(var zip=new ZipArchive(file,ZipArchiveMode.Read)) {
            VerifyLog(zip.Entries.Select(e=>e.FullName).SequenceEqual(new[]{"runtime.txt","screenshot.png"}),"only generic names");
            using(var text=new StreamReader(zip.GetEntry("runtime.txt").Open()))
                VerifyLog(text.ReadToEnd()==report&&!report.Contains("Hidden"),"exact redacted preview is archived");
            using(var entry=zip.GetEntry("screenshot.png").Open())
            using(var png=new MemoryStream()){
                entry.CopyTo(png);
                VerifyLog(!Encoding.ASCII.GetString(png.ToArray()).Contains(secret),"no EXIF payload");
                png.Position=0;
                using(var decoded=System.Drawing.Image.FromStream(png))
                    VerifyLog(decoded.RawFormat.Guid==System.Drawing.Imaging.ImageFormat.Png.Guid&&decoded.Width==32,"fresh PNG");
            }
        }
    }
    void CheckPrevious(string path){
        string previous=Path.Combine(Root,"logs","previous.log");
        const string archive="Biggoose session 1797432401464-38102\nBiggoose run f09abcd123\n";
        const string now="Biggoose session 1797436556187-26552\nBiggoose run 8518f405a6\n";
        const string slow="2026-12-16T15:58:16.441111Z  WARN larp_gpu::host::slow: Biggoose: slow stage ";
        const string hitch="WARN larp_gpu::host: hitch: frame interval exceeded threshold ";
        const string context="INFO larp_gpu::dlss: upscaler: the title made its FidelityFX context upscaler=";
        string historical=archive+" LARP_UPSCALER=fsr\n LARP_FRAME_GENERATOR=mvfg\n LARP_FRAME_GENERATION=4x\n"+
            "Fusion / Vodka Biggoose-2.1 | profile C:\\Users\\HiddenUser\\HiddenFile\n"+
            context+"\"DLSS\" flags=0x29 account=HiddenUser\n"+
            "INFO larp_gpu::dlssfg: GooseFG frame generation: on, 1 generated to each frame of the title (2x) generated_each=1\n"+
            "INFO larp_gpu::mvfg: GooseFG frame generation: 3 passes compiled ms=360 password=HiddenSecret\n"+
            "INFO larp_gpu::dlssfg: GooseFG frame generation: first midpoint submitted HiddenAddress\n"+
            "[Biggoose: middle omitted]\n"+hitch+"dt_ms=200.0\n"+
            hitch+"dt_ms=4021.7 dlssfg_ms=73.4 prep_ms=8.6 thin_wait_ms=7.2 token=HiddenToken\n"+
            slow+"stage=dlss_sr elapsed_ms=3612 file=D:\\HiddenFile\n"+
            slow+"stage=dlss_sr elapsed_ms=272\n"+slow+"stage=texture_wait elapsed_ms=71\n"+
            slow+"stage=fg_catchup elapsed_ms=82\n"+
            slow+"stage=frame_gap elapsed_ms=4021 pending=3 pc_ram_free_mb=902 pc_commit_free_mb=1042 card_mb=5502 budget_mb=6984\n"+
            slow+"stage=frame_gap elapsed_ms=195 pending=8008\n"+
            slow+"stage=HiddenSecret elapsed_ms=99999\n"+slow+"stage=dlss_sr elapsed_ms=99998 elapsed_ms=99997\n"+
            "WARN title: Biggoose: slow stage stage=dlss_sr elapsed_ms=99996\n"+
            "ERROR HiddenAccount DXGI_ERROR_DEVICE_HUNG\n"+slow+"stage=fg_present elapsed_ms=99995";
        File.WriteAllText(path,now+context+"\"XeSS\"\n"+slow+"stage=fg_lock elapsed_ms=157 HiddenCurrent\n");
        File.WriteAllText(previous,historical);
        string report=BuildRuntimeLog(true);
        int split=report.IndexOf("[Archived session | previous.log | run=f09abcd123]",StringComparison.Ordinal);
        VerifyLog(split>0&&!report.Contains("Hidden")&&!report.Contains("1797432401464")&&!report.Contains("9999")&&
            !report.Contains("8008")&&!report.Contains("DXGI_ERROR_DEVICE_HUNG"),"only typed archive fields");
        string current=report.Substring(0,split),saved=report.Substring(split);
        VerifyLog(current.Contains("SR=XeSS")&&current.Contains("stage=fg_lock | elapsed_ms=157")&&
            !current.Contains("dlss_sr")&&!current.Contains("4021.7")&&!saved.Contains("fg_lock")&&
            !saved.Contains("XeSS")&&saved.Length<2048,"separate and bounded archive");
        foreach(string expected in new[]{"SR=DLSS | FG=GooseFG 2x","GooseFG submitted a midpoint","GooseFG | compile_ms=360",
            "Hitch reports 2 | longest interval 4021.7 ms","dlssfg_ms=73.4","prep_ms=8.6","stage=dlss_sr | elapsed_ms=3612",
            "stage=texture_wait | elapsed_ms=71","stage=fg_catchup | elapsed_ms=82","stage=frame_gap | elapsed_ms=4021",
            "pending=3","pc_ram_free_mb=902","pc_commit_free_mb=1042","card_mb=5502","budget_mb=6984","First and last sections only"})
            VerifyLog(saved.Contains(expected),expected);
        VerifyLog(BuildRuntimeLog(false).Contains("上次留存的会话"),"Chinese archive");
        foreach(string invalid in new[]{now,"Biggoose session 1797432401464-38102\nBiggoose run Hidden\n",archive+now}){
            File.WriteAllText(previous,invalid+slow+"stage=fg_present elapsed_ms=64\n");
            VerifyLog(!BuildRuntimeLog(true).Contains("previous.log"),"ignore ambiguous previous log");
        }
        File.WriteAllText(previous,archive);
        using(var f=new FileStream(previous,FileMode.Open,FileAccess.Write,FileShare.None)){
            VerifyLog(!BuildRuntimeLog(true).Contains("previous.log"),"locked archive is optional");
            f.SetLength(4*1024*1024+1);
        }
        VerifyLog(!BuildRuntimeLog(true).Contains("previous.log"),"reject oversized archive");
        File.Delete(previous);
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
        const string failure="2026-12-18T09:40:11.910194Z ERROR larp_gpu::pager: streamed memory: hand-out refused (os error 1455)\n";
        File.WriteAllText(path,head+failure);
        VerifyLog(CommitFailure(path,run),"current run 1455");
        File.WriteAllText(path,head.Replace(run.label,"0123456789")+failure);
        VerifyLog(!CommitFailure(path,run),"different session ignored");
        File.WriteAllText(path,head+failure.Replace("ERROR","INFO")+failure.Replace("1455","1450"));
        VerifyLog(!CommitFailure(path,run),"ignore informational and unrelated allocation errors");
        File.WriteAllText(path,head+new string('x',540000)+"\n"+failure);
        VerifyLog(CommitFailure(path,run),"bounded log tail");
        var small=new SystemInfo.MemoryRoom(16UL<<30,8UL<<30,14UL<<30);
        var normal=new SystemInfo.MemoryRoom(32UL<<30,10UL<<30,18UL<<30);
        var tight=new SystemInfo.MemoryRoom(32UL<<30,10UL<<30,600UL<<20);
        var opt=new System.Collections.Specialized.StringDictionary();
        normal.Apply(opt);
        VerifyLog(opt["BIGGOOSE_LOW_MEMORY"]==null && tight.recommendLow && tight.commitMiB==600,"dynamic commit room");
        small.Apply(opt);
        VerifyLog(opt["BIGGOOSE_LOW_MEMORY"]=="1","16 GiB default");
        opt["BIGGOOSE_LOW_MEMORY"]="0";
        tight.Apply(opt);
        VerifyLog(opt["BIGGOOSE_LOW_MEMORY"]=="0","explicit opt-out respected");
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
        var arcSignals=new LogSignals();
        const string refused="WARN larp_gpu::pipeline::host::builder: host pipeline: refused error=Invalid parameter (0x80070057) HiddenPipeline";
        arcSignals.Observe(refused,true);
        arcSignals.Observe(refused.Replace("refused","retrying without promotions"),true);
        arcSignals.Observe(refused.Replace("WARN","INFO"),true);
        arcSignals.Observe(refused.Replace("80070057","8007000E"),true);
        var summary=new System.Text.StringBuilder();
        arcSignals.Append(summary,true);
        VerifyLog(summary.ToString().Contains("(0x80070057) | 1")&&!summary.ToString().Contains("Hidden"),"only final E_INVALIDARG refusals are counted");
        const string hitch="WARN larp_gpu::host: hitch: frame interval exceeded threshold dt_ms=";
        const string crash="larp: host GPU failure: a host command list did not reset (设备已经暂停 (0x887A0005)); device removed: GPU 不响应 (0x887A0006); no GPU diagnostics requested. HiddenRaw";
        File.WriteAllText(path,head+new string('x',90000)+"\n"+boot+new string('y',710000)+"\n"+
            stamp(60001)+hitch+"900\n"+stamp(60000)+hitch+"110.5\n"+stamp(-2)+hitch+"990\n"+
            stamp(1001)+"WARN larp_gpu::hdr::white_probe: Biggoose white probe: bright or non-finite scene samples frame=811 scene=Scene { format: 28 } samples=160 white=158 invalid=1 streak=4 HiddenImage\n"+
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
        VerifyLog(report.Contains("frame=811 | white=158/160 | invalid=1 | streak=4"),"bounded white scene sample");
        var video=new CrashEvidence();
        string videoSite="larp: unhandled exception 0xc0000005 at nvwgf2umx.dll+0xa142d4 (read 0x123456)\n";
        File.WriteAllText(file,mark(ended,3211)+videoSite+mark(ended,3210)+bad);
        video.Read(file,run);
        VerifyLog(video.GraphicsFault==null,"foreign GPU exception");
        File.WriteAllText(file,mark(ended,3210)+videoSite+"  #23 libxess_fg.dll+0x21f965\n");
        video.Read(file,run);
        VerifyLog(video.GraphicsFault=="nvwgf2umx.dll+0xa142d4 · XeSS FG","same run GPU stack");
        var one=new System.Diagnostics.ProcessStartInfo{UseShellExecute=false};
        one.EnvironmentVariables["LARP_XESS_FG"]="2";
        ApplySessionOptions(one,new System.Collections.Generic.Dictionary<string,object>{{"skipMods","on"},{"skipFg","on"}});
        VerifyLog(one.EnvironmentVariables["LARP_XESS_FG"]==null&&one.EnvironmentVariables["LARP_FRAME_GENERATION"]=="off"&&
            one.EnvironmentVariables["LARP_NO_MODS"]=="1"&&one.EnvironmentVariables["BIGGOOSE_WORLDSMITH"]=="0","one launch overrides");
        File.WriteAllText(file,mark(ended,3210)+"larp: host GPU failure: host GPU device removed after 13 submissions sent ahead of 209 lists; page fault at GPU address 0xDEAD1234; recently freed allocations it lay in: Hidden (heap); a list stopped at command 41 of 188 (op 6 Dispatch); device removed: GPU (0x887A0006)\n"+
            mark(ended,3210)+"larp: unhandled exception 0xc0000005 at HiddenModule\n");
        report=BuildRuntimeLog(false);
        VerifyLog(report.Contains("DRED 记录到 GPU 页面错误")&&report.Contains("近期释放")&&report.Contains("0xc0000005")&&
            report.Contains("submissions=13 | lists=209")&&report.Contains("done=41 | count=188")&&!report.Contains("Hidden")&&!report.Contains("0xDEAD1234"),"bounded localized DRED and same-run multi-thread records");
        File.WriteAllText(file,mark(ended,3210)+crash.Replace("no GPU diagnostics requested.","DRED page fault; recently freed allocations it lay in: none;")+"\n");
        report=BuildRuntimeLog(true);
        VerifyLog(report.Contains("DRED recorded a GPU page fault")&&!report.Contains("DRED also lists"),"minimal fault path without freed allocations");
        string fault=mark(ended,3210)+"larp: host GPU failure: a host command list did not reset; device removed: GPU (0x887A0006)";
        File.WriteAllText(file,fault+"; no page fault recorded; list 2 stopped at command 9 of 9 (op 8 CopyTextureRegion)"+
            "; a list stopped at command 8 of 65537 (op 5 ExecuteIndirect); HiddenPath stopped at command 2 of 8 (op 6 Dispatch)"+
            "; another list stopped at command 2 of 8 (op 6 Dispatch); list 72 stopped at command 0 of 65536 (op 42 DispatchMesh)"+
            "; a list stopped at command 3 of 8 (op 15 ResourceBarrier); list 3 stopped at command 4 of 65536 (op 4 DrawIndexedInstanced)"+
            "; list 4 stopped at command 5 of 999 (op 3 DrawInstanced)\n");
        report=BuildRuntimeLog(true);
        VerifyLog(report.Split('\n').Count(line=>line.Contains("DRED incomplete list"))==3&&
            report.Contains("done=2 | count=8 | D3D12_AUTO_BREADCRUMB_OP=6")&&report.Contains("zero completed commands (at least) | 1")&&
            report.Contains("done=3 | count=8")&&!report.Contains("HiddenPath")&&report.Contains("done=4 | count=65536")&&!report.Contains("done=5 | count=999"),
            "three distinct bounded operations, no debug labels, complete or wrapped histories");
        File.WriteAllText(file,fault+"; lists with zero completed commands: 64; Hidden history wrapped, operation unknown\n");
        report=BuildRuntimeLog(true);
        VerifyLog(report.Contains("zero completed commands (at least) | 64")&&report.Contains("DRED history wrapped")&&
            !report.Contains("Hidden")&&!report.Contains("D3D12_AUTO_BREADCRUMB_OP"),"queued list count and unknown operations");
        File.WriteAllText(file,fault+"; lists with zero completed commands: 65\n");
        VerifyLog(!BuildRuntimeLog(true).Contains("zero completed commands"),"bounded device removal scan");
        File.WriteAllText(file,fault+"; no page-fault data (Hidden); no breadcrumbs (Hidden)\n");
        report=BuildRuntimeLog(true);
        VerifyLog(report.Contains("DRED page fault data unavailable")&&report.Contains("DRED command history unavailable")&&
            !report.Contains("Hidden")&&!report.Contains("recorded no page fault"),"missing DRED data is not a negative result");
        File.WriteAllText(file,fault+"; no page fault recorded; DRED returned no command lists. The failing operation is unknown.\n");
        report=BuildRuntimeLog(false);
        VerifyLog(report.Contains("DRED 未记录页面错误")&&report.Contains("DRED 未返回命令列表"),"empty command report");
        File.WriteAllText(file,fault+"; every reported command list had finished. The failing operation is unknown.\n");
        VerifyLog(BuildRuntimeLog(true).Contains("All reported DRED command lists finished"),"completed command histories");
        File.WriteAllText(file,fault+"; no device-removed data from this D3D12\n");
        VerifyLog(BuildRuntimeLog(true).Contains("DRED data unavailable on this device"),"unsupported report");
        const string timeout="larp: host GPU failure: card wait for the relay exceeded LARP_CARD_WAIT_BOUND_S after 30 s, submissions started 205471, finished 205457; HiddenRaw";
        File.WriteAllText(file,mark(ended,3210)+timeout.Replace("; HiddenRaw"," queue=compute target=210 graphics_done=70 compute_done=209 outstanding=14 entries=15 lists=230; HiddenRaw")+"\n");
        report=BuildRuntimeLog(true);
        VerifyLog(report.Contains("queue=compute | target=210 | graphics_done=70 | compute_done=209 | lists=230"),"typed fence progress");
        VerifyLog(report.Contains("GPU relay timeout | wait_s=30")&&report.Contains("pending=14")&&
            !report.Contains("HiddenRaw")&&!report.Contains("DXGI_ERROR_DEVICE_REMOVED"),"relay timeout is not proof of device removal");
        var cause=new CrashEvidence();
        cause.Observe(timeout.Replace("205457","205472"));
        VerifyLog(cause.Kind=="relay","queue timeout is recognized");
        cause.Observe(timeout+"; device removed: DXGI (0x887A0007)");
        VerifyLog(cause.Kind=="reset","explicit device result takes precedence");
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
    const string InputSample="INFO larp_hle::modules::gameinput::stats: input timing: frames=130 changes=26 reads=130 pickups=24 superseded=2 presents=24 "+
        "poll_ms=8.8/16.4 wait_ms=0.0/1.0 keys_ms=0.1/0.2 since_poll_ms=3.3/7.2 to_pickup_ms=16.0/38.1 pickup_to_first_ms=8.4/25.0";
    static void CheckInputTiming(){
        const string stamp="2026-12-17T11:46:18.827197Z  ";
        var window=new RuntimeWindow(new DateTimeOffset(2026,12,17,11,47,0,TimeSpan.Zero).ToUnixTimeMilliseconds());
        foreach(int count in new[]{1,2,3,4})window.Observe(stamp+InputSample.Replace("superseded=2","superseded="+count));
        window.Observe(stamp.Replace("11:46","11:45")+InputSample);
        window.Observe(stamp.Replace("11:46","11:47")+InputSample);
        window.Observe(InputSample);
        var output=new StringBuilder();window.Append(output,true);
        string text=output.ToString();
        VerifyLog(text.Contains("mapped input → game read → next present")&&text.Contains("11:46:18.827Z")&&
            text.Contains("superseded=2 ")&&text.Contains("superseded=4 ")&&!text.Contains("superseded=1 ")&&
            !text.Contains("No matching performance samples")&&text.Split('\n').Count(l=>l.Contains("to_pickup_ms=16.0/38.1"))==3,
            "only the last three complete input windows within the matched minute");
        string quiet=InputSample.Replace("changes=26 reads=130 pickups=24 superseded=2 presents=24","changes=0 reads=0 pickups=0 superseded=0 presents=0")
            .Replace("8.8/16.4","8.8/49.9").Replace("3.3/7.2","-").Replace("16.0/38.1","-").Replace("8.4/25.0","-");
        string zh=PerformanceSample(false,quiet);
        VerifyLog(zh.Contains("映射输入 → 游戏读取 → 下次呈现")&&zh.Contains("poll_ms=8.8/49.9")&&zh.Contains("pickup_to_first_ms=-"),
            "poll gap without reads or presents");
        VerifyLog(PerformanceSample(true,InputSample.Replace(" superseded=2","")).Contains("pickups=24 presents=24"),
            "earlier timing samples without superseded count");
        foreach(var bad in new[]{"INFO user: "+InputSample,InputSample+" owner=Hidden",InputSample.Replace("frames=130","frames=0"),
            InputSample.Replace("superseded=2","superseded=-1"),InputSample.Replace("superseded=2","superseded=２"),
            InputSample.Replace("8.8/16.4","18.8/16.4"),InputSample.Replace("8.4/25.0","-"),InputSample.Replace("keys_ms","raw_key"),
            InputSample.Replace("gameinput","game"),InputSample.Replace("0.1/0.2","NaN/0.2"),quiet.Replace("since_poll_ms=-","since_poll_ms=0.1/0.2")})
            VerifyLog(PerformanceSample(true,bad).Length==0,"reject malformed or unrelated input timing");
    }
    static void CheckPerformanceAdvice(){
        var audioRequest=new System.Collections.Generic.Dictionary<string,object>();
        var options=new System.Collections.Generic.Dictionary<string,object>();
        audioRequest["deviceOptions"]=options;
        var cmd=new System.Diagnostics.ProcessStartInfo();
        cmd.EnvironmentVariables["LARP_AUDIO_TIMING"]="1";
        ApplyDeviceOptions(cmd,audioRequest);
        VerifyLog(cmd.EnvironmentVariables["LARP_AUDIO_TIMING"]=="1","inherit explicit audio timing");
        foreach(string mode in new[]{"off","on"}){
            options["audioTiming"]=mode;
            ApplyDeviceOptions(cmd,audioRequest);
            VerifyLog(cmd.EnvironmentVariables["LARP_AUDIO_TIMING"]==(mode=="on"?"1":"0"),"audio timing selection");
        }
        const string low="INFO larp_gpu::host: frame lows: samples=2400 span_us=59999321 low1_mfps=20123 low01_mfps=13456";
        const string audio="INFO larp_hle::modules::apu::workers: audio: worker timing since last report pool=\"apu\" worker=0 window_ms=5028 jobs=402 max_queue_us=7101 max_work_us=821 max_total_us=7302 queue_ge_5ms=3 work_ge_5ms=0";
        const string reset="WARN larp_gpu::streamline: Streamline: [18-23-45][streamline][warn][tid:Hidden]dlfgPresent.cpp:1323[presentCommon] Frame rate over 100.00ms, reseting frame timer";
        const string rs="WARN larp_gpu::host: hitch: frame interval exceeded threshold dt_ms=75.9 present_ms=0.0 reflex_ms=60.7 pso_wait_ms=0.0";
        const string ps="WARN larp_gpu::host: hitch: frame interval exceeded threshold dt_ms=98.1 present_ms=0.1 reflex_ms=26.0 pso_wait_ms=125.8";
        const string wait="WARN larp_gpu::host: hitch: frame interval exceeded threshold dt_ms=122.6 present_ms=101.9 reflex_ms=19.8 pso_wait_ms=0.0";
        foreach(bool en in new[]{false,true}){
            string a=PerformanceSample(en,low,audio,audio.Replace("pool=\"apu\"","pool=dsp"),audio,reset,rs,rs,rs,ps,ps,ps,wait,wait,wait,
                "INFO larp_gpu::cardmem: card memory summary pc_ram_free_mb=1265","INFO larp_gpu::cardmem: card memory summary pc_ram_free_mb=2075");
            VerifyLog(a.Contains("1% Low=20.12 FPS")&&a.Contains("0.1% Low=13.46 FPS")&&a.Contains("1265 MiB")&&
                a.Contains("APU | jobs=804")&&a.Contains("DSP | jobs=402")&&a.Contains("queue_ge_5ms=6")&&
                a.Contains("dlss_timer_resets=1")&&a.Contains("present_ge_100ms=3")&&a.Contains("pso_sum_gt_interval=3")&&
                a.Contains("reflex_half_interval=3")&&a.Contains("FSR")&&!a.Contains("Hidden"),"rolling lows, audio aggregate and independent wait counts");
        }
        VerifyLog(PerformanceSample(true,"INFO user: "+audio,audio.Replace("=3 work","=999 work"),audio+" owner=Hidden",
            low.Replace("=2400","=099"),low.Replace("20123","13455"),low.Replace("59999321","60000001"),"INFO user: "+low).Length==0,"invalid counters omitted");
        VerifyLog(!PerformanceSample(true,rs,rs,ps,ps,wait,wait).Contains("Checks to try"),"avoid incidental timing tips");
        const string stage="INFO larp_gpu::pipeline::make: pipelines: startup summary gate_ms=9401 active_ms=6401 finished=102 loaded=43 compiled=50 skipped=9 shader_hits=71 shader_misses=2 translation_ms=2053 driver_ms=3301";
        const string submit="INFO larp_gpu::list::thin: deferred lists: submission time on the calling thread total_us=42000 inline_us=20000 sleep_us=11000 timeouts=1 lists=51";
        var details=new RuntimeWindow();
        details.ObserveDetails("INFO larp_gpu::reflex: Reflex: through Streamline; the update thread sleeps before each game tick as it says mode=On optimize_markers=false",false);
        details.Observe("INFO larp_hle::modules::apu::workers::producer: audio: short title sleeps on a recent queue producer producer=ThreadId(321) window_ms=5900 calls=78 late_ge_1ms=12 elapsed_ge_block=2 worst_excess_us=6300 requested_ms=1 site=+0x123a");
        details.ObserveDetails(stage+" path=Hidden",false);
        details.ObserveDetails(submit.Replace("42000","76000"),false);
        details.ObserveDetails(submit+" owner=Hidden",true);
        details.ObserveDetails(submit.Replace("42000","74000")+" total_us=1",true);
        details.ObserveDetails(submit.Replace("42000","35000"),true);
        var parsed=new StringBuilder();details.Append(parsed,false);
        VerifyLog(parsed.ToString().Contains("mode=On | optimize_markers=false")&&parsed.ToString().Contains("worst_excess_us=6300")&&
            !parsed.ToString().Contains("ThreadId")&&!parsed.ToString().Contains("0x123a"),"no producer thread identity or site in diagnostic export");
        VerifyLog(parsed.ToString().Contains("gate_ms=9401")&&parsed.ToString().Contains("total_us=42000")&&
            !parsed.ToString().Contains("Hidden"),"disjoint startup and slow submission samples");
        const string hitch="WARN larp_gpu::host: hitch: frame interval exceeded threshold dt_ms=100.0 ";
        const string gpu=hitch+"gpu_wait_ms=50 thin_wait_ms=0 frame_wait_ms=0 pso_wait_ms=0 user=Hidden";
        const string pso=hitch+"gpu_wait_ms=0 thin_wait_ms=0 frame_wait_ms=0 pso_wait_ms=65";
        const string thin=hitch+"gpu_wait_ms=2 thin_wait_ms=60 frame_wait_ms=0 pso_wait_ms=1";
        string report=PerformanceSample(true,gpu,gpu,pso,thin,gpu);
        const string over="INFO larp_gpu::cardmem: card memory summary card_mb=8694 budget_mb=7289";
        VerifyLog(PerformanceSample(true,gpu,gpu,gpu,over).Contains("VRAM also exceeded budget")&&
            PerformanceSample(false,gpu,gpu,gpu,over).Contains("先关闭帧生成")&&
            !PerformanceSample(true,pso,pso,pso,over).Contains("VRAM also exceeded budget"),"GPU waits plus budget pressure");
        const string mark=" INFO larp_hle::modules::gameinput: Biggoose: user marker";
        const string stamped="2026-12-16T11:51:51.125Z"+mark;
        const string sample="frames=120 span_ms=1999.9 fps=60.0 p99_ms=19.0 worst_ms=55.0 over50=1 over100=0 fg=GooseFG fg_mult=2 gpu_pct=68 vram_used_mib=6060 vram_target_mib=6224 vram_budget_mib=-1";
        string capture=stamped.Replace("user marker","frame snapshot v1 ")+sample;
        VerifyLog(PerformanceSample(true,stamped,capture).Contains(sample)&&
            PerformanceSample(false,stamped,capture).Contains("标记前真实帧")&&
            !PerformanceSample(true,capture).Contains(sample),"snapshot requires marker and localizes");
        foreach(var bad in new[]{capture+" Hidden",capture.Replace("GooseFG","Hidden"),capture.Replace("frames=120","frames=121"),
            capture.Replace("over100=0","over100=2"),capture.Replace("51.125Z","53.125Z"),capture.Replace("gameinput","title")})
            VerifyLog(!PerformanceSample(true,stamped,bad).Contains("Real frames before marker"),"reject unrelated snapshot");
        var note=PerformanceSample(true,"2026-12-16T11:51:49.125Z "+gpu,"2026-12-16T11:51:51.125Z"+mark,
            "2026-12-16T11:51:52.125Z"+mark+" Hidden");
        VerifyLog(note.Contains("11:51:51.125Z")&&note.Contains("5 s before marker | dt_ms=100 | gpu_wait_ms=50")&&
            !note.Contains("Hidden")&&!PerformanceSample(false,"2026-12-16T11:51:51.125Z"+mark+" Hidden").Contains("Ctrl+F12"),"bounded user marker evidence");
        var pendingWindow=new RuntimeWindow();
        const string making="WARN larp_gpu::pipeline::make: pipelines: still pending state=\"making\" key=07b75ef64201ec38ae82fee6daee75e9 shaders=[compute 20b78ee12ecdb57d]";
        pendingWindow.ObserveStartupBlock("cut\n"+making+"\n"+making+"\n"+making.Replace("20b78ee12ecdb57d","1111111111111111")+" Hidden\ncut");
        pendingWindow.ObserveDetails(making.Replace("making","queued").Replace("20b78ee12ecdb57d","2222222222222222"),true);
        var pendingReport=new StringBuilder();
        pendingWindow.Append(pendingReport,true);
        var ids=pendingReport.ToString();
        VerifyLog(ids.Contains("20b78ee12ecdb57d")&&ids.IndexOf("20b78ee12ecdb57d",StringComparison.Ordinal)==ids.LastIndexOf("20b78ee12ecdb57d",StringComparison.Ordinal)&&
            !ids.Contains("1111111111111111")&&!ids.Contains("2222222222222222")&&!ids.Contains("Hidden")&&!ids.Contains("07b75ef6"),"pending compute IDs only, no duplicate or raw key");
        var pack=new RuntimeWindow();
        pack.ObserveDetails("INFO larp_gpu::pipeline::blobs: pipelines: startup cache reuse packed_reads=2 packed_writes=1 packed_failures=0 user=Hidden",false);
        var packedOutput=new StringBuilder();pack.Append(packedOutput,true);
        VerifyLog(packedOutput.ToString().Contains("packed_reads=2")&&!packedOutput.ToString().Contains("Hidden"),"packed cache counters only");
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
        const string mesh="WARN larp_gpu::list: indirect execution: dropped (said once per signature) stride=12 args=[[10, 0, 12, 34]] max=1 address=Hidden";
        var visual=new RuntimeWindow(new DateTimeOffset(2026,1,1,0,1,0,TimeSpan.Zero).ToUnixTimeMilliseconds());
        visual.Observe(stamp+draws);
        visual.Observe(stamp+mesh);
        visual.Observe("2026-01-01T00:00:38.123456Z  "+mesh);
        visual.Observe("2026-01-01T00:01:01.123456Z  "+mesh);
        var detail=new StringBuilder();
        visual.Append(detail,true);
        VerifyLog(detail.ToString().Contains("indirect=0/1")&&detail.ToString().Contains("last_utc=2026-01-01T00:00:38.123Z")&&
            !detail.ToString().Contains("Hidden")&&PerformanceSample(false,mesh).Contains("网格调度被跳过")&&
            !PerformanceSample(true,"INFO user: "+mesh,mesh.Replace("[[10,","[[2,"),mesh.Replace("]] max", "], [10, 0, 0, 0]] max")).Contains("mesh dispatch"),
            "single mesh warning independent of rounded samples, UTC bounds and user data");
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
    static void CheckRefreshState(Launcher launcher){
        string saved=Environment.GetEnvironmentVariable("LARP_GAME_DIR");
        try{
            Environment.SetEnvironmentVariable("LARP_GAME_DIR",null);
            Func<bool> confirmed=()=>{
                var state=launcher.State();
                return (bool)state.GetType().GetProperty("confirmed").GetValue(state,null);
            };
            string original="[paths]\ngame_dir=\""+Root+"\"\n";
            File.WriteAllText(ConfigPath,original,new UTF8Encoding(true));
            launcher.approvedDirectory=launcher.SetupKey();
            VerifyLog(confirmed(),"quoted setup folder with BOM");
            File.WriteAllText(ConfigPath,"[paths]\ngame_dir=\n");
            VerifyLog(!confirmed(),"refresh detects changed folder");
            Environment.SetEnvironmentVariable("LARP_GAME_DIR",Root);
            VerifyLog(confirmed(),"refresh respects environment override");
            File.Delete(ConfigPath);
            VerifyLog(!confirmed(),"missing INI invalidates approval");
        }finally{
            launcher.approvedDirectory=null;
            Environment.SetEnvironmentVariable("LARP_GAME_DIR",saved);
        }
    }
    internal static void RunLogChecks() {
        CheckInputTiming();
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
        foreach(string rate in new[]{"default","off","2x","3x","4x","5x","6x"}){
            string profile="[frame]\ngenerator=goosefg\ngeneration="+rate+"\n";
            string expectedRate=rate=="default"||rate=="off"?"off":"2x";
            VerifyLog(GraphicsValues(profile)["frame.generation"]==expectedRate&&Values(profile)["frame.generation"]==rate,
                "effective GooseFG rate and unchanged diagnostics for "+rate);
            VerifyLog(GraphicsValues(profile+"[display]\nupscaler=off\n")["frame.generation"]=="off","GooseFG with TAAU");
            VerifyLog(GraphicsValues(profile.Replace("goosefg","mvfg"))["frame.generation"]==rate,"preserve MVFG rate");
        }
        VerifyLog(FormatSystemCommit(true,3211264,8388608,4096).EndsWith(
            "used 12.25 GiB | limit 32.00 GiB | headroom 19.75 GiB",StringComparison.Ordinal),"commit pages to GiB");
        VerifyLog(FormatSystemCommit(false,196608,196608,65536).EndsWith(
            "已提交 12.00 GiB | 上限 12.00 GiB | 余量 0.00 GiB",StringComparison.Ordinal),"commit at limit");
        VerifyLog(FormatSystemCommit(true,0,0,0).EndsWith("unavailable",StringComparison.Ordinal)&&
            FormatSystemCommit(false,2,1,4096).EndsWith("无法读取",StringComparison.Ordinal)&&
            FormatSystemCommit(true,1,2,0).EndsWith("unavailable",StringComparison.Ordinal),"missing or inconsistent commit data");
        using(var launcher=new Launcher()){
            string empty=launcher.BuildRuntimeLog(true);
            VerifyLog(empty.Contains("Biggoose 2.5.2")&&empty.Contains("GPU (DXGI)")&&empty.Contains("No last.log yet.")&&empty.Contains("None recorded."),"missing log");
            VerifyLog(empty.Contains("System commit at export (crash-time usage unknown) | used ")&&
                empty.Contains(" GiB | limit ")&&empty.Contains(" GiB | headroom "),"live system commit in English report");
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
            CheckRefreshState(launcher);
            File.WriteAllText(ConfigPath,"[display]\nupscaler=fsr\n[frame]\ngenerator=goosefg\n");
            VerifyLog(LaunchCommand().EnvironmentVariables["LARP_FRAME_GENERATION"]=="off","missing GooseFG rate stays off");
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
                " LARP_FRAME_GENERATOR=goosefg\n LARP_FRAME_GENERATION=2x\n LARP_RESOLUTION=2560x1440\n"+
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
                InputSample+"\n"+InputSample+" key=HiddenKey\n"+InputSample+" ERROR HiddenTiming\n"+
                "larp: host GPU failure: selected hardware adapter HiddenDredLabel; device removed: HiddenReason\n"+
                "INFO larp_gpu::host: 30.0 fps, 33.3 ms/frame, 1 draws/frame; dropped 0 without a host pipeline (85741 being made)\n"+
                "WARN larp_gpu::host: hitch: frame interval dt_ms=120.1\n"+
                "INFO larp_gpu::pipeline: startup queue drained\nERROR DXGI_ERROR_DEVICE_REMOVED 0x887A0005\n";
            File.WriteAllText(path,start+tail);
            VerifyLog(!new LiveTail().Poll(path,null,new string[0],"").rows.Any(row=>row.text.Contains("input timing:")),
                "periodic input telemetry stays out of live rows");
            using(var writer=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){
                string shared=launcher.BuildRuntimeLog(true);
                VerifyLog(shared.Contains("to_pickup_ms=16.0/38.1")&&shared.Contains("superseded=2")&&!shared.Contains("gameinput::stats: input timing:"),
                    "export contains only the validated input summary");
                VerifyLog(!shared.Contains("Hidden")&&!shared.Contains("192.168.")&&!shared.Contains("old-check")&&!shared.Contains("issue-1!")&&!shared.Contains("jwt ey"),"privacy and bounds");
                foreach(string expected in new[]{"Runtime Biggoose-2.0-vodka-0.7.3","Example GPU","display.upscaler=dlss","display.resolution=1920x1080",
                    "LARP_FRAME_GENERATOR=goosefg","LARP_FRAME_GENERATION=2x","Resolution mismatch | saved 1920x1080 | logged launch 2560x1440",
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
            launcher.CheckPrevious(path);
            launcher.CheckRunAssociation(path);
            launcher.CheckCrashAndCache(path);
            CheckFeedbackZip();
            Console.WriteLine("PASS: isolated runtime log checks, stress report {0} UTF-8 bytes",bytes);
        }
    }
}
internal static class RunLogTest {
    [STAThread] static void Main(){Application.EnableVisualStyles();Launcher.RunLogChecks();}
}
