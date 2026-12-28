using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal static class UpdateFeedChecks {
    static readonly JavaScriptSerializer J=new JavaScriptSerializer();
    static readonly Version Current=new Version("2.1.0.11");
    static void Check(bool ok,string what){if(!ok)throw new Exception(what);}
    static void Reject(Action f,string what){
        try{f();}catch(InvalidDataException){return;}
        throw new Exception(what);
    }
    static byte[] Release(string tag,bool preview,params object[] assets){
        return Encoding.UTF8.GetBytes(J.Serialize(new{tag_name=tag,body="<b>untrusted release notes</b>",draft=false,prerelease=preview,assets=assets}));
    }
    static void Main(string[] args){
        Func<string,int,byte[]> noDownload=(n,l)=>{throw new Exception("Unexpected network fetch");};
        var local=UpdateFeed.InstalledNotes();
        Check(local!=null&&!String.IsNullOrWhiteSpace(local.zh)&&!String.IsNullOrWhiteSpace(local.en),"embedded bilingual notes");
        var legacy=UpdateFeed.Parse(Current,Release("v2.1",false),noDownload,0);
        Check(legacy.status=="current"&&legacy.notes==null,"legacy release text leaked");
        Check(UpdateFeed.Parse(Current,Release("v2.0",false),noDownload,0).status=="current","older stable");
        var previous=new Version("2.2.0.0");
        var installed=new Version("2.3.0.0");
        Check(UpdateFeed.Parse(previous,Release("v2.3",false),noDownload,0).status=="manual","2.2 must see the stable upgrade");
        Check(UpdateFeed.Parse(installed,Release("v2.3",false),noDownload,0).status=="current","2.3 must not reinstall itself");
        Check(UpdateFeed.Parse(installed,Release("v2.2",false),noDownload,0).status=="current","2.3 must reject a downgrade");
        var manual=UpdateFeed.Parse(Current,Release("v2.10",false),noDownload,0);
        Check(manual.status=="manual"&&manual.notes==null,"manual release text leaked");
        Reject(()=>UpdateFeed.Parse(Current,Release("v2.2",true),noDownload,0),"prerelease accepted");
        Reject(()=>UpdateFeed.Parse(Current,Release("v2.2/../../other",false),noDownload,0),"malformed tag accepted");
        Reject(()=>UpdateTrust.Verify(Encoding.ASCII.GetBytes("{}"),new byte[384],Current,0),"forged package accepted");
        foreach(var url in new[]{"http://release-assets.githubusercontent.com/x","https://example.com","https://release-assets.githubusercontent.com.example.com/a","https://a@objects.githubusercontent.com/b","https://objects.githubusercontent.com:9000/a"})
            Check(!UpdateFeed.AllowedRedirect(new Uri(url)),"unsafe redirect");
        Check(UpdateFeed.AllowedRedirect(new Uri("https://release-assets.githubusercontent.com/x")),"GitHub redirect");
        ReleaseDownloadChecks.Main();
        foreach(bool first in new[]{true,false}){
            int attempts=0;
            var fallback=UpdateFeed.CheckSources(first,CancellationToken.None,(mirror,token)=>{
                Check(mirror==(attempts==0?first:!first),"unexpected source order");
                if(attempts++==0)throw new IOException("offline");
                return new UpdateFeed.Result(Current,"available");
            });
            Check(attempts==2&&fallback.status=="available","fallback failed");
            attempts=0;
            UpdateFeed.CheckSources(first,CancellationToken.None,(mirror,token)=>{
                attempts++;
                return new UpdateFeed.Result(Current,"available");
            });
            Check(attempts==1,"redundant source request");
            var stale=UpdateFeed.CheckSources(first,CancellationToken.None,(mirror,token)=>
                new UpdateFeed.Result(Current,mirror==first?"current":"available"),true);
            Check(stale.status=="available","manual check missed update on secondary");
            var fresh=UpdateFeed.CheckSources(first,CancellationToken.None,(mirror,token)=>{
                if(mirror!=first)throw new IOException();
                return new UpdateFeed.Result(Current,"current");
            },true);
            Check(fresh.status=="current","secondary outage blocked current release");
        }
        using(var cancelled=new CancellationTokenSource()){
            cancelled.Cancel();
            try{
                UpdateFeed.CheckSources(true,cancelled.Token,(mirror,token)=>{throw new Exception("ignored cancellation");});
                throw new Exception("expected cancellation");
            }catch(OperationCanceledException){}
        }
        object manifest=new{name="update.json"},sig=new{name="update.json.sig"};
        var none=CancellationToken.None;
        var same=Release("v2.3",false,manifest,sig);
        Check(UpdateFeed.ParseMirror(installed,same,noDownload,0,none).status=="current","current mirror");
        Reject(()=>UpdateFeed.ParseMirror(installed,Release("v2.4",true,manifest,sig),noDownload,0,none),"mirror preview");
        Reject(()=>UpdateFeed.ParseMirror(installed,Release("v2.4",false,manifest),noDownload,0,none),"missing signature");
        Reject(()=>UpdateFeed.ParseMirror(installed,Release("v2.4",false,manifest,sig,sig),noDownload,0,none),"duplicate signature");
        Reject(()=>UpdateFeed.ParseMirror(installed,Release("v2.4",false,manifest,sig),(n,l)=>new byte[l],0,none),"forged mirror");
        Reject(()=>UpdateFeed.ParseMirror(installed,Release("v2.3/../x",false,manifest,sig),noDownload,0,none),"mirror traversal");
        if(args.Length>0){
            using(var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(28))){
                var result=UpdateFeed.Check(Current,cancel.Token);
                if(result.status=="current")Check(result.notes!=null&&result.notes.zh==local.zh&&result.notes.en==local.en,"wrong installed notes");
                Console.WriteLine("Public stable feed | "+result.current+" | "+result.status+" | "+result.version);
            }
        }
        Console.WriteLine("PASS: numeric ordering, unsigned fallback, redirect restrictions, invalid signature and release channel.");
    }
}
