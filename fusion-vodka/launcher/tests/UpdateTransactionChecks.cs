using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

// Compile with ../UpdateTransaction.cs. No network, elevation or child processes.
internal static class UpdateTransactionChecks {
    static void Check(bool ok,string name){if(!ok)throw new Exception("Update check failed: "+name);}
    static void Reject(Action operation,string name){
        try{operation();}
        catch(InvalidDataException){return;}
        catch(IOException){return;}
        catch(AggregateException){return;}
        throw new Exception("Unexpectedly accepted: "+name);
    }
    sealed class Fixture : IDisposable {
        readonly string parent=Path.GetFullPath(Path.GetTempPath());
        internal readonly string root,stage,backup;
        internal readonly Dictionary<string,string> oldFiles=new Dictionary<string,string>(),newFiles=new Dictionary<string,string>();
        internal Fixture(){
            root=Path.Combine(parent,"BigGoose-Txn-"+Guid.NewGuid().ToString("N"));
            stage=Path.Combine(root,".biggoose-update","stage");
            backup=Path.Combine(root,".biggoose-update","backup");
            Directory.CreateDirectory(stage);
            Write("config/fusion.ini","user settings");
            Write("data/user/save","game progress");
            Write("launcher/untracked.js","local");
            Write("bindings.ini","user keys");
        }
        internal void Write(string name,string value){
            string path=Path.Combine(root,name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,value);
        }
        internal string Read(string name){
            string path=Path.Combine(root,name);
            return File.Exists(path)?File.ReadAllText(path):null;
        }
        internal void FilePair(string name,string before,string after){
            if(before!=null){Write(name,before);oldFiles.Add(name,Sha(Path.Combine(root,name)));}
            if(after!=null){
                string path=Path.Combine(stage,name);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path,after);
                newFiles.Add(name,Sha(path).ToLowerInvariant());
            }
        }
        static string Sha(string path){
            using(var sha=SHA256.Create())
            using(var stream=File.OpenRead(path))return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
        }
        internal void Apply(){UpdateTransaction.Apply(root,stage,backup,oldFiles,newFiles);}
        internal void Rollback(){UpdateTransaction.Rollback(root,backup);}
        internal bool Pending {get{return UpdateTransaction.Pending(backup);}}
        public void Dispose(){
            Check(Read("config/fusion.ini")=="user settings"&&Read("data/user/save")=="game progress"&&Read("bindings.ini")=="user keys"&&
                Read("launcher/untracked.js")=="local","unmanaged files preserved");
            var folder=new DirectoryInfo(root);
            if(String.Equals(folder.Parent.FullName,parent.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)&&
               folder.Name.StartsWith("BigGoose-Txn-",StringComparison.Ordinal)&&!folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
                folder.Delete(true);
        }
    }
    static int Main(string[] args){
        try{Run(args);return 0;}
        catch(Exception ex){
            for(;ex!=null;ex=ex.InnerException)Console.Error.WriteLine(ex.GetType().Name+": "+ex.Message);
            return 1;
        }
    }
    static void Run(string[] args){
        foreach(string name in new[]{null,"","../data/a","C:/bad","/launcher/a","launcher\\bad","launcher/../../data/a","launcher/a:stream",
            "launcher/CON.txt","launcher/NUL","launcher/com1.foo","launcher/AUX","launcher/Lpt9","launcher/x.","launcher/.hidden",
            "launcher/trailing ","launcher//bad","launcher/UPD~1.dll","launcher/logs/a","launcher/evil\njs","launcher/evil|js","launcher",
            ".biggoose-update/backup/pending","mods/script","launcher-data/user/preferences","bindings.ini","config/fusion.ini","data/a","cache/a","logs/a"})
            Reject(()=>UpdateTransaction.ValidatePath(name),"unsafe path");
        UpdateTransaction.ValidatePath("launcher/update-files.sha256");
        UpdateTransaction.ValidatePath("使用指南.txt");
        if(args.Length>0){
            string dist=Path.GetFullPath(args[0]).TrimEnd('\\');
            foreach(string file in Directory.GetFiles(dist,"*",SearchOption.AllDirectories)){
                string name=file.Substring(dist.Length+1).Replace('\\','/');
                if(name!="config/fusion.ini")UpdateTransaction.ValidatePath(name);
            }
        }
        foreach(bool commit in new[]{false,true})using(var f=new Fixture()){
            f.FilePair("launcher/app.js","old","new");
            f.FilePair("Biggoose.exe","one","two");
            f.FilePair("dlss-int8/v1/backend.dll",null,"added");
            f.FilePair("launcher/retired.css","retired",null);
            f.FilePair("launcher/same","same","same");
            f.Apply();
            Check(f.Pending&&f.Read("launcher/app.js")=="new"&&f.Read("Biggoose.exe")=="two"&&
                f.Read("dlss-int8/v1/backend.dll")=="added"&&f.Read("launcher/retired.css")==null,"install and pending");
            if(commit)UpdateTransaction.Commit(f.backup);
            f.Rollback();
            f.Rollback();
            Check(!f.Pending&&File.Exists(Path.Combine(f.backup,commit?"committed":"rolledback")),"terminal marker");
            Check(f.Read("launcher/app.js")==(commit?"new":"old")&&f.Read("Biggoose.exe")==(commit?"two":"one")&&
                f.Read("dlss-int8/v1/backend.dll")==(commit?"added":null)&&f.Read("launcher/retired.css")==(commit?null:"retired")&&
                f.Read("launcher/same")=="same","complete or repeatable rollback");
        }
        using(var f=new Fixture()){
            f.FilePair("launcher/a.js","v1","v2");
            f.FilePair("launcher/b.js","locked","changed");
            using(var locked=File.OpenRead(Path.Combine(f.root,"launcher/b.js")))Reject(f.Apply,"sharing violation");
            Check(!f.Pending&&File.Exists(Path.Combine(f.backup,"rolledback"))&&f.Read("launcher/a.js")=="v1"&&
                f.Read("launcher/b.js")=="locked","partial install rolled back");
        }
        using(var f=new Fixture()){
            f.FilePair("launcher/a.js","v1","v2");
            f.FilePair("launcher/b.js","same","same");
            f.Write("launcher/b.js","modified");
            Reject(f.Apply,"user edit");
            f.Write("launcher/b.js","same");
            f.Write(Path.Combine(f.stage,"launcher/a.js"),"corrupt");
            Reject(f.Apply,"corrupt staging");
            f.Write(Path.Combine(f.stage,"launcher/a.js"),"v2");
            f.FilePair("launcher/untracked.js",null,"conflict");
            Reject(f.Apply,"unmanaged name conflict");
            Check(!Directory.Exists(f.backup)&&f.Read("launcher/a.js")=="v1","preflight before writes");
        }
        using(var f=new Fixture()){
            f.FilePair("launcher/a.js","v1","v2");
            Reject(()=>UpdateTransaction.Apply(f.root,f.root,f.backup,f.oldFiles,f.newFiles),"wrong stage");
            Reject(()=>UpdateTransaction.Apply(f.root,f.stage,Path.Combine(f.root,"data"),f.oldFiles,f.newFiles),"wrong backup");
            f.newFiles.Add("Launcher/A.js",f.newFiles["launcher/a.js"]);
            Reject(f.Apply,"duplicate name");
            f.newFiles.Remove("Launcher/A.js");
            f.Apply();
            f.Write("launcher/a.js","user modification");
            Reject(f.Rollback,"edit during recovery");
            Check(f.Pending&&f.Read("launcher/a.js")=="user modification","pause recovery without data loss");
            f.Write("launcher/a.js","v2");
            string journal=Path.Combine(f.backup,"pending"),original=f.Read(journal);
            f.Write(journal,original.Replace("launcher/a.js","data/user/save"));
            Reject(f.Rollback,"corrupt journal");
            f.Write(journal,original);
            f.Rollback();
            Check(f.Read("launcher/a.js")=="v1"&&!f.Pending,"recovery after interruption");
        }
        Console.WriteLine("PASS: update paths, clean install, commit, interrupted rollback, locked files and preservation of user data.");
    }
}
