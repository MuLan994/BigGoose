using System;
using System.IO;
using System.Xml;

internal static class IntegrationChecks {
    static void Check(bool pass,string name) { if(!pass) throw new Exception(name); }
    static void Main(string[] args) {
        string dir=args[0];
        string layout=Path.Combine(dir,"layout_test_xs.xml");
        string config=Path.Combine(dir,"MicrosoftGame.Config");
        Action<string> manifest=items=>File.WriteAllText(layout,"<Package>"+items+"</Package>");
        Check(!GameFiles.HasExe(dir),"absent exe");
        File.WriteAllText(Path.Combine(dir,"game_scarlett_master.exe"),"test");
        bool ok;
        Check(GameFiles.Inspect(dir,out ok).Contains("文件头")&&!ok,"bad executable header");
        File.WriteAllText(Path.Combine(dir,"game_scarlett_master.exe"),"MZ"+new string('x',62));
        Check(GameFiles.Inspect(dir,out ok).Contains("appdata0.rpf")&&!ok,"required game data");
        File.WriteAllText(Path.Combine(dir,"appdata0.rpf"),"data");
        Check(GameFiles.Inspect(dir,out ok).Contains("ttdb_graphics")&&!ok,"required graphics data");
        Directory.CreateDirectory(Path.Combine(dir,"data/ttdb/graphics"));
        File.WriteAllText(Path.Combine(dir,"data/ttdb/graphics/ttdb_graphics.ttpf"),"data");
        Check(GameFiles.Inspect(dir,out ok).Contains("缺少布局清单")&&ok,"no layout");
        manifest("<FileGroup Include='one.bin'/><FileGroup Include='*.dds'/>");
        File.WriteAllText(Path.Combine(dir,"one.bin"),"");
        Check(GameFiles.Inspect(dir,out ok).Contains("1 个缺失或为空") && !ok,"empty asset");
        File.WriteAllText(Path.Combine(dir,"one.bin"),"ok");
        string result=GameFiles.Inspect(dir,out ok);
        Check(ok,"valid explicitly listed files");
        Check(result.Contains("均存在且非空") && result.Contains("1 组未逐项核对"),"partial manifest");
        File.WriteAllText(config,"<Game><TitleId>invalid</TitleId></Game>");
        Check(GameFiles.Inspect(dir,out ok).Contains("TitleId 无效") && !ok,"invalid title");
        File.WriteAllText(config,"<Game><TitleId>7952987A</TitleId></Game>");
        manifest("<FileGroup Include='../outside.bin'/>");
        try { GameFiles.Inspect(dir);throw new Exception("escaped manifest"); } catch(InvalidDataException) {}
        File.WriteAllText(layout,"<!DOCTYPE x SYSTEM 'file:///outside'><Package/>");
        try { GameFiles.Inspect(dir);throw new Exception("DTD accepted"); } catch(XmlException) {}
        var amd=new Adapter("AMD Radeon RX 6700 XT",0x1002,12UL<<30);
        Check(amd.upscaler=="fsr" && amd.dlssMultiplier==0 && amd.gib==12,"Radeon preset");
        var ampere=new Adapter("NVIDIA GeForce RTX 3060 Ti",0x10de,8UL<<30);
        Check(ampere.dlssMultiplier==0 && ampere.mfgCompatible && ampere.int8Compatible,"Ampere extensions");
        Check(!amd.mfgCompatible && !amd.int8Compatible,"no NVIDIA extensions on Radeon");
        Check(new Adapter("NVIDIA GeForce RTX 4070",0x10de,12UL<<30).dlssMultiplier==2,"Ada preset");
        Check(new Adapter("NVIDIA GeForce RTX 5080",0x10de,16UL<<30).dlssMultiplier==6,"Blackwell preset");
        var env=new System.Collections.Specialized.StringDictionary();
        env["LARP_SUBRENDER_WORKERS"]="7";
        Tuning.Apply(env,"auto","auto","auto");
        Check(env["LARP_SUBRENDER_WORKERS"]==null,"auto uses the scheduler");
        Check(env["BIGGOOSE_PSO_HISTORY"]=="1" && env["LARP_LAZY_PIPELINES"]==null,"history preserves base warmup");
        env["BIGGOOSE_FRAME_TRACE"]="1";
        Tuning.Apply(env,"6","3.1","related");
        Check(env["BIGGOOSE_PSO_HISTORY"]==null,"explicit prediction overrides automatic masking");
        Check(env["LARP_SUBRENDER_WORKERS"]=="6" && env["LARP_FSR_VERSION"]=="3.1","explicit workers and provider");
        Check(env["LARP_WARM_SIBLINGS"]=="1" && env["LARP_CUT_PSO_PRELOAD"]=="0","bounded predictions and logs");
        Check(env["BIGGOOSE_FRAME_TRACE"]==null&&env["LARP_LOG"]==null,"normal runtime logs only");
        Tuning.Apply(env,"5","4.0","both");
        Check(env["BIGGOOSE_FRAME_TRACE"]==null,"timing off in normal environment");
        Check(env["LARP_CUT_PSO_PRELOAD"]=="1","cut predictions");
        Tuning.Apply(env,"auto","auto","lazy");
        Check(env["LARP_LAZY_PIPELINES"]=="1" && env["LARP_LAZY_DRAWN_REPLAY"]=="1" && env["LARP_WARM_SIBLINGS"]=="0","lazy history replay");
        Tuning.Apply(env,"8","auto","off");
        Check(env["LARP_WARM_SIBLINGS"]=="0" && env["LARP_CUT_PSO_PRELOAD"]=="0" && env["LARP_LAZY_PIPELINES"]=="0","prediction off");
        Check(env["BIGGOOSE_PSO_HISTORY"]==null,"full warmup must retain all target predictions");
        try {Tuning.Apply(env,"9","auto","auto");throw new Exception("worker range");}catch(InvalidDataException){}
        try {Tuning.Apply(env,"auto","3.10","auto");throw new Exception("invalid provider");}catch(InvalidDataException){}
        try {Tuning.Apply(env,"auto","auto","custom");throw new Exception("invalid prefetch");}catch(InvalidDataException){}
        Check(Tuning.MissingBindings(dir).Length!=0,"missing binding manifest");
        if(args.Length>1) Check(Tuning.MissingBindings(args[1]).Length==0,"deployment binding files");
        Console.WriteLine("Launcher checks passed: files, adapters, shader bindings, tuning and invalid options.");
    }
}
