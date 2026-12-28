using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Use the Windows country/region, independent of UI language and number format.
// No network lookup. Only a preference is selectable, never a custom URL.
internal static class DownloadRegion {
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,ExactSpelling=true)]
    static extern int GetUserDefaultGeoName(StringBuilder name,int size);
    static string WindowsRegion(){
        try{
            var name=new StringBuilder(8);
            return GetUserDefaultGeoName(name,name.Capacity)>0?name.ToString():null;
        }catch(EntryPointNotFoundException){return null;}
         catch(DllNotFoundException){return null;}
         catch(System.Security.SecurityException){return null;}
    }
    static readonly string Region=WindowsRegion();
    internal static volatile string Mode="auto";
    internal static bool Valid(string mode){return mode=="auto"||mode=="gitee"||mode=="github";}
    internal static bool PreferGitee(string mode,string region){
        return mode=="gitee"||(mode=="auto"&&String.Equals(region,"CN",StringComparison.OrdinalIgnoreCase));
    }
    internal static bool ChinaFirst {get{return PreferGitee(Mode,Region);}}
}

// Shared by the launcher and the independent update worker. The public key is
// embedded at compile time. Nothing in the network response selects a key.
internal sealed class UpdateTrust {
    internal const string Index="launcher/update-files.sha256";
    internal const long MaxArchive=1024L*1024*1024;
    internal const long MaxExpanded=2048L*1024*1024;
    internal const string Product="BigGoose";
    static readonly Encoding Utf8=new UTF8Encoding(false,true);
    static readonly StringComparer CI=StringComparer.OrdinalIgnoreCase;
    internal Version Build;
    internal string Tag,Asset,Hash;
    internal long Size;
    internal long AssetId; // Optional GitHub transport hint only. Never used to validate content.
    internal byte[] Manifest,Signature;

