using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

internal sealed partial class Launcher {
    // Only the known files and fields below are writable. No paths from WebView.
    internal sealed class ModKeys {
        readonly string group,path,section;
        readonly string[] fields,defaults,options;
        readonly bool pocket;
        static readonly string[] Fn=Enumerable.Range(1,12).Select(i=>"F"+i).ToArray();
        static readonly string[] Alpha="ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789".Select(c=>c.ToString()).ToArray();
        static readonly string[] Special={"Home","End","PageUp","PageDown","Insert","Delete","Pause"};
        static readonly int[] Codes={36,35,33,34,45,46,19};
        static int Code(string name){
            int i=Array.IndexOf(Special,name);
            if(i>=0)return Codes[i];
            if(name.Length==1)return name[0];
            return 112+Array.IndexOf(Fn,name);
        }
        internal ModKeys(string root,string id){
            group=id;section="";string relative;
            switch(id){
            // worldsmith by worldsmithh, settings.rs and hotkey.rs
            case "wsfp":
                relative="data/settings.txt";
                fields=new[]{"key_fp"};defaults=new[]{"F5"};
                options=Fn.Concat(Special).Concat(Alpha).Concat(new[]{"None"}).ToArray();break;
            case "wspad":
                relative="data/settings.txt";
                fields=new[]{"pad_fp_combo","pad_act_combo"};defaults=new[]{"None","None"};
                options=new[]{"None","LB + ↓","RB + ↓","L3 + ↓","R3 + ↓","LB + RB"};break;
            case "viceLocale":
                relative="mods/ViceMenu.ini";section="menu";
                fields=new[]{"language"};defaults=new[]{"auto"};options=new[]{"en","zh-CN"};break;
            case "coopLocale":
                relative="launcher-data/Friendzone/app/mods/vicehook/Kerosene/settings.ini";
                fields=new[]{"language"};defaults=new[]{"auto"};options=new[]{"en-US","zh-CN"};break;
            case "creator":
                relative="mods/CharacterCreator/settings.ini";
                fields=new[]{"menu_key"};defaults=new[]{"End"};
                options=Fn.Concat(Special).Concat(Alpha).ToArray();break;
            case "life":
                relative="mods/LivingVice.ini";section="Hotkeys";
                fields="CruiseKey HazardsKey CarLockKey LeftSignalKey RightSignalKey BlackoutKey ToggleKey ReloadKey".Split(' ');
                defaults="Semicolon Apostrophe PageDown Comma Period None None None".Split(' ');
                options=Fn.Concat("PageUp PageDown LBracket RBracket Semicolon Apostrophe Comma Period None".Split(' ')).Concat(Alpha).ToArray();break;
            case "pocket":
                relative="plugins/DeepPockets.ini";pocket=true;
                fields="open tab_prev tab_next filter_prev filter_next search up left down right second third favourite rename more undo switch".Split(' ');
                defaults="N Q E [ ] / W A S D X T F R M U C".Split(' ');
                options=Fn.Concat(Alpha).Concat("HOME END DELETE INSERT PAUSE CAPSLOCK [ ] / ; = , - .".Split(' ')).ToArray();break;
            case "coop":
                relative="launcher-data/Friendzone/app/mods/vicehook/Kerosene/settings.ini";
                fields="menu_key clean_key ghost_key noclip_key first_person_key".Split(' ');
                defaults="F5 F8 F4 F11 F12".Split(' ');
                options="F1 F3 F4 F5 F8 F11 F12 Home End Delete Pause".Split(' ');break;
            case "vice":
                relative="mods/ViceHook.ini";section="keys";
                fields=new[]{"console_key","reload_key"};defaults=new[]{"`","Insert"};
                options=Fn.Concat("` Insert Home End Delete none".Split(' ')).ToArray();break;
            case "vicemenu":
                relative="mods/ViceMenu.ini";section="keys";
                fields=new[]{"open"};defaults=new[]{"F4"};
                options=Fn.Concat(Alpha).Concat("END DELETE PRIOR NEXT".Split(' ')).ToArray();break;
            case "radio":
                relative="mods/vi_radio.toml";
                fields=new[]{"controller_skip"};defaults=new[]{"true"};options=new[]{"true","false"};break;
            default:throw new InvalidDataException("FORMAT");
            }
            path=root;
            foreach(var part in relative.Split('/')){
                path=Path.Combine(path,part);
                if((Directory.Exists(path)||File.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("LINK");
            }
        }
        static readonly int[] PadCodes={0,0x102,0x202,0x42,0x82,0x300};
        string Encode(string key){
            if(group=="wspad")return PadCodes[Array.IndexOf(options,key)].ToString("x");
            if(group=="wsfp")return key=="None"?"0":Code(key).ToString("x");
            if(group=="creator"||group=="life"&&key.Length==1)return "0x"+Code(key).ToString("X2");
            return key;
        }
        string Decode(string token,int index){
            if(group=="coop"&&token.Equals("auto",StringComparison.OrdinalIgnoreCase))return defaults[index];
            if(group=="wsfp"||group=="wspad")
                return options.FirstOrDefault(k=>String.Equals(Encode(k),token,StringComparison.OrdinalIgnoreCase))??token;
            int code;
            if(token.StartsWith("0x",StringComparison.OrdinalIgnoreCase)&&Int32.TryParse(token.Substring(2),System.Globalization.NumberStyles.HexNumber,null,out code)
                ||group=="creator"&&Int32.TryParse(token,out code)){
                foreach(string k in Fn.Concat(Special).Concat(Alpha))if(Code(k)==code&&options.Contains(k))return k;
            }
            return options.FirstOrDefault(k=>String.Equals(k,token,StringComparison.OrdinalIgnoreCase))??token;
        }
        internal void SyncLanguage(string language){
            string code=language=="en"?(group=="coopLocale"?"en-US":"en"):"zh-CN";
            Edit(Fingerprint(Bytes()),new Dictionary<string,object>{{"language",code}});
        }
        byte[] Bytes(){
            var info=new FileInfo(path);
            if(!info.Exists)return new byte[0];
            if(info.Length>4194304)throw new IOException("SIZE");
            return File.ReadAllBytes(path);
        }
        // A broken optional config must not hide the other mods.
        internal static Dictionary<string,object> Summaries(string root,string[] groups){
            var result=new Dictionary<string,object>();
            foreach(var id in groups.Distinct()){
                try{result[id]=new ModKeys(root,id).Edit(summary:true);}
                catch(Exception e){if(!(e is IOException||e is InvalidDataException||e is UnauthorizedAccessException||e is DecoderFallbackException))throw;}
            }
            return result;
        }
        internal object Edit(string revision=null,Dictionary<string,object> changes=null,bool summary=false){
            byte[] original=Bytes();
            var utf8=new UTF8Encoding(false,true);
            string text=utf8.GetString(original),stamp=summary?null:Fingerprint(original);
            string bom=text.StartsWith("\uFEFF",StringComparison.Ordinal)?"\uFEFF":"";
            text=text.Substring(bom.Length);
            string nl=text.Contains("\r\n")?"\r\n":"\n";
            var lines=Regex.Split(text,"(?<=\\n)").ToList();
            bool inside=section=="",found=inside;
            int insert=lines.Count;
            var before=(string[])defaults.Clone();
            var positions=new Dictionary<int,int>();
            var values=new Dictionary<int,Group>();
            for(int i=0;i<lines.Count;i++){
                var line=lines[i].TrimEnd('\r','\n');
                if(section!=""&&line.TrimStart().StartsWith("[")){
                    if(inside)insert=i;
                    inside=line.Trim().Split(';')[0].Trim().Equals("["+section+"]",StringComparison.OrdinalIgnoreCase);
                    if(inside){if(found)throw new InvalidDataException("DUP");found=true;}
                    continue;
                }
                if(!inside)continue;
                var m=Regex.Match(line,pocket?@"^\s*key\s+(\w+)\s+(\S+)":@"^\s*(\w+)\s*=\s*([^;#\s]+)");
                if(!m.Success)continue;
                int ix=Array.FindIndex(fields,k=>String.Equals(k,m.Groups[1].Value,StringComparison.OrdinalIgnoreCase));
                if(ix<0)continue;
                if(positions.ContainsKey(ix))throw new InvalidDataException("DUP");
                positions[ix]=i;values[ix]=m.Groups[2];
                before[ix]=Decode(m.Groups[2].Value,ix);
            }
            if(summary)return new {values=before};
            if(changes==null)return new {revision=stamp,fields=fields,defaults=defaults,options=options,values=before};
            if(stamp!=revision)throw new IOException("STALE");
            var next=(string[])before.Clone();
            foreach(var pair in changes){
                int ix=Array.IndexOf(fields,pair.Key);string value=pair.Value as string;
                if(ix<0||!options.Contains(value))throw new InvalidDataException("KEYS");
                next[ix]=value;
            }
            if(group=="wsfp"&&changes.Count>0){
                var existing=TrainerKeys.ReadOrSave(Path.GetDirectoryName(Path.GetDirectoryName(path)));
                if(next[0]=="F"+existing.menu||next[0]=="F"+existing.action)throw new InvalidDataException("KEYS");
            }
            var additions=new List<string>();
            for(int ix=0;ix<fields.Length;ix++){
                if(next[ix]==before[ix])continue;
                if(!next[ix].Equals("none",StringComparison.OrdinalIgnoreCase)&&next.Count(k=>k==next[ix])>1)
                    throw new InvalidDataException("KEYS");
                string val=Encode(next[ix]);
                if(positions.ContainsKey(ix)){
                    int n=positions[ix];var v=values[ix];
                    lines[n]=lines[n].Remove(v.Index,v.Length).Insert(v.Index,val);
                }else additions.Add((pocket?"key "+fields[ix]+" ":fields[ix]+"=")+val+nl);
            }
            if(additions.Count>0){
                if(!found)additions.Insert(0,"["+section+"]"+nl);
                if(insert>0&&lines[insert-1].Length>0&&!lines[insert-1].EndsWith("\n"))additions.Insert(0,nl);
                lines.InsertRange(insert,additions);
            }
            var bytes=utf8.GetBytes(bom+String.Concat(lines));
            if(!bytes.SequenceEqual(original)){
                if(group=="wsfp"||group=="wspad")Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    File.WriteAllBytes(tmp,bytes);
                    if(Fingerprint(Bytes())!=stamp)throw new IOException("STALE");
                    if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
                }finally{if(File.Exists(tmp))File.Delete(tmp);}
            }
            return new {revision=Fingerprint(bytes),fields=fields,defaults=defaults,options=options,values=next};
        }
    }
}
