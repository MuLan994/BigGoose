using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

// Honor the Windows TLS policy instead of the legacy csc.exe defaults.
[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

// Public, anonymous release metadata only. Only the locally pinned update key
// can authorize a package. Do not follow publisher-provided web links.
internal static class UpdateFeed {
    internal const string Page="https://github.com/MuLan994/BigGoose/releases/latest";
    const string Api="https://api.github.com/repos/MuLan994/BigGoose/releases/latest";
    const string MirrorApi="https://gitee.com/api/v5/repos/bigger-goose/BigGoose/releases/latest";
    const string Downloads="https://github.com/MuLan994/BigGoose/releases/download/";
    internal sealed class Notes {
        public string zh,en;
    }
    internal sealed class Result {
        public string status,current,version;
        public Notes notes;
        public long size;
        internal UpdateTrust candidate;
        internal Result(Version v,string state){current=v.ToString();status=state;}
    }
    internal sealed class ReleaseInfo {
        public string tag_name {get;set;}
        public bool? draft {get;set;}
        public bool? prerelease {get;set;}
        public AssetInfo[] assets {get;set;}
    }
    internal sealed class AssetInfo {
        public long id {get;set;}
        public string name {get;set;}
        public string state {get;set;}
        public long size {get;set;}
        public string digest {get;set;}
    }

    internal static bool AllowedRedirect(Uri url){
        return url!=null&&url.IsAbsoluteUri&&url.Scheme=="https"&&url.IsDefaultPort&&url.UserInfo==""&&
            (url.Host=="release-assets.githubusercontent.com"||url.Host=="objects.githubusercontent.com");
    }
    internal static void ReadHttps(string address,Stream output,long limit,CancellationToken cancel,Action<int> progress){
        var uri=new Uri(address);
        bool mirror=address.StartsWith(ReleaseDownload.MirrorBase,StringComparison.Ordinal);
        for(int attempt=0;attempt<3;attempt++){
            var req=(HttpWebRequest)WebRequest.Create(uri);
            req.UserAgent="BigGoose-Updater";
            req.Accept=address==Api?"application/vnd.github+json":address==MirrorApi?"application/json":"application/octet-stream";
            req.AllowAutoRedirect=false;
            req.Timeout=progress==null?8000:25000;
            req.ReadWriteTimeout=req.Timeout;
            using(cancel.Register(req.Abort))
            using(var response=(HttpWebResponse)req.GetResponse()){
                int code=(int)response.StatusCode;
                if(code==301||code==302||code==307||code==308){
                    Uri next;
                    if(address==Api||address==MirrorApi||!Uri.TryCreate(uri,response.Headers["Location"],out next)||
                        !(mirror?ReleaseDownload.AllowedGiteeRedirect(next):AllowedRedirect(next)))
                        throw new InvalidDataException("Unexpected redirect");
                    uri=next;
                    continue;
                }
                if(code!=200||response.ContentLength>limit||ReleaseDownload.IsHtml(response.ContentType))throw new IOException("Unexpected release response");
                using(var source=response.GetResponseStream()){
                    byte[] buffer=new byte[65536];
                    long count=0;
                    int reported=-1;
                    for(int n;(n=source.Read(buffer,0,buffer.Length))>0;){
                        cancel.ThrowIfCancellationRequested();
                        count+=n;
                        if(count>limit)throw new InvalidDataException("Oversize release response");
                        output.Write(buffer,0,n);
                        int percent=(int)(count*99/limit);
                        if(progress!=null&&reported!=percent){reported=percent;progress(percent);}
                    }
                    if(progress!=null&&count!=limit)throw new InvalidDataException("Incomplete download");
                    return;
                }
            }
        }
        throw new IOException("Too many redirects");
    }
    static byte[] Fetch(string address,int limit,CancellationToken token){
        using(var stream=new MemoryStream()){
            ReadHttps(address,stream,limit,token,null);
            return stream.ToArray();
        }
    }
    static string AssetUrl(long id){
        return id<=0?null:"https://api.github.com/repos/MuLan994/BigGoose/releases/assets/"+id;
    }
    internal static Result Check(Version current,CancellationToken token){
        return CheckRelease(current,token,false);
    }
    internal static Result CheckRelease(Version current,CancellationToken token,bool manualCheck){
        var result=CheckSources(DownloadRegion.ChinaFirst,token,(mirror,stop)=>{
            var raw=Fetch(mirror?MirrorApi:Api,512*1024,stop);
            var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if(!mirror)return Parse(current,raw,null,now,stop);
            return ParseMirror(current,raw,(name,limit)=>Fetch(ReleaseDownload.MirrorBase+name,limit,stop),now,stop);
        },manualCheck);
        if(result.status=="current")result.notes=InstalledNotes();
        return result;
    }

    // Reserve time for a second host even when the preferred one stalls.
    internal static Result CheckSources(bool chinaFirst,CancellationToken token,Func<bool,CancellationToken,Result> check,bool manualCheck=false){
        Result manual=null,current=null;
        for(int i=0;i<2;i++){
            token.ThrowIfCancellationRequested();
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)){
                if(i==0)timeout.CancelAfter(TimeSpan.FromSeconds(12));
                else if(current!=null)timeout.CancelAfter(TimeSpan.FromSeconds(4));
                try{
                    var result=check(i==0?chinaFirst:!chinaFirst,timeout.Token);
                    token.ThrowIfCancellationRequested();
                    if(result.status=="available")return result;
                    // Only a manual check consults a second host on an up-to-date
                    // response. Routine checks stay on the selected regional host.
                    if(result.status=="current"){
                        if(i==1||!manualCheck)return manual??result;
                        current=result;continue;
                    }
                    manual=result;
                }catch(Exception ex){
                    var web=ex as WebException;
                    if(web!=null&&web.Response!=null)web.Response.Dispose();
                    token.ThrowIfCancellationRequested();
                    if(i==1&&manual==null&&current==null)throw;
                }
            }
        }
        return manual??current;
    }

    // Gitee lists names without reliable sizes. Never use a supplied download
    // URL. The signed manifest determines the exact ZIP name, length and hash.
    internal static Result ParseMirror(Version current,byte[] data,Func<string,int,byte[]> fetch,long now,CancellationToken token){
        var release=new JavaScriptSerializer{MaxJsonLength=512*1024,RecursionLimit=16}
            .Deserialize<ReleaseInfo>(new UTF8Encoding(false,true).GetString(data));
        if(release==null||release.prerelease!=false||release.draft==true||release.assets==null)
            throw new InvalidDataException("Expected a stable mirror release");
        var tag=release.tag_name;
        var version=UpdateTrust.Release(tag);
        if(version<new Version(current.Major,current.Minor,current.Build,0))throw new InvalidDataException("Mirror is behind");
        var names=new HashSet<string>(StringComparer.Ordinal);
        foreach(var item in release.assets)
            if(item==null||String.IsNullOrEmpty(item.name)||!names.Add(item.name))
                throw new InvalidDataException("Invalid mirror listing");
        if(!names.Contains("update.json")||!names.Contains("update.json.sig"))
            throw new InvalidDataException("Missing mirror manifest");
        if(version<=current)return new Result(current,"current");
        token.ThrowIfCancellationRequested();
        var next=UpdateTrust.Verify(fetch(tag+"/update.json",4096),fetch(tag+"/update.json.sig",384),current,now);
        if(next.Tag!=tag)throw new InvalidDataException("Mirror tag mismatch");
        for(int i=0;i*ReleaseDownload.MirrorPartBytes<next.Size;i++){
            var path=ReleaseDownload.PartUri(tag,next.Asset,i).AbsolutePath;
            if(!names.Contains(Path.GetFileName(path)))throw new InvalidDataException("Missing mirror volume");
        }
        var result=new Result(current,"available"){candidate=next,size=next.Size,version=next.Build.ToString()};
        if(names.Contains("update-notes.json"))
            result.notes=ReleaseNotes(next,new AssetInfo{name="update-notes.json",size=-1},fetch);
        token.ThrowIfCancellationRequested();
        return result;
    }

    // Release prose has no role in validating or installing an update. Keep
    // the original signed manifest readable by 2.1.0.7 and bind optional
    // bilingual notes to the exact build and ZIP they describe.
    const int NotesLimit=16384;
    static Dictionary<string,object> NotesObject(byte[] json){
        return new JavaScriptSerializer{MaxJsonLength=NotesLimit,RecursionLimit=4}
            .Deserialize<Dictionary<string,object>>(new UTF8Encoding(false,true).GetString(json));
    }
    static Notes ReadLanguages(Dictionary<string,object> fields){
        var copy=new Notes{zh=fields["zh"] as string,en=fields["en"] as string};
        if(String.IsNullOrWhiteSpace(copy.zh)||String.IsNullOrWhiteSpace(copy.en)||
            copy.zh.Length>1200||copy.en.Length>1200)return null;
        return copy;
    }
    internal static Notes InstalledNotes(){
        using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("BigGoose.UpdateNotes.json"))
        using(var buffer=new MemoryStream()){
            if(source==null||source.Length>NotesLimit)return null;
            source.CopyTo(buffer);
            return ReadLanguages(NotesObject(buffer.ToArray()));
        }
    }
    static Notes ReleaseNotes(UpdateTrust next,AssetInfo asset,Func<string,int,byte[]> fetch){
        if((asset.size<1&&asset.size!=-1)||asset.size>NotesLimit||asset.name!="update-notes.json")return null;
        try{
            var bytes=fetch(next.Tag+"/update-notes.json",NotesLimit);
            if(asset.size!=-1&&bytes.Length!=asset.size)return null;
            var envelope=NotesObject(bytes);
            if(envelope==null||envelope.Count!=2)return null;
            var payload=Convert.FromBase64String((string)envelope["payload"]);
            var signature=Convert.FromBase64String((string)envelope["signature"]);
            if(!UpdateTrust.Signed(payload,signature))return null;
            var fields=NotesObject(payload);
            if(fields==null||fields.Count!=6||!Object.Equals(fields["schema"],1)||
                !Object.Equals(fields["tag"],next.Tag)||!Object.Equals(fields["build"],next.Build.ToString())||
                !Object.Equals(fields["sha256"],next.Hash))return null;
            return ReadLanguages(fields);
        }catch(Exception){
            // A missing, damaged or unreachable translation cannot invalidate
            // the already verified package or substitute someone else's text.
            return null;
        }
    }
    internal static Result Parse(Version current,byte[] data,Func<string,int,byte[]> fetch,long now,CancellationToken token=default(CancellationToken)){
        var release=new JavaScriptSerializer{MaxJsonLength=512*1024,RecursionLimit=16}
            .Deserialize<ReleaseInfo>(new UTF8Encoding(false,true).GetString(data));
        if(release==null||release.draft!=false||release.prerelease!=false||release.assets==null)
            throw new InvalidDataException("Expected a stable release");
        string tag=release.tag_name;
        Version v=UpdateTrust.Release(tag);
        var result=new Result(current,"current");
        if(v<new Version(current.Major,current.Minor,current.Build,0))return result;
        var assets=new Dictionary<string,AssetInfo>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in release.assets)if(item.state=="uploaded")assets.Add(item.name,item);
        if(fetch==null)fetch=(name,limit)=>{
            token.ThrowIfCancellationRequested();
            // Reuse the API host that just served the release metadata.
            var url=AssetUrl(assets[Path.GetFileName(name)].id);
            if(url!=null){
                try{return Fetch(url,limit,token);}
                catch(WebException ex){if(ex.Response!=null)ex.Response.Dispose();}
                catch(IOException){}
            }
            token.ThrowIfCancellationRequested();
            return Fetch(Downloads+name,limit,token);
        };
        if(v>current){
            result.status="manual";
            result.version=tag.Substring(1);
        }
        AssetInfo manifest,sig,zip;
        if(!assets.TryGetValue("update.json",out manifest)||!assets.TryGetValue("update.json.sig",out sig))return result;
        if(manifest.size>4096||manifest.size<=0||sig.size!=384)throw new InvalidDataException("Bad manifest assets");
        byte[] raw=fetch(tag+"/update.json",4096), signature=fetch(tag+"/update.json.sig",384);
        if(raw.Length!=manifest.size)throw new InvalidDataException("Manifest size mismatch");
        UpdateTrust next;
        try{ next=UpdateTrust.Verify(raw,signature,current,now); }
        catch(InvalidDataException){return result;}
        if(next.Tag!=tag||!assets.TryGetValue(next.Asset,out zip)||zip.name!=next.Asset||zip.size!=next.Size||
            (!String.IsNullOrEmpty(zip.digest)&&zip.digest!="sha256:"+next.Hash))
            throw new InvalidDataException("Release metadata mismatch");
        next.AssetId=zip.id;
        result.candidate=next;
        result.status="available";result.size=next.Size;result.version=next.Build.ToString();
        AssetInfo notes;
        if(assets.TryGetValue("update-notes.json",out notes))result.notes=ReleaseNotes(next,notes,fetch);
        return result;
    }

    static byte[] BundleRecord(ZipArchive zip,string name,int max){
        var entry=zip.GetEntry(name);
        if(entry==null||entry.Length<=0||entry.Length>max)throw new InvalidDataException("Missing update record");
        using(var source=entry.Open())
        using(var reader=new BinaryReader(source)){
            var bytes=reader.ReadBytes(max+1);
            if(bytes.Length!=entry.Length)throw new InvalidDataException("Bad update record");
            return bytes;
        }
    }
    // A cloud drive can carry the three unchanged release files together.
    // An offline bundle cannot choose a key, a URL or an installation path.
    internal static UpdateTrust Import(string local,UpdateTrust known,Version current,string work,CancellationToken token,Action<int> progress){
        UpdateTrust.CheckFile(local);
        if(Path.GetFullPath(local).StartsWith(Path.GetFullPath(work).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose an external package");
        using(var input=File.OpenRead(local)){
            if(input.Length>UpdateTrust.MaxArchive+2*1024*1024)throw new InvalidDataException("Oversize update");
            var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if(known!=null&&input.Length==known.Size){
                var verified=UpdateTrust.Verify(known.Manifest,known.Signature,current,now);
                Download(verified,work,token,progress,input);
                return verified;
            }
            using(var zip=new ZipArchive(input,ZipArchiveMode.Read,true)){
                if(zip.Entries.Count!=3)throw new InvalidDataException("Expected offline update bundle");
                var verified=UpdateTrust.Verify(BundleRecord(zip,"update.json",4096),BundleRecord(zip,"update.json.sig",384),current,now);
                var entry=zip.GetEntry(verified.Asset);
                if(entry==null||entry.Length!=verified.Size||known!=null&&verified.Build<known.Build)
                    throw new InvalidDataException("Unexpected offline package");
                using(var package=entry.Open())Download(verified,work,token,progress,package);
                return verified;
            }
        }
    }
    internal static void Download(UpdateTrust release,string work,CancellationToken token,Action<int> progress,Stream local=null){
        UpdateTrust.CheckDirectory(work);
        string archive=Path.Combine(work,"package.zip");
        var drive=new DriveInfo(Path.GetPathRoot(work));
        if(drive.AvailableFreeSpace<(local==null?2:1)*release.Size+UpdateTrust.MaxExpanded+128L*1024*1024)
            throw new IOException("Insufficient update space");
        foreach(string name in new[]{"package.zip","update.json","update.json.sig"}){
            var path=Path.Combine(work,name);
            if(UpdateTransaction.Exists(path,false))File.Delete(path);
        }
        try{
            string url=Downloads+release.Tag+"/"+release.Asset;
            if(local!=null){
                using(var file=new FileStream(archive,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    var buffer=new byte[131072];int percent=-1;
                    for(int n;(n=local.Read(buffer,0,buffer.Length))!=0;){
                        token.ThrowIfCancellationRequested();
                        if(file.Position+n>release.Size)throw new InvalidDataException("Oversize package");
                        file.Write(buffer,0,n);
                        int next=(int)(file.Position*99/release.Size);
                        if(percent!=next)progress(percent=next);
                    }
                    if(file.Position!=release.Size)throw new InvalidDataException("Incomplete package");
                    file.Flush(true);
                }
            }else{
                try{
                    ReleaseDownload.GetMirrored(url,AssetUrl(release.AssetId),release.Size,0,release.Size,release.Hash,work,archive,token,progress,release.Tag,release.Asset,DownloadRegion.ChinaFirst);
                }catch(ReleaseDownload.NoRanges){
                    using(var file=new FileStream(archive,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        ReadHttps(url,file,release.Size,token,progress);
                        file.Flush(true);
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            UpdateTrust.HashCheck(archive,release.Hash);
            token.ThrowIfCancellationRequested();
            using(var f=new FileStream(Path.Combine(work,"update.json"),FileMode.CreateNew))
                f.Write(release.Manifest,0,release.Manifest.Length);
            using(var f=new FileStream(Path.Combine(work,"update.json.sig"),FileMode.CreateNew))
                f.Write(release.Signature,0,release.Signature.Length);
            progress(100);
        }catch{
            if(UpdateTransaction.Exists(archive,false))File.Delete(archive);
            throw;
        }
    }
}