    internal static Version Release(string tag){
        if(tag==null||!Regex.IsMatch(tag,@"^v(?:0|[1-9][0-9]{0,4})\.(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4}))?\z"))
            throw new InvalidDataException("Bad release tag");
        var v=new Version(tag.Substring(1));
        return new Version(v.Major,v.Minor,Math.Max(0,v.Build),0);
    }
    static long Integer(object o){
        if(!(o is int)&&!(o is long))throw new InvalidDataException("Expected an integer");
        return Convert.ToInt64(o);
    }
    internal static bool Signed(byte[] json,byte[] signature){
        if(signature.Length!=384)return false;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("BigGoose.UpdateKey.xml"))
        using(var reader=new StreamReader(stream))
        using(var rsa=new RSACryptoServiceProvider(new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey})){
            rsa.PersistKeyInCsp=false;
            rsa.FromXmlString(reader.ReadToEnd());
            return rsa.KeySize==3072&&rsa.VerifyData(json,CryptoConfig.MapNameToOID("SHA256"),signature);
        }
    }
    internal static UpdateTrust Verify(byte[] json,byte[] signature,Version current,long now){
        if(json.Length<2||json.Length>4096||signature.Length!=384)throw new InvalidDataException("Invalid update data");
        if(!Signed(json,signature))throw new InvalidDataException("Invalid publisher signature");
        var m=new JavaScriptSerializer{MaxJsonLength=4096,RecursionLimit=4}.Deserialize<Dictionary<string,object>>(Utf8.GetString(json));
        if(m==null||m.Count!=11||Integer(m["schema"])!=1||(string)m["product"]!=Product||(string)m["platform"]!="windows-x64")
            throw new InvalidDataException("Incompatible update");
        var tag=(string)m["tag"];
        var target=Release(tag);
        var build=new Version((string)m["build"]);
        var floor=new Version((string)m["minimum"]);
        long issued=Integer(m["published"]),expires=Integer(m["expires"]),size=Integer(m["size"]);
        string asset=(string)m["asset"],hash=(string)m["sha256"];
        if(build.Revision<0||floor.Revision<0||floor>current||build<=current||
            build.Major!=target.Major||build.Minor!=target.Minor||build.Build!=target.Build||
            size<=0||size>MaxArchive||asset!="BigGoose-"+tag+"-windows-x64.zip"||
            issued<0||issued>now+900||expires<=now||expires<=issued||expires-issued>93L*86400||
            !Regex.IsMatch(hash,@"^[a-f0-9]{64}\z"))throw new InvalidDataException("Unexpected update metadata");
        return new UpdateTrust{Build=build,Tag=tag,Asset=asset,Hash=hash,Size=size,Manifest=json,Signature=signature};
    }
    internal static string Digest(Stream input){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","");
    }
    internal static void CheckFile(string path){
        if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)
            throw new IOException("Unexpected update file");
    }
    internal static void CheckDirectory(string path){
        for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)
            if(!d.Exists||(d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Unsafe update folder");
    }
    internal static byte[] Read(string path,int limit){
        CheckDirectory(Path.GetDirectoryName(path));
        CheckFile(path);
        using(var f=File.OpenRead(path)){
            if(f.Length>limit)throw new InvalidDataException("Oversize update record");
            using(var reader=new BinaryReader(f))return reader.ReadBytes((int)f.Length);
        }
    }
    internal static Dictionary<string,string> Inventory(string folder){
        byte[] bytes=Read(Path.Combine(folder,Index),1024*1024);
        var files=new Dictionary<string,string>(CI);
        using(var lines=new StringReader(Utf8.GetString(bytes))){
            string line;
            while((line=lines.ReadLine())!=null){
                var p=line.Split('|');
                if(p.Length!=2||files.Count>=4095||!Regex.IsMatch(p[1],@"^[0-9A-F]{64}\z"))throw new InvalidDataException("Invalid update inventory");
                UpdateTransaction.ValidatePath(p[0]);
                files.Add(p[0],p[1]);
            }
        }
        foreach(string p in new[]{"Biggoose.exe","vodka.exe","Biggoose.exe.config","launcher/index.html","launcher/build.sha256","launcher/app.js","WebView2Loader.dll"})
            if(!files.ContainsKey(p))throw new InvalidDataException("Incomplete program inventory");
        using(var memory=new MemoryStream(bytes))files.Add(Index,Digest(memory));
        return files;
    }
    internal static void HashCheck(string path,string expected){
        CheckFile(path);
        using(var f=File.OpenRead(path))if(!CI.Equals(Digest(f),expected))throw new InvalidDataException("Update checksum mismatch");
    }

    // Keep the validated ZIP open read-only until all entries are consumed.
    // Extract to a new tree only. An existing user config is never staged.
    internal Dictionary<string,string> Stage(string path,string stage){
        CheckFile(path);
        CheckDirectory(Path.GetDirectoryName(stage));
        if(Directory.Exists(stage)||File.Exists(stage))throw new IOException("Update staging area is in use");
        Directory.CreateDirectory(stage);
        CheckDirectory(stage);
        string prefix="BigGoose "+Tag.Substring(1)+"/";
        var seen=new HashSet<string>(CI);
        long left=MaxExpanded;
        using(var f=File.OpenRead(path)){
            if(f.Length!=Size||!CI.Equals(Digest(f),Hash))throw new InvalidDataException("Invalid update ZIP");
            f.Position=0;
            using(var archive=new ZipArchive(f,ZipArchiveMode.Read,false,Utf8)){
                if(archive.Entries.Count>4097)throw new InvalidDataException("Too many archive entries");
                foreach(var entry in archive.Entries){
                    if(!entry.FullName.StartsWith(prefix,StringComparison.Ordinal)||
                       (entry.ExternalAttributes&0x400)!=0||((entry.ExternalAttributes>>16)&0xf000)==0xa000)
                        throw new InvalidDataException("Invalid archive entry");
                    string name=entry.FullName.Substring(prefix.Length);
                    if(!seen.Add(name)||entry.Length<0||entry.Length>left)throw new InvalidDataException("Duplicate or large archive entry");
                    left-=entry.Length;
                    if(name=="config/fusion.ini")continue;
                    UpdateTransaction.ValidatePath(name);
                    string target=Path.Combine(stage,name);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    CheckDirectory(Path.GetDirectoryName(target));
                    using(var source=entry.Open())
                    using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        var buffer=new byte[65536];
                        long remaining=entry.Length;
                        for(int n;(n=source.Read(buffer,0,buffer.Length))>0;){
                            remaining-=n;
                            if(remaining<0)throw new InvalidDataException("Invalid expanded size");
                            output.Write(buffer,0,n);
                        }
                        if(remaining!=0)throw new InvalidDataException("Truncated archive entry");
                    }
                }
            }
        }
        if(!seen.Remove("config/fusion.ini"))throw new InvalidDataException("Expected a full release");
        var files=Inventory(stage);
        if(!seen.SetEquals(files.Keys))throw new InvalidDataException("Unexpected archive file list");
        // UpdateTransaction verifies every staged file immediately before apply.
        string exe=Path.Combine(stage,"Biggoose.exe");
        HashCheck(exe,files["Biggoose.exe"]);
        if(FileVersionInfo.GetVersionInfo(exe).FileVersion!=Build.ToString())throw new InvalidDataException("Wrong application build");
        return files;
    }
}
