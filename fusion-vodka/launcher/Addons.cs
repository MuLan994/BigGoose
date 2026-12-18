using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Fixed providers, no URL, destination, or source path received from WebView.
// Keep the two NR files separate. Only the signed file belongs on the NGX path.
internal static class AddonFiles {
    internal const string Model="nvngx_dlssnr.dll";
    const string NativeHash="2BC19BC09A7B89DD44F73E2AC0108FCC586E2154BDD0830F242F4F040E28789F";
    const string CompatHash="CDFA6C1EC784867182164C7836F324F087B5C9F374D0C9FE46F54999FEABF3ED";
    const string ViceHash="4F49292FBBD9D245A2ABE21EE5958385A3C66D6228F0FE56C822621A4E96FC9E";
    const int MiB=1024*1024;
    internal static readonly StringComparer CI=StringComparer.OrdinalIgnoreCase;
    internal sealed class Package {
        internal readonly string url,api,hash;
        internal readonly long length;
        internal Package(string release,string file,long bytes,string digest,long asset){
            url="https://github.com/"+release+"/"+file;length=bytes;hash=digest;
            api="https://api.github.com/repos/"+release.Substring(0,release.IndexOf("/releases/",StringComparison.Ordinal))+"/releases/assets/"+asset;
        }
    }
    internal static Package Catalog(string id){
        switch(id){
        case "nr":return new Package("ShyVortex/dlss-unlocked/releases/download/NR-v0.10.11",
            "dlss-unlocked-standalone-NR-v0.10.11.zip",745405590,"CCDAEED76F8A1CF4247909B11635B79AA23A727012A7BAF867C8B4796F7488E4",875524704);
        case "vice":return new Package("0x000NULL/vicehook/releases/download/v0.14.2",
            "ViceHook-0.14.2-windows-x64.zip",8628036,ViceHash,897888108);
        case "radio":return new Package("c4k3ss/GTA-VI-Spotify-Radio/releases/download/v0.3.2",
            "vi_radio.zip",491619,"584084A054447BE11C2FEEAF8ACF4B81C7B57125A613427E28EC0C5FA742300A",875597258);
        default:throw new InvalidDataException("FORMAT");
        }
    }
    // Mirrors larp-gpu/src/dlss/nr/runtime.rs, independently of FG multipliers.
    internal static string Route(string name,bool nvidia){
        if(!nvidia || String.IsNullOrWhiteSpace(name))return "";
        var s=Regex.Replace(name.TrimEnd('\0').Trim().ToUpperInvariant(),@"\s+"," ");
        var match=Regex.Match(s,@"\bGEFORCE RTX ([2-5])0[1-9]\d(?:TI|D)?(?: |$)");
        if(match.Success)return match.Groups[1].Value=="5"?"nr":"openNR";
        s=Regex.Replace(s,@" (LAPTOP|MOBILE)( GPU)?$","");
        if(Regex.IsMatch(s,@"^(NVIDIA )?RTX PRO ((500|1000|2000|3000|4000|4500|5000|6000) BLACKWELL( GENERATION)?|4000 BLACKWELL SFF EDITION|6000 BLACKWELL (MAX-Q )?WORKSTATION EDITION)$"))return "nr";
        return Regex.IsMatch(s,@"^(NVIDIA )?RTX (A(400|500|1000|2000|3000|4000|4500|5000|5500|6000)|A1000 6GB|A2000 (8|12)GB|A3000 12GB|(2000|3000|3500|4000( SFF)?|5000|6000) ADA( GENERATION)?)$")?"openNR":"";
    }
    internal static string Folder(string route){
        if(route=="nr")return "dlss";
        if(route=="openNR")return "dlss-nr-compat";
        throw new InvalidDataException("GPU");
    }
    static string Expected(string route){return route=="nr"?NativeHash:CompatHash;}
    static string Digest(Stream data,CancellationToken stop){
        using(var sha=SHA256.Create()){
            var b=new byte[128*1024];int n;
            while((n=data.Read(b,0,b.Length))!=0){stop.ThrowIfCancellationRequested();sha.TransformBlock(b,0,n,b,0);}
            sha.TransformFinalBlock(b,0,0);
            return BitConverter.ToString(sha.Hash).Replace("-","");
        }
    }
    static FileAttributes? Attributes(string path){
        try{
            var a=File.GetAttributes(path);
            if((a&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("LINK");
            return a;
        }catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
    }
    static string DirectoryUnder(string root,string name,bool create){
        string path=Path.Combine(root,name);
        if(create&&!Attributes(path).HasValue)Directory.CreateDirectory(path);
        var a=Attributes(path);
        if(a.HasValue&&(a.Value&FileAttributes.Directory)==0)throw new IOException("CONFLICT");
        return path;
    }
    internal static string ModelStatus(string root,string route){
        if(route=="")return "unsupported";
        try{
            var path=Path.Combine(DirectoryUnder(root,Folder(route),false),Model);
            if(!Attributes(path).HasValue)return "missing";
            using(var f=File.OpenRead(path))
                return f.Length>0&&f.Length<=276162560&&Digest(f,CancellationToken.None)==Expected(route)?"ready":"invalid";
        }catch(IOException){return "blocked";}catch(UnauthorizedAccessException){return "blocked";}catch(InvalidDataException){return "blocked";}
    }
    internal static string SafeName(string path){
        if(String.IsNullOrWhiteSpace(path)||path.Length>512)throw new InvalidDataException("UNSAFE");
        var parts=path.Replace('\\','/').Split('/');
        foreach(var part in parts){
            if(String.IsNullOrWhiteSpace(part)||part.Length>150||part.EndsWith(".")||part.EndsWith(" ")||
               part.IndexOfAny(Path.GetInvalidFileNameChars())>=0||part.Any(c=>c>=0x202a&&c<=0x202e||c>=0x2066&&c<=0x2069)||
               Regex.IsMatch(part,@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|$)",RegexOptions.IgnoreCase))
                throw new InvalidDataException("UNSAFE");
        }
        return parts.Last();
    }
    static bool Plugin(string name){return Regex.IsMatch(name,@"^.+\.(asi|dll)$",RegexOptions.IgnoreCase);}
    static bool Reserved(string name){
        return Regex.IsMatch(name,@"^(worldsmith|xinput.*|dinput8|dxgi|d3d1[12]|dsound|winmm|version|vcruntime.*|nvngx.*|sl\..*|vicerpf_mods|mfgunlocker|WebView2Loader|opengl32|winhttp)\.(dll|asi)$",RegexOptions.IgnoreCase);
    }
    static void CheckPlugin(string path){
        // Parse the PE header as data. Never load plug-ins to inspect them.
        using(var reader=new BinaryReader(File.OpenRead(path))){
            var file=reader.BaseStream;
            if(file.Length<88||reader.ReadUInt16()!=0x5a4d)throw new InvalidDataException("X64");
            file.Position=60;long pe=reader.ReadUInt32();
            if(pe<64||pe>file.Length-26)throw new InvalidDataException("X64");
            file.Position=pe;
            if(reader.ReadUInt32()!=0x4550||reader.ReadUInt16()!=0x8664)throw new InvalidDataException("X64");
            file.Position=pe+20;int size=reader.ReadUInt16();
            if(size<112||pe+24+size>file.Length||(reader.ReadUInt16()&0x2000)==0||reader.ReadUInt16()!=0x20b)
                throw new InvalidDataException("X64");
        }
    }

    internal sealed class Plan : IDisposable {
        readonly string root,temp,route;
        readonly CancellationToken stop;
        readonly Dictionary<string,string> contents=new Dictionary<string,string>(CI);
        readonly Dictionary<string,string> stagedHashes=new Dictionary<string,string>(CI);
        readonly List<string> files=new List<string>();
        long expanded;
        public readonly string id=Guid.NewGuid().ToString("N");
        internal Plan(string home,string backend,CancellationToken token){
            root=home;route=backend;stop=token;
            var parent=DirectoryUnder(root,"launcher-data",true);
            temp=DirectoryUnder(parent,"import-"+id,true);
        }
        string NewFile(){
            string p=Path.Combine(temp,Guid.NewGuid().ToString("N")+".part");
            files.Add(p);return p;
        }
        public void Dispose(){
            try{
                if(!Attributes(temp).HasValue)return;
                foreach(var path in files)File.Delete(path);
                Directory.Delete(temp,false);
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidDataException){}
        }
        string Stage(Stream input,long length,long max){
            if(length<=0||length>max||(expanded+=length)>576L*MiB)throw new InvalidDataException("SIZE");
            string path=NewFile();
            using(var o=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                var buf=new byte[131072];int n;
                while((n=input.Read(buf,0,buf.Length))!=0){
                    stop.ThrowIfCancellationRequested();
                    if((length-=n)<0)throw new InvalidDataException("SIZE");
                    o.Write(buf,0,n);
                }
                if(length!=0)throw new InvalidDataException("SIZE");
            }
            return path;
        }
        void ModelInput(Stream input,long length){
            var path=Stage(input,length,276162560);
            using(var f=File.OpenRead(path)){
                if(Digest(f,stop)==Expected(route))contents[Model]=path;
            }
        }
        void PluginInput(string name,Stream input,long length){
            if(Reserved(name))throw new InvalidDataException("PROXY");
            if(contents.ContainsKey(name))throw new InvalidDataException("DUP");
            string path=Stage(input,length,128*MiB);CheckPlugin(path);contents.Add(name,path);
        }
        void ReadArchive(Stream input,bool vice){
            using(var z=new ZipArchive(input,ZipArchiveMode.Read,true)){
                if(z.Entries.Count>1024)throw new InvalidDataException("SIZE");
                var names=new Dictionary<string,ZipArchiveEntry>(CI);
                foreach(var e in z.Entries){
                    string full=e.FullName.Replace('\\','/');
                    string name=SafeName(full.EndsWith("/")?full.Substring(0,full.Length-1):full);
                    if(((e.ExternalAttributes>>16)&0xf000)==0xa000||(e.ExternalAttributes&1024)!=0)throw new InvalidDataException("UNSAFE");
                    if(full.EndsWith("/"))continue;
                    if(route!=""){
                        if(CI.Equals(name,Model)){
                            using(var stream=e.Open())ModelInput(stream,e.Length);
                            if(contents.Count!=0)return;
                        }
                        continue;
                    }
                    if(vice&&full!="bin/ViceHook.dll"&&full!="bin/ViceMenu.asi")continue;
                    if(!Plugin(name)&&!Regex.IsMatch(name,@"\.(ini|json|toml)$",RegexOptions.IgnoreCase))continue;
                    if(names.ContainsKey(name))throw new InvalidDataException("DUP");
                    names.Add(name,e);
                }
                if(route!="")return;
                foreach(var p in names.Where(p=>Plugin(p.Key))){
                    if(contents.Count>=32)throw new InvalidDataException("SIZE");
                    using(var stream=p.Value.Open())PluginInput(p.Key,stream,p.Value.Length);
                }
                foreach(var p in names.Where(p=>!Plugin(p.Key))){
                    var stem=Path.GetFileNameWithoutExtension(p.Key);
                    if(!contents.ContainsKey(stem+".dll")&&!contents.ContainsKey(stem+".asi"))continue;
                    using(var stream=p.Value.Open())contents.Add(p.Key,Stage(stream,p.Value.Length,MiB));
                }
            }
        }
        // Deflated member spans for the immutable NR-v0.10.11 standalone ZIP.
        // Validate the compressed bytes before inflation and the DLL afterwards.
        void DownloadModel(Package pkg,string path,Action<int> progress){
            bool legacy=route=="openNR";
            string hash=legacy?"3279A2A1F859D025078A65FC51EB663706EFC65F5EF1514DA6C1CAEF0FC9414A":
                               "C77E227744FAB45E3E1A4CEA0D6693978F6EFF69A13358D207544161CA8966C2";
            ReleaseDownload.Get(pkg.url,pkg.api,
                pkg.length,legacy?6628067:546782223,legacy?192378673:182609524,hash,
                Path.GetDirectoryName(temp),path,stop,progress);
            using(var file=File.OpenRead(path))
            using(var stream=new DeflateStream(file,CompressionMode.Decompress))
                ModelInput(stream,legacy?276162560:266424944);
            if(!contents.ContainsKey(Model))throw new InvalidDataException("MODEL");
        }
        internal void Prepare(string provider,string local,Action<int> progress){
            Package pkg=null;
            if(local==null){
                pkg=Catalog(provider);
                if((provider=="nr")!=(route!=""))throw new InvalidDataException("FORMAT");
                local=NewFile();
                if(route!=""){
                    try{DownloadModel(pkg,local,progress);return;}
                    catch(ReleaseDownload.NoRanges){throw new IOException("RANGE");}
                }
                try{
                    ReleaseDownload.Get(pkg.url,pkg.api,pkg.length,0,pkg.length,pkg.hash,
                        Path.GetDirectoryName(temp),local,stop,progress);
                }catch(ReleaseDownload.NoRanges){
                    using(var f=new FileStream(local,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        UpdateFeed.ReadHttps(pkg.url,f,pkg.length,stop,progress);
                }
            }
            stop.ThrowIfCancellationRequested();
            if(!Attributes(local).HasValue)throw new FileNotFoundException();
            using(var f=File.OpenRead(local)){
                if(f.Length>1024L*MiB)throw new InvalidDataException("SIZE");
                var name=SafeName(Path.GetFileName(local));
                if(pkg!=null||CI.Equals(Path.GetExtension(name),".zip")){
                    progress(99);
                    string hash=Digest(f,stop);
                    if(pkg!=null&&hash!=pkg.hash)throw new InvalidDataException("HASH");
                    f.Position=0;
                    ReadArchive(f,hash==ViceHash);
                }else if(route!="")ModelInput(f,f.Length);
                else if(Plugin(name))PluginInput(name,f,f.Length);
                else throw new InvalidDataException("FORMAT");
            }
            if(contents.Count==0)throw new InvalidDataException(route!=""?"MODEL":"FORMAT");
            if(route=="")foreach(var file in contents.Values)
                using(var f=File.OpenRead(file))stagedHashes.Add(file,Digest(f,stop));
            stop.ThrowIfCancellationRequested();
        }
        internal string[] Plugins(){return contents.Keys.Where(Plugin).ToArray();}
        internal string[] Settings(){return contents.Keys.Where(k=>!Plugin(k)).ToArray();}
        internal void CommitModel(){
            var dest=Path.Combine(DirectoryUnder(root,Folder(route),true),Model);
            var staged=contents[Model];
            using(var f=new FileStream(staged,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                if(Digest(f,stop)!=Expected(route))throw new InvalidDataException("HASH");
                stop.ThrowIfCancellationRequested();
                if(Attributes(dest).HasValue)File.Replace(staged,dest,dest+"."+id+".bak");
                else File.Move(staged,dest);
            }
        }
        internal int CommitMods(string[] selected,bool enable){
            if(route!=""||selected==null||selected.Length==0||selected.Distinct(CI).Count()!=selected.Length)throw new InvalidDataException("FORMAT");
            var folder=DirectoryUnder(root,"mods",true);
            var moves=new Dictionary<string,string>(CI);
            foreach(var item in selected){
                // Resolve to the original vetted archive name, never use a caller path.
                var name=Plugins().FirstOrDefault(n=>CI.Equals(n,item));
                if(name==null)throw new InvalidDataException("FORMAT");
                var target=Path.Combine(folder,name);
                if(Attributes(target).HasValue||Attributes(target+".disabled").HasValue)
                    throw new IOException("CONFLICT");
                moves.Add(enable?target:target+".disabled",contents[name]);
            }
            foreach(var name in Settings()){
                if(!selected.Any(p=>CI.Equals(Path.GetFileNameWithoutExtension(p),Path.GetFileNameWithoutExtension(name))))continue;
                var target=Path.Combine(folder,name);
                if(!Attributes(target).HasValue)moves.Add(target,contents[name]);
            }
            var moved=new Stack<KeyValuePair<string,string>>();
            try{
                foreach(var pair in moves){
                    if(!Attributes(pair.Value).HasValue)throw new IOException();
                    using(var f=new FileStream(pair.Value,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                        if(Digest(f,stop)!=stagedHashes[pair.Value])throw new InvalidDataException("HASH");
                        File.Move(pair.Value,pair.Key);
                    }
                    moved.Push(pair);
                }
            }catch{
                foreach(var pair in moved)File.Move(pair.Key,pair.Value);
                throw;
            }
            return selected.Length;
        }
    }
}

internal sealed partial class Launcher {
    CancellationTokenSource addonJob;
    bool closeAfterAddon;
    Dictionary<string,Library> CheckedLibraries(){
        var libs=Libraries();
        libs["nr"]=NrComponent("nr");
        libs["openNR"]=NrComponent("openNR");
        return libs;
    }
    AddonFiles.Plan addonPreview;
    string NrRoute(){return adapter==null?"":AddonFiles.Route(adapter.name,adapter.nvidia);}
    string checkedRoute="",checkedStamp="";
    static string ModelStamp(string route){
        var info=new FileInfo(Path.Combine(Root,AddonFiles.Folder(route),AddonFiles.Model));
        return info.Exists?info.Length+"/"+info.LastWriteTimeUtc.Ticks:"";
    }
    Library NrComponent(string route){
        bool ready=checkedRoute==route&&checkedStamp!=""&&checkedStamp==ModelStamp(route);
        return new Library{ready=ready,missing=ready?new string[0]:new[]{AddonFiles.Model}};
    }
    async Task<object> NrStatus(){
        var route=NrRoute();
        var before=route==""?"":ModelStamp(route);
        var status=await Task.Run(()=>AddonFiles.ModelStatus(Root,route));
        if(route!=NrRoute()||route!=""&&before!=ModelStamp(route))return new {route=route,status="changed"};
        checkedRoute=route;checkedStamp=status=="ready"?before:"";
        return new {route=route,status=status};
    }
    void DropPreview(){
        var plan=addonPreview; addonPreview=null;
        if(plan!=null)plan.Dispose();
    }
    bool AddonLocked(){return addonJob!=null||download!=null||AdvancedLocked()||changingHeap||updateExit||probeId!=null;}
    async Task<object> PrepareAddon(Dictionary<string,object> req){
        if(AddonLocked())throw new InvalidOperationException("BUSY");
        string provider=Read(req,"provider");
        bool model=provider=="nr"||provider=="modelFile";
        string route=model?NrRoute():"";
        if(model&&route=="")throw new InvalidOperationException("GPU");
        DropPreview();
        AddonFiles.Plan plan=null;
        addonJob=new CancellationTokenSource();
        var token=addonJob.Token;
        try{
            string local=null;
            if(provider=="modelFile"||provider=="modFile"){
                using(var picker=new OpenFileDialog()){
                    picker.Filter=model?"DLSS 5 NR (*.zip, *.dll)|*.zip;*.dll":"Mods (*.zip, *.asi, *.dll)|*.zip;*.asi;*.dll";
                    picker.RestoreDirectory=true;picker.CheckFileExists=true;
                    if(picker.ShowDialog(this)!=DialogResult.OK)return new {cancelled=true};
                    local=picker.FileName;
                }
            }else AddonFiles.Catalog(provider);
            addonJob.CancelAfter(TimeSpan.FromHours(4));
            plan=new AddonFiles.Plan(Root,route,token);
            var progress=new Progress<int>(p=>PostBrowserMessage(new {@event="addonProgress",job=Read(req,"ticket"),percent=p})) as IProgress<int>;
            await Task.Run(()=>plan.Prepare(provider,local,progress.Report),token);
            token.ThrowIfCancellationRequested();
            if(AdvancedLocked()||updateExit||changingHeap)throw new InvalidOperationException("BUSY");
            if(model){
                if(route!=NrRoute())throw new InvalidOperationException("GPU");
                await Task.Run(()=>plan.CommitModel(),token);
                checkedRoute=route;checkedStamp=ModelStamp(route);
                return new {installed=true,route=route};
            }
            addonPreview=plan;plan=null;
            return new {id=addonPreview.id,plugins=addonPreview.Plugins(),settings=addonPreview.Settings()};
        }catch(Exception ex){
            if(token.IsCancellationRequested)return new {cancelled=true};
            if(ex is System.Net.WebException)throw new IOException("NETWORK");
            if(ex is UnauthorizedAccessException)throw new IOException("ACCESS");
            if(ex is InvalidDataException && !Regex.IsMatch(ex.Message,"^[A-Z0-9_]+$"))throw new IOException("FORMAT");
            throw;
        }finally{
            if(plan!=null)plan.Dispose();
            addonJob.Dispose();addonJob=null;
            if(closeAfterAddon&&!IsDisposed)BeginInvoke(new Action(Close));
        }
    }
    object InstallMods(Dictionary<string,object> req){
        if(AddonLocked())throw new InvalidOperationException("BUSY");
        if(addonPreview==null||addonPreview.id!=Read(req,"id"))throw new IOException("STALE");
        var selected=json.Deserialize<string[]>(Read(req,"selection"));
        bool enable=Read(req,"mode")=="enable";
        if(enable&&Environment.GetEnvironmentVariable("LARP_NO_MODS")=="1")throw new IOException("NO_MODS");
        int count=addonPreview.CommitMods(selected,enable);
        DropPreview();
        return new {count=count,enabled=enable};
    }
}
