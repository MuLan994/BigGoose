using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal sealed partial class Launcher {
    readonly LiveTail liveTail=new LiveTail();
    object ReadLiveLog(string cursor){
        lock(liveTail){
            string[] events;
            string check;
            lock(recentIssues){events=recentIssues.ToArray();check=recentCheck;}
            return liveTail.Poll(Path.Combine(Root,"logs","last.log"),cursor,events,check);
        }
    }

    // The client retains the last 8,000 displayed rows. Here we hold only a
    // bounded block of unread bytes, the launcher snapshot and cursor metadata.
    // The cursor is opaque. No path or byte range is accepted from the client.
    internal sealed class LiveTail {
        internal sealed class Row {
            public string time,source,level,text;
        }
        internal sealed class Batch {
            public string cursor;
            public bool reset,more;
            public List<Row> rows=new List<Row>();
        }
        const int MaxRows=8000,MaxPage=400,InitialBytes=2*1024*1024,ReadBytes=128*1024;
        const int MaxLineBytes=8192,SampleSize=64;
        static readonly byte[] Empty=new byte[0];
        static readonly Regex Stamp=new Regex(@"^\[?((?:\d{4}-\d\d-\d\d[T ])?((?:[01]\d|2[0-3]):[0-5]\d:[0-5]\d)(?:\.\d+)?(?:Z|[+-]\d\d:\d\d)?)\]?\s+");
        static readonly Regex Severity=new Regex(@"(?i)^\[?(ERROR|FATAL|WARN(?:ING)?|INFO|DEBUG|TRACE)\b[\]:]?\s*");
        static readonly Regex Shader=new Regex(@"(?i)^(?:PROGRESS|programs|containers|DXIL|replaced)\b|larp_(?:shader|gpu::(?:shader|pipeline))|\bshader[s]?\b|管线|着色器");
        static readonly Regex Failure=new Regex(@"(?i)panicked at |^Reading process output:|^LLVM ERROR:|^larp: (?:unhandled exception|host GPU failure:|windows commit limit reached|unimplemented import )|^exit\s*\|\s*0x(?!00000000\b)");
        static readonly Regex Sampling=new Regex(@"(?i)Biggoose (?:timing v1|pacing v1|session \d+-\d+|test(?:ing)? only)\b|::sendprep:");
        static readonly Regex EnvironmentLine=new Regex(@"^[A-Z][A-Z_0-9]{1,63}=");
        static readonly Regex LauncherLine=new Regex(@"(?i)^(?:\[launcher\]|launcher:|Fusion / Vodka |Biggoose launcher\b)");
        static Row Parse(string line,bool fromLauncher){
            if(line.Length==0)return null;
            // High-frequency developer traces dominate older logs. Reject known
            // INFO samples before timestamp conversion or full-line regex work.
            if(!fromLauncher&&line.Contains(" INFO ")&&(line.Contains("Biggoose timing v1 ")||
               line.Contains("Biggoose pacing v1 ")||line.Contains("::sendprep:")))return null;
            line=RunAnsi.Replace(line," ").Trim().TrimStart('\uFEFF');
            if(line.Length==0)return null;
            string time="—";
            var stamp=Stamp.Match(line);
            if(stamp.Success){
                time=stamp.Groups[2].Value;
                string value=stamp.Groups[1].Value;
                DateTimeOffset dt;
                if(value.Length>=19&&DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.AllowWhiteSpaces,out dt))
                    time=dt.ToLocalTime().ToString("HH:mm:ss",CultureInfo.InvariantCulture);
                line=line.Substring(stamp.Length);
            }
            var severity=Severity.Match(line);
            string flag=severity.Groups[1].Value.ToUpperInvariant();
            string body=severity.Success?line.Substring(severity.Length):line;
            bool warning=flag=="WARN"||flag=="WARNING"||body.StartsWith("larp: first-chance exception ",StringComparison.Ordinal);
            bool error=flag=="ERROR"||flag=="FATAL"||Failure.IsMatch(body);
            if(!fromLauncher){
                if(!error&&!warning&&Sampling.IsMatch(body))return null;
                if(!error&&!warning&&EnvironmentLine.IsMatch(body)&&!RunOption.IsMatch(body))return null;
            }
            bool launcher=fromLauncher||LauncherLine.IsMatch(body);
            bool shader=!launcher&&!body.Contains("draws/frame")&&(Shader.IsMatch(body)||RunPipeline.IsMatch(body));
            if(!error&&!warning&&flag==""){
                warning=Regex.IsMatch(body,@"(?i)^\[?warn(?:ing)?\b|警告");
                if(!warning&&RunError.IsMatch(body))error=true;
            }
            string safe=ShareLine(body.Length==0?line:body);
            if(safe.Length==0)return null;
            // ShareLine caps the visible string at 380 UTF-16 code units.
            if(safe.EndsWith("...",StringComparison.Ordinal)&&safe.Length>=4&&Char.IsHighSurrogate(safe[safe.Length-4]))
                safe=safe.Remove(safe.Length-4,1);
            return new Row{time=time,source=launcher?"launcher":shader?"shader":"game",
                level=error?"error":warning?"warn":"info",text=safe};
        }

        // File creation times alone can be preserved across replacement on NTFS.
        // Check the actual open handle plus a prefix (includes Biggoose session)
        // and a small suffix for in-place truncation followed by rapid regrowth.
        [StructLayout(LayoutKind.Sequential)]
        struct FileIdentity {
            public uint attributes,createdLo,createdHi,accessLo,accessHi,writeLo,writeHi;
            public uint volume,sizeHi,sizeLo,links,indexHi,indexLo;
            public bool Same(FileIdentity other){
                return volume==other.volume&&indexHi==other.indexHi&&indexLo==other.indexLo&&
                    createdHi==other.createdHi&&createdLo==other.createdLo;
            }
        }
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle handle,out FileIdentity data);
        FileIdentity identity;
        bool present,dropping,unavailable;
        long offset;
        string token,lastCheck;
        string[] previous=new string[0];
        byte[] prefix=Empty,suffix=Empty,block=Empty;
        int start;
        readonly byte[] scratch=new byte[SampleSize];

        static void ReadAt(FileStream f,long pos,byte[] buffer,int index,int count){
            f.Seek(pos,SeekOrigin.Begin);
            while(count>0){
                int n=f.Read(buffer,index,count);
                if(n==0)throw new EndOfStreamException();
                count-=n;index+=n;
            }
        }
        bool Matches(FileStream f,long pos,byte[] bytes){
            if(bytes.Length==0)return true;
            ReadAt(f,pos,scratch,0,bytes.Length);
            for(int i=0;i<bytes.Length;i++)if(bytes[i]!=scratch[i])return false;
            return true;
        }
        void ClearFile(){
            present=dropping=false;offset=0;start=0;block=prefix=suffix=Empty;
        }
        void Fill(FileStream f,long size,bool reset,int limit){
            if(!reset&&size==offset)return;
            // Drain the current page before fetching another block. A split UTF-8
            // codepoint or CRLF stays as bytes until the next complete newline.
            int carry=reset?0:block.Length-start;
            if(!reset&&carry>0&&Array.IndexOf(block,(byte)10,start)>=0)return;
            long readFrom=reset?Math.Max(0,size-InitialBytes):offset;
            int count=(int)Math.Min(size-readFrom,reset?InitialBytes:ReadBytes);
            long end=readFrom+count;
            var next=new byte[carry+count];
            if(carry>0)Buffer.BlockCopy(block,start,next,0,carry);
            ReadAt(f,readFrom,next,carry,count);
            int sample=(int)Math.Min(end,SampleSize);
            byte[] first=reset||prefix.Length<sample?new byte[sample]:prefix;
            if(first!=prefix)ReadAt(f,0,first,0,sample);
            var last=new byte[sample];
            ReadAt(f,end-sample,last,0,sample);
            int skip=0;
            if(reset){
                dropping=false;
                if(readFrom>0){
                    ReadAt(f,readFrom-1,scratch,0,1);
                    dropping=scratch[0]!=10;
                }
                // Locate the tail without decoding or splitting the whole file.
                for(int i=next.Length-1;i>=0;i--)if(next[i]==10&&--limit<0){
                    skip=i+1;dropping=false;break;
                }
            }
            offset=end;start=skip;block=next;prefix=first;suffix=last;
        }
        void Drain(Batch batch){
            int chars=0,scanned=0;
            while(start<block.Length&&batch.rows.Count<MaxPage&&chars<48000&&scanned<1600){
                int nl=Array.IndexOf(block,(byte)10,start);
                if(nl<0){
                    if(dropping||block.Length-start>MaxLineBytes){dropping=true;start=block.Length;}
                    break;
                }
                int at=start;start=nl+1;scanned++;
                if(dropping){dropping=false;continue;}
                int length=nl-at;
                if(length>0&&block[nl-1]==13)length--;
                if(length==0||length>MaxLineBytes)continue;
                var row=Parse(Encoding.UTF8.GetString(block,at,length),false);
                if(row!=null){batch.rows.Add(row);chars+=row.text.Length;}
            }
            if(start==block.Length){block=Empty;start=0;}
            else if(block.Length>ReadBytes&&block.Length-start<=MaxLineBytes){
                var remainder=new byte[block.Length-start];
                Buffer.BlockCopy(block,start,remainder,0,remainder.Length);block=remainder;start=0;
            }
            batch.more=start<block.Length&&Array.IndexOf(block,(byte)10,start)>=0;
        }
        void AppendLauncher(Batch batch,string[] events,string check){
            // A rolling Queue<string> can evict old entries. Reference identity
            // distinguishes equal messages emitted in the same second.
            int overlap=batch.reset?0:Math.Min(previous.Length,events.Length);
            for(;overlap>0;overlap--){
                int i=0;
                while(i<overlap&&Object.ReferenceEquals(previous[previous.Length-overlap+i],events[i]))i++;
                if(i==overlap)break;
            }
            if(check!=null&&(batch.reset||!Object.ReferenceEquals(lastCheck,check))){
                var row=Parse(check,true);
                if(row!=null)batch.rows.Add(row);
            }
            for(int i=overlap;i<events.Length;i++){
                var row=Parse(events[i],true);
                if(row!=null)batch.rows.Add(row);
            }
        }
        internal Batch Poll(string path,string cursor,string[] events,string check){
            var batch=new Batch{reset=String.IsNullOrEmpty(cursor)||cursor!=token};
            try{
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,256)){
                    FileIdentity id;
                    if(!GetFileInformationByHandle(file.SafeFileHandle,out id))throw new IOException();
                    long size=file.Length;
                    if(!present||!identity.Same(id)||size<offset||size-offset>InitialBytes||
                       !Matches(file,0,prefix)||!Matches(file,offset-suffix.Length,suffix))batch.reset=true;
                    AppendLauncher(batch,events,check);
                    Fill(file,size,batch.reset,MaxRows-batch.rows.Count);
                    identity=id;present=true;unavailable=false;
                    Drain(batch);batch.more|=size>offset;
                }
            }catch(FileNotFoundException){Missing(batch,events,check);}
             catch(DirectoryNotFoundException){Missing(batch,events,check);}
             catch(IOException){Unavailable(batch,events,check);}
             catch(UnauthorizedAccessException){Unavailable(batch,events,check);}
            previous=events;lastCheck=check;
            if(batch.reset||batch.rows.Count>0||batch.more)token=Guid.NewGuid().ToString("N");
            batch.cursor=token;
            return batch;
        }
        void Missing(Batch batch,string[] events,string check){
            batch.reset|=present;
            ClearFile();unavailable=false;batch.rows.Clear();
            AppendLauncher(batch,events,check);
        }
        void Unavailable(Batch batch,string[] events,string check){
            if(batch.reset)ClearFile();
            batch.rows.Clear();AppendLauncher(batch,events,check);
            if(batch.reset||!unavailable)batch.rows.Add(new Row{source="launcher",level="warn",time="—",text="last.log unavailable"});
            unavailable=true;
        }
    }
}
