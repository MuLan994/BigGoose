using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Collections.Generic;
internal static class TransferChecks {
    static void Check(bool b,string msg){ if(!b)throw new Exception(msg); }
    static string Source(Transfers transfer,string path,string kind){
        var json=new JavaScriptSerializer();
        var o=json.Deserialize<Dictionary<string,object>>(json.Serialize(transfer.Scan("7952987A",path)));
        var items=(System.Collections.ArrayList)o["items"];
        return items.Cast<Dictionary<string,object>>().Single(a=>(string)a["kind"]==kind)["id"].ToString();
    }
    static void Record(string file,string magic,string value){
        using(var w=new BinaryWriter(File.Create(file))){
            w.Write(Encoding.ASCII.GetBytes(magic));
            w.Write(value.Length);
            w.Write(Encoding.ASCII.GetBytes(value));
        }
    }
    // Optional, deterministic and local-only. Windows process I/O counters measure
    // logical bytes, not disk traffic. Do not enforce timing thresholds in CI.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct Counters {
        public ulong reads,writes,other,readBytes,writeBytes,otherBytes;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetProcessIoCounters(IntPtr process,out Counters result);
    static void Measure(string name,Action action){
        Counters before,after;
        using(var process=System.Diagnostics.Process.GetCurrentProcess()){
            if(!GetProcessIoCounters(process.Handle,out before))throw new IOException("I/O counters unavailable");
            var timer=System.Diagnostics.Stopwatch.StartNew();
            action();timer.Stop();
            if(!GetProcessIoCounters(process.Handle,out after))throw new IOException("I/O counters unavailable");
            Console.WriteLine("{0} {1}ms read={2}B wrote={3}B otherOps={4}",name,timer.ElapsedMilliseconds,
                after.readBytes-before.readBytes,after.writeBytes-before.writeBytes,after.other-before.other);
        }
    }
    static void Benchmark(string temp){
        string from=Path.Combine(temp,"benchmark-old"),to=Path.Combine(temp,"benchmark-new");
        string p=Directory.CreateDirectory(Path.Combine(from,"pipelines")).FullName;
        string s=Directory.CreateDirectory(Path.Combine(from,"7952987A","saves")).FullName;
        Directory.CreateDirectory(to);
        var rng=new Random(127);
        var slot=new byte[65536];
        for(int i=0;i<128;i++){
            rng.NextBytes(slot);File.WriteAllBytes(Path.Combine(s,i+".sav"),slot);
        }
        foreach(bool shaders in new[]{true,false}){
            var buffer=new byte[shaders?8192:1024];
            using(var w=new BinaryWriter(File.Create(Path.Combine(p,shaders?"created-shaders.bin":"created-pipelines.bin")))){
                w.Write(Encoding.ASCII.GetBytes(shaders?"VICPSHD1":"VICPSOS1"));
                for(int i=0;i<8192;i++){
                    rng.NextBytes(buffer);w.Write(buffer.Length);w.Write(buffer);
                }
            }
        }
        // Manual scan only: never enumerate user directories during benchmarks.
        string tree=Directory.CreateDirectory(Path.Combine(temp,"synthetic-tree")).FullName;
        for(int i=0;i<512;i++)Directory.CreateDirectory(Path.Combine(tree,"branch-"+(i/32),"leaf-"+i));
        var tr=new Transfers(to);
        for(int i=0;i<3;i++)Measure("manual-scan",()=>tr.Scan("7952987A",tree));
        string id=Source(tr,p,"cache");
        Measure("pipeline-new",()=>tr.Import(id,"7952987A"));
        for(int i=0;i<3;i++)Measure("pipeline-repeat",()=>tr.Import(id,"7952987A"));
        using(var w=new BinaryWriter(File.Open(Path.Combine(p,"created-shaders.bin"),FileMode.Append))){
            w.Write(slot.Length);w.Write(slot);
        }
        id=Source(tr,p,"cache");
        Measure("pipeline-incremental",()=>tr.Import(id,"7952987A"));
        id=Source(tr,s,"save");
        for(int i=0;i<3;i++)Measure("save",()=>tr.Import(id,"7952987A"));
    }
    static void Records(string file,string magic,params byte[][] records){
        using(var w=new BinaryWriter(File.Create(file))){
            w.Write(Encoding.ASCII.GetBytes(magic));
            foreach(var bytes in records){w.Write(bytes.Length);w.Write(bytes);}
        }
    }
    static void AssertUsage(Func<object> read,long index,long blob,long shader,long other,bool partial){
        var values=Json(read());
        Check(values.Count==5&&Convert.ToInt64(values["indexBytes"])==index&&Convert.ToInt64(values["blobBytes"])==blob
            &&Convert.ToInt64(values["shaderBytes"])==shader&&Convert.ToInt64(values["otherBytes"])==other
            &&(bool)values["partial"]==partial,"cache usage "+new JavaScriptSerializer().Serialize(values));
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    [return:System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.U1)]
    static extern bool CreateSymbolicLink(string path,string target,int flags);
    static void CacheUsage(string temp){
        string root=Path.Combine(temp,"usage"),cache=Path.Combine(root,"cache"),p=Path.Combine(cache,"pipelines");
        var t=new Transfers(root);
        var local=t.PrepareCacheUsage("",null);
        AssertUsage(local,0,0,0,0,false);
        Check(!Directory.Exists(root),"measurement created a cache directory");
        Action<string,int> put=(file,n)=>{
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllBytes(file,new byte[n]);
        };
        put(Path.Combine(p,"created-shaders.bin"),10);
        put(Path.Combine(p,"created-pipelines.bin"),20);
        put(Path.Combine(p,"drawn-pipelines.txt"),30);
        put(Path.Combine(p,"quad-pipelines.txt"),40);
        string blob=Path.Combine(p,"blobs","af","payload");
        put(blob,50);
        put(Path.Combine(p,"blobs","warm-manifest-v2-stub.bin"),60);
        put(Path.Combine(p,"blobs-host","deep","nested","file"),70);
        put(Path.Combine(cache,"shaders","ff","vsh"),80);
        put(Path.Combine(cache,"images","cache.dll"),90);
        put(Path.Combine(cache,"dstorage","data.bin"),100);
        foreach(string ignored in new[]{"other","blobsnot","save","shaders"})put(Path.Combine(p,ignored,"hidden"),800);
        put(Path.Combine(p,"unrelated.txt"),900);
        put(Path.Combine(cache,"backup","other"),1000);
        using(var handle=File.Open(blob,FileMode.Open,FileAccess.Read,FileShare.None))
            AssertUsage(local,100,180,80,190,false);
        int calls=0;
        var cancelled=Json(t.PrepareCacheUsage("",()=>++calls==3)());
        Check((bool)cancelled["partial"]&&calls==3,"cache measurement did not stop promptly");
        File.SetAttributes(blob,FileAttributes.Offline);
        try{AssertUsage(local,100,130,80,190,true);}
        finally{File.SetAttributes(blob,FileAttributes.Normal);}
        var link=Path.Combine(p,"blobs","linked");
        if(CreateSymbolicLink(link,Path.Combine(cache,"backup"),3)||CreateSymbolicLink(link,Path.Combine(cache,"backup"),1)){
            try{AssertUsage(local,100,180,80,190,true);}
            finally{Directory.Delete(link);}
        }else Console.WriteLine("Directory symlink test unavailable on this host (Win32 {0}).",System.Runtime.InteropServices.Marshal.GetLastWin32Error());

        string old=Path.Combine(temp,"old-usage","cache"),found=Path.Combine(old,"pipelines");
        Directory.CreateDirectory(found);
        File.WriteAllText(Path.Combine(found,"drawn-pipelines.txt"),new string('a',32));
        put(Path.Combine(found,"blobs-pix","x"),36);
        put(Path.Combine(old,"shaders","vsh"),17);
        var id=Source(t,found,"cache");
        var deferred=t.PrepareCacheUsage(id,null);
        Source(t,found,"cache"); // Replaces this ID. Already captured work still has the correct folder.
        AssertUsage(deferred,32,36,17,0,false);
        string save=Path.Combine(temp,"usage-save","7952987A");
        put(Path.Combine(save,"saves","slot"),15);
        foreach(var invalid in new[]{found,"unknown",id,Source(t,save,"save")}){
            try{t.PrepareCacheUsage(invalid,null);throw new Exception("accepted invalid ID "+invalid);}
            catch(InvalidDataException){}
        }
        string renamed=Path.Combine(old,"pipelines-imported");
        Directory.Move(found,renamed);
        Check((bool)Json(deferred())["partial"],"missing scanned folder should mark its measurement partial");
        var another=new Transfers(root);
        AssertUsage(another.PrepareCacheUsage(Source(another,renamed,"cache"),null),32,36,0,0,false);
        Console.WriteLine("Cache usage: scopes, locked files, exclusions, partial results, cancellation and ID checks passed.");
    }
    static Dictionary<string,object> Json(object value){
        var json=new JavaScriptSerializer();
        return json.Deserialize<Dictionary<string,object>>(json.Serialize(value));
    }
    // Emulate an entire PC below the test folder. All configured directories
    // except the game live under AppData, deliberately skipped by the generic walk.
    static void Discovery(string temp){
        const string title="7952987A",index="created-pipelines.bin",shader="created-shaders.bin",history="drawn-pipelines.txt";
        string drive=Directory.CreateDirectory(Path.Combine(temp,"drive")).FullName;
        string app=Path.Combine(drive,"Users","T","AppData"),deep=Path.Combine(drive,@"a\b\c\d\e\f\g\h\i\j\k\bundle");
        string target=Directory.CreateDirectory(Path.Combine(drive,"current","Biggoose")).FullName;
        var scope=new Transfers.SearchScope{
            drives=new[]{drive},local=Path.Combine(app,"Local"),roaming=Path.Combine(app,"Roaming"),
            game=Directory.CreateDirectory(Path.Combine(deep,"game")).FullName,
            pipeline=Path.Combine(app,"explicit"),cache=Path.Combine(app,"cache-home"),data=Path.Combine(app,"saved")
        };
        var json=new JavaScriptSerializer();
        Func<object,Dictionary<string,object>> fields=o=>json.Deserialize<Dictionary<string,object>>(json.Serialize(o));
        var expected=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Action<string> make=folder=>{
            Directory.CreateDirectory(folder);
            Record(Path.Combine(folder,shader),"VICPSHD1","shader");
            Record(Path.Combine(folder,index),"VICPSOS1","index");
        };
        string old=Path.Combine(scope.local,"FusionLarp"),tauri=Path.Combine(scope.roaming,"app.skuza.vodka");
        string renamed=Path.Combine(app,"custom"),cache=Path.Combine(app,"other-cache"),data=Path.Combine(app,"other-data");
        foreach(var folder in new[]{Path.Combine(scope.local,"larp","cache","pipelines"),Path.Combine(old,"cache","pipelines-imported-1"),
            Path.Combine(tauri,"cache","pipelines"),Path.Combine(deep,"Biggoose","cache","pipelines"),
            Path.Combine(drive,"games","Vodka","cache","pipelines"),Path.Combine(scope.cache,"pipelines"),
            scope.pipeline,renamed,Path.Combine(cache,"pipelines")}){
            expected.Add(folder);make(folder);
        }
        Records(Path.Combine(renamed,index),"VICPSOS1");
        var outside=Path.Combine(temp,"outside","pipelines");
        make(outside);
        Directory.CreateDirectory(Path.Combine(scope.local,"Vodka"));
        File.WriteAllText(Path.Combine(scope.local,"Vodka","launcher-config.json"),json.Serialize(new{paths=new{cacheDir=outside}}));
        File.WriteAllText(Path.Combine(old,"launcher-settings.json"),json.Serialize(new{pipelineCacheDirectory=renamed}));
        File.WriteAllText(Path.Combine(tauri,"launcher-config.json"),json.Serialize(new{paths=new{cacheDir=cache,dataDir=data}}));
        foreach(string location in new[]{scope.data,data}){
            var slot=Path.Combine(location,title);
            Directory.CreateDirectory(Path.Combine(slot,"saves"));File.WriteAllText(Path.Combine(slot,"saves","1.sav"),"save");
            expected.Add(slot);
        }
        string good=Directory.CreateDirectory(Path.Combine(old,"cache","pipelines-imported-log")).FullName;
        expected.Add(good);
        File.WriteAllLines(Path.Combine(good,history),new[]{"bad",new string('A',32),new string('a',32)});
        File.WriteAllText(Path.Combine(good,"blobs-windows-v1-ignored"),"device");
        string bad=Directory.CreateDirectory(Path.Combine(old,"cache","pipelines-invalid")).FullName;
        File.WriteAllLines(Path.Combine(bad,history),new[]{new string('z',32),"short"});
        string missing=Directory.CreateDirectory(Path.Combine(old,"cache","pipelines-incomplete")).FullName;
        Record(Path.Combine(missing,index),"VICPSOS1","solo");
        File.WriteAllText(Path.Combine(missing,history),new string('b',32));
        string native=Directory.CreateDirectory(Path.Combine(scope.local,"larp","cache","pipelines-native")).FullName;
        File.WriteAllText(Path.Combine(native,"blobs-windows-v1-only"),"native");
        make(Path.Combine(drive,"migration-backups","pipelines"));
        string dest=Path.Combine(target,"cache","pipelines");make(dest);
        var x=new Transfers(target);
        Func<string,Dictionary<string,object>> scan=selected=>fields(x.Scan(title,selected,null,scope));
        var results=scan(null);
        var items=((System.Collections.ArrayList)results["items"]).Cast<Dictionary<string,object>>().ToArray();
        var paths=items.Select(i=>(string)i["path"]).ToArray();
        var vk=((System.Collections.ArrayList)results["vodka"]).Cast<Dictionary<string,object>>().Single();
        Check((string)vk["source"]==(string)items.Single(i=>(string)i["path"]==Path.Combine(cache,"pipelines"))["id"],"Vodka origin");
        Check(items.Length==expected.Count&&expected.SetEquals(paths),"unexpected directories: "+String.Join(",",paths.Except(expected).Concat(expected.Except(paths))));
        var progress=fields(x.Progress());
        Check((string)progress["stage"]=="idle"&&(int)progress["visited"]==(int)results["visited"]&&(int)results["visited"]>0
            &&!(bool)results["partial"]&&(int)progress["saves"]==2&&(int)progress["caches"]==expected.Count-2,"progress totals");
        var draw=items.Single(i=>(string)i["format"]=="history");
        Check((string)draw["path"]==good&&((int)draw["count"])==1,"history-only cache");
        var existing=File.ReadAllBytes(Path.Combine(dest,index));
        x.Import((string)draw["id"],title);
        Check(File.ReadAllBytes(Path.Combine(dest,index)).SequenceEqual(existing)
            &&File.ReadAllLines(Path.Combine(dest,history)).Single()==new string('a',32)
            &&!File.Exists(Path.Combine(dest,"blobs-windows-v1-ignored")),"merge history without device or index changes");
        Check((int)scan(bad)["matched"]==0&&(int)scan(renamed)["matched"]==1,"manual selection reports only new matches");
        File.Delete(Path.Combine(good,history));
        var again=scan(null);
        Check((int)again["matched"]==expected.Count-1,"rescan should drop outdated results");
        bool rejected=false;
        try{x.Import((string)draw["id"],title);}catch(InvalidOperationException){rejected=true;}
        Check(rejected,"rescan must invalidate stale IDs");
        var empty=Directory.CreateDirectory(Path.Combine(drive,"empty")).FullName;
        var fresh=new Transfers(empty);
        fresh.Import(Source(fresh,renamed,"cache"),title);
        Check(File.ReadAllText(Path.Combine(empty,"cache","pipelines",index))=="VICPSOS1","header-only companion");
        string bare=Directory.CreateDirectory(Path.Combine(app,"vodka-empty-cache")).FullName;
        Directory.CreateDirectory(Path.Combine(bare,"images"));
        File.WriteAllBytes(Path.Combine(bare,"images","game"),new byte[512]);
        File.WriteAllText(Path.Combine(tauri,"launcher-config.json"),json.Serialize(new{paths=new{cacheDir=bare}}));
        var site=((System.Collections.ArrayList)scan(null)["vodka"]).Cast<Dictionary<string,object>>().Single();
        Check(site["source"]==null,"Vodka without pipelines cannot be imported");
        AssertUsage(x.PrepareCacheUsage((string)site["id"],null),0,0,0,512,false);
        try{x.Import((string)site["id"],title);throw new Exception("Vodka info accepted for import");}catch(InvalidOperationException){}
        Console.WriteLine("Automatic discovery, Vodka status, configured paths, format filtering, history merge and rescan passed.");
    }
    static void SaveChanges(string temp){
        const string title="7952987A";
        string s=Directory.CreateDirectory(Path.Combine(temp,"source",title,"saves")).FullName;
        string target=Directory.CreateDirectory(Path.Combine(temp,"dest")).FullName;
        string path=Path.Combine(s,"slot"),renamed=Path.Combine(s,"renamed");
        var snapshot=new Transfers(target);
        var data=new byte[160000];
        new Random(421).NextBytes(data);
        File.WriteAllBytes(path,data);File.WriteAllBytes(Path.Combine(s,"empty"),new byte[0]);
        string id=Source(snapshot,s,"save");
        File.Move(path,renamed);
        try{snapshot.Import(id,title);throw new Exception("same-size rename accepted");}catch(IOException){}
        string newer=Source(snapshot,s,"save");
        Check(id!=newer,"reselecting saves directory should replace previous source ID");
        data[0]^=1;
        File.WriteAllBytes(renamed,data);
        File.SetLastWriteTimeUtc(renamed,DateTime.UtcNow.AddMinutes(-30));
        try{snapshot.Import(newer,title);throw new Exception("stale equal-size save accepted");}catch(IOException){}
        Check(!Directory.Exists(Path.Combine(target,"data")),"stale selection must not touch destination");
        snapshot.Import(Source(snapshot,s,"save"),title);
        string copied=Path.Combine(target,"data",title,"saves","renamed");
        Check(File.ReadAllBytes(copied).SequenceEqual(data),"save larger than copy buffer");
        Check(File.GetLastWriteTimeUtc(copied)==File.GetLastWriteTimeUtc(renamed),"slot timestamp");
        Check(new FileInfo(Path.Combine(target,"data",title,"saves","empty")).Length==0,"empty companion");
    }
    static void PipelineEdges(string temp){
        var digestSet=new System.Collections.Generic.HashSet<Transfers.RecordDigest>();
        var digest=new byte[32];
        Check(digestSet.Add(new Transfers.RecordDigest(digest)),"first digest");
        for(int i=0;i<digest.Length;i++){
            digest[i]=1;
            Check(digestSet.Add(new Transfers.RecordDigest(digest)),"digest byte "+i);
            digest[i]=0;
        }
        Check(!digestSet.Add(new Transfers.RecordDigest(digest)),"exact digest duplicate");
        const string title="7952987A",shader="created-shaders.bin",index="created-pipelines.bin";
        string from=Directory.CreateDirectory(Path.Combine(temp,"source","pipelines")).FullName;
        string target=Path.Combine(temp,"dest");
        string to=Directory.CreateDirectory(Path.Combine(target,"cache","pipelines")).FullName;
        string destIndex=Path.Combine(to,index),destShader=Path.Combine(to,shader),incoming=Path.Combine(from,index);
        byte[] old={1,2,3},large=new byte[1100000],small={8,9},empty={};
        new Random(2).NextBytes(large);
        Records(destShader,"VICPSHD1",old);Records(destIndex,"VICPSOS1",old);
        Records(Path.Combine(from,shader),"VICPSHD1",large,small,large);
        Records(incoming,"VICPSOS1",old,small,empty,small);
        File.WriteAllLines(Path.Combine(from,"quad-pipelines.txt"),new[]{new string('A',32),new string('a',32),new string('b',33)});
        var x=new Transfers(target);
        string id=Source(x,from,"cache");
        byte[] beforeShader=File.ReadAllBytes(destShader),beforeIndex=File.ReadAllBytes(destIndex);
        // Windows allows reads of this second index but denies its replacement.
        // The first index will already have moved and must be rolled back.
        using(var handle=File.OpenRead(destIndex)){
            try{x.Import(id,title);throw new Exception("locked second file accepted");}catch(IOException){}
        }
        Check(File.ReadAllBytes(destShader).SequenceEqual(beforeShader)&&File.ReadAllBytes(destIndex).SequenceEqual(beforeIndex),"rollback after first index");
        x.Import(id,title);
        string expected=Path.Combine(temp,"expected-records.bin");
        Records(expected,"VICPSHD1",old,large,small);
        Check(File.ReadAllBytes(destShader).SequenceEqual(File.ReadAllBytes(expected)),"large record and short tail");
        Records(expected,"VICPSOS1",old,small,empty);
        Check(File.ReadAllBytes(destIndex).SequenceEqual(File.ReadAllBytes(expected)),"existing prefix, zero length and duplicates");
        Check(File.ReadAllLines(Path.Combine(to,"quad-pipelines.txt")).Single()==new string('a',32),"runtime reads lowercase keys");
        var backups=Path.Combine(target,"migration-backups");
        int oldCount=Directory.GetDirectories(backups).Length;
        var result=new JavaScriptSerializer().Serialize(x.Import(id,title));
        Check(result.Contains("\"added\":0")&&result.Contains("\"backup\":\"\""),"repeat must be a no-op");
        Check(Directory.GetDirectories(backups).Length==oldCount,"no empty backup");
        // The deferred-copy path must preserve a nonempty prefix even if the
        // smaller incoming file contains both a duplicate and a new record.
        byte[] extra={1};
        Records(incoming,"VICPSOS1",empty,extra);
        x.Import(Source(x,from,"cache"),title);
        Records(expected,"VICPSOS1",old,small,empty,extra);
        Check(File.ReadAllBytes(destIndex).SequenceEqual(File.ReadAllBytes(expected)),"mixed smaller source");
        foreach(int bad in new[]{-1,(64<<20)+1,19}){
            using(var w=new BinaryWriter(File.Create(incoming))){
                w.Write(Encoding.ASCII.GetBytes("VICPSOS1"));w.Write(bad);w.Write((byte)7);
            }
            try{x.Import(Source(x,from,"cache"),title);throw new Exception("invalid record size accepted");}
            catch(InvalidDataException){}
            Check(File.ReadAllBytes(destIndex).SequenceEqual(File.ReadAllBytes(expected)),"bad index changed destination");
        }
    }
    static void Main(string[] args){try{ Run(args); }catch(Exception ex){Console.WriteLine(ex.GetType().Name+" "+ex.Message+" "+ex.StackTrace); Environment.ExitCode=1;} }
    static void ManualSaves(string temp){
        const string id="7952987A";
        var root=Path.Combine(temp,"manual");
        var tr=new Transfers(root);
        string source=Path.Combine(root,"data",id);
        Directory.CreateDirectory(Path.Combine(source,"saves"));
        Directory.CreateDirectory(Path.Combine(source,"storage"));
        string a=Path.Combine(source,"saves","slot"),b=Path.Combine(source,"storage","state");
        File.WriteAllText(a,"slot1");File.WriteAllText(b,"state1");
        try{tr.BackupSaves("../other");throw new Exception("invalid title accepted");}catch(InvalidDataException){}
        var folder=tr.BackupSaves(id);
        var first=tr.ListBackups(id).Single();
        Check(first.count==2&&first.path==Path.Combine(folder,id),"save pair");
        File.WriteAllText(a,"slot2");File.WriteAllText(b,"state2");
        var result=Json(tr.Import(first.id,id));
        Check(File.ReadAllText(a)=="slot1"&&File.ReadAllText(b)=="state1","restored content");
        Check(File.ReadAllText(Path.Combine((string)result["backup"],"saves","slot"))=="slot2","prior save preserved");
        File.AppendAllText(Path.Combine(first.path,"saves","slot"),"changed");
        try{tr.Import(first.id,id);throw new Exception("stale backup accepted");}catch(IOException){}
        Check(File.ReadAllText(a)=="slot1","stale backup wrote to live data");
        Check(tr.ListBackups("00000001").Length==0,"wrong game");
        using(var hold=File.Open(b,FileMode.Open,FileAccess.Read,FileShare.None)){
            try{tr.BackupSaves(id);throw new Exception("locked source accepted");}catch(IOException){}
        }
        Check(Directory.GetDirectories(Path.Combine(root,"migration-backups"),"pending-*").Length==0,"left pending backup");
        Console.WriteLine("PASS local save pair, restore, stale backup, game isolation and locked file");
    }
    static void Run(string[] args){
        if(args.Length==2&&args[0]=="--cache-usage"){
            var read=new Transfers(args[1]).PrepareCacheUsage("",null);
            var json=new JavaScriptSerializer();
            for(int i=0;i<3;i++){
                var watch=System.Diagnostics.Stopwatch.StartNew();
                var result=read();
                watch.Stop();
                Console.WriteLine("Cache usage {0} ms {1}",watch.ElapsedMilliseconds,json.Serialize(result));
            }
            return;
        }
        string temp=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"BiggooseChecks-"+Guid.NewGuid().ToString("N"));
        string from=Path.Combine(temp,"old"), to=Path.Combine(temp,"new");
        Directory.CreateDirectory(temp);
        try{
            string p=Path.Combine(from,"cache","pipelines"),d=Path.Combine(to,"cache","pipelines");
            string s=Path.Combine(from,"data","7952987A","saves","profile"),t=Path.Combine(to,"data","7952987A","saves","profile");
            foreach(string path in new[]{p,d,s,t})Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(s,"slot"),"progress");File.WriteAllText(Path.Combine(t,"slot"),"original");
            string settings=Path.Combine(to,"data","7952987A","settings.ini");
            File.WriteAllText(settings,"keep");
            var x=new Transfers(to);
            string id=Source(x,from,"save");
            try{x.Import(id,"ABCDEF01");throw new Exception("wrong title accepted");}catch(InvalidDataException){}
            x.Import(id,"7952987A");
            Check(File.ReadAllText(Path.Combine(t,"slot"))=="progress"&&File.ReadAllText(Path.Combine(s,"slot"))=="progress","save");
            Check(File.ReadAllText(settings)=="keep","preserve settings");
            Check(File.ReadAllText(Directory.GetFiles(Path.Combine(to,"migration-backups"),"slot",SearchOption.AllDirectories).Single())=="original","backup");
            string index="created-pipelines.bin", shader="created-shaders.bin", log="drawn-pipelines.txt";
            Record(Path.Combine(p,index),"VICPSOS1","new");
            Record(Path.Combine(p,shader),"VICPSHD1","shader");
            Record(Path.Combine(d,index),"VICPSOS1","old");
            File.WriteAllLines(Path.Combine(p,log),new[]{new string('a',32),"bad"});
            File.WriteAllLines(Path.Combine(d,log),new[]{new string('b',32)});
            File.WriteAllText(Path.Combine(p,"blob.dll"),"ignored");
            var y=new Transfers(to);string k=Source(y,p,"cache");
            y.Import(k,"7952987A");y.Import(k,"7952987A");
            Check(new FileInfo(Path.Combine(d,index)).Length==22,"merged without duplicates");
            Check(File.ReadAllLines(Path.Combine(d,log)).Length==2,"history");
            Check(!File.Exists(Path.Combine(d,"blob.dll")),"block extra files");
            File.AppendAllText(Path.Combine(p,index),"!");
            var bad=new Transfers(to);var truncated=Source(bad,p,"cache");
            try{bad.Import(truncated,"7952987A");throw new Exception("truncated accepted");}catch(IOException){}
            Check(new FileInfo(Path.Combine(d,index)).Length==22,"destination preserved");
            var self=new Transfers(to);
            try{Source(self,to,"save");throw new Exception("self import");}catch(InvalidOperationException){}
            if(args.Length>0&&args[0]=="--benchmark")Benchmark(temp);
            else if(args.Length>0){
                var test=new Transfers(to);
                var real=Source(test,args[0],"cache");
                test.Import(real,"7952987A");
                Check(new FileInfo(Path.Combine(d,index)).Length>1000000,"real data");
                Console.WriteLine("Real PSO indexes imported in isolated directory.");
            }
            else {SaveChanges(temp);PipelineEdges(temp);Discovery(temp);CacheUsage(temp);ManualSaves(temp);}
            Console.WriteLine("Transfer guards, rollback staging, backup, merge, duplicates and corruption checks passed.");
        }finally{Directory.Delete(temp,true);}
    }
}
