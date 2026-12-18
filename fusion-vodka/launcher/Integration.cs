using System;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

internal static class Tuning {
    // Automatic recording must use the core scheduler, not a stale shell setting.
    internal static void Apply(System.Collections.Specialized.StringDictionary env, string workers, string fsr, string prefetch) {
        if(String.IsNullOrEmpty(workers)||workers=="auto")env.Remove("LARP_SUBRENDER_WORKERS");
        else {
            if(workers!="5" && workers!="6" && workers!="7" && workers!="8") throw new InvalidDataException("录制线程数无效。");
            env["LARP_SUBRENDER_WORKERS"]=workers;
        }
        if(!String.IsNullOrEmpty(fsr) && fsr!="auto") {
            if(fsr!="3.1" && fsr!="4.0") throw new InvalidDataException("FSR 版本无效。");
            env["LARP_FSR_VERSION"]=fsr;
        }
        // Only automatic scheduling may narrow speculative quad expansion.
        // Preserve explicit worker, prefetch, and draw-wait choices.
        if(String.IsNullOrEmpty(prefetch)||prefetch=="auto")env["BIGGOOSE_PSO_HISTORY"]="1";
        else {
            env.Remove("BIGGOOSE_PSO_HISTORY");
            if(prefetch!="off" && prefetch!="related" && prefetch!="both" && prefetch!="lazy") throw new InvalidDataException("管线预取模式无效。");
            env["LARP_WARM_SIBLINGS"]=(prefetch=="related"||prefetch=="both")?"1":"0";
            env["LARP_CUT_PSO_PRELOAD"]=prefetch=="both"?"1":"0";
            env["LARP_LAZY_PIPELINES"]=env["LARP_LAZY_DRAWN_REPLAY"]=prefetch=="lazy"?"1":"0";
        }
        env.Remove("BIGGOOSE_FRAME_TRACE");
        // Keep the normal release logger. A launcher preference must never turn on frame sampling.
    }
    internal static string[] MissingBindings(string root) {
        string index=Path.Combine(root,"launcher","shader-bindings.txt");
        if(!File.Exists(index)) return new[]{"shader-bindings.txt"};
        var names=File.ReadAllLines(index).Distinct().ToArray();
        if(names.Length!=4 || names.Any(n=>!Regex.IsMatch(n,@"^[0-9a-f]{16}\.compute$"))) return new[]{"绑定清单无效"};
        return names.SelectMany(n=>new[]{".dxil",".cbvs",".srvs",".tsrvs",".tuavs"}.Select(ext=>n+ext))
            .Where(name=>{var file=new FileInfo(Path.Combine(root,"shader-replace",name));return !file.Exists || file.Length==0;}).ToArray();
    }
}

