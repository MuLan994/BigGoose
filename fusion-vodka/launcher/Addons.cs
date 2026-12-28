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
    const string ViceHash="F28C4B142B94FF1127463A40EBEED7840BB9AD4F5985AED4BB51D05098B0F367";
    const string LegacyViceHash="4F49292FBBD9D245A2ABE21EE5958385A3C66D6228F0FE56C822621A4E96FC9E";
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
        case "vice":return new Package("0x000NULL/vicehook/releases/download/v0.31.0",
            "ViceHook-0.31.0-windows-x64.zip",16602907,ViceHash,924638352);
        case "housing":return new Package("pictoe/vice-living/releases/download/v1.18",
            "ViceLiving.zip",212950900,"F76BE78CEF06598FE6CB162361184C7FB36B9571F9AEDDD747213A3C9C115447",924532932);
        case "creator":return new Package("pictoe/character-creator/releases/download/v1.0",
            "CharacterCreator.zip",967614,"71D99F5D5406AB04206CB908DA0657EA8049727E32EAE7398D3A356D2A039A0C",920133270);
        case "life":return new Package("LivingPrism/LivingVice/releases/download/v8.0.0",
            "LivingVice-v8.0.0-win64.zip",396393,"20690B9242ED6BB9A60EF4EB03745C904712EF4C85FE30962C47AF2C1941CF8F",901311553);
        case "pocket":return new Package("tv7/DeepPockets/releases/download/v1.7.0",
            "DeepPockets-1.7.0.zip",1748356,"460C016EBE12FABECF48A7C78A9BE5F6D6CA3BF19A82640A614877D530569201",907349847);
        case "radio":return new Package("c4k3ss/GTA-VI-Spotify-Radio/releases/download/v0.3.3",
            "vi_radio.zip",513171,"5C2DAD7FB0F85A396C52DF0CB9ADE1DB6D9668092D4FF58827868A24E534FAAF",905726037);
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
    const string OfflineHash="E65BC0205A327161F047DBE93A28BA3D293E33CAAF93508E6BAB22197DD8AF23";
    const string ViseLoader="CCC77ABC8A6218F569892CDD03187A24827C39C20E79E6403F654E48FBC9DFDD";
    internal static string OfflinePack(string root){
        return Path.Combine(DirectoryUnder(root,"launcher",false),"offline-mods.zip");
    }
    static string Stamp(string root){
        return Path.Combine(DirectoryUnder(root,"launcher-data",false),"modpack-"+OfflineHash.Substring(0,16)+".ready");
    }
    internal static bool PendingPack(string root){
        return Attributes(OfflinePack(root)).HasValue&&!Attributes(Stamp(root)).HasValue;
    }
    internal static bool PackInstalled(string root){return Attributes(Stamp(root)).HasValue;}
    const long PackBytes=303325351;
    const string PackTag="v2.5.1";
    const string PackName="BigGoose-"+PackTag+"-mods.zip";
    const string PackUrl="https://github.com/MuLan994/BigGoose/releases/download/"+PackTag+"/"+PackName;
    static bool Matches(string path,string expected){
        if(!Attributes(path).HasValue)return false;
        using(var f=File.OpenRead(path))return Digest(f,CancellationToken.None)==expected;
    }
    internal static string ViseState(string root){
        string loader=Path.Combine(root,"xinput1_4.dll");
        try{
            bool active=Attributes(loader).HasValue;
            if(!active&&!Attributes(loader+".disabled").HasValue)return "missing";
            if(active&&Attributes(loader+".disabled").HasValue)return "conflict";
            if(!Matches(active?loader:loader+".disabled",ViseLoader)||
                !Matches(Path.Combine(root,"vise_core.dll"),"E6BE3DD322D589592863E6FE5FC70BD42A1553FD83CB18DC6ECC103776349CF3")||
                !Matches(Path.Combine(root,"ViceHook.dll"),"4DCA0B91E0B6816043AE2F21292849BA566F6AFBCFDD2FFD352B56145A00DE35"))
                return "conflict";
            return active?"on":"off";
        }catch(IOException){return "conflict";}catch(InvalidDataException){return "conflict";}catch(UnauthorizedAccessException){return "conflict";}
    }
    internal static void SwitchVise(string root,bool enable){
        if(ViseState(root)!=(enable?"off":"on"))throw new IOException("CONFLICT");
        if(!enable&&(File.Exists(Path.Combine(root,"plugins","DeepPockets.asi"))||
            File.Exists(Path.Combine(root,"mods","ViceLiving.asi"))))throw new IOException("VISE_USED");
        string loader=Path.Combine(root,"xinput1_4.dll");
        File.Move(enable?loader+".disabled":loader,enable?loader:loader+".disabled");
    }
    // Only the pinned pack may populate these folders. Existing files, including
    // active counterparts of disabled plugins, are never replaced.
    internal static void InstallOffline(string root,CancellationToken stop){
        if(!PendingPack(root))return;
        InstallPack(root,OfflinePack(root),stop,null);
    }
    internal static int InstallPack(string root,string source,CancellationToken stop,Action<int> progress){
        var dir=DirectoryUnder(root,"launcher-data",true);
        if(source!=null)return ExtractPack(root,source,stop,progress);
        string tmp=Path.Combine(dir,"mods-"+Guid.NewGuid().ToString("N")+".zip");
        try{
            if(new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace<PackBytes+(128L<<20))throw new IOException("SPACE");
            Action<int> downloading=p=>progress(Math.Min(79,p*4/5));
            try{ReleaseDownload.GetMirrored(PackUrl,null,PackBytes,0,PackBytes,OfflineHash,dir,tmp,stop,downloading,PackTag,PackName,DownloadRegion.ChinaFirst);}
            catch(ReleaseDownload.NoRanges){
                using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    UpdateFeed.ReadHttps(PackUrl,output,PackBytes,stop,downloading);
            }
            return ExtractPack(root,tmp,stop,progress);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    static int ExtractPack(string root,string source,CancellationToken stop,Action<int> progress){
        if(progress!=null)progress(80);
        using(var input=File.OpenRead(source)){
            if(input.Length!=PackBytes||Digest(input,stop)!=OfflineHash)throw new InvalidDataException("HASH");
            input.Position=0;
            using(var archive=new ZipArchive(input,ZipArchiveMode.Read,true)){
                if(new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace<archive.Entries.Sum(e=>e.Length)+(128L<<20))
                    throw new IOException("SPACE");
                var known=new Dictionary<string,string>(CI);
                var created=new Stack<string>();
                bool coop=File.Exists(Path.Combine(root,"launcher-data","Friendzone","Friendzone.exe"));
                bool external=ViseState(root)=="conflict"||(!File.Exists(Path.Combine(root,"xinput1_4.dll.disabled"))&&
                    !File.Exists(Path.Combine(root,"xinput1_4.dll"))&&
                    (File.Exists(Path.Combine(root,"vise_core.dll"))||File.Exists(Path.Combine(root,"ViceHook.dll"))));
                try{
                    int done=0;
                    foreach(var e in archive.Entries){
                        stop.ThrowIfCancellationRequested();
                        if(progress!=null&&done++%100==0)progress(81+18*done/archive.Entries.Count);
                        string name=SafeName(e.FullName);
                        if(coop&&e.FullName.StartsWith("launcher-data/Friendzone/"))continue;
                        if(external&&!(e.FullName.StartsWith("mods/")||e.FullName.StartsWith("launcher-data/")||
                            e.FullName.StartsWith("plugins/DeepPockets")||e.FullName=="plugins/ViceLivingLink.asi.disabled"||
                            e.FullName=="scripts/vice_living_phone.luau.disabled"))continue;
                        string folder=root;
                        var parts=e.FullName.Split('/');
                        foreach(var part in parts.Take(parts.Length-1)){
                            string key=Path.Combine(folder,part);
                            if(!known.TryGetValue(key,out folder))known[key]=folder=DirectoryUnder(Path.GetDirectoryName(key),part,true);
                        }
                        string dest=Path.Combine(folder,name);
                        if(Attributes(dest).HasValue||Attributes(name.EndsWith(".disabled",StringComparison.OrdinalIgnoreCase)?
                            dest.Substring(0,dest.Length-9):dest+".disabled").HasValue)continue;
                        string tmp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
                        try{
                            using(var src=e.Open())
                            using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                                src.CopyTo(output);
                                if(output.Length!=e.Length)throw new IOException("SIZE");
                            }
                            File.Move(tmp,dest);created.Push(dest);
                        }finally{if(File.Exists(tmp))File.Delete(tmp);}
                    }
                    stop.ThrowIfCancellationRequested();
                    if(!PackInstalled(root))using(File.Open(Stamp(root),FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
                    return created.Count;
                }catch{
                    foreach(var path in created)try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
                    throw;
                }
            }
        }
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

    static readonly string[] PhoneFiles={"plugins/ViceLivingLink.asi","scripts/vice_living_phone.luau"};
    static string BundleFolder(string name){return name=="DeepPockets"?"plugins":"mods";}
    internal static void RequireFramework(string root,string name){
        if((name=="DeepPockets"||name=="ViceLiving")&&File.Exists(Path.Combine(root,"xinput1_4.dll.disabled")))throw new IOException("VISE_OFF");
        if(name=="DeepPockets"){
            if(!File.Exists(Path.Combine(root,"vise_core.dll"))||!File.Exists(Path.Combine(root,"ViceHook.dll")))throw new IOException("NEED_VISE");
            return;
        }
        if(!File.Exists(Path.Combine(root,"mods","ViceHook.dll")))throw new IOException("NEED_HOOK");
        if(name=="ViceLiving" && (!File.Exists(Path.Combine(root,"vise_core.dll"))||
           !File.Exists(Path.Combine(root,"plugins","vise-luau.asi"))))throw new IOException("NEED_VISE");
    }
    internal static void ToggleBundle(string root,string name,bool enable){
        if(enable)RequireFramework(root,name);
        var paths=new List<string>{BundleFolder(name)+"/"+name+".asi"};
        if(name=="ViceLiving")paths.AddRange(PhoneFiles);
        var moves=new List<KeyValuePair<string,string>>();
        foreach(var rel in paths){
            var path=Path.Combine(DirectoryUnder(root,Path.GetDirectoryName(rel),false),Path.GetFileName(rel));
            var src=enable?path+".disabled":path;
            var dst=enable?path:path+".disabled";
            if(!Attributes(src).HasValue||Attributes(dst).HasValue)throw new IOException("CONFLICT");
            moves.Add(new KeyValuePair<string,string>(src,dst));
        }
        int done=0;
        try{foreach(var p in moves){File.Move(p.Key,p.Value);done++;}}
        catch{while(done>0){done--;File.Move(moves[done].Value,moves[done].Key);}throw;}
    }
    internal sealed partial class Plan {
        internal string bundle;
        string archivePath,bundleHash;
        // Only exact upstream ZIPs can supply nested resources. Never run their installers.
        int InstallBundle(bool enable){
            if(enable)RequireFramework(root,bundle);
            var folder=BundleFolder(bundle);
            var mods=DirectoryUnder(root,folder,true);
            string dest=Path.Combine(mods,bundle);
            var other=Path.Combine(DirectoryUnder(root,folder=="mods"?"plugins":"mods",false),bundle+".asi");
            if(Attributes(dest).HasValue||Attributes(other).HasValue||Attributes(other+".disabled").HasValue)
                throw new IOException("CONFLICT");
            var paths=new List<string>{folder+"/"+bundle+".asi"};
            if(bundle=="ViceLiving")paths.AddRange(PhoneFiles);
            var targets=new Dictionary<string,string>(CI);
            foreach(var rel in paths){
                var file=Path.Combine(DirectoryUnder(root,Path.GetDirectoryName(rel),true),Path.GetFileName(rel));
                if(Attributes(file).HasValue||Attributes(file+".disabled").HasValue)throw new IOException("CONFLICT");
                targets.Add(rel,enable?file:file+".disabled");
            }
            var staged=new Dictionary<string,string>(CI);
            var written=new List<string>();
            var dirs=new List<string>();
            var published=new Stack<KeyValuePair<string,string>>();
            string tree=Path.Combine(temp,"r");
            bool moved=false;
            try{
                using(var file=File.OpenRead(archivePath)){
                    if(Digest(file,stop)!=bundleHash)throw new InvalidDataException("HASH");
                    file.Position=0;
                    if(Attributes(tree).HasValue)throw new IOException("CONFLICT");
                    Directory.CreateDirectory(tree);dirs.Add(tree);
                    using(var zip=new ZipArchive(file,ZipArchiveMode.Read)){
                        string prefix=folder+"/"+bundle+"/";
                        foreach(var entry in zip.Entries){
                            stop.ThrowIfCancellationRequested();
                            string rel=entry.FullName;
                            SafeName(rel);
                            if(bundle=="DeepPockets"){
                                const string wrap="DeepPockets-1.7.0/";
                                if(!rel.StartsWith(wrap,StringComparison.Ordinal))throw new InvalidDataException("FORMAT");
                                rel=rel.Substring(wrap.Length);
                                if(rel.StartsWith("mods/",StringComparison.Ordinal))rel="plugins/"+rel.Substring(5);
                            }
                            if(targets.ContainsKey(rel)){
                                string p;
                                using(var s=entry.Open())p=Stage(s,entry.Length,128*MiB);
                                if(Plugin(rel))CheckPlugin(p);
                                staged.Add(rel,p);continue;
                            }
                            string sub;
                            if(rel.StartsWith(prefix,StringComparison.Ordinal))sub=rel.Substring(prefix.Length);
                            else if(rel=="LICENSE"||rel=="THIRD_PARTY.md"||rel=="LICENSE-Kerosene"||rel=="README.md"||rel.StartsWith("licenses/",StringComparison.Ordinal))sub=rel;
                            else continue;
                            string path=tree;
                            var parts=sub.Split('/');
                            for(int i=0;i<parts.Length-1;i++){
                                var next=Path.Combine(path,parts[i]);
                                if(!Directory.Exists(next))dirs.Add(next);
                                path=DirectoryUnder(path,parts[i],true);
                            }
                            path=Path.Combine(path,parts.Last());
                            using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                                written.Add(path);
                                using(var input=entry.Open())input.CopyTo(output);
                                if(output.Length!=entry.Length)throw new InvalidDataException("SIZE");
                            }
                        }
                    }
                }
                if(staged.Count!=targets.Count)throw new InvalidDataException("FORMAT");
                File.WriteAllText(Path.Combine(tree,".biggoose-bundle"),bundleHash);
                written.Add(Path.Combine(tree,".biggoose-bundle"));
                stop.ThrowIfCancellationRequested();
                Directory.Move(tree,dest);moved=true;
                foreach(var rel in paths.AsEnumerable().Reverse()){
                    File.Move(staged[rel],targets[rel]);
                    published.Push(new KeyValuePair<string,string>(targets[rel],staged[rel]));
                }
                return 1;
            }catch{
                foreach(var p in published)File.Move(p.Key,p.Value);
                if(moved)Directory.Move(dest,tree);
                foreach(var path in written)File.Delete(path);
                foreach(var dir in dirs.AsEnumerable().Reverse())if(Directory.Exists(dir))Directory.Delete(dir,false);
                throw;
            }
        }
    }
    internal sealed partial class Plan : IDisposable {
        readonly string root,temp,route;
        CancellationToken stop;
        internal void SetCommitToken(CancellationToken token){stop=token;}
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
            if(CI.Equals(name,"ultimate_dlc_unlock.dll"))throw new InvalidDataException("DARNER");
            if(CI.Equals(name,"DeepPockets.asi")||CI.Equals(name,"ViceLiving.asi")||CI.Equals(name,"CharacterCreator.asi"))throw new InvalidDataException("BUNDLE");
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
            string archiveDigest=null;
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
                    if(route==""&&(hash==Catalog("housing").hash||hash==Catalog("creator").hash||hash==Catalog("pocket").hash)){
                        bundle=hash==Catalog("pocket").hash?"DeepPockets":hash==Catalog("housing").hash?"ViceLiving":"CharacterCreator";
                        archivePath=local;bundleHash=hash;return;
                    }
                    archiveDigest=hash;
                    ReadArchive(f,hash==ViceHash||hash==LegacyViceHash);
                }else if(route!="")ModelInput(f,f.Length);
                else if(Plugin(name))PluginInput(name,f,f.Length);
                else throw new InvalidDataException("FORMAT");
            }
            if(contents.Count==0)throw new InvalidDataException(route!=""?"MODEL":"FORMAT");
            if(route=="")foreach(var file in contents.Values)
                using(var f=File.OpenRead(file))stagedHashes.Add(file,Digest(f,stop));
            if(archiveDigest==ViceHash){
                VerifyPinned("ViceHook.dll","81FAA8379DFF5AF0FBD7DE00AA120A9D9850E8A6C6912F29D3BA2862AC433ADC");
                VerifyPinned("ViceMenu.asi","70635DB9961DF160E433FB4684884271099DCCD2FAA967A7B2664D231F9F7342");
            }else if(archiveDigest==Catalog("radio").hash){
                VerifyPinned("vi_radio.asi","4C50211473A668181EA306D74473DB579556193F0B48757C3FA7138B2694030C");
            }
            stop.ThrowIfCancellationRequested();
        }
        void VerifyPinned(string name,string expected){
            string path;
            if(!contents.TryGetValue(name,out path)||stagedHashes[path]!=expected)throw new InvalidDataException("HASH");
        }
        internal string[] Plugins(){if(bundle!=null)return new[]{bundle+".asi"};return contents.Keys.Where(Plugin).ToArray();}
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
            if(bundle!=null){
                if(selected.Length!=1||selected[0]!=bundle+".asi")throw new InvalidDataException("FORMAT");
                return InstallBundle(enable);
            }
            var folder=DirectoryUnder(root,"mods",true);
            var moves=new Dictionary<string,string>(CI);
            foreach(var item in selected){
                // Resolve to the original vetted archive name, never use a caller path.
                var name=Plugins().FirstOrDefault(n=>CI.Equals(n,item));
                if(name==null)throw new InvalidDataException("FORMAT");
                if(enable&&CI.Equals(name,"LivingVice.asi"))RequireFramework(root,"LivingVice");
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
            bool pack=provider=="packFile"||provider=="pack";
            if(provider=="modelFile"||provider=="modFile"||provider=="packFile"){
                using(var picker=new OpenFileDialog()){
                    picker.Filter=pack?"BigGoose Mods (*.zip)|*.zip":model?"DLSS 5 NR (*.zip, *.dll)|*.zip;*.dll":"Mods (*.zip, *.asi, *.dll)|*.zip;*.asi;*.dll";
                    picker.RestoreDirectory=true;picker.CheckFileExists=true;
                    if(picker.ShowDialog(this)!=DialogResult.OK)return new {cancelled=true};
                    local=picker.FileName;
                }
            }else if(!pack)AddonFiles.Catalog(provider);
            addonJob.CancelAfter(TimeSpan.FromHours(4));
            plan=new AddonFiles.Plan(Root,route,token);
            var progress=new Progress<int>(p=>PostBrowserMessage(new {@event="addonProgress",job=Read(req,"ticket"),percent=p})) as IProgress<int>;
            if(pack||(provider=="modFile"&&new FileInfo(local).Length==303325351&&Path.GetExtension(local).Equals(".zip",StringComparison.OrdinalIgnoreCase))){
                int added=await Task.Run(()=>AddonFiles.InstallPack(Root,local,token,progress.Report),token);
                return new {pack=true,added=added};
            }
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
            return new {id=addonPreview.id,bundle=addonPreview.bundle,plugins=addonPreview.Plugins(),settings=addonPreview.Settings()};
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
    async Task<object> InstallMods(Dictionary<string,object> req){
        if(AddonLocked())throw new InvalidOperationException("BUSY");
        if(addonPreview==null||addonPreview.id!=Read(req,"id"))throw new IOException("STALE");
        var selected=json.Deserialize<string[]>(Read(req,"selection"));
        bool enable=Read(req,"mode")=="enable";
        if(enable&&Environment.GetEnvironmentVariable("LARP_NO_MODS")=="1")throw new IOException("NO_MODS");
        int count;
        if(addonPreview.bundle==null)count=addonPreview.CommitMods(selected,enable);
        else{
            addonJob=new CancellationTokenSource();
            addonPreview.SetCommitToken(addonJob.Token);
            try{count=await Task.Run(()=>addonPreview.CommitMods(selected,enable));}
            finally{
                addonJob.Dispose();addonJob=null;
                if(closeAfterAddon&&!IsDisposed)BeginInvoke(new Action(Close));
            }
        }
        DropPreview();
        return new {count=count,enabled=enable};
    }
}
