using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

// Mirror and original share resume blocks. Only the independently pinned
// digest of the completed archive (or compressed member) authorizes its use.
internal static class ReleaseDownload {
    internal const int Block=4*1024*1024;
    internal sealed class NoRanges:Exception {}
    internal delegate byte[] ReadBlock(long start,int count,CancellationToken token);
    internal static bool ValidRange(string value,long start,int count,long total){
        return value=="bytes "+start+"-"+(start+count-1)+"/"+total;
    }

    internal const long MirrorPartBytes=22L*Block; // 88 MiB, aligned to the resume cache.
    internal const string MirrorBase="https://gitee.com/bigger-goose/BigGoose/releases/download/";
    internal delegate void OpenPart(int index,int size,CancellationToken token,Action<Stream> consume);
    internal static Uri PartUri(string tag,string asset,int index){
        UpdateTrust.Release(tag);
        if(index<0||index>=999||asset!="BigGoose-"+tag+"-windows-x64.zip"&&asset!="BigGoose-"+tag+"-mods.zip")
            throw new InvalidDataException("Unexpected mirror asset");
        return new Uri(MirrorBase+tag+"/"+asset+"."+(index+1).ToString("D3",System.Globalization.CultureInfo.InvariantCulture));
    }
    internal static bool AllowedGiteeRedirect(Uri url){
        return url!=null&&url.IsAbsoluteUri&&url.Scheme=="https"&&url.IsDefaultPort&&url.UserInfo==""&&
            (url.Host=="foruda.gitee.com"||url.Host=="gitee.com"&&
             url.AbsolutePath.StartsWith("/bigger-goose/BigGoose/attach_files/",StringComparison.OrdinalIgnoreCase));
    }
    internal static bool IsHtml(string contentType){
        return contentType!=null&&(contentType.StartsWith("text/html",StringComparison.OrdinalIgnoreCase)||
            contentType.StartsWith("application/xhtml+xml",StringComparison.OrdinalIgnoreCase));
    }
    // Gitee can ignore Range. Issue one GET per volume, consuming its 4 MiB
    // blocks directly into the same cache as GitHub without buffering the ZIP.
    static void ReadPart(Uri uri,int size,CancellationToken token,Action<Stream> consume){
        for(int hop=0;hop<4;hop++){
            token.ThrowIfCancellationRequested();
            var req=(HttpWebRequest)WebRequest.Create(uri);
            req.UserAgent="BigGoose-Updater";req.Accept="application/octet-stream";
            req.AllowAutoRedirect=false;req.Timeout=8000;req.ReadWriteTimeout=25000;
            try{
                using(token.Register(req.Abort))
                using(var response=(HttpWebResponse)req.GetResponse()){
                    int code=(int)response.StatusCode;
                    if(code==301||code==302||code==307||code==308){
                        Uri next;
                        if(!Uri.TryCreate(uri,response.Headers["Location"],out next)||!AllowedGiteeRedirect(next))
                            throw new InvalidDataException("NETWORK");
                        uri=next;continue;
                    }
                    if(code!=200||IsHtml(response.ContentType)||response.ContentLength>=0&&response.ContentLength!=size)
                        throw new InvalidDataException("NETWORK");
                    using(var input=response.GetResponseStream())consume(input);
                    return;
                }
            }catch(WebException ex){
                if(ex.Response!=null)ex.Response.Dispose();
                token.ThrowIfCancellationRequested();
                throw;
            }
        }
        throw new InvalidDataException("NETWORK");
    }

    static void ReadExact(Stream stream,byte[] data,int count,CancellationToken token){
        for(int at=0;at<count;){
            token.ThrowIfCancellationRequested();
            int n=stream.Read(data,at,count-at);
            if(n==0)throw new EndOfStreamException();
            at+=n;
        }
    }

