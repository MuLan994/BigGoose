using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Only paths discovered here can be imported. The WebView receives opaque IDs.
internal sealed class Transfers {
    internal sealed class Source {
        public string id,kind,path,date,format;
        public long bytes;
        public int count;
        internal string title;
        internal byte[] snapshot;
    }
    static readonly StringComparer CI=StringComparer.OrdinalIgnoreCase;
    static readonly string[] binary={"created-shaders.bin","created-pipelines.bin"};
    static readonly string[] tags={"VICPSHD1","VICPSOS1"};
    static readonly string[] histories={"drawn-pipelines.txt","quad-pipelines.txt"};
    static readonly string[] saves={"saves","storage"};
    static readonly HashSet<string> skip=new HashSet<string>(new[]{
        "Windows","WinSxS","System Volume Information","$Recycle.Bin","node_modules",".git","target",
        "ProgramData","WindowsApps","Recovery","AppData","build-temp","migration-backups","launcher-data",
        "blobs","webview","WebView2","shaders","shader-replace","dstorage","images","saves","storage","OneDrive"
    },CI);
    // Progress polling is read-only. Never enumerate the worker-owned source
    // list or expose an unvalidated path from a partially scanned directory.
    volatile int inspected,cacheCount,saveCount;
    volatile string phase="idle";
    internal object Progress(){
        return new {stage=phase,visited=inspected,caches=cacheCount,saves=saveCount};
    }

    // Resolve the opaque ID on the UI thread. The worker captures only a
    // path, and does not revisit the mutable discovery list during a rescan.
    internal Func<object> PrepareCacheUsage(string id,Func<bool> cancelled){
        bool local=id=="";
        string path;
        if(local)path=Path.Combine(root,"cache","pipelines");
        else{
            if(phase!="idle")throw new InvalidOperationException("请等待缓存扫描完成。");
            var source=found.SingleOrDefault(x=>x.kind=="cache"&&x.id==id);
            if(source!=null)path=source.path;
            else if(vodkaLocations.TryGetValue(id,out path))local=true; // Optional indexes, informational only.
            else throw new InvalidDataException("缓存来源无效，请重新扫描。");
        }
        return ()=>CacheUsage(path,local,cancelled);
    }

    enum CachePart {Index,Blobs,Shaders,Other}
    static object CacheUsage(string path,bool local,Func<bool> cancelled){
        var totals=new long[4];
        bool partial=false;
        var rootDir=new DirectoryInfo(path);
        // Optional top-level folders can be absent before the first run.
        var dirs=new Stack<Tuple<DirectoryInfo,CachePart,bool>>();
        if(CI.Equals(rootDir.Name,"pipelines")&&rootDir.Parent!=null){
            foreach(string name in new[]{"shaders","dstorage","images"}){
                var sibling=new DirectoryInfo(Path.Combine(rootDir.Parent.FullName,name));
                dirs.Push(Tuple.Create(sibling,name=="shaders"?CachePart.Shaders:CachePart.Other,true));
            }
        }
        dirs.Push(Tuple.Create(rootDir,CachePart.Index,local));
        try{
            while(dirs.Count>0){
                if(cancelled!=null&&cancelled())throw new OperationCanceledException();
                var current=dirs.Pop();
                try{
                    NoLinks(current.Item1.FullName);
                    // The Win32 directory enumeration already supplies lengths.
                    // No opens of shader, index or blob contents, even to check magic.
                    foreach(var item in current.Item1.EnumerateFileSystemInfos()){
                        if(cancelled!=null&&cancelled())throw new OperationCanceledException();
                        var part=current.Item2;
                        var directory=item as DirectoryInfo;
                        if(part==CachePart.Index){
                            if(directory!=null){
                                if(!CI.Equals(item.Name,"blobs")&&!item.Name.StartsWith("blobs-",StringComparison.OrdinalIgnoreCase))continue;
                                part=CachePart.Blobs;
                            }else if(!binary.Contains(item.Name,CI)&&!histories.Contains(item.Name,CI))continue;
                        }
                        if((item.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0){
                            partial=true;
                            continue;
                        }
                        if(directory!=null)dirs.Push(Tuple.Create(directory,part,false));
                        else totals[(int)part]+=((FileInfo)item).Length;
                    }
                }catch(DirectoryNotFoundException){if(!current.Item3)partial=true;}
                catch(FileNotFoundException){partial=true;}
                catch(InvalidDataException){partial=true;}
                catch(IOException){partial=true;}
                catch(UnauthorizedAccessException){partial=true;}
                catch(System.Security.SecurityException){partial=true;}
            }
        }catch(OperationCanceledException){partial=true;}
        return new {indexBytes=totals[(int)CachePart.Index],blobBytes=totals[(int)CachePart.Blobs],
            shaderBytes=totals[(int)CachePart.Shaders],otherBytes=totals[(int)CachePart.Other],partial=partial};
    }

