using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Linq;
using System.Text;

internal static class AddonChecks {
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static void Reject(Action action,string reason){
        try{action();}catch(Exception e){
            if(e.Message==reason||reason==""&&e is InvalidDataException)return;
            throw;
        }
        throw new Exception("Expected rejection "+reason);
    }
    static string Zip(string root,byte[] dll,params string[] names){
        string path=Path.Combine(root,Guid.NewGuid().ToString("N")+".zip");
        using(var file=File.Create(path))
        using(var archive=new ZipArchive(file,ZipArchiveMode.Create)){
            foreach(var name in names)using(var e=archive.CreateEntry(name).Open())e.Write(dll,0,dll.Length);
        }
        return path;
    }
    static void Offline(string root){
        Check(AddonFiles.Route("NVIDIA GeForce RTX 3060 Ti",true)=="openNR","legacy");
        Check(AddonFiles.Route("NVIDIA GeForce RTX 5090 Laptop GPU",true)=="nr","signed");
        Check(AddonFiles.Route("NVIDIA RTX PRO 6000 Blackwell Workstation Edition",true)=="nr","pro");
        Check(AddonFiles.Route("AMD Radeon RX 7900 XTX",false)=="","radeon");
        Check(AddonFiles.Route("GeForce GTX 1660",true)=="","gtx");
        foreach(string name in new[]{"../mod.asi","/mod.dll","CON.asi","C:/mod.dll","a/../b","stream:bits","dir\\a. ","x\u202E.dll"})
            Reject(()=>AddonFiles.SafeName(name),"UNSAFE");
        // This executable is x64. Mark a private copy as a DLL fixture. No loading or execution.
        var dll=File.ReadAllBytes(typeof(AddonChecks).Assembly.Location);
        int pe=BitConverter.ToInt32(dll,60);dll[pe+23]|=0x20;
        using(var p=new AddonFiles.Plan(root,"",CancellationToken.None)){
            p.Prepare("modFile",Zip(root,dll,"bin/Foo.asi","bin/Foo.ini","Bar.dll","Bar.json","setup.exe","evil.bat","other.ini"),n=>{});
            Check(p.Plugins().Length==2&&p.Settings().Length==2,"filter");
            Reject(()=>p.CommitMods(new[]{"../Foo.asi"},true),"FORMAT");
            Reject(()=>p.CommitMods(new[]{"Foo.asi","foo.ASI"},true),"FORMAT");
            p.CommitMods(new[]{"Foo.asi"},false);
            var files=Directory.GetFiles(Path.Combine(root,"mods"));
            Check(files.Length==2&&files.Any(f=>f.EndsWith("Foo.ini"))&&files.Any(f=>f.EndsWith("Foo.asi.disabled")),"selected only");
        }
        using(var p=new AddonFiles.Plan(root,"",CancellationToken.None)){
            p.Prepare("modFile",Zip(root,dll,"Bar.dll","Foo.asi"),n=>{});
            Reject(()=>p.CommitMods(p.Plugins(),true),"CONFLICT");
            Check(!File.Exists(Path.Combine(root,"mods","Bar.dll")),"atomic conflict");
        }
        using(var p=new AddonFiles.Plan(root,"",CancellationToken.None)){
            var raw=Path.Combine(root,"local.dll");
            File.WriteAllBytes(raw,dll);p.Prepare("modFile",raw,n=>{});
            var staged=Directory.GetFiles(Path.Combine(root,"launcher-data"),"*.part",SearchOption.AllDirectories).Single();
            File.AppendAllText(staged,"changed");
            Reject(()=>p.CommitMods(p.Plugins(),true),"HASH");
        }
        using(var p=new AddonFiles.Plan(root,"",CancellationToken.None)){
            p.Prepare("modFile",Path.Combine(root,"local.dll"),n=>{});
            p.CommitMods(p.Plugins(),true);
            Check(File.Exists(Path.Combine(root,"mods","local.dll")),"enabled file");
        }
        using(var p=new AddonFiles.Plan(root,"openNR",CancellationToken.None))
            Reject(()=>p.Prepare("modelFile",Zip(root,dll,"nvngx_dlssnr.dll"),n=>{}),"MODEL");
        Action<string,string> reject=(path,code)=>{
            using(var p=new AddonFiles.Plan(root,"",CancellationToken.None))
                Reject(()=>p.Prepare("modFile",path,n=>{}),code);
        };
        reject(Zip(root,dll,"../escape.asi"),"UNSAFE");
        reject(Zip(root,dll,"worldsmith.dll"),"PROXY");
        reject(Zip(root,dll,"bin/a.dll","A.DLL"),"DUP");
        reject(Zip(root,dll,"setup.exe"),"FORMAT");
        reject(Zip(root,new byte[200],"fake.asi"),"X64");
        var broken=Path.Combine(root,"broken.zip");File.WriteAllText(broken,"broken");reject(broken,"");
        Check(!Directory.GetDirectories(Path.Combine(root,"launcher-data"),"import-*").Any(),"staging cleanup");
        Check(ReleaseDownload.ValidRange("bytes 10-12/18",10,3,18)&&!ReleaseDownload.ValidRange("bytes 9-11/18",10,3,18),"response offsets");
        var sample=new byte[ReleaseDownload.Block*3+7];new Random(42).NextBytes(sample);
        string hash;using(var memory=new MemoryStream(sample))hash=UpdateTrust.Digest(memory);
        var dest=Path.Combine(root,"stream.bin");int starts=0,done=0;
        ReleaseDownload.ReadBlock read=(offset,count,t)=>{
            if(offset==42)Interlocked.Increment(ref starts);
            byte[] part=new byte[count];Buffer.BlockCopy(sample,(int)offset-42,part,0,count);return part;
        };
        using(var cancel=new CancellationTokenSource()){
            try{ReleaseDownload.GetBlocks(read,42,sample.Length,hash,root,dest,cancel.Token,n=>cancel.Cancel());throw new Exception("cancellation ignored");}
            catch(OperationCanceledException){}
        }
        Check(!File.Exists(dest),"partial data not installed");
        ReleaseDownload.GetBlocks(read,42,sample.Length,hash,root,dest,CancellationToken.None,n=>{Check(n>=done,"monotonic progress");done=n;});
        Check(starts==1&&done==99,"completed block reused");UpdateTrust.HashCheck(dest,hash);
        var bad=Path.Combine(root,"bad.bin");
        Reject(()=>ReleaseDownload.GetBlocks((a,b,c)=>new byte[b],42,sample.Length,hash,root,bad,CancellationToken.None,n=>{}),"");
        Check(!Directory.GetFiles(root,"*.part",SearchOption.AllDirectories).Any(),"corrupt cache invalidated");
        Console.WriteLine("PASS GPU routing, ZIP and DLL imports, malformed inputs, conflict and tamper checks, cancellation, resume, hash rejection");
    }
    static void Main(string[] args){
        var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"fixture-"+Guid.NewGuid().ToString("N"))).FullName;
        if(args.Length==2&&args[0]=="--offline-update"){
            var verified=UpdateFeed.Import(args[1],null,new Version("2.2.0.0"),root,CancellationToken.None,n=>{});
            UpdateTrust.HashCheck(Path.Combine(root,"package.zip"),verified.Hash);
            Reject(()=>UpdateFeed.Import(args[1],null,verified.Build,root,CancellationToken.None,n=>{}),"");
            var fake=Zip(root,new byte[384],"update.json","update.json.sig","payload.zip");
            var isolated=Directory.CreateDirectory(Path.Combine(root,"reject")).FullName;
            Reject(()=>UpdateFeed.Import(fake,null,new Version("2.2.0.0"),isolated,CancellationToken.None,n=>{}),"");
            UpdateTrust.HashCheck(Path.Combine(root,"package.zip"),verified.Hash);
            Console.WriteLine("PASS offline bundle "+verified.Tag+", signature, identical build rejection and fake bundle rejection");
            return;
        }
        if(args.Length==1&&args[0]=="--update"){
            var release=UpdateFeed.Check(new Version("2.2.0.0"),CancellationToken.None).candidate;
            Check(release!=null,"signed release expected");
            var cancel=new CancellationTokenSource();
            try{
                UpdateFeed.Download(release,root,cancel.Token,n=>{if(n>=15)cancel.Cancel();});
                throw new Exception("cancel ignored");
            }catch(OperationCanceledException){}
            int parts=Directory.GetFiles(root,"*.part",SearchOption.AllDirectories).Length;
            Check(parts>0&&!File.Exists(Path.Combine(root,"package.zip")),"resume cache");
            Console.WriteLine("Kept "+parts+" blocks after cancellation");
            UpdateFeed.Download(release,root,CancellationToken.None,n=>{});
            string zip=Path.Combine(root,"package.zip");
            UpdateTrust.HashCheck(zip,release.Hash);
            Check(Directory.GetFiles(root,"*.part",SearchOption.AllDirectories).Length==0,"cache cleanup");
            var other=Directory.CreateDirectory(Path.Combine(root,"local")).FullName;
            UpdateFeed.Import(zip,release,new Version("2.2.0.0"),other,CancellationToken.None,n=>{});
            UpdateTrust.HashCheck(Path.Combine(other,"package.zip"),release.Hash);
            Console.WriteLine("PASS signed "+release.Tag+" ZIP, resume, local import");
            return;
        }
        if(args.Length!=0){
            // Explicit opt-in only. Never load downloaded DLLs.
            Console.WriteLine("Isolated fixture "+root);
            string route=args[0]=="--blackwell"?"nr":"openNR";
            using(var p=new AddonFiles.Plan(root,route,CancellationToken.None)){
                p.Prepare("nr",args[0].StartsWith("--")?null:args[0],n=>{if(n%20==0)Console.WriteLine("download "+n);});
                p.CommitModel();
                Check(AddonFiles.ModelStatus(root,route)=="ready","NR digest");
                Check(AddonFiles.ModelStatus(root,route=="nr"?"openNR":"nr")=="missing","directory isolation");
                Console.WriteLine("PASS verified "+route);
            }
            if(args[0]=="--online"){
                foreach(string id in new[]{"radio","vice"}){
                    using(var p=new AddonFiles.Plan(root,"",CancellationToken.None)){
                        p.Prepare(id,null,n=>{});
                        Console.WriteLine("Preview "+id+" "+String.Join(", ",p.Plugins()));
                        p.CommitMods(p.Plugins(),false);
                        foreach(string file in p.Plugins())Check(File.Exists(Path.Combine(root,"mods",file+".disabled")),"disabled import");
                    }
                }
            }
            return;
        }
        Offline(root);
    }
}