    sealed class Source {
        readonly Uri origin,api;
        readonly long total;
        volatile Uri resolved;
        int failures;
        internal Source(string address,string alternate,long size){
            origin=new Uri(address);api=String.IsNullOrEmpty(alternate)?null:new Uri(alternate);total=size;
            if(origin.Scheme!="https"||origin.Host!="github.com"||!origin.IsDefaultPort||origin.UserInfo!=""||
                api!=null&&(api.Scheme!="https"||api.Host!="api.github.com"||!api.IsDefaultPort||api.UserInfo!=""))
                throw new InvalidDataException("NETWORK");
        }
        internal byte[] Read(long start,int count,CancellationToken token){
            for(int attempt=0;;attempt++){
                token.ThrowIfCancellationRequested();
                Uri uri=resolved??(api!=null&&(failures&1)!=0?api:origin);
                try{
                    for(int hop=0;hop<3;hop++){
                        var req=(HttpWebRequest)WebRequest.Create(uri);
                        req.UserAgent="BigGoose-Updater";req.Accept="application/octet-stream";
                        req.AllowAutoRedirect=false;req.Timeout=12000;req.ReadWriteTimeout=25000;
                        req.AddRange(start,start+count-1);
                        req.ServicePoint.ConnectionLimit=Math.Max(4,req.ServicePoint.ConnectionLimit);
                        using(token.Register(req.Abort))
                        using(var response=(HttpWebResponse)req.GetResponse()){
                            int code=(int)response.StatusCode;
                            if(code==301||code==302||code==307||code==308){
                                Uri next;
                                if(!Uri.TryCreate(uri,response.Headers["Location"],out next)||!UpdateFeed.AllowedRedirect(next))
                                    throw new InvalidDataException("NETWORK");
                                uri=next;continue;
                            }
                            if(code==200)throw new NoRanges();
                            if(code!=206||IsHtml(response.ContentType)||response.ContentLength!=count||!ValidRange(response.Headers["Content-Range"],start,count,total))
                                throw new InvalidDataException("NETWORK");
                            resolved=uri;
                            byte[] data=new byte[count];
                            using(var stream=response.GetResponseStream())ReadExact(stream,data,count,token);
                            return data;
                        }
                    }
                    throw new InvalidDataException("NETWORK");
                }catch(Exception ex){
                    var web=ex as WebException;
                    if(web!=null&&web.Response!=null)web.Response.Dispose();
                    token.ThrowIfCancellationRequested();
                    if(attempt>=2||web==null&&!(ex is IOException))throw;
                    resolved=null;Interlocked.Increment(ref failures);
                    token.WaitHandle.WaitOne(400*(attempt+1));
                }
            }
        }
    }
    internal static void Get(string address,string alternate,long total,long offset,long length,string digest,
                             string work,string target,CancellationToken token,Action<int> progress){
        GetBlocks(new Source(address,alternate,total).Read,offset,length,digest,work,target,token,progress);
    }

    internal static void GetMirrored(string address,string alternate,long total,long offset,long length,string digest,
                                    string work,string target,CancellationToken token,Action<int> progress,
                                    string tag,string asset,bool chinaFirst){
        if(total<=0||length<=0||offset<0||offset>total-length)throw new InvalidDataException("SIZE");
        // Only complete release assets are mirrored. Third-party model spans
        // retain their exact compressed offsets and original pinned hashes.
        if(offset!=0||length!=total){Get(address,alternate,total,offset,length,digest,work,target,token,progress);return;}
        ReadBlock github=new Source(address,alternate,total).Read;
        OpenPart mirror=(i,size,stop,consume)=>ReadPart(PartUri(tag,asset,i),size,stop,consume);
        GetPreferred(github,mirror,length,digest,work,target,token,progress,chinaFirst);
    }
    static bool Unavailable(Exception e){
        return e is NoRanges||e is WebException||e is IOException||e is InvalidDataException;
    }
    internal static void GetPreferred(ReadBlock github,OpenPart mirror,long length,string digest,string work,string target,
                                      CancellationToken token,Action<int> progress,bool chinaFirst){
        int high=-1;
        Action<int> report=n=>{if(n>high)progress(high=n);};
        Action<bool> download=china=>GetBlocks(github,0,length,digest,work,target,token,report,china?mirror:null);
        try{download(chinaFirst);}
        catch(Exception first){
            token.ThrowIfCancellationRequested();
            if(!Unavailable(first)||File.Exists(target))throw;
            bool mixed=chinaFirst&&high>=0&&high<99;
            if(high==99){high=0;progress(0);} // Bad digest, all cached blocks were discarded.
            try{download(!chinaFirst);}
            catch(Exception second){
                token.ThrowIfCancellationRequested();
                // A mirror may have supplied bad blocks before disconnecting.
                // After the cache is discarded, try the original alone once.
                if(mixed&&high==99&&second is InvalidDataException&&!File.Exists(target)){
                    high=0;progress(0);download(false);return;
                }
                // Preserve the caller's full GitHub transfer for non-Range gateways.
                if(!chinaFirst&&first is NoRanges&&Unavailable(second)&&!File.Exists(target))throw new NoRanges();
                throw;
            }
        }
    }