    // The launcher may keep its files beside the executable, under Local,
    // under Roaming (Tauri), or in explicitly configured cache locations.
    // A scope also lets tests exercise the automatic path without reading the PC.
    internal sealed class SearchScope {
        internal string local,roaming,game,cache,pipeline,data;
        internal string[] drives;
        internal static SearchScope SystemPaths(string gamePath){
            var fixedDrives=new List<string>();
            foreach(var d in DriveInfo.GetDrives()){
                try{if(d.DriveType==DriveType.Fixed&&d.IsReady)fixedDrives.Add(d.RootDirectory.FullName);}
                catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return new SearchScope{
                local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                game=String.IsNullOrWhiteSpace(gamePath)?Environment.GetEnvironmentVariable("LARP_GAME_DIR"):gamePath,
                cache=Environment.GetEnvironmentVariable("LARP_CACHE_DIR"),
                pipeline=Environment.GetEnvironmentVariable("LARP_PIPELINE_CACHE_DIR"),
                data=Environment.GetEnvironmentVariable("LARP_DATA_DIR"),drives=fixedDrives.ToArray()
            };
        }
    }
    static readonly string[] appNames={"larp","FusionLarp","Vodka","BigGoose","Kovak","Project Kovak","FusionVodka","app.skuza.vodka"};
    static readonly Regex likelyInstall=new Regex("larp|biggoose|vodka|fusion|kovak|启动器|^(?:cache|data|dist|releases)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static string SafeFolder(string hint,SearchScope scope){
        if(String.IsNullOrWhiteSpace(hint)||hint.Length>2048||!Regex.IsMatch(hint,@"^[a-zA-Z]:[\\/]"))return null;
        try{
            var path=Path.GetFullPath(hint).TrimEnd('\\');
            if(!scope.drives.Any(d=>Inside(path,d.TrimEnd('\\')))||path.Length<=2)return null;
            NoLinks(path);
            return Directory.Exists(path)?path:null;
        }catch(IOException){}catch(ArgumentException){}catch(NotSupportedException){}
         catch(UnauthorizedAccessException){}catch(InvalidDataException){}
        return null;
    }
    static string[] ConfiguredPaths(string file,Action<string> noteCache){
        // Read only a known launcher's small settings file, never follow arbitrary
        // path trees from a JSON document or resolve relative / network paths.
        try{
            if(!File.Exists(file))return new string[0];
            NoLinks(file);
            using(var stream=File.OpenRead(file)){
                if(stream.Length>262144)return new string[0];
                var json=new JavaScriptSerializer{MaxJsonLength=262144,RecursionLimit=16};
                using(var reader=new StreamReader(stream,Encoding.UTF8,true)){
                    var fields=json.DeserializeObject(reader.ReadToEnd()) as Dictionary<string,object>;
                    object section,value;
                    if(fields==null)return new string[0];
                    if(fields.TryGetValue("pipelineCacheDirectory",out value)||fields.TryGetValue("PipelineCacheDirectory",out value))return new[]{value as string};
                    if(fields.TryGetValue("paths",out section)){
                        var paths=section as Dictionary<string,object>;
                        if(paths!=null&&paths.TryGetValue("cacheDir",out value))noteCache(value as string);
                        if(paths!=null)return new[]{"cacheDir","dataDir"}.Where(paths.ContainsKey).Select(k=>paths[k] as string).ToArray();
                    }
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidDataException){}
         catch(ArgumentException){}catch(InvalidOperationException){}catch(FormatException){}catch(OverflowException){}
        return new string[0];
    }
    // The original launcher may have created a cache without ever compiling
    // pipelines. Keep these locations outside found: they are never import IDs.
    readonly Dictionary<string,string> vodkaLocations=new Dictionary<string,string>();
    IEnumerable<string> KnownRoots(SearchScope scope,string install){
        var paths=new HashSet<string>(CI);
        foreach(string hint in new[]{scope.pipeline,scope.cache,scope.data}){
            var folder=SafeFolder(hint,scope);
            if(folder!=null&&paths.Add(folder))yield return folder;
        }
        foreach(string baseDir in new[]{scope.local,scope.roaming}){
            if(String.IsNullOrWhiteSpace(baseDir))continue;
            foreach(string app in appNames){
                var folder=SafeFolder(Path.Combine(baseDir,app),scope);
                if(folder==null)continue;
                if(paths.Add(folder))yield return folder;
                var filename=app=="FusionLarp"?"launcher-settings.json":"launcher-config.json";
                string cacheHint=null;
                var hints=ConfiguredPaths(Path.Combine(folder,filename),value=>cacheHint=value);
                if(app=="app.skuza.vodka"){
                    string cache=SafeFolder(String.IsNullOrWhiteSpace(cacheHint)?Path.Combine(folder,"cache"):cacheHint,scope);
                    if(cache!=null&&!Inside(cache,install)&&!Inside(install,cache)){
                        string p=CI.Equals(Path.GetFileName(cache),"pipelines")?cache:Path.Combine(cache,"pipelines");
                        if(!vodkaLocations.Values.Contains(p,CI))vodkaLocations.Add(Guid.NewGuid().ToString("N"),p);
                    }
                }
                foreach(var hint in hints){
                    var configured=SafeFolder(hint,scope);
                    if(configured!=null&&paths.Add(configured))yield return configured;
                }
            }
        }
        foreach(string path in new[]{scope.game,install}){
            string folder=SafeFolder(path,scope);
            if(folder==null)continue;
            var dir=new DirectoryInfo(folder);
            // Prioritize the previous launcher's neighbours, including installs
            // nested deeper than the normal fixed-drive walk's depth limit.
            for(int depth=0;dir!=null&&dir.Parent!=null&&depth<=3;depth++,dir=dir.Parent){
                if(!scope.drives.Any(d=>Inside(dir.FullName,d.TrimEnd('\\')))||skip.Contains(dir.Name))break;
                if(!CI.Equals(dir.FullName,install)&&paths.Add(dir.FullName))yield return dir.FullName;
            }
        }
    }
    volatile bool stop;
    internal bool Stopped {get{return stop;}}
    internal void PauseScan(){stop=true;}
    readonly string root;
    readonly List<Source> found=new List<Source>();
    internal Transfers(string folder){root=Path.GetFullPath(folder).TrimEnd('\\');}
    static void NoLinks(string path){
        // Reject a junction in an ancestor before touching its target.
        var parents=new Stack<string>();
        for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)parents.Push(d.FullName);
        while(parents.Count>0){
            FileAttributes flags;
            try{flags=File.GetAttributes(parents.Pop());}
            catch(FileNotFoundException){continue;}
            catch(DirectoryNotFoundException){continue;}
            if((flags&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("不能通过链接读取或写入。");
            if((flags&FileAttributes.Offline)!=0)throw new InvalidDataException("已跳过脱机文件。");
        }
    }
    static bool Inside(string path,string parent){
        return CI.Equals(path,parent)||path.StartsWith(parent+"\\",StringComparison.OrdinalIgnoreCase);
    }
    static bool TagMatches(string file,string expected){
        if(!File.Exists(file))return false;
        NoLinks(file);
        using(var s=new BinaryReader(File.OpenRead(file)))return s.BaseStream.Length>=8 && Encoding.ASCII.GetString(s.ReadBytes(8))==expected;
    }
    static bool HasHistory(FileInfo file){
        // History-only caches are useful even without binary indexes. Inspect a
        // bounded prefix at discovery, never a whole blob tree or shader payload.
        using(var input=new StreamReader(file.FullName,Encoding.UTF8,true)){
            var buf=new char[8192];
            int size=input.ReadBlock(buf,0,buf.Length);
            var prefix=new string(buf,0,size);
            if(size==buf.Length&&input.Peek()>=0)prefix=prefix.Substring(0,prefix.LastIndexOf('\n')+1);
            return Regex.IsMatch(prefix,@"(?m)^[0-9a-fA-F]{32}\r?$");
        }
    }
    static List<FileInfo> Contents(string source,bool pipeline,Func<bool> cancelled=null){
        NoLinks(source);
        var list=new List<FileInfo>();
        if(pipeline){
            foreach(string name in binary.Concat(histories)){
                var f=new FileInfo(Path.Combine(source,name));
                if(f.Exists){
                    if((f.Attributes&FileAttributes.Offline)!=0)throw new InvalidDataException("缓存未保存在本机。");
                    NoLinks(f.FullName);list.Add(f);
                }
            }
            var indexes=list.Where(f=>binary.Contains(f.Name,CI)).ToList();
            if(indexes.Count>0){
                for(int i=0;i<binary.Length;i++)
                    if(!TagMatches(Path.Combine(source,binary[i]),tags[i]))throw new InvalidDataException("管线索引不完整或格式不兼容。");
            }
            if(!indexes.Any(f=>f.Length>8)&&!list.Where(f=>histories.Contains(f.Name,CI)).Any(HasHistory))
                throw new InvalidDataException("没有可合并的管线记录。");
        }else{
            foreach(string name in saves){
                string start=Path.Combine(source,name);
                if(!Directory.Exists(start))continue;
                var dirs=new Stack<DirectoryInfo>(); dirs.Push(new DirectoryInfo(start));
                while(dirs.Count>0){
                    if(cancelled!=null&&cancelled())return null;
                    var dir=dirs.Pop(); NoLinks(dir.FullName);
                    foreach(var info in dir.EnumerateFileSystemInfos()){
                        if(cancelled!=null&&(list.Count&127)==0&&cancelled())return null;
                        if((info.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)throw new InvalidDataException("存档含链接或脱机文件，已跳过。");
                        if(info is DirectoryInfo)dirs.Push((DirectoryInfo)info);
                        else list.Add((FileInfo)info);
                        if(list.Count>20000)throw new InvalidDataException("文件数量异常。");
                    }
                }
            }
            if(!list.Any(x=>x.Length>0))throw new InvalidDataException("没有存档。");
        }
        return list;
    }
    // Keep a compact, order-independent snapshot. Two saves with identical file
    // counts and sizes may still have different names or newer slot timestamps.
    static byte[] Snapshot(List<FileInfo> files){
        using(var hash=SHA256.Create())
        using(var sink=new CryptoStream(Stream.Null,hash,CryptoStreamMode.Write))
        using(var writer=new BinaryWriter(sink,Encoding.UTF8)){
            foreach(var f in files.OrderBy(x=>x.FullName,StringComparer.Ordinal)){
                writer.Write(f.FullName);writer.Write(f.Length);writer.Write(f.LastWriteTimeUtc.Ticks);
            }
            writer.Flush();sink.FlushFinalBlock();
            return hash.Hash;
        }
    }
    void Consider(string path,string title,bool pipeline,Func<bool> cancelled){
        if(Inside(path,root)||Inside(root,path)||found.Any(x=>CI.Equals(x.path,path)))return;
        try{
            var list=Contents(path,pipeline,cancelled);
            if(list==null||cancelled())return;
            found.Add(new Source{id=Guid.NewGuid().ToString("N"),kind=pipeline?"cache":"save",path=path,title=title,
                format=!pipeline?"save":list.Any(f=>binary.Contains(f.Name,CI)&&f.Length>8)?"index":"history",
                snapshot=Snapshot(list),count=list.Count,bytes=list.Sum(x=>x.Length),date=list.Max(x=>x.LastWriteTime).ToString("yyyy-MM-dd HH:mm")});
            if(pipeline)cacheCount++;else saveCount++;
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidDataException){}
    }
    internal object Scan(string title,string selected,string gameRoot=null,SearchScope scope=null){
        bool manual=!String.IsNullOrWhiteSpace(selected);
        stop=false;
        inspected=cacheCount=saveCount=0;
        phase=manual?"manual":"known";
        try{
            return ScanFolders(title,selected,manual,manual?null:(scope??SearchScope.SystemPaths(gameRoot)));
        }finally{phase="idle";}
    }
    object ScanFolders(string title,string selected,bool manual,SearchScope scope){
        var todo=new Queue<Tuple<string,int>>();
        var priority=new Queue<Tuple<string,int>>();
        var visited=new HashSet<string>(CI);
        var watch=Stopwatch.StartNew();
        bool partialScan=false;
        Func<bool> cancelled=()=>{
            if(!stop&&watch.ElapsedMilliseconds<16000)return false;
            partialScan=true;return true;
        };
        string selectedRoot=null;
        if(manual){
            var chosen=new DirectoryInfo(selected);
            if(saves.Contains(chosen.Name,CI))chosen=chosen.Parent;
            selectedRoot=chosen.FullName.TrimEnd('\\');
            NoLinks(chosen.FullName);
            found.RemoveAll(x=>Inside(x.path,selectedRoot));
            todo.Enqueue(Tuple.Create(chosen.FullName,0));
        }else{
            found.Clear();vodkaLocations.Clear();
            foreach(string path in KnownRoots(scope,root)){
                if(cancelled())break;
                priority.Enqueue(Tuple.Create(path,0));
            }
            foreach(string drive in scope.drives)todo.Enqueue(Tuple.Create(drive,0));
        }
        while((priority.Count>0||todo.Count>0)&&visited.Count<60000&&!cancelled()){
            if(!manual&&priority.Count==0)phase="drives";
            var next=(priority.Count>0?priority:todo).Dequeue();
            string path=next.Item1;
            if(!visited.Add(path.TrimEnd('\\'))||Inside(path,root))continue;
            inspected=visited.Count;
            try{
                var dir=new DirectoryInfo(path);
                if((dir.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)continue;
                if(dir.Name.StartsWith("pipelines",StringComparison.OrdinalIgnoreCase)){
                    Consider(path,title,true,cancelled);continue;
                }
                if(title!=""&&CI.Equals(dir.Name,title)){
                    Consider(path,title,false,cancelled);continue;
                }
                // User-selected and configured roots can be renamed or point
                // directly at the indexes. Avoid these probes on unrelated dirs.
                if(next.Item2==0||CI.Equals(dir.Name,"cache")){
                    if(binary.Concat(histories).Any(n=>File.Exists(Path.Combine(path,n))))Consider(path,title,true,cancelled);
                }
                if(next.Item2>=(manual?5:10))continue;
                foreach(var child in dir.EnumerateDirectories()){
                    if(cancelled())break;
                    if(!manual&&(CI.Equals(child.Name,"build")||child.Name.StartsWith("backup-",StringComparison.OrdinalIgnoreCase)))continue;
                    if(skip.Contains(child.Name)||child.Name.StartsWith("blobs-",StringComparison.OrdinalIgnoreCase)
                       ||(child.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)continue;
                    if(todo.Count+priority.Count>=70000){partialScan=true;break;}
                    bool important=child.Name.StartsWith("pipelines",StringComparison.OrdinalIgnoreCase)||CI.Equals(child.Name,title);
                    if(important)Consider(child.FullName,title,!CI.Equals(child.Name,title),cancelled);
                    else{
                        var queue=!manual&&likelyInstall.IsMatch(child.Name)?priority:todo;
                        queue.Enqueue(Tuple.Create(child.FullName,next.Item2+1));
                    }
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        var items=found.Where(x=>x.kind=="cache"||x.title==title)
            .OrderByDescending(x=>manual&&Inside(x.path,selectedRoot))
            .ThenByDescending(x=>x.format=="index").ThenByDescending(x=>x.kind=="cache"?x.bytes:0L)
            .ThenByDescending(x=>x.date).ToArray();
        var vodka=vodkaLocations.Select(pair=>new {id=pair.Key,path=Path.GetDirectoryName(pair.Value),
            source=items.Where(x=>x.kind=="cache"&&(CI.Equals(x.path,pair.Value)||CI.Equals(x.path,Path.GetDirectoryName(pair.Value))))
                        .Select(x=>x.id).FirstOrDefault()}).ToArray();
        return new {items=items,vodka=vodka,stopped=stop,partial=partialScan||todo.Count>0||priority.Count>0,
            visited=visited.Count,title=title,matched=manual?items.Count(x=>Inside(x.path,selectedRoot)):items.Length};
    }

    // Retain all 256 digest bits inline instead of a Base64 string per record.
    // Bucket collisions always resolve against the full SHA-256.
    internal struct RecordDigest : IEquatable<RecordDigest> {
        readonly ulong a,b,c,d;
        internal RecordDigest(byte[] hash){
            a=BitConverter.ToUInt64(hash,0); b=BitConverter.ToUInt64(hash,8);
            c=BitConverter.ToUInt64(hash,16); d=BitConverter.ToUInt64(hash,24);
        }
        public bool Equals(RecordDigest other){
            return a==other.a && b==other.b && c==other.c && d==other.d;
        }
        public override bool Equals(object other){return other is RecordDigest && Equals((RecordDigest)other);}
        public override int GetHashCode(){return a.GetHashCode();}
    }

    // Keep the local index open for the whole merge. For a larger source
    // (usually newer) stage the local prefix during validation to avoid a
    // second local read. For equal or smaller sources defer all writes until
    // the first new record. Only commit an index that gained records.
    static int MergeIndex(string existing,string source,string output,string tag){
        NoLinks(existing);NoLinks(source);
        var seen=new HashSet<RecordDigest>();
        int added=0;
        const int block=1<<20;
        byte[] record=new byte[65536];
        using(var sha=new SHA256Cng())
        using(var local=File.Exists(existing)?new FileStream(existing,FileMode.Open,FileAccess.Read,FileShare.Read,block,FileOptions.SequentialScan):null)
        using(var incoming=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read,block,FileOptions.SequentialScan)){
            bool copyLocal=local!=null&&incoming.Length>local.Length;
            BinaryWriter staged=null;
            try{
                foreach(var stream in new[]{local,incoming}){
                    if(stream==null)continue;
                    // No writers are allowed while these handles are open. Avoid
                    // seeking or querying the file size between individual records.
                    long remaining=stream.Length-8;
                    using(var input=new BinaryReader(stream,Encoding.UTF8,true)){
                        if(remaining<0||Encoding.ASCII.GetString(input.ReadBytes(8))!=tag)
                            throw new InvalidDataException("管线索引格式不兼容。");
                        while(remaining>0){
                            int len=input.ReadInt32();
                            remaining-=4;
                            if(len<0 || len>(64<<20) || len>remaining)
                                throw new InvalidDataException("检测到损坏或未写完的管线记录。");
                            if(len>record.Length)record=new byte[Math.Min(64<<20,Math.Max(record.Length*2,len))];
                            int offset=0;
                            while(offset<len){
                                int n=input.Read(record,offset,len-offset);
                                if(n==0)throw new EndOfStreamException();
                                offset+=n;
                            }
                            remaining-=len;
                            bool fresh=seen.Add(new RecordDigest(sha.ComputeHash(record,0,len)));
                            if(stream==local?!copyLocal:!fresh)continue;
                            if(staged==null){
                                staged=new BinaryWriter(new BufferedStream(File.Create(output),block));
                                if(stream==local||local==null)staged.Write(Encoding.ASCII.GetBytes(tag));
                                else{
                                    local.Position=0;
                                    local.CopyTo(staged.BaseStream,block);
                                }
                            }
                            staged.Write(len);staged.Write(record,0,len);
                            if(stream==incoming)added++;
                        }
                    }
                }
            }finally{if(staged!=null)staged.Dispose();}
        }
        return added;
    }
    // Hash while copying, then reread the entire staged file for verification.
    // Never seek back through the original slot, which may be on a slow disk.
    static void CopySlot(FileInfo file,string to,byte[] buffer,SHA256 sha){
        NoLinks(file.FullName);
        using(var input=File.OpenRead(file.FullName))
        using(var dst=File.Open(to,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
            if(input.Length!=file.Length||File.GetLastWriteTimeUtc(file.FullName)!=file.LastWriteTimeUtc)
                throw new IOException("源文件已变化，请重新查找。");
            int n;
            while((n=input.Read(buffer,0,buffer.Length))!=0){
                sha.TransformBlock(buffer,0,n,buffer,0);
                dst.Write(buffer,0,n);
            }
            sha.TransformFinalBlock(buffer,0,0);
            var digest=sha.Hash;
            sha.Initialize();
            dst.Position=0;
            if(dst.Length!=file.Length||!digest.SequenceEqual(sha.ComputeHash(dst)))throw new IOException("存档校验失败。");
        }
        File.SetLastWriteTimeUtc(to,file.LastWriteTimeUtc);
    }
    static void Relocate(string from,string to){
        if(Directory.Exists(from))Directory.Move(from,to);
        else File.Move(from,to);
    }
    static bool Exists(string p){return File.Exists(p)||Directory.Exists(p);}
    static void StageSaves(string source,string temp,List<FileInfo> list){
            byte[] buffer=new byte[65536];
            using(var sha=SHA256.Create()){
                foreach(var file in list){
                    var relative=file.FullName.Substring(source.Length+1);
                    var to=Path.GetFullPath(Path.Combine(temp,relative));
                    if(!Inside(to,temp))throw new IOException("存档路径超出临时目录。");
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    CopySlot(file,to,buffer,sha);
                }
            }
    }
    readonly List<Source> localBackups=new List<Source>();
    internal string BackupSaves(string title){
        if(!Regex.IsMatch(title??"",@"^[A-F0-9]{8}\z"))throw new InvalidDataException("TITLE");
        string source=Path.Combine(root,"data",title);
        var list=Contents(source,false);
        var stamp=Snapshot(list);
        if(new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace<list.Sum(f=>f.Length)+(512L<<20))throw new IOException("SPACE");
        string parent=Path.Combine(root,"migration-backups");
        string name="manual-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
        string temp=Path.Combine(parent,"pending-"+name),dest=Path.Combine(parent,name);
        NoLinks(temp);NoLinks(dest);
        Directory.CreateDirectory(temp);
        try{
            StageSaves(source,Path.Combine(temp,title),list);
            if(!stamp.SequenceEqual(Snapshot(Contents(source,false))))throw new IOException("STALE");
            Directory.Move(temp,dest);
            return dest;
        }finally{if(Directory.Exists(temp))Directory.Delete(temp,true);}
    }
    internal Source[] ListBackups(string title){
        localBackups.Clear();
        if(!Regex.IsMatch(title??"",@"^[A-F0-9]{8}\z"))throw new InvalidDataException("TITLE");
        string parent=Path.Combine(root,"migration-backups");
        NoLinks(parent);
        if(!Directory.Exists(parent))return localBackups.ToArray();
        foreach(var folder in new DirectoryInfo(parent).EnumerateDirectories("manual-*").OrderByDescending(x=>x.Name,StringComparer.Ordinal)){
            if(!Regex.IsMatch(folder.Name,@"^manual-[0-9]{8}-[0-9]{6}-[0-9]{3}-[a-f0-9]{8}\z"))continue;
            string path=Path.Combine(folder.FullName,title);
            try{
                NoLinks(path);
                if(!Directory.Exists(path))continue;
                var files=Contents(path,false);
                localBackups.Add(new Source{id=Guid.NewGuid().ToString("N"),kind="save",format="save",path=path,title=title,
                    count=files.Count,bytes=files.Sum(x=>x.Length),snapshot=Snapshot(files),date=folder.CreationTime.ToString("yyyy-MM-dd HH:mm:ss")});
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidDataException){}
        }
        return localBackups.ToArray();
    }
    internal object Import(string id,string title){
        var source=found.Concat(localBackups).SingleOrDefault(x=>x.id==id);
        if(source==null)throw new InvalidOperationException("请重新查找来源。");
        bool pipeline=source.kind=="cache";
        if(!pipeline&&(title==""||source.title!=title||!Regex.IsMatch(title,"^[A-F0-9]{8}$")))throw new InvalidDataException("存档与当前游戏不匹配。");
        var list=Contents(source.path,pipeline);
        if(list.Count!=source.count||list.Sum(f=>f.Length)!=source.bytes||!source.snapshot.SequenceEqual(Snapshot(list)))throw new IOException("源文件已变化，请重新查找。");
        string dest=Path.Combine(root,pipeline?"cache":"data",pipeline?"pipelines":title);
        string backup=Path.Combine(root,"migration-backups",DateTime.Now.ToString("yyyyMMdd-HHmmss-")+Guid.NewGuid().ToString("N").Substring(0,8));
        string temp=Path.Combine(backup,"pending");
        NoLinks(dest);NoLinks(backup);
        long required=source.bytes+(pipeline?binary.Concat(histories).Select(n=>new FileInfo(Path.Combine(dest,n))).Where(f=>f.Exists).Sum(f=>f.Length):0);
        if(new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace<required+(512L<<20))throw new IOException("磁盘可用空间不足。");
        Directory.CreateDirectory(temp);
        int added=0;
        var replace=new List<string>();
        try{
            if(pipeline){
                for(int i=0;source.format=="index"&&i<binary.Length;i++){
                    string name=binary[i];
                    int n=MergeIndex(Path.Combine(dest,name),Path.Combine(source.path,name),Path.Combine(temp,name),tags[i]);
                    if(n>0){added+=n;replace.Add(name);}
                    else if(!File.Exists(Path.Combine(dest,name))){
                        // Preserve a valid header-only companion when the other index is populated.
                        File.WriteAllBytes(Path.Combine(temp,name),Encoding.ASCII.GetBytes(tags[i]));replace.Add(name);
                    }
                }
                foreach(string name in histories){
                    var path=Path.Combine(source.path,name);
                    if(!File.Exists(path))continue;
                    var current=Path.Combine(dest,name);
                    NoLinks(current);
                    var lines=File.Exists(current)?File.ReadAllLines(current).ToList():new List<string>();
                    var seen=new HashSet<string>(lines,StringComparer.Ordinal);
                    int before=lines.Count;
                    foreach(string line in File.ReadLines(path)){
                        // Rust read_key_lines accepts only 32 lowercase hexadecimal digits.
                        if(line.Length!=32||!Regex.IsMatch(line,"^[0-9a-fA-F]{32}$"))continue;
                        var canonical=line.ToLowerInvariant();
                        if(seen.Add(canonical))lines.Add(canonical);
                    }
                    if(before!=lines.Count){
                        added+=lines.Count-before;replace.Add(name);
                        File.WriteAllLines(Path.Combine(temp,name),lines,new UTF8Encoding(false));
                    }
                }
            }else{
                StageSaves(source.path,temp,list);added=list.Count;
                replace.AddRange(saves.Where(n=>Directory.Exists(Path.Combine(temp,n))));
            }
            Directory.CreateDirectory(dest);
            var undo=new Stack<Action>();
            try{
                foreach(var name in replace){
                    string current=Path.Combine(dest,name),old=Path.Combine(backup,name),next=Path.Combine(temp,name);
                    NoLinks(current);
                    if(Exists(current)){Relocate(current,old);undo.Push(()=>Relocate(old,current));}
                    Relocate(next,current);undo.Push(()=>Relocate(current,next));
                }
            }catch{
                while(undo.Count!=0)undo.Pop()();
                throw;
            }
            return new {added=added,backup=Directory.EnumerateFileSystemEntries(backup).Any(x=>x!=temp)?backup:""};
        }finally{
            // Only the newly created staging directory is disposable. Original files stay beside it.
            if(Directory.Exists(temp))Directory.Delete(temp,true);
            if(!Directory.EnumerateFileSystemEntries(backup).Any())Directory.Delete(backup);
        }
    }
}
