using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Web.Script.Serialization;

// This is linked with the production launcher. All writes are to a unique
// fixture directory. Neither a user profile nor a game process is opened.
internal sealed partial class Launcher {
    static void MatrixCheck(bool ok, string what) {
        if(!ok) throw new InvalidOperationException(what);
    }

    static void FixtureIni(string sr, string provider, string rate) {
        File.WriteAllText(ConfigPath,"[display]\nupscaler = "+sr+"\nmode = native\n"+
            "resolution = 2560x1440\n[frame]\ngenerator = "+provider+"\ngeneration = "+rate+"\n");
    }

    internal static void RunAdapterMatrix(string distribution) {
        MatrixCheck(new DirectoryInfo(Root).Name.StartsWith("amd-matrix-") &&
                    !Directory.Exists(Path.GetDirectoryName(ConfigPath)), "Expected a fresh test stage");
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
        // Enumerate requirements using the real component probe on the empty
        // fixture. Match file presence against the package without loading it.
        var groups=new Dictionary<string,string> {
            {"fsr","fsr"},{"fg","fsr"},{"xess","xess"},{"xessSR","xess"},
            {"dlss","dlss"},{"streamline","streamline"},{"int8","dlss-int8"},{"mfg","mfg"}
        };
        var missing=Libraries();
        foreach(var pair in groups) {
            MatrixCheck(!missing[pair.Key].ready && missing[pair.Key].missing.Length>0,"empty "+pair.Key);
            Directory.CreateDirectory(Path.Combine(Root,pair.Value));
            foreach(string name in missing[pair.Key].missing) {
                var path=Path.Combine(pair.Value,name);
                var package=new FileInfo(Path.Combine(distribution,path));
                MatrixCheck(package.Exists && package.Length>0,"missing from selected distribution: "+path);
                File.WriteAllBytes(Path.Combine(Root,path),new byte[] {1});
            }
        }
        var all=Libraries();
        MatrixCheck(groups.Keys.All(k=>all[k].ready),"full component set");
        string fgFile=Path.Combine(Root,"fsr","amd_fidelityfx_framegeneration_dx12.dll");
        File.WriteAllBytes(fgFile,new byte[0]);
        var noFsrFg=Libraries();
        MatrixCheck(noFsrFg["fsr"].ready && !noFsrFg["fg"].ready,"empty interpolation DLL");
        File.Delete(Path.Combine(Root,"xess","libxess_fg.dll"));
        var builtIn=Libraries();
        MatrixCheck(!builtIn["xess"].ready && builtIn["xessSR"].ready,"XeSS SR independent of FG");
        File.Delete(Path.Combine(Root,"fsr","amd_fidelityfx_loader_dx12.dll"));
        var noFsr=Libraries();
        MatrixCheck(!noFsr["fsr"].ready && !noFsr["fg"].ready,"loader prerequisite");

        // Use the real instance method without constructing a Form or probing
        // physical hardware. It only reads the adapter, which is injected here.
        var host=(Launcher)FormatterServices.GetUninitializedObject(typeof(Launcher));
        GC.SuppressFinalize(host);
        var field=typeof(Launcher).GetField("adapter",BindingFlags.Instance|BindingFlags.NonPublic);
        var cases=new List<object>();
        // Family and capacity vary independently. These are synthetic inputs,
        // not a claim that every memory configuration is sold.
        foreach(var family in new[]{"6000","7000","9000"})
        foreach(int gib in new[]{6,8,12,16}) {
            var gpu=new Adapter("AMD Radeon RX "+family+" Series",0x1002,(ulong)gib<<30);
            field.SetValue(host,gpu);
            MatrixCheck(gpu.amd && !gpu.nvidia && gpu.gib==gib && gpu.upscaler=="fsr" &&
                gpu.dlssUnavailable && gpu.xessMultiplier==2 && !gpu.mfgCompatible &&
                !gpu.int8Compatible && DlssCap(gpu,"mfg")==0,"Radeon capabilities");
            FixtureIni("dlss","dlss","4x");
            string original=File.ReadAllText(ConfigPath);
            var projected=GraphicsValues(original);
            MatrixCheck(gpu.ResolveGraphics(projected) && !gpu.ResolveGraphics(projected) &&
                projected["display.upscaler"]=="fsr" && projected["display.mode"]=="quality" &&
                projected["frame.generator"]=="default" && projected["frame.generation"]=="off","profile projection");
            var cmd=LaunchCommand(gpu:gpu,extension:"mfg");
            var env=cmd.EnvironmentVariables;
            MatrixCheck(env["LARP_UPSCALER"]=="fsr" && env["LARP_UPSCALER_SCALE"].StartsWith("0.666") &&
                env["LARP_FRAME_GENERATION"]=="off" && env["LARP_MFG_UNLOCKER"]==null &&
                env["LARP_XESS_FG"]==null && env["LARP_DLSS_INT8"]==null &&
                File.ReadAllText(ConfigPath)==original,"non-destructive fallback");
            ApplyDeviceOptions(cmd,new Dictionary<string,object>{
                {"deviceOptions",new Dictionary<string,object>{{"lowMemory","on"},{"motionGuard","adaptive"}}}
            });
            MatrixCheck(env["BIGGOOSE_LOW_MEMORY"]=="1" && env["LARP_FG_PAUSE_SPEED"]=="10","device options");
            foreach(string provider in new[]{"goosefg","mvfg","xess","fsr"}) {
                string rate=provider=="mvfg"?"6x":"2x";
                FixtureIni("fsr",provider,provider=="goosefg"?"6x":rate);
                var active=LaunchCommand(gpu:gpu).EnvironmentVariables;
                MatrixCheck(active["LARP_FRAME_GENERATOR"]==provider && active["LARP_FRAME_GENERATION"]==rate &&
                    active["LARP_XESS_FG"]==(provider=="xess"?"2":null),"manual "+provider);
            }
            FixtureIni("off","goosefg","2x");
            var off=LaunchCommand(gpu:gpu).EnvironmentVariables;
            MatrixCheck(off["LARP_FRAME_GENERATION"]=="off" && off["LARP_FRAME_GENERATOR"]==null,"TAAU");
            string[] auto={host.AutomaticGenerator(2,all,"stock"),host.AutomaticGenerator(2,noFsrFg,"stock"),
                host.AutomaticGenerator(2,builtIn,"stock"),host.AutomaticGenerator(4,all,"stock")};
            MatrixCheck(auto.SequenceEqual(new[]{"fsr","xess","mvfg","mvfg"}),"automatic fallback");
            cases.Add(new {gpu,auto,projected});
        }
        var controls=new List<Adapter>();
        foreach(int series in new[]{3060,4070,5080}) {
            var gpu=new Adapter("NVIDIA GeForce RTX "+series,0x10de,12UL<<30);
            field.SetValue(host,gpu);
            MatrixCheck(gpu.nvidia && !gpu.amd && !gpu.dlssUnavailable && gpu.upscaler=="dlss" &&
                DlssCap(gpu,"stock")== (series==3060?0:series==4070?2:6) &&
                host.AutomaticGenerator(2,all,"stock")== (series==3060?"fsr":"dlss"),"RTX "+series);
            controls.Add(gpu);
        }
        var result=new {cases,controls,all,noFsrFg,builtIn,noFsr};
        File.WriteAllText(Path.Combine(Root,"adapters.json"),new JavaScriptSerializer().Serialize(result));
        Console.WriteLine("Native matrix passed. 12 synthetic Radeon profiles, 3 RTX controls, component presence and process options checked.");
    }
}

internal static class AdapterTest {
    [STAThread] static void Main(string[] args){Launcher.RunAdapterMatrix(args[0]);}
}
