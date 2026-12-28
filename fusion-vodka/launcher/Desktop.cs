using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Compression;
using Drawing=System.Drawing;
using Imaging=System.Drawing.Imaging;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed partial class Launcher {
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int msg,IntPtr wParam,IntPtr lParam);
    readonly Transfers transfer=new Transfers(Root);
    bool searching,copying;
    static readonly Dictionary<string,string> Links=new Dictionary<string,string>{
        {"releases",UpdateFeed.Page},
        {"nrSource","https://github.com/ShyVortex/dlss-unlocked/releases/tag/NR-v0.10.11"},
        {"viseSource","https://github.com/letilav0/VISE/releases/tag/v0.9.5"},
        {"coopSource","https://github.com/Galacticlink/Friendzone/releases/tag/v1.3.6"},
        {"lifeSource","https://github.com/LivingPrism/LivingVice/releases/tag/v8.0.0"},
        {"pocketSource","https://github.com/tv7/DeepPockets/releases/tag/v1.7.0"},
        {"housingSource","https://github.com/pictoe/vice-living"},
        {"creatorSource","https://github.com/pictoe/character-creator"},
        {"viceSource","https://github.com/0x000NULL/vicehook/releases/tag/v0.31.0"},
        {"radioSource","https://github.com/c4k3ss/GTA-VI-Spotify-Radio/releases/tag/v0.3.3"},
        {"bilibili","https://space.bilibili.com/696998029"},
        {"douyin","https://www.douyin.com/user/MS4wLjABAAAATO5Wju92pT87ItOwPL5Hs1a9SkYasJk5gDbdOpp6YgdnMTQSV_jOE2AP7qY0OZeJ"},{"baidu","https://pan.baidu.com/s/1ObcBJAJQarkWYhfxdBkrtA?pwd=ng69"},{"quark","https://pan.quark.cn/s/166b2928069d"}
    };
    // Only retain short, scrubbed events from this instance. A failed check can be
    // newer than last.log, e.g. when no game process could be started.
    readonly Queue<string> recentIssues=new Queue<string>();
    string recentCheck;
    static readonly Regex PrivateField=new Regex(
        @"(?i)(?:[a-z]:[\\/]|\\|(?:^|[\s""'=(\[])/|(?:^|\s)\.{1,2}/|%[a-z_0-9]+%|%(?:2f|5c|3a)|"+
        @"[a-z][a-z0-9+.-]{0,15}://|www\.|[^\s=,;""']{1,96}@|(?:\d{1,3}\.){3}\d{1,3}(?::\d+)?\b|"+
        @"(?:^|[\s=,\[])(?:(?:[a-f0-9]{1,4}:){7}[a-f0-9]{1,4}|[a-f0-9:]{0,32}::[a-f0-9:]+)|"+
        @"\b(?:bearer|basic\s+[A-Za-z0-9+/]{12}|authorization|cookie|credentials?|password|passwd|pwd|auth|"+
        @"(?:[a-z0-9_-]+_)?(?:path|dir|folder|url|login|profile|code_verifier|key|sig)(?=\s*[""']?\s*[:=])|"+
        @"user(?:name|_name|id)?|account|email|machine(?:name)?|computer(?:name)?|device_id|session(?:id)?|"+
        @"[a-z0-9_-]{0,32}(?:token|secret|api[-_]?key|access[-_]?key|private[-_]?key)|signature(?=\s*[:=]))\b|"+
        @"用户名|密码|密钥|令牌|账号|[a-z0-9_+-]{32,}|[a-z0-9_-]{10,}\.[a-z0-9_-]{10,}\.)",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(25));
    static readonly Regex RunAnsi=new Regex(@"\x1b\[[0-?]*[ -/]*[@-~]|[\x00-\x1f\x7f\u2028\u2029\u202a-\u202e\u2066-\u2069]");
    static readonly Regex LocalIdentity=new Regex(@"(?<![a-zA-Z0-9])(?:"+Regex.Escape(Environment.UserName)+"|"+
        Regex.Escape(Environment.MachineName)+@")(?![a-zA-Z0-9])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static string ShareLine(string line) {
        if(String.IsNullOrEmpty(line))return "";
        // Never export the suffix of a path or credential, even when it has spaces.
        if(line.Length>2048)return "[long line omitted]";
        line=RunAnsi.Replace(line," ").Trim();
        try {
            var field=PrivateField.Match(line);
            int cut=field.Success?field.Index:line.Length;
            var identity=LocalIdentity.Match(line);
            if(identity.Success)cut=Math.Min(cut,identity.Index);
            if(cut<line.Length) {
                // WebView2 frequently appends the HRESULT after the profile path.
                var code=Regex.Match(line.Substring(cut),@"\(0x[89a-fA-F][a-fA-F0-9]{7}\)$");
                line=line.Substring(0,cut).TrimEnd()+" [redacted]"+(code.Success?" "+code.Value:"");
            }
            return line.Length>380?line.Substring(0,377)+"...":line;
        } catch(RegexMatchTimeoutException) {return "[redacted]";}
    }
    void RecordIssue(string op,string text) {
        string key=op!=null&&Regex.IsMatch(op,@"^[A-Za-z][A-Za-z0-9_-]{0,31}$")?op:"launcher";
        string entry=DateTime.Now.ToString("HH:mm:ss")+" "+ShareLine(key)+" | "+ShareLine(text);
        lock(recentIssues) {
            if(key=="check")recentCheck=entry;
            else {
                if(recentIssues.Count==12)recentIssues.Dequeue();
                recentIssues.Enqueue(entry);
            }
        }
    }
    // Snapshot only known graphics values, excluding paths, arbitrary INI keys,
    // comments and environment variables inherited from the parent process.
    static string ShareConfig(bool en,Adapter gpu) {
        string unused;
        return ShareConfig(en,gpu,out unused);
    }
    static string ShareConfig(bool en,Adapter gpu,out string resolution) {
        resolution=null;
        try {
            using(var f=new FileStream(ConfigPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                int size=(int)Math.Min(f.Length,64*1024+1);
                if(size>64*1024)return en?"Configuration too large.":"配置文件超出读取上限。";
                string ini=ReadLogBlock(f,0,size);
                var list=new List<string>();
                var saved=Values(ini.TrimStart('\uFEFF'));
                foreach(var item in saved.OrderBy(k=>k.Key,StringComparer.Ordinal)) {
                    string[] allowed;
                    if(Choices.TryGetValue(item.Key,out allowed) && allowed.Contains(item.Value,StringComparer.OrdinalIgnoreCase)){
                        list.Add(item.Key+"="+item.Value);
                        if(item.Key=="display.resolution")resolution=item.Value;
                    }
                }
                if(gpu!=null) {
                    var effective=new Dictionary<string,string>(saved,saved.Comparer);
                    if(gpu.ResolveGraphics(effective)) {
                        list.Add(en?"Temporary GPU overrides (INI unchanged)":"当前显卡临时替代项（未写入配置）");
                        foreach(var key in new[]{"display.upscaler","display.mode","frame.generator","frame.generation"}) {
                            string before,after;
                            if(effective.TryGetValue(key,out after)&&(!saved.TryGetValue(key,out before)||before!=after))
                                list.Add(key+"="+after);
                        }
                    }
                }
                if(list.Count!=0)return String.Join(Environment.NewLine,list);
            }
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
        return en?"Configuration unavailable.":"暂无可读取的画面配置。";
    }
    static string ReadLogBlock(FileStream file,long offset,int length) {
        file.Position=offset;
        byte[] block=new byte[length];
        int used=0,n;
        while(used<length&&(n=file.Read(block,used,length-used))>0)used+=n;
        return Encoding.UTF8.GetString(block,0,used);
    }
    static void RunSection(StringBuilder output,string name,IEnumerable<string> lines,bool en) {
        output.AppendLine().AppendLine("["+name+"]");
        bool any=false;
        foreach(string line in lines){output.AppendLine(line);any=true;}
        if(!any)output.AppendLine(en?"None recorded.":"暂无记录。");
    }
    static readonly Regex RunOption=new Regex(
        @"^LARP_(?:D3D12_DRED=(?:1|hw)|FG_PAUSE_SPEED=(?:0|10))$|"+
        @"^LARP_(?:PINGPONG_EXCHANGE|PROMOTE_BINDINGS|LIGHTING_SPLIT|P11_SPLIT)=[01]$|"+
        @"^(?:LARP_(?:FRAME_GENERATION|FRAME_GENERATOR|UPSCALER|UPSCALER_SCALE|RESOLUTION|FRAME_RATE|TEXTURE_DETAIL|REFLEX|"+
        @"LAZY_PIPELINES|LAZY_DRAWN_REPLAY|PIPELINE_WORKERS|SUBRENDER_WORKERS|MVFG_GHOST|PRELOAD|WARM_SIBLINGS|CUT_PSO_PRELOAD|FSR_VERSION)|"+
        @"FUSION_STREAM_BUDGET_PERCENT|BIGGOOSE_LANGUAGE)=(?:[0-9.]{1,5}(?:x[0-9]{0,5})?|[12] level[s]? down|zh-CN|en|on|off|auto|default|full|dlss|fsr|mvfg|goosefg|xess|boost)$");
    static readonly Regex RunStart=new Regex(@"(?i)^(?:build\s+|resolution\s+|console\s+)|selected hardware adapter|host device:|frame generation (?:by|off)|recording threads:|upscaler versions|Biggoose trainer:");
    static readonly Regex RunError=new Regex(@"(?i)\b(?:warn(?:ing)?|error|fatal|panic(?:ked)?|exception|failed|crash(?:ed)?|timeout|device_removed|dxgi_error_\w+)\b|0x8[0-9a-f]{7}\b|错误|失败|崩溃");
    static readonly Regex RunPipeline=new Regex(@"(?i)\bpipelines?\b(?! \()|warm manifest|shader cache|PSO\b");
    static readonly Regex RunFailure=new Regex(@"^larp: (?:windows commit limit reached\b|host GPU failure:)",RegexOptions.IgnoreCase);
    static readonly Regex RunMetric=new Regex(@"(?i)draws/frame|card memory summary|times between presents over|hitch: frame interval|frame generation:|(?:MVFG|GooseFG) sample|FSR:|fps\b|\b(?:shutdown|shutting down|exit(?:ed)?|terminated)\b");
    // The web view only receives counters. Parse the regular five-second
    // summaries without enabling frame traces or sending raw text to the page.
    static readonly Regex FrameBlock=new Regex(@"\b([\d.]+) fps, ([\d.]+) ms/frame.*?([\d.]+) draws/frame");
    static readonly Regex Percentiles=new Regex(@"times between presents over \d+ frames:.*?95th percentile ([\d.]+), 99th ([\d.]+)");
    static double? NumberIn(string line,string pattern){
        var m=Regex.Match(line,pattern);
        double n;
        return m.Success&&Double.TryParse(m.Groups[1].Value,System.Globalization.NumberStyles.AllowDecimalPoint,System.Globalization.CultureInfo.InvariantCulture,out n)&&n>=0&&n<1e10?(double?)n:null;
    }
    static object RunStats(string previous){
        string path=Path.Combine(Root,"logs","last.log");
        try{
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                long size=f.Length;
                var when=File.GetLastWriteTime(path);
                string stamp=when.Ticks+"-"+size;
                if(previous==stamp)return new {unchanged=true};
                long offset=Math.Max(0,size-512*1024);
                var lines=ReadLogBlock(f,offset,(int)(size-offset)).Split('\n');
                var fps=new Queue<double>();
                double? ms=null,p95=null,p99=null,next95=null,next99=null,pending=null,used=null,budget=null,throughput=null;
                int blocks=0,lastBulk=-1;
                for(int i=offset==0?0:1;i<lines.Length;i++){
                    string line=lines[i];
                    if(line.Length==0||line.Length>2048)continue;
                    if(line.Contains("times between presents over ")){
                        var m=Percentiles.Match(line);
                        if(m.Success){next95=NumberIn(m.Groups[1].Value,@"^([\d.]+)$");next99=NumberIn(m.Groups[2].Value,@"^([\d.]+)$");}
                    }else if(line.Contains("draws/frame")&&line.Contains(" fps, ")){
                        var m=FrameBlock.Match(line);
                        if(!m.Success)continue;
                        double? n=NumberIn(m.Groups[1].Value,@"^([\d.]+)$");
                        if(!n.HasValue)continue;
                        fps.Enqueue(n.Value);if(fps.Count>60)fps.Dequeue();
                        ms=NumberIn(m.Groups[2].Value,@"^([\d.]+)$");
                        p95=next95;p99=next99;next95=next99=null;
                        pending=NumberIn(line,@"\((\d+) being made\)");
                        blocks++;
                    }else if(line.Contains("card memory summary")){
                        used=NumberIn(line,@"\bcard_mb=([\d.]+)");
                        budget=NumberIn(line,@"\bbudget_mb=([\d.]+)");
                    }else if(line.Contains("pipelines: bulk throughput")){
                        pending=NumberIn(line,@"\bwaiting=(\d+)");
                        throughput=NumberIn(line,@"\bper_second=([\d.]+)");
                        lastBulk=blocks;
                    }
                }
                if(lastBulk<0||blocks-lastBulk>4||pending==0)throughput=null;
                return new { stamp=stamp,when=when.ToString("yyyy-MM-dd HH:mm:ss"),fps=fps.ToArray(),
                    ms=ms,p95=p95,p99=p99,pending=pending,used=used,budget=budget,throughput=throughput };
            }
        }catch(FileNotFoundException){return new {empty=true};}
         catch(DirectoryNotFoundException){return new {empty=true};}
         catch(IOException){return new {unavailable=true};}
         catch(UnauthorizedAccessException){return new {unavailable=true};}
    }
    // Never attribute last.log to a particular exit event. The file can be
    // from an earlier run. Keep only known categories and the last explicit
    // unhandled code, not fault addresses, path names or quoted exceptions.
    sealed class LogSignals {
        static readonly Regex Informational=new Regex(@"^(?:\d{4}-\d{2}-\d{2}T\S+\s+)?(?:INFO|DEBUG|TRACE)\b",RegexOptions.IgnoreCase);
        static readonly Regex Fault=new Regex(@"^(?:larp: )?unhandled exception (0x[0-9a-f]{8}) at ",RegexOptions.IgnoreCase);
        static readonly Regex Device=new Regex(@"\b(?:0x887a00(?:05|06|07|20)|DXGI_ERROR_(?:DEVICE_(?:REMOVED|HUNG|RESET)|DRIVER_INTERNAL_ERROR))\b",RegexOptions.IgnoreCase);
        static readonly Regex CommitLimit=new Regex(@"windows commit limit reached|paging file is too small|\bos error 1455\b|\b0x800705af\b",RegexOptions.IgnoreCase);
        static readonly Regex Resources=new Regex(@"\bos error 1450\b|\b0x800705aa\b",RegexOptions.IgnoreCase);
        string exception;
        bool gpu,commit,resources;
        int refusedPipelines;
        public bool CommitFailed { get { return commit; } }
        public void Observe(string line,bool error) {
            var m=Fault.Match(line);
            if(m.Success)exception=m.Groups[1].Value;
            if(!error||Informational.IsMatch(line))return;
            if(line.Contains("host pipeline: refused")&&line.IndexOf("0x80070057",StringComparison.OrdinalIgnoreCase)>=0)
                refusedPipelines++;
            gpu|=Device.IsMatch(line);
            commit|=CommitLimit.IsMatch(line);
            resources|=Resources.IsMatch(line);
        }
        public void Append(StringBuilder output,bool en) {
            if(!gpu&&!commit&&!resources&&exception==null&&refusedPipelines==0)return;
            output.AppendLine(en?"[Signals in sampled last.log]":"[本次读取的 last.log 片段]");
            if(refusedPipelines>0)output.AppendLine((en?"Pipeline creation refusals in sample":"采样片段中管线创建被拒绝的记录数")+" (0x80070057) | "+refusedPipelines);
            if(exception!=null)output.AppendLine((en?"Last unhandled exception in sample ":"片段中最后一次未处理异常 ")+exception);
            if(gpu)output.AppendLine(en?"Graphics device error. Compare the device reason with the exit code.":"检测到图形设备错误。请对照设备报告与退出码。");
            if(commit)output.AppendLine(en?"Windows commit limit reported. Check page file settings and available disk space.":"检测到 Windows 提交内存不足。请检查页面文件设置和磁盘剩余空间。");
            if(resources)output.AppendLine(en?"Windows reported insufficient resources (1450). Check memory pressure during play.":"Windows 报告系统资源不足（1450）。请检查游玩时的内存压力。");
        }
    }
    // Unlike the export, exit advice must match this exact launch. Read
    // both header and bounded tail from one handle even during log rotation.
    static bool CommitFailure(string path,RunTrace run){
        if(run.exitCode=="0x800705AF"||run.exitCode=="0xC000012D")return true;
        try {
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                long size=f.Length;
                if(!run.Matches(ReadLogBlock(f,0,(int)Math.Min(256,size))))return false;
                long offset=Math.Max(0,size-524288);
                string[] lines=ReadLogBlock(f,offset,(int)(size-offset)).Split('\n');
                var signals=new LogSignals();
                for(int i=offset==0?0:1;i<lines.Length;i++){
                    string line=lines[i];
                    if(line.Length>4096||!Regex.IsMatch(line,@"^(?:\d{4}-\d\d-\d\dT\S+Z\s+)?ERROR\s+larp_gpu::"))continue;
                    signals.Observe(line,true);
                    if(signals.CommitFailed)return true;
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return false;
    }
    static void AddRuntimeLog(StringBuilder output,bool en,string path,RunTrace run,string savedResolution) {
        var signals=new LogSignals();
        var window=new RuntimeWindow(run!=null&&run.exitCode!=null?run.endMs:0);
        var start=new List<string>();
        var errors=new Queue<string>();
        var pipeline=new Queue<string>();
        var tail=new Queue<string>();
        const int headSize=65536,tailSize=524288;
        try {
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                long size=f.Length;
                output.AppendLine().AppendLine("[last.log] "+File.GetLastWriteTimeUtc(path).ToString("u")+" | "+size+" B");
                if(size==0){output.AppendLine(en?"Log is empty.":"日志为空。");return;}
                bool split=size>headSize+tailSize;
                if(split)output.AppendLine(en?"Text from first 64 KiB and last 512 KiB. Pipeline counters also sampled within the first 2 MiB.":
                    "文本取开头 64 KiB 和末尾 512 KiB，另在前 2 MiB 中采集管线计数。");
                // Discard both partial boundary lines before screening any text.
                for(int part=0;part<=(split?1:0);part++) {
                    if(part==1){
                        // Overlap the cut to recover a record spanning either
                        // boundary. Compact summaries are idempotent.
                        int from=headSize-2049;
                        int to=(int)Math.Min(size-tailSize+2049L,2L*1024*1024);
                        window.ObserveStartupBlock(ReadLogBlock(f,from,to-from));
                    }
                    string block=part==1?ReadLogBlock(f,size-tailSize,tailSize):ReadLogBlock(f,0,split?headSize:(int)size);
                    if(part==0){
                        if(run==null){
                            string label=RunTrace.HistoricalLabel(block);
                            output.AppendLine((en?"Historical sample only. No launch tracked in this instance.":"仅为历史样本，当前启动器尚无启动记录。")+
                                (label==null?"":" | run="+label));
                        }
                        else if(!run.Matches(block)){
                            output.AppendLine(en?"No matching log for this launch. Unverified contents omitted.":"此日志无法与本次启动匹配，已忽略未核实的内容。");
                            return;
                        }else output.AppendLine((en?"Matched launch | run=":"已匹配本次启动 | run=")+run.label);
                    }
                    var lines=block.Split('\n');
                    for(int i=part;i<lines.Length-(part==0&&split?1:0);i++) {
                        string line=lines[i].Trim().TrimStart('\uFEFF');
                        if(line.Length==0 || line.Length>2048 || line.Contains("Biggoose timing v1 ") || line.Contains("Biggoose pacing v1 ") || line.Contains("::sendprep:"))continue;
                        if(line.StartsWith("Fusion / Vodka ",StringComparison.Ordinal)) {
                            var version=Regex.Match(line,@"^Fusion / Vodka ([a-zA-Z0-9_.-]{1,48})(?:\s|$)");
                            if(version.Success&&start.Count<44)start.Add("Runtime "+ShareLine(version.Groups[1].Value));
                            continue;
                        }
                        if(line.StartsWith("build ",StringComparison.Ordinal)) {
                            // Preserve the four-part build version, never the file hash.
                            var build=Regex.Match(line,@"^build\s+Series [XS] \d{1,4}(?:\.\d{1,4}){3}\b");
                            if(build.Success&&start.Count<44)start.Add(build.Value);
                            continue;
                        }
                        if(RunOption.IsMatch(line)){
                            if(part==0)window.ObserveResolution(line);
                            window.render.Observe(line);
                            if(start.Count<44)start.Add(line);
                            continue;
                        }
                        if(Regex.IsMatch(line,@"^[A-Z_0-9]+="))continue;
                        // Never copy a malformed timing sample through the free-text error or metric tail.
                        if(line.Contains(InputTimingSource)){if(!split||part==1)window.Observe(line);continue;}
                        if(line.Contains("Biggoose: slow stage")){window.render.Observe(line);continue;}
                        if(line.Contains("Biggoose white probe:")){window.SceneSample(line);continue;}
                        bool error=RunError.IsMatch(line)||RunFailure.IsMatch(line),pso=!line.Contains("draws/frame")&&RunPipeline.IsMatch(line);
                        signals.Observe(line,error);
                        // DRED can include raw addresses and arbitrary resource
                        // labels. Share only the structured crash fields.
                        if(line.Contains("larp: host GPU failure:")||line.Contains("; device removed:")||
                            line.Contains("page fault at GPU address ")||line.Contains("recently freed allocations it lay in:"))continue;
                        if(part==0 && start.Count<44 && RunStart.IsMatch(line))start.Add(ShareLine(line));
                        window.ObserveDetails(line,!split||part==1);
                        if(!split||part==1)window.Observe(line);
                        if(error || pso || RunMetric.IsMatch(line)) {
                            if(error){if(errors.Count==24)errors.Dequeue();errors.Enqueue(line);}
                            if(pso){if(pipeline.Count==24)pipeline.Dequeue();pipeline.Enqueue(line);}
                            if(tail.Count==40)tail.Dequeue();
                            tail.Enqueue(line);
                        }
                    }
                }
            }
        } catch(FileNotFoundException) { output.AppendLine(en?"No last.log yet.":"尚无 last.log。");return; }
        catch(DirectoryNotFoundException) { output.AppendLine(en?"No last.log yet.":"尚无 last.log。");return; }
        catch(IOException) {output.AppendLine(en?"last.log is busy or unreadable.":"last.log 正在使用或无法读取。");return;}
        catch(UnauthorizedAccessException) {output.AppendLine(en?"Cannot read last.log.":"没有权限读取 last.log。");return;}
        signals.Append(output,en);
        window.CompareResolution(output,en,savedResolution);
        window.Append(output,en);
        RunSection(output,en?"Startup":"启动摘要",start,en);
        RunSection(output,en?"Warnings and errors":"警告与错误",errors.Select(ShareLine),en);
        RunSection(output,en?"Pipelines":"管线",pipeline.Select(ShareLine),en);
        RunSection(output,en?"Recent runtime events":"近期运行记录",tail.Select(ShareLine),en);
    }
    string BuildRuntimeLog(bool en) {
        var output=new StringBuilder();
        var assembly=typeof(Launcher).Assembly;
        output.AppendLine("Biggoose "+assembly.GetName().Version.ToString(3)+" | "+DateTime.UtcNow.ToString("u")+
            " | build="+FileVersionInfo.GetVersionInfo(assembly.Location).FileVersion);
        output.AppendLine(en?"Local diagnostic summary. Review before sharing. The latest game log may predate this launcher session.":
            "本地诊断摘要，分享前请先检查。最近的游戏日志可能早于本次启动器会话。");
        output.AppendLine(ShareLine(systemInfo.os)+" | "+ShareLine(systemInfo.cpu)+" | CPU threads "+Environment.ProcessorCount+" | RAM "+systemInfo.ram+" GiB");
        output.AppendLine("GPU (DXGI) | "+(adapter==null?"-":ShareLine(adapter.name)+" | "+adapter.gib+" GiB"));
        string driver=adapter==null?null:adapter.DriverAtExport();
        if(driver!=null)output.AppendLine((en?"Windows display driver at export | ":"导出时 Windows 显示驱动版本 | ")+driver);
        output.AppendLine(SystemCommitSnapshot(en));
        RunTrace run;
        lock(recentIssues) {
            run=latestRun==null?null:latestRun.Snapshot();
            if(run!=null)output.AppendLine((en?"Latest launch attempt | run=":"最近启动尝试 | run=")+run.label);
            RunSection(output,en?"Latest check in this session":"本次会话最近核验",recentCheck==null?new string[0]:new[]{recentCheck},en);
            RunSection(output,en?"Launcher events (local time)":"启动器记录（本地时间）",recentIssues,en);
        }
        string savedResolution;
        RunSection(output,en?"Saved graphics settings":"已保存的画面设置",new[]{ShareConfig(en,adapter,out savedResolution)},en);
        if(run!=null&&run.exitCode!=null){
            output.AppendLine((en?"Process exit | run=":"进程退出 | run=")+run.label+" | "+run.exitCode);
            var crash=new CrashEvidence();
            crash.Read(Path.Combine(Root,"data","7952987A","crashes.log"),run);
            crash.Append(output,en,run);
        }
        AddRuntimeLog(output,en,Path.Combine(Root,"logs","last.log"),run,savedResolution);
        AddPreviousLog(output,en,run);
        return output.ToString();
    }
    bool ExportRuntimeLog(bool en) {
        using(var dialog=new SaveFileDialog {
            Title=en?"Save runtime log":"导出运行日志",Filter=en?"Text file (*.txt)|*.txt":"文本文件 (*.txt)|*.txt",
            FileName="Biggoose-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt",DefaultExt="txt",
            AddExtension=true,OverwritePrompt=true,RestoreDirectory=true
        }) {
            if(dialog.ShowDialog(this)!=DialogResult.OK)return false;
            SaveRuntimeLog(dialog.FileName,en);
            return true;
        }
    }
    void SaveRuntimeLog(string path,bool en){
        if(!String.Equals(Path.GetExtension(path),".txt",StringComparison.OrdinalIgnoreCase))
            throw new IOException(en?"Choose a .txt file.":"请选择 .txt 文本文件。");
        File.WriteAllText(path,BuildRuntimeLog(en),new UTF8Encoding(true));
    }
    // Screenshot feedback is a separate, local-only action. No filename, image
    // bytes, clipboard content or path is ever exchanged with the WebView.
    static bool LocalFeedbackFile(string path) {
        if(!Path.IsPathRooted(path)||path.StartsWith(@"\\")||path.IndexOf(':',2)>=0)return false;
        var drive=new DriveInfo(Path.GetPathRoot(path));
        return (drive.DriveType==DriveType.Fixed||drive.DriveType==DriveType.Removable)&&
            (!File.Exists(path)||(File.GetAttributes(path)&(FileAttributes.Offline|FileAttributes.ReparsePoint))==0);
    }
    static bool FeedbackSize(int width,int height) {
        return width>0&&height>0&&width<=8192&&height<=8192&&(long)width*height<=16777216;
    }
    static Drawing.Bitmap FeedbackImage(Stream source) {
        if(source.Length<8||source.Length>24*1024*1024)throw new InvalidDataException();
        var header=new byte[8];
        if(source.Read(header,0,header.Length)!=header.Length)throw new InvalidDataException();
        bool png=header.SequenceEqual(new byte[]{137,80,78,71,13,10,26,10});
        if(!png&&!(header[0]==255&&header[1]==216&&header[2]==255))throw new InvalidDataException();
        source.Position=0;
        using(var image=Drawing.Image.FromStream(source,false,false)) {
            if(image.RawFormat.Guid!=(png?Imaging.ImageFormat.Png:Imaging.ImageFormat.Jpeg).Guid||
               !FeedbackSize(image.Width,image.Height))throw new InvalidDataException();
            // Render into a fresh opaque bitmap. Re-encoding the source image
            // directly could retain EXIF, thumbnails, profiles or hidden RGB.
            double scale=Math.Min(1.0,2560.0/Math.Max(image.Width,image.Height));
            int w=Math.Max(1,(int)Math.Round(image.Width*scale)),h=Math.Max(1,(int)Math.Round(image.Height*scale));
            var clean=new Drawing.Bitmap(w,h,Imaging.PixelFormat.Format24bppRgb);
            try {
                using(var g=Drawing.Graphics.FromImage(clean)) {
                    g.Clear(Drawing.Color.Black);
                    g.InterpolationMode=Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(image,new Drawing.Rectangle(0,0,w,h),0,0,image.Width,image.Height,Drawing.GraphicsUnit.Pixel);
                }
                return clean;
            } catch { clean.Dispose();throw; }
        }
    }
    static void SaveFeedbackZip(string path,string report,Drawing.Bitmap clean) {
        if(!String.Equals(Path.GetExtension(path),".zip",StringComparison.OrdinalIgnoreCase)||!LocalFeedbackFile(path))
            throw new IOException();
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        bool created=false;
        try {
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                created=true;
                using(var zip=new ZipArchive(file,ZipArchiveMode.Create)) {
                    using(var text=new StreamWriter(zip.CreateEntry("runtime.txt").Open(),new UTF8Encoding(true)))
                        text.Write(report);
                    using(var png=new MemoryStream()){
                        clean.Save(png,Imaging.ImageFormat.Png);
                        png.Position=0;
                        using(var output=zip.CreateEntry("screenshot.png",CompressionLevel.NoCompression).Open())png.CopyTo(output);
                    }
                }
            }
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        } finally { if(created&&File.Exists(temp))File.Delete(temp); }
    }
    bool ReviewFeedback(bool en,Drawing.Bitmap clean,string report) {
        var area=Screen.FromControl(this).WorkingArea;
        using(var review=new Form {
            Text=en?"Review feedback ZIP":"预览反馈包",StartPosition=FormStartPosition.CenterParent,
            ShowInTaskbar=false,ShowIcon=false,MinimizeBox=false,MaximizeBox=false,
            BackColor=Drawing.Color.FromArgb(20,25,38),ForeColor=Drawing.Color.White,
            ClientSize=new Drawing.Size(Math.Min(800,area.Width-64),Math.Min(590,area.Height-90)),
            MinimumSize=new Drawing.Size(360,330),Font=Font
        }) {
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(14)};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var notice=new Label {AutoSize=true,Dock=DockStyle.Fill,Padding=new Padding(0,0,0,8),
                Text=en?"Check the image for names, paths and messages. The ZIP contains only this image and the redacted log. Nothing is uploaded.":
                        "请检查截图中的昵称、路径和聊天记录。ZIP 只包含此图和脱敏日志，仅保存在本地。"};
            var tabs=new TabControl {Dock=DockStyle.Fill,ForeColor=Drawing.SystemColors.ControlText};
            var picture=new TabPage(en?"Screenshot · click to zoom":"截图 · 点击缩放"){BackColor=Drawing.Color.Black,AutoScroll=true};
            var image=new PictureBox {Image=clean,SizeMode=PictureBoxSizeMode.Zoom,Dock=DockStyle.Fill,Cursor=Cursors.Hand};
            image.Click+=(sender,args)=>{
                bool zoom=image.Dock==DockStyle.Fill;
                picture.AutoScrollPosition=Drawing.Point.Empty;
                image.Dock=zoom?DockStyle.None:DockStyle.Fill;
                if(zoom){image.Location=Drawing.Point.Empty;image.Size=clean.Size;}
            };
            picture.Controls.Add(image);
            var log=new TabPage(en?"Redacted log":"脱敏日志");
            log.Controls.Add(new TextBox {Multiline=true,ReadOnly=true,MaxLength=0,WordWrap=true,ScrollBars=ScrollBars.Vertical,
                Dock=DockStyle.Fill,BackColor=review.BackColor,ForeColor=review.ForeColor,Text=report});
            tabs.TabPages.Add(picture);tabs.TabPages.Add(log);
            var actions=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,
                AutoSize=true,Padding=new Padding(0,8,0,0)};
            var save=new Button {Text=en?"Save ZIP…":"保存 ZIP…",DialogResult=DialogResult.OK,AutoSize=true,
                Padding=new Padding(12,5,12,5),FlatStyle=FlatStyle.Flat,ForeColor=review.BackColor,BackColor=Drawing.Color.LightSkyBlue};
            var cancel=new Button {Text=en?"Cancel":"取消",DialogResult=DialogResult.Cancel,AutoSize=true,
                Padding=save.Padding,FlatStyle=FlatStyle.Flat,ForeColor=review.ForeColor};
            actions.Controls.Add(save);actions.Controls.Add(cancel);
            review.CancelButton=cancel;
            layout.Controls.Add(notice,0,0);layout.Controls.Add(tabs,0,1);layout.Controls.Add(actions,0,2);
            review.Controls.Add(layout);
            return review.ShowDialog(this)==DialogResult.OK;
        }
    }
    bool ExportFeedback(bool en) {
        Drawing.Bitmap clean;
        try {
            using(var pick=new OpenFileDialog {Title=en?"Select one screenshot to preview":"选择一张截图进行预览",
                Filter="PNG / JPEG (*.png, *.jpg, *.jpeg)|*.png;*.jpg;*.jpeg",
                CheckFileExists=true,RestoreDirectory=true,Multiselect=false}) {
                if(pick.ShowDialog(this)!=DialogResult.OK)return false;
                if(!LocalFeedbackFile(pick.FileName))throw new InvalidDataException();
                using(var file=new FileStream(pick.FileName,FileMode.Open,FileAccess.Read,FileShare.Read))
                    clean=FeedbackImage(file);
            }
        } catch(Exception) {
            throw new IOException(en?"Choose a local PNG or JPEG up to 24 MiB and 16 megapixels.":
                "请选择本地 PNG 或 JPEG 截图，文件不超过 24 MiB，像素不超过 1600 万。");
        }
        using(clean) {
            string report=BuildRuntimeLog(en);
            if(!ReviewFeedback(en,clean,report))return false;
            using(var save=new SaveFileDialog {Title=en?"Save feedback ZIP":"保存反馈包",
                Filter="ZIP (*.zip)|*.zip",DefaultExt="zip",AddExtension=true,OverwritePrompt=true,RestoreDirectory=true,
                FileName="Biggoose-Feedback-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".zip"}) {
                if(save.ShowDialog(this)!=DialogResult.OK)return false;
                try { SaveFeedbackZip(save.FileName,report,clean);return true; }
                catch(Exception) { throw new IOException(en?"Could not save the ZIP. Choose a writable local folder.":
                    "反馈包保存失败，请选择可写入的本地文件夹。"); }
            }
        }
    }
    void BeginDrag(){
        if(Control.MouseButtons!=MouseButtons.Left)return;
        ReleaseCapture();
        SendMessage(Handle,0x00A1,(IntPtr)2,IntPtr.Zero);
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==0x00A3 || (m.Msg==0x0112 && (m.WParam.ToInt64()&0xFFF0)==0xF030))return;
        base.WndProc(ref m);
    }
    static string BindingFile(){
        string path=Environment.GetEnvironmentVariable("LARP_MNK_BINDINGS");
        if(!String.IsNullOrEmpty(path))return Path.GetFullPath(Path.Combine(Root,path));
        string main=Path.Combine(Root,"bindings.ini"),fallback=Path.Combine(Root,"data","larp","bindings.ini");
        return !File.Exists(main)&&File.Exists(fallback)?fallback:main;
    }
    // Match mnk.rs: action names are case-insensitive, single-key actions
    // use their first token, and multiple lines for a button/axis accumulate.
    static readonly StringComparer KeyComparer=StringComparer.OrdinalIgnoreCase;
    static readonly HashSet<string> PrimaryBindings=new HashSet<string>(new[]{
        "Headlights","QuickThrow","SwitchShoulder","Dive","VehicleAim","Horn","Handbrake",
        "AircraftYawLeft","AircraftYawRight","AircraftGear","RightStickMouse"
    },KeyComparer);
    static readonly Dictionary<string,string> BindingNames=BuildBindingNames();
    static Dictionary<string,string> BuildBindingNames(){
        var names=new Dictionary<string,string>(KeyComparer);
        foreach(var key in ("Headlights QuickThrow SwitchShoulder Dive VehicleAim Horn Handbrake AircraftYawLeft AircraftYawRight "+
            "AircraftPitchForward AircraftPitchBack AircraftGear Focus RightStickMouse MoveUp MoveDown MoveLeft MoveRight "+
            "Sprint RT LT A B X Y LB RB LS RS Menu View DpadUp DpadDown DpadLeft DpadRight LookUp LookDown LookLeft LookRight").Split(' '))names.Add(key,key);
        foreach(var key in new[]{"QuickThrow","SwitchShoulder","VehicleAim","RightStickMouse","AircraftYawLeft","AircraftYawRight","AircraftGear"})
            names.Add(Regex.Replace(key,@"([a-z])([A-Z])","$1_$2"),key);
        names.Add("YawLeft","AircraftYawLeft");names.Add("YawRight","AircraftYawRight");names.Add("LandingGear","AircraftGear");
        return names;
    }
    static readonly Regex KeyName=new Regex(@"^(?:[A-Z0-9]|F(?:[1-9]|1[012])|Num(?:pad)?[0-9]|Mouse[1-5]|WheelUp|WheelDown|Space|Tab|Backspace|Enter|(?:L|R)?(?:Ctrl|Alt|Shift)|CapsLock|Esc|Up|Down|Left|Right|Home|End|Delete|Insert|PageUp|PageDown|Semicolon|Equals|Comma|Minus|Period|Slash|Grave|LBracket|Backslash|RBracket|Quote|LMB|RMB|MMB|XButton[12]|LeftMouse|RightMouse|Back|Return|(?:L|R)?Control|(?:L|R)?Menu|(?:Left|Right)_?(?:Shift|Ctrl|Alt)|Caps|Escape|Spacebar|PgUp|PgDn|Arrow_(?:Left|Right|Up|Down)|Ins|Del|Plus|Dot|Tilde|Apostrophe|0x(?:[1-9A-F]|0[1-9A-F]|[1-E][0-9A-F]|F[0-9A-E]))$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static string Template(){return File.ReadAllText(Path.Combine(Ui,"default-bindings.ini"));}
    static void EnsureDefaultBindings(){
        // Without this seed the runtime creates its own layout on first launch.
        // Never edit a player file, including a fallback or explicit override.
        if(!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("LARP_MNK_BINDINGS")))return;
        string path=BindingFile();
        if(File.Exists(path))return;
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(temp,Template(),new UTF8Encoding(false));
            try{File.Move(temp,path);}
            catch(IOException){if(!File.Exists(path))throw;}
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static Dictionary<string,string> KeysOf(string text){
        var result=new Dictionary<string,string>(KeyComparer);
        foreach(string line in text.Split('\n')){
            var m=Setting.Match(line.TrimEnd('\r'));
            string name;
            if(!m.Success||!BindingNames.TryGetValue(m.Groups[2].Value,out name))continue;
            string v=m.Groups[3].Value.Trim(),prior;
            if(v==""||Regex.IsMatch(v,"^(none|off|unbound)$",RegexOptions.IgnoreCase))v="none";
            if(PrimaryBindings.Contains(name))v=v.Split(',')[0].Trim();
            else if(result.TryGetValue(name,out prior)&&prior!="none")v=v=="none"?prior:prior+", "+v;
            result[name]=v;
        }
        return result;
    }
    static void CompleteKeys(Dictionary<string,string> keys,Dictionary<string,string> defaults){
        // A partial custom file unbinds omitted buttons. Only these actions
        // receive implicit keys from the engine when it parses an older file.
        if(keys.Count==0){foreach(var p in defaults)keys.Add(p.Key,p.Value);return;}
        bool pitch=keys.ContainsKey("AircraftPitchForward")||keys.ContainsKey("AircraftPitchBack");
        var fallback=new Dictionary<string,string>(KeyComparer){
            {"Focus","CapsLock"},{"Handbrake","Space"},{"Horn","N"},{"AircraftYawLeft","Q"},{"AircraftYawRight","E"},
            {"AircraftGear","G"},{"RightStickMouse","Alt"},{"Headlights","H"},{"QuickThrow","G"},{"SwitchShoulder","X"},
            {"Dive","Ctrl"},{"VehicleAim","Mouse2"},{"AircraftPitchForward",pitch?"none":"Shift"},{"AircraftPitchBack",pitch?"none":"Ctrl"}
        };
        if(keys.Values.Any(v=>v.Split(',').Any(k=>KeyComparer.Equals(k.Trim(),"N"))))fallback["Horn"]="none";
        foreach(var name in defaults.Keys){
            string v;
            if(!keys.ContainsKey(name))keys[name]=fallback.TryGetValue(name,out v)?v:"none";
        }
    }
    // These are options in bindings.ini, not keyboard tokens. Use the same INI
    // revision and staged replacement as the action map, including its aliases.
    static readonly Dictionary<string,string> PreferenceNames=BuildPreferenceNames();
    static Dictionary<string,string> BuildPreferenceNames(){
        var names=new Dictionary<string,string>(KeyComparer);
        foreach(string name in "Sensitivity AimSensitivity NativeAim InvertY MenuMouse Prompts SprintMode AutoPadLayout KeyboardDriving VehicleAutoCenter NativeActions WheelWeaponSwitch".Split(' '))names.Add(name,name);
        foreach(string name in "AutoPadLayout KeyboardDriving VehicleAutoCenter NativeActions WheelWeaponSwitch".Split(' '))
            names.Add(Regex.Replace(name,@"([a-z])([A-Z])","$1_$2"),name);
        names.Add("MouseSensitivity","AimSensitivity");
        return names;
    }
    static string PreferenceValue(string name,string value,bool writing){
        if(value==null||value.Length>48||value.Contains("\r")||value.Contains("\n"))return null;
        string v=value.Trim().ToLowerInvariant();
        if(name=="Sensitivity"||name=="AimSensitivity"){
            float number;
            var culture=System.Globalization.CultureInfo.InvariantCulture;
            if(!Single.TryParse(v,System.Globalization.NumberStyles.Float,culture,out number)||
               !(number>0)||Single.IsInfinity(number))return null;
            if(writing&&(name=="Sensitivity"?number>5:number<0.00005f||number>0.05f))return null;
            return number.ToString("R",culture);
        }
        if(name=="Prompts"){
            if(v=="auto"||v=="xbox")return v;
            if(v=="keys"||v=="kb"||v=="keyboard"||v=="keycaps")return "keys";
            return v=="playstation"||v=="ps"||v=="dualsense"?"playstation":null;
        }
        if(name=="SprintMode"){
            if(v=="tap"||v=="tapa")return "tap";
            if(v=="hold"||v=="holdls")return "hold";
            return v=="click"||v=="holda"?v:null;
        }
        bool center=name=="VehicleAutoCenter";
        if(center&&(v=="auto"||v=="delay"||v=="pc"))return "auto";
        if(v=="on"||v=="yes"||v=="true"||v=="1"||(center&&v=="stock"))return center?"on":"1";
        if(v=="off"||v=="no"||v=="false"||v=="0"||(center&&v=="never"))return center?"off":"0";
        return null;
    }
    static Dictionary<string,string> PreferencesOf(string text,bool hasActions){
        // With no explicit layout, mnk.rs compares effective actions against its
        // built-in mapping. Do not overwrite this inference on unrelated edits.
        var values=new Dictionary<string,string>(KeyComparer){
            {"Sensitivity",hasActions?"0.045":"0.135"},{"AimSensitivity","0.0015"},
            {"NativeAim","1"},{"InvertY","0"},{"MenuMouse","1"},{"Prompts","auto"},
            {"SprintMode","tap"},{"AutoPadLayout",""},{"KeyboardDriving","1"},
            {"VehicleAutoCenter","auto"},{"NativeActions","1"},{"WheelWeaponSwitch","1"}
        };
        Visit(text,(key,m)=>{
            string name;
            if(PreferenceNames.TryGetValue(m.Groups[2].Value,out name)){
                var v=PreferenceValue(name,m.Groups[3].Value,false);
                if(v!=null)values[name]=v;
            }
            return m.Value;
        });
        return values;
    }
    static object Bindings(){
        string path=BindingFile();
        bool exists=File.Exists(path);
        var bytes=exists?File.ReadAllBytes(path):new byte[0];
        string text=new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');
        string template=Template();
        var defaults=KeysOf(template);
        var keys=KeysOf(text);
        var preferenceDefaults=PreferencesOf(template,true);
        var preferences=exists?PreferencesOf(text,keys.Count>0):preferenceDefaults;
        CompleteKeys(keys,defaults);
        return new {path=path,revision=exists?Fingerprint(bytes):"new",keys=keys,defaults=defaults,preferences=preferences,preferenceDefaults=preferenceDefaults,single=PrimaryBindings.ToArray()};
    }
    static object SaveBindings(Dictionary<string,object> req){
        string path=BindingFile();
        bool english=Read(req,"language")=="en",reset=Read(req,"restore")=="yes";
        var edit=req["changes"] as Dictionary<string,object>;
        bool exists=File.Exists(path);
        var raw=exists?File.ReadAllBytes(path):Encoding.UTF8.GetBytes(Template());
        string changed=english?"Bindings changed outside the launcher. Reload the file.":"键位文件已在外部修改，请重新读取。";
        if(Read(req,"path")!=path||Read(req,"revision")!=(exists?Fingerprint(raw):"new"))throw new IOException(changed);
        if(!Path.GetFileName(path).EndsWith(".ini",StringComparison.OrdinalIgnoreCase))throw new IOException(english?"Only INI files can be edited.":"仅支持编辑 INI 格式的键位文件。");
        string original=new UTF8Encoding(false,true).GetString(raw).TrimStart('\uFEFF');
        var keys=KeysOf(original);
        if(edit==null||(!reset&&edit.Count==0))throw new InvalidDataException("没有修改。");
        var changes=new Dictionary<string,string>(KeyComparer);
        if(reset||(keys.Count==0&&edit.Keys.Any(k=>BindingNames.ContainsKey(k)))){
            foreach(var p in KeysOf(Template()))changes[p.Key]=p.Value;
            changes["AutoPadLayout"]="0";
        }
        foreach(var item in edit){
            string preference;
            if(PreferenceNames.TryGetValue(item.Key,out preference)){
                string normalized=PreferenceValue(preference,item.Value as string,true);
                if(normalized==null)throw new InvalidDataException(english?"Invalid input preference.":"键鼠偏好值无效。");
                changes[preference]=normalized;
                continue;
            }
            var v=(item.Value as string??"").Trim();
            var parts=v.Split(',');
            string name;
            if(!BindingNames.TryGetValue(item.Key,out name)||v.Length>96||v.Contains("\r")||v.Contains("\n")||
                (v!="none"&&(parts.Length>(PrimaryBindings.Contains(name)?1:4)||parts.Any(x=>!KeyName.IsMatch(x.Trim())))))
                throw new InvalidDataException(english?"Check the binding for "+item.Key+".":"请检查 "+item.Key+" 的按键。");
            changes[name]=v;
        }
        // The first explicit pitch edit suppresses both implicit directions in mnk.rs.
        if(!keys.ContainsKey("AircraftPitchForward")&&!keys.ContainsKey("AircraftPitchBack")&&
            (changes.ContainsKey("AircraftPitchForward")||changes.ContainsKey("AircraftPitchBack"))){
            if(!changes.ContainsKey("AircraftPitchForward"))changes["AircraftPitchForward"]="Shift";
            if(!changes.ContainsKey("AircraftPitchBack"))changes["AircraftPitchBack"]="Ctrl";
        }
        var written=new HashSet<string>(KeyComparer);
        string text=Visit(original,(key,m)=>{
            string next,name,label=m.Groups[2].Value;
            if(!PreferenceNames.TryGetValue(label,out name)&&!BindingNames.TryGetValue(label,out name))return m.Value;
            if(!changes.TryGetValue(name,out next))return m.Value;
            return written.Add(name)?m.Groups[1].Value+next+m.Groups[4].Value:m.Groups[4].Value;
        });
        var extra=changes.Where(p=>!written.Contains(p.Key)).Select(p=>p.Key+" = "+p.Value).ToArray();
        if(extra.Length!=0){
            string eol=original.Contains("\r\n")?"\r\n":"\n";
            if(text!=""&&!text.EndsWith("\n"))text+=eol;
            text+=String.Join(eol,extra)+eol;
        }
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(temp,text,new UTF8Encoding(raw.Take(3).SequenceEqual(Encoding.UTF8.GetPreamble())));
            if(exists){
                if(Fingerprint(File.ReadAllBytes(path))!=Fingerprint(raw))throw new IOException(changed);
                File.Replace(temp,path,path+".biggoose.bak");
            }else File.Move(temp,path);
        }finally{if(File.Exists(temp))File.Delete(temp);}
        return Bindings();
    }
    static string ModsDir(){return Path.Combine(Root,"mods");}
    static bool IsPlugin(string file){
        return Regex.IsMatch(file,@"^.+\.(dll|asi)(\.disabled)?$",RegexOptions.IgnoreCase);
    }
    // Only report local file presence here. Do not start the separate co-op runner.
    internal static bool CoopFilesPresent(string root){
        string folder=Path.Combine(root,"launcher-data","Friendzone");
        string app=Path.Combine(folder,"app");
        try{
            if(!File.Exists(Path.Combine(folder,"Friendzone.exe")))return false;
            foreach(string file in new[]{"vodka.exe","friendzone-version.txt","files.txt","runtimes.txt",
                "mods/ViceHookBoot.dll","mods/vicehook/ViceHook.dll","mods/vicehook/Kerosene.asi",
                "SDL3.dll","sdl3-license.txt","D3D12/D3D12Core.dll","D3D12/LICENSE.txt",
                "D3D12/LICENSE-CODE.txt","dlss/nvngx_dlss.dll","dlss/LICENSE.txt"}){
                var info=new FileInfo(Path.Combine(app,file));
                if(!info.Exists||info.Length==0)return false;
            }
            return true;
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    void SyncModLanguage(string language){
        foreach(var group in new[]{"viceLocale","coopLocale"}){
            try{
                if(group=="viceLocale"){
                    var path=Path.Combine(Root,"mods","ViceMenu.asi");
                    if(!File.Exists(path)&&!File.Exists(path+".disabled"))continue;
                }else if(!CoopFilesPresent(Root)||RunningAt(Path.Combine(Root,"launcher-data","Friendzone","app","vodka.exe")))continue;
                new ModKeys(Root,group).SyncLanguage(language);
            }catch(Exception e){RecordIssue("mod-language",group+" "+e.Message);}
        }
    }
    static object ListMods(){
        string local=ModsDir();
        string extra=Environment.GetEnvironmentVariable("LARP_MODS_DIR");
        var dirs=new List<string>();
        if(!String.IsNullOrWhiteSpace(extra))dirs.Add(Path.GetFullPath(Path.Combine(Root,extra)).TrimEnd('\\'));
        if(!dirs.Contains(local,StringComparer.OrdinalIgnoreCase))dirs.Add(local);
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mods=new List<object>();
        foreach(string folder in dirs){
            if(!Directory.Exists(folder))continue;
            foreach(string file in Directory.GetFiles(folder).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)){
                string name=Path.GetFileName(file);
                if(!IsPlugin(name))continue;
                bool enabled=!name.EndsWith(".disabled",StringComparison.OrdinalIgnoreCase);
                string key=enabled?name:Path.GetFileNameWithoutExtension(name);
                bool builtin=String.Equals(Path.GetFileNameWithoutExtension(key),"worldsmith",StringComparison.OrdinalIgnoreCase);
                bool shadowed=enabled&&!builtin&&!seen.Add(key);
                bool conflict=File.Exists(enabled?file+".disabled":Path.Combine(folder,key));
                bool writable=!builtin&&!conflict&&String.Equals(folder,local,StringComparison.OrdinalIgnoreCase);
                mods.Add(new {name=name,path=folder,enabled=enabled,blocked=!writable,
                    status=builtin?"已集成，外部文件将跳过":conflict?"同时存在启用和停用文件":shadowed?"同名文件优先从外部目录加载":enabled?"已启用":"已停用"});
            }
        }
        var pocketDir=Path.Combine(Root,"plugins");
        foreach(string name in new[]{"DeepPockets.asi","DeepPockets.asi.disabled"}){
            if(!File.Exists(Path.Combine(pocketDir,name)))continue;
            bool enabled=name=="DeepPockets.asi";
            bool conflict=File.Exists(Path.Combine(pocketDir,enabled?name+".disabled":"DeepPockets.asi"));
            mods.Add(new {name=name,path=pocketDir,enabled=enabled,blocked=conflict,viaVise=true,
                status=conflict?"同时存在启用和停用文件":enabled?"已启用":"已停用"});
        }
        return new {items=mods,vise=AddonFiles.ViseState(Root),bundled=AddonFiles.PackInstalled(Root),coopFiles=CoopFilesPresent(Root),off=Environment.GetEnvironmentVariable("LARP_NO_MODS")=="1"};
    }
    // worldsmith by worldsmithh reads two distinct hexadecimal Windows F-key codes.
    internal sealed class TrainerKeys {
        public int menu=4,action=3;
        public string revision;
        static int Key(string text,string name){
            var match=Regex.Match(text,"(?m)^"+name+"=([^\r\n]*)");
            int vk;
            return match.Success&&Int32.TryParse(match.Groups[1].Value.Trim(),System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture,out vk)&&vk>=0x70&&vk<=0x7b?vk-0x6f:0;
        }
        static string Set(string text,string name,int key){
            var pattern=new Regex("(?m)^"+name+"=[^\r\n]*");
            var line=name+"="+(0x6f+key).ToString("x");
            if(pattern.IsMatch(text))return pattern.Replace(text,line,1);
            var nl=text.Contains("\r\n")?"\r\n":"\n";
            return text+(text.Length>0&&!text.EndsWith("\n")?nl:"")+line+nl;
        }
        internal static TrainerKeys ReadOrSave(string root,string revision=null,int menu=0,int action=0){
            string dir=Path.Combine(root,"data"),path=Path.Combine(dir,"settings.txt");
            if(Directory.Exists(dir)&&(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException("LINK");
            bool exists=File.Exists(path);
            if(exists&&((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0||new FileInfo(path).Length>4*1024*1024))throw new IOException("FORMAT");
            var bytes=exists?File.ReadAllBytes(path):new byte[0];
            var utf8=new UTF8Encoding(false,true);
            string text=utf8.GetString(bytes),stamp=Fingerprint(bytes);
            if(revision==null){
                var result=new TrainerKeys{revision=stamp};
                int m=Key(text,"key_open"),a=Key(text,"key_act");
                if(m!=0&&a!=0&&m!=a){result.menu=m;result.action=a;}
                return result;
            }
            if(menu<1||menu>12||action<1||action>12||menu==action)throw new InvalidDataException("KEYS");
            if(stamp!=revision)throw new IOException("STALE");
            Directory.CreateDirectory(dir);
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            var next=utf8.GetBytes(Set(Set(text,"key_open",menu),"key_act",action));
            try{
                File.WriteAllBytes(tmp,next);
                if(exists){
                    if(Fingerprint(File.ReadAllBytes(path))!=stamp)throw new IOException("STALE");
                    File.Replace(tmp,path,null);
                }else File.Move(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
            return new TrainerKeys{menu=menu,action=action,revision=Fingerprint(next)};
        }
    }
    internal static int EnsureTrainerCatalogs(string root,bool enabled){
        if(!enabled)return 0;
        string dir=Path.Combine(root,"data");
        Directory.CreateDirectory(dir);
        if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("无法写入链接目录。");
        int added=0;
        foreach(string name in new[]{"Kerosene-LICENSE.txt","vehicles.txt","vehicle-names.txt","ped-models.tsv"}){
            string path=Path.Combine(dir,name);
            if(File.Exists(path))continue;
            string tmp=Path.Combine(dir,Path.GetRandomFileName());
            using(var input=typeof(Launcher).Assembly.GetManifestResourceStream("catalog."+name)){
                if(input==null)throw new IOException("缺少模组资源。");
                var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                try{
                    using(output)input.CopyTo(output);
                    File.Move(tmp,path);
                    if(name!="Kerosene-LICENSE.txt")added++;
                }finally{if(File.Exists(tmp))File.Delete(tmp);}
            }
        }
        return added;
    }
    void ToggleMod(string name,bool viaVise){
        if(preparing||copying||Busy())throw new IOException("请先退出游戏。");
        if(Path.GetFileName(name)!=name||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||!IsPlugin(name)||
           Regex.IsMatch(name,@"^worldsmith\.(dll|asi)(\.disabled)?$",RegexOptions.IgnoreCase))throw new IOException("不可修改此文件。");
        if(addonJob!=null)throw new IOException("请先等待安装完成。");
        if((viaVise||name=="ViceLiving.asi.disabled")&&name.EndsWith(".disabled")&&AddonFiles.ViseState(Root)=="off")throw new IOException("VISE_OFF");
        if(viaVise){
            if(name!="DeepPockets.asi"&&name!="DeepPockets.asi.disabled")throw new IOException("未知插件。");
            try{AddonFiles.ToggleBundle(Root,"DeepPockets",name.EndsWith(".disabled"));}
            catch(IOException e){if(e.Message=="NEED_VISE")throw new IOException("请先安装 VISE 及其 ViceHook 桥接组件。");throw;}
            return;
        }
        if(String.Equals(name,"LivingVice.asi.disabled",StringComparison.OrdinalIgnoreCase)&&!File.Exists(Path.Combine(ModsDir(),"ViceHook.dll")))
            throw new IOException("请先启用 ViceHook.dll。");
        if(String.Equals(name,"ViceHook.dll",StringComparison.OrdinalIgnoreCase)&&(File.Exists(Path.Combine(ModsDir(),"LivingVice.asi"))||
            new[]{"ViceLiving","CharacterCreator"}.Any(n=>File.Exists(Path.Combine(ModsDir(),n+".asi"))&&File.Exists(Path.Combine(ModsDir(),n,".biggoose-bundle")))))
            throw new IOException("请先停用依赖 ViceHook 的房产、角色或沉浸玩法模组。");
        string path=Path.Combine(ModsDir(),name);
        if((File.GetAttributes(ModsDir())&FileAttributes.ReparsePoint)!=0||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("不能切换链接文件。");
        string next=name.EndsWith(".disabled",StringComparison.OrdinalIgnoreCase)?Path.Combine(ModsDir(),Path.GetFileNameWithoutExtension(name)):path+".disabled";
        if(File.Exists(next))throw new IOException("文件名冲突，未修改。");
        foreach(string bundle in new[]{"ViceLiving","CharacterCreator"}){
            if((name==bundle+".asi"||name==bundle+".asi.disabled")&&File.Exists(Path.Combine(ModsDir(),bundle,".biggoose-bundle"))){
                try{AddonFiles.ToggleBundle(Root,bundle,name.EndsWith(".disabled"));}
                catch(IOException e){
                    if(e.Message=="NEED_HOOK")throw new IOException("请先启用 ViceHook.dll。");
                    if(e.Message=="NEED_VISE")throw new IOException("房产手机应用需要先安装 VISE 和 Luau 组件。");
                    throw;
                }
                return;
            }
        }
        File.Move(path,next);
    }
    static void CheckPackage(){
        string index=Path.Combine(Ui,"build.sha256");
        if(!File.Exists(index))throw new IOException("缺少组件版本清单，请恢复配套发行文件。");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using(var sha=new System.Security.Cryptography.SHA256Cng())
        foreach(var line in File.ReadAllLines(index)){
            var pair=line.Split('|');
            if(pair.Length!=2||!Regex.IsMatch(pair[0],@"^(?:Biggoose\.exe|vodka\.exe|shader-replace/[a-zA-Z0-9_.-]+)$")||!names.Add(pair[0]))
                throw new IOException("组件清单格式错误。");
            string path=Path.Combine(Root,pair[0]);
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan))
                if(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")!=pair[1])
                    throw new IOException("组件版本不匹配或文件损坏 · "+pair[0]);
        }
        if(!names.Contains("Biggoose.exe")||!names.Contains("vodka.exe"))
            throw new IOException("内核或着色器清单不完整。");
        var extra=Directory.GetFiles(Path.Combine(Root,"shader-replace"))
            .Where(path=>!names.Contains("shader-replace/"+Path.GetFileName(path))).ToArray();
        if(extra.Length!=0&&!LegacyReplacements(extra))throw new IOException("内核或着色器清单不完整。");
    }
    // Overlay upgrades can leave exactly the 14 retired bg4 DXIL files.
    // Accept only the known set, including every filename and SHA-256.
    static bool LegacyReplacements(string[] files){
        if(files.Length!=14)return false;
        using(var sha=new System.Security.Cryptography.SHA256Cng()){
            var entries=new List<string>();
            foreach(string path in files){
                var file=new FileInfo(path);
                if((file.Attributes&FileAttributes.ReparsePoint)!=0||file.Length>159316)return false;
                entries.Add(file.Name+"|"+BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-",""));
            }
            entries.Sort(StringComparer.Ordinal);
            var bytes=Encoding.UTF8.GetBytes(String.Join("\n",entries));
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","")==
                "545D32FE955505CD7C966F08E659EFF428858A14F8015167A5A8B31F3E568DC7";
        }
    }
}
