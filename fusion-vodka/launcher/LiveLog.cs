using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal sealed partial class Launcher {
    // fusion.rs writes this header before any metrics. PID alone is reusable;
    // compare the timestamp as well. Only a fresh local label is shared.
    sealed class RunTrace {
        static readonly Regex Header=new Regex(@"^\uFEFF?Biggoose session ([0-9]{13})-([0-9]{1,10})\r?\n");
        static readonly Regex Label=new Regex(@"\GBiggoose run ([a-f0-9]{10})\r?\n");
        public readonly string label=Guid.NewGuid().ToString("N").Substring(0,10);
        public readonly long startMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        public int pid;
        public long endMs;
        public string exitCode;
        public bool? hadFg;
        bool bound;
        public void Bind(System.Diagnostics.ProcessStartInfo command){
            command.EnvironmentVariables["BIGGOOSE_RUN_ID"]=label;
            bound=true;
            string rate=command.EnvironmentVariables["LARP_FRAME_GENERATION"]??"";
            hadFg=rate=="off"?(bool?)false:Regex.IsMatch(rate,@"^[2-6]x\z")?(bool?)true:null;
        }
        public static string HistoricalLabel(string head){
            var header=Header.Match(head);
            if(!header.Success)return null;
            var id=Label.Match(head,header.Length);
            return id.Success?id.Groups[1].Value:null;
        }
        public bool Matches(string head) {
            var m=Header.Match(head);
            long stamp;
            int id;
            return pid>0&&m.Success&&(!bound||HistoricalLabel(head)==label)&&Int32.TryParse(m.Groups[2].Value,out id)&&id==pid&&
                Int64.TryParse(m.Groups[1].Value,out stamp)&&stamp>=startMs&&
                stamp<=(endMs!=0?endMs:DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }
        public RunTrace Snapshot(){return (RunTrace)MemberwiseClone();}
    }
    RunTrace latestRun;
    void BeginLaunch(){
        lock(recentIssues)latestRun=new RunTrace();
    }

    // The loader persists its fault before terminating the child. last.log is
    // buffered, so the corresponding stderr line may never reach that file.
    // Only consider the first line after an exact record boundary. Never copy
    // title output, resource names, file paths, fault addresses or process IDs.
    sealed class CrashEvidence {
        static readonly Regex Header=new Regex(@"^unix time ([0-9]{10}), process ([1-9][0-9]{0,9})\z");
        static readonly Regex Reason=new Regex(@"; device removed: [^;\r\n]{0,1024}?\b(0x887a00(?:05|06|07|20))\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex ExceptionCode=new Regex(@"^(?:larp: )?unhandled exception (0x[0-9a-fA-F]{8}) at ");
        static readonly Regex QueueDepth=new Regex(@"^larp: host GPU failure: host GPU device removed after ([0-9]{1,8}) submissions sent ahead of ([0-9]{1,8}) lists\b");
        bool gpu,reset,prelude,hung,removed,driver,deviceReset,noDred,pageFault,freed,noPageFault,panic;
        string exception,queue,lastOp;
        public void Observe(string body){
            var ex=ExceptionCode.Match(body);
            if(ex.Success)exception=ex.Groups[1].Value;
            panic|=body.StartsWith("larp: panic on thread ",StringComparison.Ordinal);
            if(!body.StartsWith("larp: host GPU failure: ",StringComparison.Ordinal))return;
            gpu=true;
            reset|=body.Contains("a host command list did not reset");
            prelude|=body.Contains("no host list for the submission prelude");
            var depth=QueueDepth.Match(body);
            if(depth.Success)queue="submissions="+depth.Groups[1].Value+" | lists="+depth.Groups[2].Value;
            switch(Reason.Match(body).Groups[1].Value.ToUpperInvariant()){
                case "0X887A0006":hung=true;break;
                case "0X887A0005":removed=true;break;
                case "0X887A0007":deviceReset=true;break;
                case "0X887A0020":driver=true;break;
            }
            noDred|=body.Contains("; no GPU diagnostics requested.");
            noPageFault|=body.Contains("; no page fault recorded");
            var op=Regex.Match(body,@"; a list stopped at command ([0-9]{1,5}) of ([0-9]{1,5}) \(op ([0-9]{1,3}) ");
            if(op.Success)lastOp="done="+op.Groups[1].Value+" | count="+op.Groups[2].Value+" | D3D12_AUTO_BREADCRUMB_OP="+op.Groups[3].Value;
            if(body.Contains("; page fault at GPU address ")||body.Contains("; DRED page fault;")){
                pageFault=true;
                freed|=Regex.IsMatch(body,@"; recently freed allocations it lay in: (?!none(?:;|$))[^;\s]");
            }
        }
        public void Read(string path,RunTrace run){
            if(run==null||run.pid<=0||run.endMs<run.startMs||run.exitCode==null||run.exitCode=="0x00000000")return;
            try{
                using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                    long size=f.Length,offset=Math.Max(0,size-128*1024);
                    string[] lines=ReadLogBlock(f,offset,(int)(size-offset)).Split('\n');
                    for(int i=offset==0?0:1;i+1<lines.Length;i++){
                        if(lines[i].Length>64)continue;
                        var m=Header.Match(lines[i].TrimEnd('\r'));
                        long seconds;
                        int pid;
                        if(!m.Success||!Int32.TryParse(m.Groups[2].Value,out pid)||pid!=run.pid||
                            !Int64.TryParse(m.Groups[1].Value,out seconds)||seconds<run.startMs/1000||seconds>run.endMs/1000)continue;
                        Observe(lines[i+1].TrimEnd('\r'));
                    }
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        public void Append(StringBuilder output,bool en,RunTrace run){
            if(!gpu&&!panic&&exception==null)return;
            output.AppendLine((en?"[Matched crash records | run=":"[同次运行崩溃记录 | run=")+run.label+"]");
            if(exception!=null)output.AppendLine((en?"Unhandled exception ":"未处理异常 ")+exception);
            if(panic)output.AppendLine(en?"Runtime panic recorded.":"记录到内核 panic。");
            if(!gpu)return;
            output.AppendLine(en?"Host GPU failure. Device reason and observations below.":"宿主 GPU 故障。以下为设备报告和故障现场。");
            if(hung)output.AppendLine("DXGI_ERROR_DEVICE_HUNG (0x887A0006)");
            if(deviceReset)output.AppendLine("DXGI_ERROR_DEVICE_RESET (0x887A0007)");
            if(driver)output.AppendLine("DXGI_ERROR_DRIVER_INTERNAL_ERROR (0x887A0020)");
            if(removed)output.AppendLine("DXGI_ERROR_DEVICE_REMOVED (0x887A0005)");
            if(reset)output.AppendLine(en?"Command list reset failed.":"命令列表重置失败。");
            if(prelude)output.AppendLine(en?"Submission prelude list unavailable.":"提交前置命令列表不可用。");
            if(queue!=null)output.AppendLine((en?"In flight | ":"在途提交 | ")+queue);
            if(lastOp!=null)output.AppendLine((en?"DRED incomplete list | ":"DRED 未完成命令列表 | ")+lastOp);
            if(pageFault)output.AppendLine(en?"DRED recorded a GPU page fault.":"DRED 记录到 GPU 页面错误。");
            if(freed)output.AppendLine(en?"DRED also lists recently freed allocations at that address. Cause unconfirmed.":"DRED 同时列出该地址近期释放的分配，原因待查。");
            if(noPageFault&&!pageFault)output.AppendLine(en?"DRED recorded no page fault.":"DRED 未记录页面错误。");
            if(noDred&&!pageFault&&!noPageFault)output.AppendLine(en?"DRED was off. Try GPU crash details → Basic.":"未启用 DRED。复测时可选「显卡崩溃诊断 → 基础」。");
        }
    }

    // A bounded sample of the newest block only. Wait counters can overlap.
    // Keep their original units and never infer a cause by adding them up.
    sealed class RuntimeWindow {
        static readonly Regex Source=new Regex(@"^(?:[0-9]{4}-[0-9]{2}-[0-9]{2}T\S+\s+)?(?:WARN|INFO)\s+larp_gpu::(?:host: hitch: frame interval(?: exceeded threshold)? |cardmem: card memory summary )");
        static readonly Regex Counter=new Regex(@"(?:^|\s)(dt_ms|gpu_wait_ms|thin_wait_ms|frame_wait_ms|pso_wait_ms|card_mb|budget_mb|budget_samples|at_budget_samples|min_headroom_mb|window_refused|pc_ram_free_mb|pc_commit_free_mb|committed_mb)=(-?[0-9]{1,10}(?:\.[0-9]{1,3})?)(?=\s|$)");
        double worst;
        int hitches;
        string waits,vram;
        int longFrames,pipelineHeavy,gpuHeavy,submitHeavy;
        // A Streamline warning is not a count of lost frames. The host rounds
        // its per-frame averages, so count reports with nonzero values only.
        static readonly Regex SkipPresent=new Regex(@"^(?:[0-9]{4}-[0-9]{2}-[0-9]{2}T\S+\s+)?WARN\s+larp_gpu::streamline: Streamline: .{0,300}dlfgPresent\.cpp:\d{1,6}\[presentFrame\] (Out of order frame|Couldn't lock the mutex on sync present) - will skip the present\.$");
        static readonly Regex DrawSample=new Regex(@"^(?:[0-9]{4}-[0-9]{2}-[0-9]{2}T\S+\s+)?INFO\s+larp_gpu::host: [0-9.]{1,12} fps, .{1,512} draws/frame; dropped per frame: ([0-9]{1,10}) without a host pipeline \([0-9]{1,10} being made\), ([0-9]{1,10}) indirect executions$");
        int orderSkips,lockSkips,drawReports,pipelineDrops,indirectDrops,memoryReports,overBudget;
        double largestExcess;
        string budgetHits;
        static readonly Regex PipelineSample=new Regex(@"^(?:[0-9]{4}-[0-9]{2}-[0-9]{2}T\S+\s+)?INFO\s+larp_gpu::pipeline::make: pipelines: startup summary ");
        static readonly Regex SubmitSample=new Regex(@"^(?:[0-9]{4}-[0-9]{2}-[0-9]{2}T\S+\s+)?INFO\s+larp_gpu::list::thin: deferred lists: submission time on the calling thread ");
        static readonly Regex Numbers=new Regex(@"(?:^|\s)([a-z_]+)=([0-9]{1,13})(?=\s|$)");
        string startup,submission;
        long slowestUs;
        static readonly Regex BootRecord=new Regex(@"^(?:[0-9]{4}-[0-9]{2}-[0-9]{2}T\S+\s+)?(?:INFO|WARN)\s+larp_gpu::pipeline::(?:make|blobs): (pipelines: (?:startup cache reuse|startup queue drained, switching to steady workers|no progress for 30 seconds)|host pipeline workers: (?:started|recovered one startup slot|low Windows memory headroom, throttling bulk compile)) ");
        static readonly Regex CardWait=new Regex(@"^(?:[0-9]{4}-[0-9]{2}-[0-9]{2}T\S+\s+)?WARN\s+larp_gpu::host::cardwait: card wait ended .*?\bms=([0-9]{1,10})(?:\s|$)");
        static readonly Regex ScopeRecord=new Regex(@"^(?:[0-9]{4}-[0-9]{2}-[0-9]{2}T\S+\s+)?INFO\s+larp_gpu::pipeline::blobs: pipeline blobs: cache scope scope=""(windows|windows-pix|memory)""$");
        static readonly Regex FsrContext=new Regex(@"^(?:[0-9]{4}-[0-9]{2}-[0-9]{2}T\S+\s+)?INFO\s+larp_gpu::dlssfg: AMD FSR interpolation: requesting first context deferred_frames=([1-3])$");
        string reuse,drain,workers,limit,recovered,scope,deferred;
        bool stalled;
        long cardWait;
        readonly long endMs;
        long memoryMs;
        public RuntimeWindow(long end=0){endMs=end;}

        // The actor emitting a line matters: arbitrary title output can also
        // contain counters. Only export allowlisted integers, never full lines.
        static string Counters(string line,params string[] names){
            var values=new Dictionary<string,string>();
            foreach(Match m in Numbers.Matches(line)){
                string name=m.Groups[1].Value;
                if(!names.Contains(name))continue;
                if(values.ContainsKey(name))return null;
                values[name]=m.Groups[2].Value;
            }
            return values.Count==names.Length?String.Join(" | ",names.Select(k=>k+"="+values[k])):null;
        }
        void ObserveStartup(string line){
            var source=ScopeRecord.Match(line);
            if(source.Success){scope=source.Groups[1].Value;return;}
            var entry=BootRecord.Match(line);
            if(!entry.Success)return;
            switch(entry.Groups[1].Value){
                case "pipelines: startup cache reuse":
                    reuse=Counters(line,"loaded_with_blob","made_without","no_entry","damaged","refused","write_failed","shader_hits","shader_misses")??reuse;break;
                case "pipelines: startup queue drained, switching to steady workers":
                    drain=Counters(line,"made","skipped_with_blob","manifest_skipped","preload_ram_skipped")??drain;break;
                case "host pipeline workers: started":
                    workers=Counters(line,"workers","while_held","ceiling","logical")??workers;break;
                case "host pipeline workers: recovered one startup slot":
                    recovered=Counters(line,"workers","ceiling","headroom_mb")??recovered;break;
                case "host pipeline workers: low Windows memory headroom, throttling bulk compile":
                    limit=Counters(line,"avail_commit_mb","avail_phys_mb","workers")??limit;break;
                case "pipelines: no progress for 30 seconds":stalled=true;break;
            }
        }
        public void ObserveStartupBlock(string block){
            // Skip both cut edges and ignore everything except pipeline markers.
            int start=block.IndexOf('\n')+1;
            while(start>0&&start<block.Length){
                int end=block.IndexOf('\n',start);
                if(end<0)break;
                if(end-start<=2048&&(block.IndexOf("larp_gpu::pipeline::",start,end-start,StringComparison.Ordinal)>=0||
                    block.IndexOf("larp_gpu::dlssfg:",start,end-start,StringComparison.Ordinal)>=0))
                    ObserveDetails(block.Substring(start,end-start).TrimEnd('\r'),false);
                start=end+1;
            }
        }
        bool InWindow(string line,out long timestamp){
            timestamp=0;
            if(endMs<=0)return true;
            int index=line.IndexOf(' ');
            DateTimeOffset stamp;
            if(index<20||index>28||line[index-1]!='Z'||!DateTimeOffset.TryParseExact(line.Substring(0,index),
                "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out stamp))return false;
            timestamp=stamp.ToUnixTimeMilliseconds();
            return timestamp>=endMs-60000&&timestamp<=endMs;
        }

        // Only forward complete sets of engine counters, never trailing text.
        // A submission is one call. The hitch line sums calls across a frame.
        public void ObserveDetails(string line,bool recent){
            if(line.Contains("larp_gpu::pipeline::"))ObserveStartup(line);
            if(line.Contains("AMD FSR interpolation:")){
                var context=FsrContext.Match(line);
                if(context.Success)deferred=context.Groups[1].Value;
            }
            bool boot=PipelineSample.IsMatch(line);
            if(!boot){
                if(!recent||(!line.Contains("card wait ended")&&!SubmitSample.IsMatch(line)))return;
                long timestamp;
                if(!InWindow(line,out timestamp))return;
                var wait=CardWait.Match(line);
                if(wait.Success){cardWait=Math.Max(cardWait,Int64.Parse(wait.Groups[1].Value,CultureInfo.InvariantCulture));return;}
                if(!SubmitSample.IsMatch(line))return;
            }
            var names=boot?new[]{"gate_ms","active_ms","finished","loaded","compiled","skipped","shader_hits","shader_misses","translation_ms","driver_ms"}:
                new[]{"total_us","inline_us","sleep_us","timeouts","lists"};
            var parsed=new Dictionary<string,long>();
            foreach(Match m in Numbers.Matches(line)){
                string name=m.Groups[1].Value;
                if(!names.Contains(name))continue;
                if(parsed.ContainsKey(name))return;
                parsed[name]=Int64.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture);
            }
            if(parsed.Count!=names.Length)return;
            string text=String.Join(" | ",names.Select(k=>k+"="+parsed[k].ToString(CultureInfo.InvariantCulture)));
            if(boot){
                if(parsed["gate_ms"]>=parsed["active_ms"])startup=text;
            }else if(parsed["total_us"]>slowestUs&&parsed["inline_us"]+parsed["sleep_us"]<=parsed["total_us"]){
                slowestUs=parsed["total_us"];
                submission=text;
            }
        }

        // Heuristics for a repeatable test, not a diagnosis. Only count a
        // complete breakdown with one wait spanning at least half the interval.
        // frame_wait_ms (pacing) can veto a tip but never triggers one.
        void ObserveWaits(double dt,Dictionary<string,double> values){
            if(dt<100)return;
            longFrames++;
            double pipeline,gpu,submit,pacing;
            if(!values.TryGetValue("pso_wait_ms",out pipeline)||!values.TryGetValue("gpu_wait_ms",out gpu)||
                !values.TryGetValue("thin_wait_ms",out submit)||!values.TryGetValue("frame_wait_ms",out pacing))return;
            double half=dt/2;
            if(pacing>=half||pipeline>dt||gpu>dt||submit>dt)return;
            if(pipeline>=half&&gpu<half&&submit<half)pipelineHeavy++;
            if(gpu>=half&&pipeline<half&&submit<half)gpuHeavy++;
            if(submit>=half&&pipeline<half&&gpu<half)submitHeavy++;
        }
        static string BudgetHits(Dictionary<string,double> values){
            // Pool refusals can be retried within the budget. Require repeated
            // at-budget samples and matching headroom in the same DXGI window.
            double samples,hits,minimum;
            if(!values.TryGetValue("budget_samples",out samples)||!values.TryGetValue("at_budget_samples",out hits)||
                !values.TryGetValue("min_headroom_mb",out minimum)||minimum>0||samples<60||hits>samples||
                samples%1!=0||hits%1!=0||hits*20<samples)return null;
            return hits.ToString(CultureInfo.InvariantCulture)+"/"+samples.ToString(CultureInfo.InvariantCulture);
        }
        public void Observe(string line){
            long timestamp;
            if(line.Contains("will skip the present.")||line.Contains("dropped per frame:")){
                if(!InWindow(line,out timestamp))return;
                var skip=SkipPresent.Match(line);
                if(skip.Success){
                    if(skip.Groups[1].Value=="Out of order frame")orderSkips++;
                    else lockSkips++;
                    return;
                }
                var draw=DrawSample.Match(line);
                if(draw.Success){
                    drawReports++;
                    if(draw.Groups[1].Value!="0")pipelineDrops++;
                    if(draw.Groups[2].Value!="0")indirectDrops++;
                }
                return;
            }
            if(!Source.IsMatch(line)||!InWindow(line,out timestamp))return;
            var values=new Dictionary<string,double>();
            foreach(Match m in Counter.Matches(line)){
                string key=m.Groups[1].Value;
                double value;
                if(!Double.TryParse(m.Groups[2].Value,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,out value)||value<0&&key!="min_headroom_mb"||values.ContainsKey(key))return;
                values.Add(key,value);
            }
            if(line.Contains("larp_gpu::host: hitch:")){
                double dt;
                if(!values.TryGetValue("dt_ms",out dt)||dt<=0)return;
                hitches++;
                ObserveWaits(dt,values);
                if(dt<worst)return;
                worst=dt;
                waits=String.Join(" | ",values.Where(p=>p.Key.EndsWith("_wait_ms",StringComparison.Ordinal))
                    .OrderByDescending(p=>p.Value).Select(p=>p.Key+"="+p.Value.ToString("0.###",CultureInfo.InvariantCulture)));
            }else if(values.ContainsKey("card_mb")&&values.ContainsKey("budget_mb")&&values["budget_mb"]>0){
                memoryReports++;
                double excess=values["card_mb"]-values["budget_mb"];
                if(excess>0){overBudget++;largestExcess=Math.Max(largestExcess,excess);}
                memoryMs=timestamp;
                budgetHits=BudgetHits(values);
                vram=String.Join(" | ",values.Where(p=>!p.Key.EndsWith("_ms",StringComparison.Ordinal))
                    .Select(p=>p.Key+"="+p.Value.ToString(CultureInfo.InvariantCulture)));
            }
        }
        public void Append(StringBuilder output,bool en){
            if(scope!=null)output.AppendLine((en?"Driver cache scope | ":"驱动缓存范围 | ")+scope);
            if(deferred!=null)output.AppendLine((en?"AMD FSR first interpolation context requested | ":"AMD FSR 首次请求插帧上下文 | ")+"deferred_frames="+deferred);
            if(workers!=null)output.AppendLine((en?"Initial pipeline workers | ":"初始管线线程 | ")+workers);
            if(limit!=null)output.AppendLine((en?"Memory throttle warning | ":"内存限流警告 | ")+limit);
            if(recovered!=null)output.AppendLine((en?"Last sampled worker recovery | ":"采样中最近一次恢复并发 | ")+recovered);
            if(stalled)output.AppendLine(en?"Pipeline queue reported no progress for 30 s.":"管线队列报告连续 30 秒无进展。");
            if(reuse!=null)output.AppendLine((en?"Startup driver cache and shader translations | ":"启动时驱动缓存与着色器翻译 | ")+reuse);
            if(drain!=null)output.AppendLine((en?"Startup queue (skipped does not mean loaded) | ":"启动队列（跳过不代表已加载） | ")+drain);
            if(startup!=null)output.AppendLine((en?"Pipeline startup (worker times overlap) | ":"管线启动（线程累计时间有重叠） | ")+startup);
            if(endMs>0)output.AppendLine(en?"[Timestamped samples from the final 60 s before exit]":"[退出前 60 秒内带时间戳的采样]");
            if(cardWait>0)output.AppendLine((en?"Longest completed GPU wait | ":"已结束的最长 GPU 等待 | ")+cardWait+" ms");
            if(submission!=null)output.AppendLine((en?"Slowest sampled list submission (µs) | ":"采样中最慢的一次命令列表提交（微秒） | ")+submission);
            if(hitches==0&&vram==null&&drawReports==0&&orderSkips+lockSkips==0){
                if(endMs>0&&cardWait==0&&submission==null)output.AppendLine(en?"No matching performance samples.":"未找到匹配的性能采样。");
                return;
            }
            if(endMs<=0)output.AppendLine(en?"[Performance in recent log sample]":"[近期日志片段的性能摘要]");
            if(orderSkips+lockSkips>0)output.AppendLine((en?"DLSS FG skip warnings":"DLSS 帧生成跳过显示警告")+
                " | out_of_order="+orderSkips+" | sync_lock="+lockSkips);
            if(drawReports>0)output.AppendLine((en?"Reports with nonzero rounded drops per frame":"每帧平均丢弃量取整后非零的报告数")+
                " | missing_pipeline="+pipelineDrops+"/"+drawReports+" | indirect="+indirectDrops+"/"+drawReports);
            if(overBudget>0)output.AppendLine((en?"Above VRAM budget ":"显存超预算采样 ")+overBudget+"/"+memoryReports+
                " | peak_excess_mb="+largestExcess.ToString("0.###",CultureInfo.InvariantCulture));
            if(hitches>0){
                output.AppendLine((en?"Hitch reports ":"卡顿记录 ")+hitches+(en?" | longest interval ":" | 最长间隔 ")+
                    worst.ToString("0.###",CultureInfo.InvariantCulture)+" ms");
                if(!String.IsNullOrEmpty(waits))output.AppendLine((en?"Waits for that interval (may overlap) | ":"该间隔等待项（可能重叠） | ")+waits);
            }
            if(vram!=null)output.AppendLine((en?"Latest VRAM window (_mb in MiB) | ":"最近显存窗口（_mb 单位为 MiB） | ")+vram);
            if(memoryMs>0)output.AppendLine((en?"Memory sample age at exit | ":"内存采样距退出 | ")+(endMs-memoryMs)+" ms");
            int hits=Math.Max(pipelineHeavy,Math.Max(gpuHeavy,submitHeavy));
            bool recurring=hits>=3&&hits*2>longFrames;
            if(!recurring&&budgetHits==null)return;
            output.AppendLine(en?"[Checks to try | same scene, one change at a time | cause unconfirmed]":
                "[排查建议 | 在同一场景逐项对照，原因尚未确认]");
            if(recurring){
                string evidence=en?hits+"/"+longFrames+" intervals ≥100 ms had a wait ≥50% | ":
                    "长帧（≥100 ms）共 "+longFrames+" 次，其中 "+hits+" 次该项计时占比 ≥50% | ";
                if(hits==pipelineHeavy)output.AppendLine(evidence+"pso_wait_ms | "+(en?
                    "Keep the cache and repeat the route after pipeline compilation. Compare pipeline waits.":
                    "保留缓存，等管线编译完成后重走同一路线，对比管线等待时间。"));
                else if(hits==gpuHeavy)output.AppendLine(evidence+"gpu_wait_ms | "+(en?
                    "Lower Render quality one step if available. Compare GPU waits.":
                    "若有更低档位，将「渲染质量」调低一档，对比 GPU 等待时间。"));
                else output.AppendLine(evidence+"thin_wait_ms | "+(en?
                    "Lower Base FPS cap one step if available. Compare command list submission times.":
                    "若有更低档位，将「基础帧率上限」调低一档，对比命令列表提交耗时。"));
            }
            if(budgetHits!=null)output.AppendLine(budgetHits+(en?
                " samples reached the VRAM budget | Lower “Texture distance, all” one step if available. Compare the share at budget.":
                " 个采样达到显存预算 | 若有更低档位，将「纹理显示距离（全部）」调低一档，对比触及预算的采样占比。"));
        }
    }

    // PERFORMANCE_INFORMATION counters are in pages. Query once when building
    // a shareable report so normal log polling does no extra work.
    [StructLayout(LayoutKind.Sequential)]
    struct PerformanceInfo {
        public uint cb;
        public UIntPtr commitTotal,commitLimit,commitPeak,physicalTotal,physicalAvailable,
            systemCache,kernelTotal,kernelPaged,kernelNonpaged,pageSize;
        public uint handleCount,processCount,threadCount;
    }
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern bool K32GetPerformanceInfo(out PerformanceInfo info,uint size);

    static string SystemCommitSnapshot(bool en) {
        try {
            PerformanceInfo info;
            if(K32GetPerformanceInfo(out info,(uint)Marshal.SizeOf(typeof(PerformanceInfo))))
                return FormatSystemCommit(en,info.commitTotal.ToUInt64(),info.commitLimit.ToUInt64(),info.pageSize.ToUInt64());
        } catch(EntryPointNotFoundException) {
        } catch(DllNotFoundException) {
        }
        return FormatSystemCommit(en,0,0,0);
    }
    static string FormatSystemCommit(bool en,ulong used,ulong limit,ulong pageSize) {
        string label=en?"System commit at export (crash-time usage unknown)":"系统提交内存（导出时快照，崩溃时用量未知）";
        if(pageSize==0||limit==0||used>limit)return label+(en?" | unavailable":" | 无法读取");
        double gibPerPage=pageSize/1073741824.0;
        return label+String.Format(CultureInfo.InvariantCulture,
            en?" | used {0:F2} GiB | limit {1:F2} GiB | headroom {2:F2} GiB":
               " | 已提交 {0:F2} GiB | 上限 {1:F2} GiB | 余量 {2:F2} GiB",
            used*gibPerPage,limit*gibPerPage,(limit-used)*gibPerPage);
    }

    readonly LiveTail liveTail=new LiveTail();
    object ReadLiveLog(string cursor){
        lock(liveTail){
            string[] events;
            string check;
            lock(recentIssues){events=recentIssues.ToArray();check=recentCheck;}
            return liveTail.Poll(Path.Combine(Root,"logs","last.log"),cursor,events,check);
        }
    }

    // The client retains the last 8,000 displayed rows. Here we hold only a
    // bounded block of unread bytes, the launcher snapshot and cursor metadata.
    // The cursor is opaque. No path or byte range is accepted from the client.
    internal sealed class LiveTail {
        internal sealed class Row {
            public string time,source,level,text;
        }
        internal sealed class Batch {
            public string cursor;
            public bool reset,more;
            public List<Row> rows=new List<Row>();
        }
        const int MaxRows=8000,MaxPage=400,InitialBytes=2*1024*1024,ReadBytes=128*1024;
        const int MaxLineBytes=8192,SampleSize=64;
        static readonly byte[] Empty=new byte[0];
        static readonly Regex Stamp=new Regex(@"^\[?((?:\d{4}-\d\d-\d\d[T ])?((?:[01]\d|2[0-3]):[0-5]\d:[0-5]\d)(?:\.\d+)?(?:Z|[+-]\d\d:\d\d)?)\]?\s+");
        static readonly Regex Severity=new Regex(@"(?i)^\[?(ERROR|FATAL|WARN(?:ING)?|INFO|DEBUG|TRACE)\b[\]:]?\s*");
        static readonly Regex Shader=new Regex(@"(?i)^(?:PROGRESS|programs|containers|DXIL|replaced)\b|larp_(?:shader|gpu::(?:shader|pipeline))|\bshader[s]?\b|管线|着色器");
        static readonly Regex Failure=new Regex(@"(?i)panicked at |^Reading process output:|^LLVM ERROR:|^larp: (?:unhandled exception|host GPU failure:|windows commit limit reached|unimplemented import )|^exit\s*\|\s*0x(?!00000000\b)");
        static readonly Regex Sampling=new Regex(@"(?i)Biggoose (?:timing v1|pacing v1|session \d+-\d+|run [0-9a-f]{10}|test(?:ing)? only)\b|::sendprep:");
        static readonly Regex EnvironmentLine=new Regex(@"^[A-Z][A-Z_0-9]{1,63}=");
        static readonly Regex LauncherLine=new Regex(@"(?i)^(?:\[launcher\]|launcher:|Fusion / Vodka |Biggoose launcher\b)");
        static Row Parse(string line,bool fromLauncher){
            if(line.Length==0)return null;
            // High-frequency developer traces dominate older logs. Reject known
            // INFO samples before timestamp conversion or full-line regex work.
            if(!fromLauncher&&line.Contains(" INFO ")&&(line.Contains("Biggoose timing v1 ")||
               line.Contains("Biggoose pacing v1 ")||line.Contains("::sendprep:")))return null;
            line=RunAnsi.Replace(line," ").Trim().TrimStart('\uFEFF');
            if(line.Length==0)return null;
            string time="—";
            var stamp=Stamp.Match(line);
            if(stamp.Success){
                time=stamp.Groups[2].Value;
                string value=stamp.Groups[1].Value;
                DateTimeOffset dt;
                if(value.Length>=19&&DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.AllowWhiteSpaces,out dt))
                    time=dt.ToLocalTime().ToString("HH:mm:ss",CultureInfo.InvariantCulture);
                line=line.Substring(stamp.Length);
            }
            var severity=Severity.Match(line);
            string flag=severity.Groups[1].Value.ToUpperInvariant();
            string body=severity.Success?line.Substring(severity.Length):line;
            bool warning=flag=="WARN"||flag=="WARNING"||body.StartsWith("larp: first-chance exception ",StringComparison.Ordinal);
            bool error=flag=="ERROR"||flag=="FATAL"||Failure.IsMatch(body);
            if(!fromLauncher){
                if(!error&&!warning&&Sampling.IsMatch(body))return null;
                if(!error&&!warning&&EnvironmentLine.IsMatch(body)&&!RunOption.IsMatch(body))return null;
            }
            bool launcher=fromLauncher||LauncherLine.IsMatch(body);
            bool shader=!launcher&&!body.Contains("draws/frame")&&(Shader.IsMatch(body)||RunPipeline.IsMatch(body));
            if(!error&&!warning&&flag==""){
                warning=Regex.IsMatch(body,@"(?i)^\[?warn(?:ing)?\b|警告");
                if(!warning&&RunError.IsMatch(body))error=true;
            }
            string safe=ShareLine(body.Length==0?line:body);
            if(safe.Length==0)return null;
            // ShareLine caps the visible string at 380 UTF-16 code units.
            if(safe.EndsWith("...",StringComparison.Ordinal)&&safe.Length>=4&&Char.IsHighSurrogate(safe[safe.Length-4]))
                safe=safe.Remove(safe.Length-4,1);
            return new Row{time=time,source=launcher?"launcher":shader?"shader":"game",
                level=error?"error":warning?"warn":"info",text=safe};
        }

        // File creation times alone can be preserved across replacement on NTFS.
        // Check the actual open handle plus a prefix (includes Biggoose session)
        // and a small suffix for in-place truncation followed by rapid regrowth.
        [StructLayout(LayoutKind.Sequential)]
        struct FileIdentity {
            public uint attributes,createdLo,createdHi,accessLo,accessHi,writeLo,writeHi;
            public uint volume,sizeHi,sizeLo,links,indexHi,indexLo;
            public bool Same(FileIdentity other){
                return volume==other.volume&&indexHi==other.indexHi&&indexLo==other.indexLo&&
                    createdHi==other.createdHi&&createdLo==other.createdLo;
            }
        }
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle handle,out FileIdentity data);
        FileIdentity identity;
        bool present,dropping,unavailable;
        long offset;
        string token,lastCheck;
        string[] previous=new string[0];
        byte[] prefix=Empty,suffix=Empty,block=Empty;
        int start;
        readonly byte[] scratch=new byte[SampleSize];

        static void ReadAt(FileStream f,long pos,byte[] buffer,int index,int count){
            f.Seek(pos,SeekOrigin.Begin);
            while(count>0){
                int n=f.Read(buffer,index,count);
                if(n==0)throw new EndOfStreamException();
                count-=n;index+=n;
            }
        }
        bool Matches(FileStream f,long pos,byte[] bytes){
            if(bytes.Length==0)return true;
            ReadAt(f,pos,scratch,0,bytes.Length);
            for(int i=0;i<bytes.Length;i++)if(bytes[i]!=scratch[i])return false;
            return true;
        }
        void ClearFile(){
            present=dropping=false;offset=0;start=0;block=prefix=suffix=Empty;
        }
        void Fill(FileStream f,long size,bool reset,int limit){
            if(!reset&&size==offset)return;
            // Drain the current page before fetching another block. A split UTF-8
            // codepoint or CRLF stays as bytes until the next complete newline.
            int carry=reset?0:block.Length-start;
            if(!reset&&carry>0&&Array.IndexOf(block,(byte)10,start)>=0)return;
            long readFrom=reset?Math.Max(0,size-InitialBytes):offset;
            int count=(int)Math.Min(size-readFrom,reset?InitialBytes:ReadBytes);
            long end=readFrom+count;
            var next=new byte[carry+count];
            if(carry>0)Buffer.BlockCopy(block,start,next,0,carry);
            ReadAt(f,readFrom,next,carry,count);
            int sample=(int)Math.Min(end,SampleSize);
            byte[] first=reset||prefix.Length<sample?new byte[sample]:prefix;
            if(first!=prefix)ReadAt(f,0,first,0,sample);
            var last=new byte[sample];
            ReadAt(f,end-sample,last,0,sample);
            int skip=0;
            if(reset){
                dropping=false;
                if(readFrom>0){
                    ReadAt(f,readFrom-1,scratch,0,1);
                    dropping=scratch[0]!=10;
                }
                // Locate the tail without decoding or splitting the whole file.
                for(int i=next.Length-1;i>=0;i--)if(next[i]==10&&--limit<0){
                    skip=i+1;dropping=false;break;
                }
            }
            offset=end;start=skip;block=next;prefix=first;suffix=last;
        }
        void Drain(Batch batch){
            int chars=0,scanned=0;
            while(start<block.Length&&batch.rows.Count<MaxPage&&chars<48000&&scanned<1600){
                int nl=Array.IndexOf(block,(byte)10,start);
                if(nl<0){
                    if(dropping||block.Length-start>MaxLineBytes){dropping=true;start=block.Length;}
                    break;
                }
                int at=start;start=nl+1;scanned++;
                if(dropping){dropping=false;continue;}
                int length=nl-at;
                if(length>0&&block[nl-1]==13)length--;
                if(length==0||length>MaxLineBytes)continue;
                var row=Parse(Encoding.UTF8.GetString(block,at,length),false);
                if(row!=null){batch.rows.Add(row);chars+=row.text.Length;}
            }
            if(start==block.Length){block=Empty;start=0;}
            else if(block.Length>ReadBytes&&block.Length-start<=MaxLineBytes){
                var remainder=new byte[block.Length-start];
                Buffer.BlockCopy(block,start,remainder,0,remainder.Length);block=remainder;start=0;
            }
            batch.more=start<block.Length&&Array.IndexOf(block,(byte)10,start)>=0;
        }
        void AppendLauncher(Batch batch,string[] events,string check){
            // A rolling Queue<string> can evict old entries. Reference identity
            // distinguishes equal messages emitted in the same second.
            int overlap=batch.reset?0:Math.Min(previous.Length,events.Length);
            for(;overlap>0;overlap--){
                int i=0;
                while(i<overlap&&Object.ReferenceEquals(previous[previous.Length-overlap+i],events[i]))i++;
                if(i==overlap)break;
            }
            if(check!=null&&(batch.reset||!Object.ReferenceEquals(lastCheck,check))){
                var row=Parse(check,true);
                if(row!=null)batch.rows.Add(row);
            }
            for(int i=overlap;i<events.Length;i++){
                var row=Parse(events[i],true);
                if(row!=null)batch.rows.Add(row);
            }
        }
        internal Batch Poll(string path,string cursor,string[] events,string check){
            var batch=new Batch{reset=String.IsNullOrEmpty(cursor)||cursor!=token};
            try{
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,256)){
                    FileIdentity id;
                    if(!GetFileInformationByHandle(file.SafeFileHandle,out id))throw new IOException();
                    long size=file.Length;
                    if(!present||!identity.Same(id)||size<offset||size-offset>InitialBytes||
                       !Matches(file,0,prefix)||!Matches(file,offset-suffix.Length,suffix))batch.reset=true;
                    AppendLauncher(batch,events,check);
                    Fill(file,size,batch.reset,MaxRows-batch.rows.Count);
                    identity=id;present=true;unavailable=false;
                    Drain(batch);batch.more|=size>offset;
                }
            }catch(FileNotFoundException){Missing(batch,events,check);}
             catch(DirectoryNotFoundException){Missing(batch,events,check);}
             catch(IOException){Unavailable(batch,events,check);}
             catch(UnauthorizedAccessException){Unavailable(batch,events,check);}
            previous=events;lastCheck=check;
            if(batch.reset||batch.rows.Count>0||batch.more)token=Guid.NewGuid().ToString("N");
            batch.cursor=token;
            return batch;
        }
        void Missing(Batch batch,string[] events,string check){
            batch.reset|=present;
            ClearFile();unavailable=false;batch.rows.Clear();
            AppendLauncher(batch,events,check);
        }
        void Unavailable(Batch batch,string[] events,string check){
            if(batch.reset)ClearFile();
            batch.rows.Clear();AppendLauncher(batch,events,check);
            if(batch.reset||!unavailable)batch.rows.Add(new Row{source="launcher",level="warn",time="—",text="last.log unavailable"});
            unavailable=true;
        }
    }
}
