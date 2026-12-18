using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

// Immutable GitHub assets only. Both the ZIP and a single deflated member
// have an independently pinned SHA-256. Never trust a cache hit by length.
internal static class ReleaseDownload {
    internal const int Block=4*1024*1024;
    internal sealed class NoRanges:Exception {}
    internal delegate byte[] ReadBlock(long start,int count,CancellationToken token);
    internal static bool ValidRange(string value,long start,int count,long total){
        return value=="bytes "+start+"-"+(start+count-1)+"/"+total;
    }

    sealed class Source {
        readonly Uri origin,api;
        readonly long total;
        volatile Uri resolved;
        int failures;
        internal Source(string address,string alternate,long size){
            origin=new Uri(address);api=String.IsNullOrEmpty(alternate)?null:new Uri(alternate);total=size;
            if(origin.Scheme!="https"||origin.Host!="github.com"||api!=null&&(api.Scheme!="https"||api.Host!="api.github.com"))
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
                            if(code!=206||response.ContentLength!=count||!ValidRange(response.Headers["Content-Range"],start,count,total))
                                throw new InvalidDataException("NETWORK");
                            resolved=uri;
                            byte[] data=new byte[count];
                            using(var stream=response.GetResponseStream()){
                                for(int at=0;at<count;){
                                    token.ThrowIfCancellationRequested();
                                    int n=stream.Read(data,at,count-at);
                                    if(n==0)throw new EndOfStreamException();
                                    at+=n;
                                }
                            }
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

    internal static void GetBlocks(ReadBlock read,long offset,long length,string digest,string work,string target,
                                   CancellationToken token,Action<int> progress){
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
                Action<int> fetch=i=>{
                    token.ThrowIfCancellationRequested();
                    int bytes=(int)Math.Min(Block,length-(long)i*Block);
                    string p=paths[i];
                    if(UpdateTransaction.Exists(p,false)&&new FileInfo(p).Length!=bytes)File.Delete(p);
                    if(!File.Exists(p)){
                        var data=read(offset+(long)i*Block,bytes,token);
                        if(data.Length!=bytes)throw new InvalidDataException("NETWORK");
                        // Incomplete blocks are discarded by length on the next attempt.
                        using(var f=new FileStream(p,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            f.Write(data,0,bytes);
                    }
                    lock(sync){received+=bytes;progress((int)(received*98/length));}
                };
                // Probe one block before parallel requests, avoiding four full
                // downloads through gateways that ignore Range.
                fetch(0);
                try{
                    Parallel.For(1,paths.Length,new ParallelOptions{MaxDegreeOfParallelism=4,CancellationToken=token},fetch);
                }catch(AggregateException ex){token.ThrowIfCancellationRequested();throw ex.GetBaseException();}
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
                UpdateTrust.HashCheck(target,digest);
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