internal static class GameFiles {
    internal static bool HasExe(string dir) {
        if (String.IsNullOrWhiteSpace(dir)) return false;
        var exe = new FileInfo(Path.Combine(dir,"game_scarlett_master.exe"));
        return exe.Exists && exe.Length > 0;
    }
    internal static string Title(string dir){
        if(String.IsNullOrWhiteSpace(dir))return "";
        try{
            string p=Path.Combine(dir,"MicrosoftGame.Config");
            if(!File.Exists(p))return "";
            var node=ReadXml(p).Descendants().FirstOrDefault(x=>x.Name.LocalName=="TitleId");
            uint value;
            return node!=null&&uint.TryParse(node.Value.Trim(),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out value)
                ?value.ToString("X8",CultureInfo.InvariantCulture):"";
        }catch(Exception){return "";}
    }
    static XDocument ReadXml(string file) {
        var settings = new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null };
        using (var reader=XmlReader.Create(file,settings)) return XDocument.Load(reader);
    }
    internal static string Inspect(string dir) {
        bool valid;
        return Inspect(dir,out valid);
    }
    internal static string Inspect(string dir,out bool valid) {
        valid=false;
        if (!HasExe(dir)) return "找不到非空的 game_scarlett_master.exe。";
        // Vodka checks these even when the layout is absent or only contains wildcards.
        using(var exe=File.OpenRead(Path.Combine(dir,"game_scarlett_master.exe"))) {
            var header=new byte[64];
            if(exe.Read(header,0,header.Length)!=header.Length||header[0]!='M'||header[1]!='Z')
                return "game_scarlett_master.exe 文件头无效。";
        }
        foreach(var required in new[]{"appdata0.rpf","data/ttdb/graphics/ttdb_graphics.ttpf"}) {
            var file=new FileInfo(Path.Combine(dir,required));
            if(!file.Exists||file.Length==0)return "缺少或为空 · "+required;
        }
        var layouts=Directory.GetFiles(dir,"layout_*_xs.xml").OrderBy(s=>s,StringComparer.OrdinalIgnoreCase).ToArray();

        var config=Path.Combine(dir,"MicrosoftGame.Config");
        if (File.Exists(config)) {
            var title=ReadXml(config).Descendants().FirstOrDefault(e=>e.Name.LocalName=="TitleId");
            uint id;
            if(title==null || !UInt32.TryParse(title.Value.Trim(),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out id))
                return "MicrosoftGame.Config 中的 TitleId 无效。";
        }
        if (layouts.Length==0) {valid=true;return "已找到主程序。缺少布局清单，其他文件未核对。";}
        string root=Path.GetFullPath(dir).TrimEnd('\\')+"\\";
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missing=new List<string>();
        int skipped=0;
        foreach(var layout in layouts) foreach(var group in ReadXml(layout).Descendants().Where(e=>e.Name.LocalName=="FileGroup")) {
            string name=(string)group.Attribute("Include") ?? "";
            string dest=((string)group.Attribute("DestinationPath") ?? "").Replace('/','\\');
            if(String.IsNullOrWhiteSpace(name)||name.IndexOfAny(new[]{'*','?'})>=0) { skipped++;continue; }
            if(dest.StartsWith(@"\\") || Path.IsPathRooted(name)) throw new InvalidDataException("清单包含非相对文件路径。");
            var rel=Path.Combine(dest.TrimStart('\\'),name);
            var full=Path.GetFullPath(Path.Combine(root,rel));
            if(!full.StartsWith(root,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("清单路径超出游戏目录。");
            if(!seen.Add(full)) continue;
            var file=new FileInfo(full);
            if(!file.Exists || file.Length==0) missing.Add(rel);
        }
        valid=missing.Count==0;
        string result=seen.Count==0 ? "清单没有可核对的明确文件。" : missing.Count==0
            ? "已核对 "+seen.Count+" 个清单文件，均存在且非空。"
            : "已核对 "+seen.Count+" 个文件，其中 "+missing.Count+" 个缺失或为空："+String.Join("、",missing.Take(6));
        return result+(skipped==0 ? "" : " 另有 "+skipped+" 组未逐项核对。");
    }
}

internal sealed class Adapter {
    public string name {get;private set;}
    public double gib {get;private set;}
    public double budgetGiB {get;private set;}
    long luid;
    string pciId;
    public string upscaler {get;private set;}
    public bool nvidia {get;private set;}
    public bool amd {get;private set;}
    public bool dlssUnavailable {get;private set;}
    public int xessMultiplier {get;private set;}
    public bool mfgCompatible {get;private set;}
    public bool int8Compatible {get;private set;}
    public int dlssMultiplier {get;private set;}

    internal Adapter(string description,uint vendor,ulong bytes) {
        name=description.TrimEnd('\0');gib=Math.Round(bytes/1073741824.0,1);
        nvidia=vendor==0x10de;
        amd=vendor==0x1002;
        bool rtx=nvidia && Regex.IsMatch(name,@"\bRTX\b",RegexOptions.IgnoreCase);
        dlssUnavailable=amd||vendor==0x8086||(nvidia&&!rtx);
        upscaler=rtx?"dlss":"fsr";
        xessMultiplier=vendor==0x8086 && Regex.IsMatch(name,@"\bArc\b",RegexOptions.IgnoreCase)?4:2;
        int8Compatible=rtx&&Regex.IsMatch(name,@"GeForce RTX\s*[23]0\d\d",RegexOptions.IgnoreCase);
        mfgCompatible=int8Compatible||rtx&&Regex.IsMatch(name,@"GeForce RTX\s*40\d\d",RegexOptions.IgnoreCase);
        dlssMultiplier=!rtx?0:Regex.IsMatch(name,@"GeForce RTX\s*50\d\d",RegexOptions.IgnoreCase)?6:
            Regex.IsMatch(name,@"GeForce RTX\s*40\d\d",RegexOptions.IgnoreCase)?2:0;
    }
    // Project a copied NVIDIA profile onto this GPU without rewriting the INI.
    // The WebView, preflight and game process must all see the same choices.
    internal bool ResolveGraphics(Dictionary<string,string> values,System.Collections.Specialized.StringDictionary env=null) {
        if(!dlssUnavailable)return false;
        string value;
        bool sr=values.TryGetValue("display.upscaler",out value)&&String.Equals(value,"dlss",StringComparison.OrdinalIgnoreCase);
        bool fg=values.TryGetValue("frame.generator",out value)&&String.Equals(value,"dlss",StringComparison.OrdinalIgnoreCase);
        if(sr){
            values["display.upscaler"]="fsr";
            if(env!=null)env["LARP_UPSCALER"]="fsr";
            if(values.TryGetValue("display.mode",out value)&&String.Equals(value,"native",StringComparison.OrdinalIgnoreCase)){
                values["display.mode"]="quality";
                // The runtime expects the numeric Quality scale, not the INI preset name.
                if(env!=null)env["LARP_UPSCALER_SCALE"]=(2f/3f).ToString("R",CultureInfo.InvariantCulture);
            }
        }
        if(fg){
            values["frame.generator"]="default";
            values["frame.generation"]="off";
            if(env!=null){
                env["LARP_FRAME_GENERATOR"]="fsr";
                env["LARP_FRAME_GENERATION"]="off";
                env.Remove("LARP_XESS_FG");
            }
        }
        return sr||fg;
    }
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid iid,out IntPtr ptr);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Description {
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name;
        public uint Vendor,Device,Subsystem,Revision;
        public UIntPtr Video,System,Shared;
        public long Luid;
        public uint Flags;
    }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Enumerate(IntPtr factory,uint index,out IntPtr adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Describe(IntPtr adapter,out Description desc);
    [StructLayout(LayoutKind.Sequential)]
    struct LocalMemory { public ulong Budget,Usage,AvailableReservation,Reservation; }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int QueryMemory(IntPtr adapter,uint node,int group,out LocalMemory info);
    // IDXGIAdapter3::QueryVideoMemoryInfo, node zero, local segment. This is
    // the launcher's current process budget, never the game's measured use.
    static double LocalBudget(IntPtr adapter) {
        var iid=new Guid("645967a4-1392-4310-a798-8053ce3e93fd");
        IntPtr adapter3;
        if(Marshal.QueryInterface(adapter,ref iid,out adapter3)<0)return 0;
        try{
            LocalMemory memory;
            if(((QueryMemory)Slot(adapter3,14,typeof(QueryMemory)))(adapter3,0,0,out memory)<0)return 0;
            return Math.Floor(memory.Budget*100.0/1073741824.0)/100.0;
        }finally{Marshal.Release(adapter3);}
    }
    internal double RefreshBudget(){
        var current=Probe();
        return current!=null&&current.luid==luid?current.budgetGiB:0;
    }
    // Read the Windows display driver version only on export. A machine
    // can have multiple cards and stale driver entries. Never guess the
    // version when matching vendor/device entries disagree.
    internal static string DriverMatch(string pci,string hardware,string version){
        if(String.IsNullOrEmpty(pci)||String.IsNullOrEmpty(hardware)||
            !Regex.IsMatch(version??"",@"\A[0-9]{1,5}(?:\.[0-9]{1,5}){3}\z"))return null;
        return hardware.Equals(pci,StringComparison.OrdinalIgnoreCase)||
               hardware.StartsWith(pci+"&",StringComparison.OrdinalIgnoreCase)?version:null;
    }
    internal string DriverAtExport(){
        if(pciId==null)return null;
        try{
            using(var category=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}")){
                if(category==null)return null;
                string found=null;
                foreach(string index in category.GetSubKeyNames()){
                    if(!Regex.IsMatch(index,@"^[0-9]{4}$"))continue;
                    using(var key=category.OpenSubKey(index)){
                        if(key==null)continue;
                        string match=DriverMatch(pciId,key.GetValue("MatchingDeviceId") as string,key.GetValue("DriverVersion") as string);
                        if(match==null)continue;
                        if(found!=null&&match!=found)return null;
                        found=match;
                    }
                }
                return found;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
        return null;
    }
    static Delegate Slot(IntPtr com,int slot,Type type) {
        return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(com),slot*IntPtr.Size),type);
    }
    internal static Adapter Probe() {
        var id=new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        IntPtr factory;
        if(CreateDXGIFactory1(ref id,out factory)<0) return null;
        try {
            var enumerate=(Enumerate)Slot(factory,12,typeof(Enumerate));
            // Vodka's active GPU may differ on hybrid systems. Label the basis for this suggestion.
            Adapter best=null;ulong bestBytes=0;
            for(uint index=0;index<32;index++) {
                IntPtr adapter;
                if(enumerate(factory,index,out adapter)<0) break;
                try {
                    Description d;
                    if(((Describe)Slot(adapter,10,typeof(Describe)))(adapter,out d)<0 || (d.Flags&2)!=0) continue;
                    ulong bytes=d.Video.ToUInt64();
                    if(best==null || bytes>bestBytes) {
                        best=new Adapter(d.Name,d.Vendor,bytes){luid=d.Luid,budgetGiB=LocalBudget(adapter),
                            pciId=@"PCI\VEN_"+d.Vendor.ToString("X4")+"&DEV_"+d.Device.ToString("X4")};
                        bestBytes=bytes;
                    }
                } finally { Marshal.Release(adapter); }
            }
            return best;
        } finally { Marshal.Release(factory); }
    }
}

