using System;
using System.IO;
using System.Net;
using System.Threading;

// No Internet access or private signing keys. Exercise both transports against
// the real cache and a synthetic ZIP-sized byte stream.
internal static class ReleaseDownloadChecks {
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static void Reject<T>(Action action) where T:Exception{
        try{action();}catch(T){return;}
        throw new Exception("Expected "+typeof(T).Name);
    }
    static void Routes(){
        const string tag="v2.5.1",file="BigGoose-v2.5.1-windows-x64.zip";
        Check(ReleaseDownload.PartUri(tag,file,0).AbsoluteUri==
            "https://gitee.com/bigger-goose/BigGoose/releases/download/v2.5.1/"+file+".001","first part");
        Check(ReleaseDownload.PartUri("v2.5","BigGoose-v2.5-mods.zip",3).AbsolutePath.EndsWith(".004"),"mods suffix");
        Reject<InvalidDataException>(()=>ReleaseDownload.PartUri(tag,"../"+file,0));
        Reject<InvalidDataException>(()=>ReleaseDownload.PartUri(tag+"/..",file,0));
        foreach(string address in new[]{"https://foruda.gitee.com/payload","https://gitee.com/bigger-goose/BigGoose/attach_files/42/download/asset"})
            Check(ReleaseDownload.AllowedGiteeRedirect(new Uri(address)),"expected download host");
        foreach(string address in new[]{"http://foruda.gitee.com/a","https://foruda.gitee.com.evil.test/a",
            "https://foruda.gitee.com:444/a","https://u@foruda.gitee.com/a","https://gitee.com/other/BigGoose/attach_files/1",
            "https://gitee.com/login","https://release-assets.githubusercontent.com/a"})
            Check(!ReleaseDownload.AllowedGiteeRedirect(new Uri(address)),"unexpected download host");
        Check(ReleaseDownload.IsHtml("Text/HTML; charset=utf8")&&ReleaseDownload.IsHtml("application/xhtml+xml")&&
            !ReleaseDownload.IsHtml("application/zip"),"HTML gateway detection");
    }
    static void Transfers(string root){
        const int part=88*1024*1024;
        Check(ReleaseDownload.MirrorPartBytes==part,"mirror format");
        byte[] sample=new byte[part+123];
        new Random(42).NextBytes(sample);
        string hash;
        using(var source=new MemoryStream(sample))hash=UpdateTrust.Digest(source);
        var dest=Path.Combine(root,"output.zip");
        var token=CancellationToken.None;
        ReleaseDownload.ReadBlock noGithub=(s,n,c)=>{throw new Exception("unexpected GitHub request");};
        int[] hits=new int[2];
        ReleaseDownload.OpenPart local=(index,size,c,read)=>{
            Check(size==(index==0?part:123),"wrong volume length");
            hits[index]++;
            using(var input=new MemoryStream(sample,index*part,size,false))read(input);
        };
        using(var stop=new CancellationTokenSource()){
            Reject<OperationCanceledException>(()=>ReleaseDownload.GetPreferred(noGithub,local,sample.Length,hash,root,dest,
                stop.Token,n=>{if(n>=97)stop.Cancel();},true));
            Check(!File.Exists(dest),"cancelled transfer installed");
        }
        ReleaseDownload.GetPreferred(noGithub,local,sample.Length,hash,root,dest,token,n=>{},true);
        Check(hits[0]==1&&hits[1]==1,"complete volume fetched twice");
        UpdateTrust.HashCheck(dest,hash);File.Delete(dest);
        int tail=0,progress=0;
        ReleaseDownload.GetPreferred((s,n,c)=>{
            Check(s==part&&n==123,"GitHub re-fetched an existing block");
            tail++;return new MemoryStream(sample,part,n).ToArray();
        },(i,n,c,read)=>{
            if(i==1)throw new WebException();
            local(i,n,c,read);
        },sample.Length,hash,root,dest,token,n=>{Check(n>=progress,"backward progress");progress=n;},true);
        Check(tail==1&&progress==99,"did not finish over GitHub");
        UpdateTrust.HashCheck(dest,hash);File.Delete(dest);

        int span=ReleaseDownload.Block+1;
        using(var source=new MemoryStream(sample,0,span))hash=UpdateTrust.Digest(source);
        ReleaseDownload.GetPreferred((s,n,c)=>new MemoryStream(sample,(int)s,n).ToArray(),
            (i,n,c,read)=>read(new MemoryStream(new byte[ReleaseDownload.Block])),
            span,hash,root,dest,token,n=>{},true);
        UpdateTrust.HashCheck(dest,hash);File.Delete(dest);

        byte[] small={1,2,3,4,5,6};
        using(var source=new MemoryStream(small))hash=UpdateTrust.Digest(source);
        ReleaseDownload.ReadBlock good=(s,n,c)=>small;
        ReleaseDownload.ReadBlock unsupported=(s,n,c)=>{throw new ReleaseDownload.NoRanges();};
        ReleaseDownload.OpenPart bad=(i,n,c,read)=>read(new MemoryStream(new byte[n]));
        ReleaseDownload.OpenPart missing=(i,n,c,read)=>{throw new WebException();};
        ReleaseDownload.GetPreferred(unsupported,(i,n,c,read)=>read(new MemoryStream(small)),small.Length,hash,root,dest,token,n=>{},false);
        UpdateTrust.HashCheck(dest,hash);File.Delete(dest);
        foreach(int extra in new[]{0,-1,1}){
            ReleaseDownload.GetPreferred(good,(i,n,c,read)=>read(new MemoryStream(new byte[n+extra])),small.Length,hash,root,dest,token,n=>{},true);
            UpdateTrust.HashCheck(dest,hash);File.Delete(dest);
        }
        Reject<InvalidDataException>(()=>ReleaseDownload.GetPreferred((s,n,c)=>new byte[n],bad,small.Length,hash,root,dest,token,n=>{},true));
        Check(!File.Exists(dest)&&Directory.GetFiles(root,"*.part",SearchOption.AllDirectories).Length==0,"corrupt cache reused");
        foreach(bool china in new[]{false,true})
            Reject<ReleaseDownload.NoRanges>(()=>ReleaseDownload.GetPreferred(unsupported,missing,small.Length,hash,root,dest,token,n=>{},china));
        ReleaseDownload.GetBlocks((s,n,c)=>{Check(s==42&&n==small.Length,"shifted member range");return small;},42,small.Length,hash,root,dest,token,n=>{});
        UpdateTrust.HashCheck(dest,hash);
    }
    public static void Main(){
        Routes();
        string root=Path.Combine(Path.GetTempPath(),"biggoose-mirror-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try{Transfers(root);}
        finally{Directory.Delete(root,true);}
        Console.WriteLine("PASS: Gitee routes, streamed volumes, cancellation, resume, failover, offsets and tamper rejection");
    }
}