    internal static void GetBlocks(ReadBlock read,long offset,long length,string digest,string work,string target,
                                   CancellationToken token,Action<int> progress,OpenPart mirror=null){
        if(length<=0||length>UpdateTrust.MaxArchive||offset<0||!System.Text.RegularExpressions.Regex.IsMatch(digest,@"\A[0-9a-fA-F]{64}\z"))
            throw new InvalidDataException("SIZE");
        UpdateTrust.CheckDirectory(work);
        var cache=Path.Combine(work,"partial-"+digest.ToLowerInvariant());
        Directory.CreateDirectory(cache);
        UpdateTrust.CheckDirectory(cache);
        var paths=Enumerable.Range(0,(int)((length+Block-1)/Block)).Select(i=>Path.Combine(cache,i+".part")).ToArray();
        string gate=Path.Combine(cache,"transfer.lock");
        if(File.Exists(gate))UpdateTrust.CheckFile(gate);
        bool discard=false;
        using(var guard=new FileStream(gate,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
            try{
                var sync=new object();
                long received=0;
                Func<int,int> size=i=>(int)Math.Min(Block,length-(long)i*Block);
                Func<int,bool> ready=i=>{
                    string path=paths[i];
                    if(!UpdateTransaction.Exists(path,false))return false;
                    if(new FileInfo(path).Length==size(i))return true;
                    File.Delete(path);return false;
                };
                Action<int,byte[]> fetch=(i,data)=>{
                    token.ThrowIfCancellationRequested();
                    int bytes=size(i);
                    if(!ready(i)){
                        if(data==null){
                            data=read(offset+(long)i*Block,bytes,token);
                            if(data.Length!=bytes)throw new InvalidDataException("NETWORK");
                        }
                        // Incomplete blocks are discarded by length on the next attempt.
                        using(var f=new FileStream(paths[i],FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            f.Write(data,0,bytes);
                    }
                    lock(sync){received+=bytes;progress((int)(received*98/length));}
                };
                int group=mirror==null?1:(int)(MirrorPartBytes/Block),groups=(paths.Length+group-1)/group;
                Func<int,bool> transfer=index=>{
                    int first=index*group,end=Math.Min(first+group,paths.Length);
                    bool cached=Enumerable.Range(first,end-first).All(ready);
                    if(mirror==null||cached){
                        for(int i=first;i<end;i++)fetch(i,null);
                        return !cached;
                    }
                    int bytes=(int)Math.Min(MirrorPartBytes,length-(long)index*MirrorPartBytes);
                    mirror(index,bytes,token,input=>{
                        var buffer=new byte[Math.Min(Block,bytes)];
                        for(int i=first;i<end;i++){
                            ReadExact(input,buffer,size(i),token);
                            if(i==end-1&&input.ReadByte()!=-1)throw new InvalidDataException("NETWORK");
                            fetch(i,buffer);
                        }
                    });
                    return true;
                };
                // Probe the first missing group before opening concurrent requests.
                int at=0;
                while(at<groups&&!transfer(at++)){}
                try{
                    if(at<groups)Parallel.For(at,groups,new ParallelOptions{MaxDegreeOfParallelism=mirror==null?4:2,CancellationToken=token},
                        i=>transfer(i));
                }catch(AggregateException ex){
                    token.ThrowIfCancellationRequested();
                    var errors=ex.Flatten().InnerExceptions;
                    if(errors.All(Unavailable))throw errors[0];
                    throw ex.GetBaseException();
                }
                token.ThrowIfCancellationRequested();progress(99);
                using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    for(int i=0;i<paths.Length;i++){
                        token.ThrowIfCancellationRequested();
                        UpdateTrust.CheckFile(paths[i]);
                        using(var f=File.OpenRead(paths[i])){
                            if(f.Length!=Math.Min(Block,length-(long)i*Block)){discard=true;throw new InvalidDataException("HASH");}
                            f.CopyTo(output);
                        }
                    }
                    output.Flush(true);
                }
                token.ThrowIfCancellationRequested();
                discard=true;
                try{UpdateTrust.HashCheck(target,digest);}
                catch(InvalidDataException){File.Delete(target);throw;}
            }finally{
                if(discard)foreach(var path in paths){
                    try{if(UpdateTransaction.Exists(path,false))File.Delete(path);}
                    catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }
        }
        // Keep the empty lock file. Removing a live peer's lock would race its next request.
    }
}