// Local machine inventory, using the same CPU and RAM sources as the original launcher.
internal sealed class SystemInfo {
    [StructLayout(LayoutKind.Sequential)]
    struct Memory { public uint length,load;public ulong total,available,page,freePage,virt,freeVirt,extended; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory status);
    public string cpu="",os="";
    public double ram;
    public int threads=Environment.ProcessorCount;
    // Sample at each check and launch, not when the window was constructed.
    // ullAvailPageFile is additional commit headroom, not free disk space.
    internal sealed class MemoryRoom {
        public ulong physicalMiB,commitMiB;
        public bool recommendLow;
        public MemoryRoom(ulong total,ulong available,ulong commit){
            physicalMiB=available>>20;
            commitMiB=commit>>20;
            recommendLow=(total>0 && total<=(16UL<<30)) || physicalMiB<4096 || commitMiB<10240;
        }
        public void Apply(System.Collections.Specialized.StringDictionary env){
            if(recommendLow && String.IsNullOrEmpty(env["BIGGOOSE_LOW_MEMORY"]))
                env["BIGGOOSE_LOW_MEMORY"]="1";
        }
    }
    internal static MemoryRoom SampleMemory(){
        var m=new Memory {length=(uint)Marshal.SizeOf(typeof(Memory))};
        return GlobalMemoryStatusEx(ref m)?new MemoryRoom(m.total,m.available,m.freePage):null;
    }
    public SystemInfo(){
        try{
            using(var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                if(key!=null)cpu=Regex.Replace(Convert.ToString(key.GetValue("ProcessorNameString")).Trim(),@"\s+"," ");
            using(var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")){
                int build;
                if(key!=null&&Int32.TryParse(Convert.ToString(key.GetValue("CurrentBuildNumber")),out build))
                    os="Windows "+(build>=22000?"11":build>=10240?"10":"")+" · "+build;
            }
        }catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}catch(IOException){}
        var mem=new Memory {length=(uint)Marshal.SizeOf(typeof(Memory))};
        if(GlobalMemoryStatusEx(ref mem))ram=Math.Round(mem.total/1073741824.0,1);
    }
}
