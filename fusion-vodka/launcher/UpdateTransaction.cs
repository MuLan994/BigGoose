using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// The caller verifies the signed package, takes the installation lock and
// waits for the old processes. Keep the journal until the new UI is healthy.
internal static class UpdateTransaction {
    static readonly StringComparer CI=StringComparer.OrdinalIgnoreCase;
    static readonly HashSet<string> TopFiles=new HashSet<string>(new[]{
        "Biggoose.exe","vodka.exe","Biggoose.exe.config","WebView2Loader.dll",
        "SDL3.dll","sdl3-license.txt","Vodka-LICENSE","使用指南.txt"
    },CI);
    static readonly HashSet<string> TopFolders=new HashSet<string>(new[]{
        "D3D12","dlss","dlss-int8","fsr","launcher","licenses","mfg","shader-replace","streamline","xess"
    },CI);
    static readonly HashSet<string> Reserved=new HashSet<string>(new[]{
        "config","data","cache","logs","launcher-data","mods","bindings.ini","migration-backups"
    },CI);
    static readonly Regex Component=new Regex(@"^[a-zA-Z0-9_][a-zA-Z0-9_.-]*\z");
    static readonly Regex Device=new Regex(@"^(CON|NUL|PRN|AUX|COM[0-9]|LPT[0-9])(\.|\z)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Hash=new Regex(@"^[A-Fa-f0-9]{64}\z");
    static readonly Encoding Utf8=new UTF8Encoding(false,true);
    const int MaxFiles=4096;

    public static void ValidatePath(string relative){
        if(String.IsNullOrEmpty(relative)||relative.Length>180)throw new InvalidDataException("Invalid update path.");
        if(TopFiles.Contains(relative))return;
        var parts=relative.Split('/');
        if(parts.Length<2||!TopFolders.Contains(parts[0]))throw new InvalidDataException("Unmanaged update path.");
        foreach(var part in parts)
            if(!Component.IsMatch(part)||part.EndsWith(".",StringComparison.Ordinal)||Device.IsMatch(part)||Reserved.Contains(part))
                throw new InvalidDataException("Unsafe update path.");
    }

    // Inspect ancestors from the volume down, including the leaf. File.Exists
    // alone hides permission failures and some broken link targets.
    internal static bool Exists(string path,bool directory){
        var chain=new Stack<string>();
        for(string item=path;item!=null;item=Path.GetDirectoryName(item))chain.Push(item);
        while(chain.Count!=0){
            FileAttributes attrs;
            try{attrs=File.GetAttributes(chain.Pop());}
            catch(FileNotFoundException){return false;}
            catch(DirectoryNotFoundException){return false;}
            if((attrs&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0||
               ((attrs&FileAttributes.Directory)!=0)!=(chain.Count!=0||directory))
                throw new IOException("Unsafe or conflicting update path.");
        }
        return true;
    }
    static string Folder(string path){
        if(String.IsNullOrEmpty(path)||!Regex.IsMatch(path,@"^[a-zA-Z]:[\\/]"))
            throw new InvalidDataException("A local absolute path is required.");
        string full=Path.GetFullPath(path).TrimEnd('\\');
        if(full.Length<=3)throw new InvalidDataException("Invalid installation folder.");
        return full;
    }
    static string Work(string root,string name){return Path.Combine(root,".biggoose-update",name);}
    static string Backup(string backup){
        backup=Folder(backup);
        if(!backup.EndsWith(@"\.biggoose-update\backup",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected update backup path.");
        return backup;
    }
    static string Digest(string path){
        if(!Exists(path,false))return null;
        using(var stream=File.OpenRead(path))
        using(var sha=new SHA256CryptoServiceProvider())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
    }
    sealed class Entry {
        internal string path,before,after;
        internal string In(string folder){return Path.Combine(folder,path.Replace('/','\\'));}
    }
    static void Merge(Dictionary<string,Entry> plan,Dictionary<string,string> files,bool old){
        foreach(var pair in files){
            ValidatePath(pair.Key);
            Entry item;
            if(!plan.TryGetValue(pair.Key,out item))plan.Add(pair.Key,item=new Entry{path=pair.Key});
            if(item.path!=pair.Key||(old?item.before:item.after)!=null||!Hash.IsMatch(pair.Value??"")||plan.Count>MaxFiles)
                throw new InvalidDataException("Duplicate or invalid update entry.");
            if(old)item.before=pair.Value;
            else item.after=pair.Value;
        }
    }
    static void Save(string backup,Entry[] changes){
        Directory.CreateDirectory(backup);
        string temp=Path.Combine(backup,"journal.tmp");
        using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var writer=new StreamWriter(stream,Utf8)){
            writer.WriteLine("v1|"+changes.Length);
            foreach(var entry in changes)writer.WriteLine(entry.path+"|"+entry.before+"|"+entry.after);
            writer.Flush();
            stream.Flush(true);
        }
        File.Move(temp,Path.Combine(backup,"pending"));
    }
    static Entry[] Read(string backup){
        string path=Path.Combine(backup,"pending");
        if(new FileInfo(path).Length>2*1024*1024)throw new InvalidDataException("Oversize update journal.");
        var lines=File.ReadAllLines(path,Utf8);
        if(lines.Length==0||lines.Length>MaxFiles+1||lines[0]!="v1|"+(lines.Length-1))
            throw new InvalidDataException("Incomplete update journal.");
        var names=new HashSet<string>(CI);
        return lines.Skip(1).Select(line=>{
            var fields=line.Split('|');
            ValidatePath(fields[0]);
            if(fields.Length!=3||!names.Add(fields[0])||CI.Equals(fields[1],fields[2])||
               fields.Skip(1).Any(v=>v.Length>0&&!Hash.IsMatch(v)))
                throw new InvalidDataException("Invalid update journal entry.");
            return new Entry{path=fields[0],before=fields[1]==""?null:fields[1],after=fields[2]==""?null:fields[2]};
        }).ToArray();
    }
    public static bool Pending(string backup){
        return Exists(Path.Combine(Backup(backup),"pending"),false);
    }
    public static void Commit(string backup){
        backup=Backup(backup);
        if(Pending(backup))File.Move(Path.Combine(backup,"pending"),Path.Combine(backup,"committed"));
    }

    public static void Apply(string root,string stage,string backup,Dictionary<string,string> oldFiles,Dictionary<string,string> newFiles){
        root=Folder(root);stage=Folder(stage);backup=Backup(backup);
        if(!CI.Equals(stage,Work(root,"stage"))||!CI.Equals(backup,Work(root,"backup"))||
           !Exists(root,true)||!Exists(stage,true)||Exists(backup,true))
            throw new IOException("Unexpected update workspace.");
        var plan=new Dictionary<string,Entry>(CI);
        Merge(plan,oldFiles,true);
        Merge(plan,newFiles,false);
        // Verify the whole managed installation before writing a single file.
        foreach(var item in plan.Values){
            if(!CI.Equals(Digest(item.In(root)),item.before))throw new IOException("Local change or collision: "+item.path);
            if(item.after!=null&&!CI.Equals(Digest(item.In(stage)),item.after))throw new InvalidDataException("Staged hash mismatch.");
        }
        var changes=plan.Values.Where(e=>!CI.Equals(e.before,e.after))
            .OrderBy(e=>CI.Equals(e.path,"Biggoose.exe")).ThenBy(e=>e.path,CI).ToArray();
        Save(backup,changes);
        try{
            for(int i=0;i<changes.Length;i++){
                var e=changes[i];
                string file=e.In(root),source=e.In(stage),saved=Path.Combine(backup,"old-"+i);
                if(!CI.Equals(Digest(file),e.before)||Exists(saved,false)||
                   (e.after!=null&&!CI.Equals(Digest(source),e.after)))
                    throw new IOException("Update files changed during installation.");
                if(e.after==null)File.Move(file,saved);
                else if(e.before==null){
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.Move(source,file);
                }else File.Replace(source,file,saved);
            }
        }catch(Exception failure){
            try{Rollback(root,backup);}
            catch(Exception recovery){throw new AggregateException(failure,recovery);}
            throw;
        }
    }

    // Recovery can itself be interrupted. An original hash is already safe.
    // Never overwrite a file edited after installation, even during rollback.
    public static void Rollback(string root,string backup){
        root=Folder(root);backup=Backup(backup);
        if(!CI.Equals(backup,Work(root,"backup")))throw new InvalidDataException("Mismatched update backup.");
        if(!Pending(backup))return;
        var changes=Read(backup);
        var errors=new List<Exception>();
        for(int i=changes.Length-1;i>=0;i--){
            try{
                var e=changes[i];
                string file=e.In(root),saved=Path.Combine(backup,"old-"+i);
                string current=Digest(file);
                if(CI.Equals(current,e.before))continue;
                if(current!=null&&!CI.Equals(current,e.after))throw new IOException("Local file changed during recovery.");
                if(e.before==null){
                    // A new file was renamed out of staging. Never remove a
                    // conflicting file that appeared before the rename.
                    if(!Exists(e.In(Work(root,"stage")),false))File.Move(file,Path.Combine(backup,"new-"+i));
                }else{
                    if(!CI.Equals(Digest(saved),e.before))throw new InvalidDataException("Backup hash mismatch.");
                    if(current==null)File.Move(saved,file);
                    else File.Replace(saved,file,null);
                }
            }catch(Exception ex){errors.Add(ex);}
        }
        if(errors.Count!=0)throw new AggregateException(errors);
        File.Move(Path.Combine(backup,"pending"),Path.Combine(backup,"rolledback"));
    }
}
