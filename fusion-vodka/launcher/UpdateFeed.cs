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
        for(int attempt=0;attempt<3;attempt++){
            var req=(HttpWebRequest)WebRequest.Create(uri);
            req.UserAgent="BigGoose-Updater";
            req.Accept=address==Api?"application/vnd.github+json":"application/octet-stream";
            req.AllowAutoRedirect=false;
            req.Timeout=progress==null?8000:25000;
            req.ReadWriteTimeout=req.Timeout;
            using(cancel.Register(req.Abort))
            using(var response=(HttpWebResponse)req.GetResponse()){
                int code=(int)response.StatusCode;
                if(code==301||code==302||code==307||code==308){
                    Uri next;
                    if(address==Api||!Uri.TryCreate(uri,response.Headers["Location"],out next)||!AllowedRedirect(next))
                        throw new InvalidDataException("Unexpected redirect");
                    uri=next;
                    continue;
                }
                if(code!=200||response.ContentLength>limit)throw new IOException("Unexpected release response");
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
        var result=Parse(current,Fetch(Api,512*1024,token),
            null,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),token);
        if(result.status=="current")result.notes=InstalledNotes();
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
        if(asset.size<1||asset.size>NotesLimit||asset.name!="update-notes.json")return null;
        try{
            var bytes=fetch(next.Tag+"/update-notes.json",NotesLimit);
            if(bytes.Length!=asset.size)return null;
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
                    ReleaseDownload.Get(url,AssetUrl(release.AssetId),release.Size,0,release.Size,release.Hash,work,archive,token,progress);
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
