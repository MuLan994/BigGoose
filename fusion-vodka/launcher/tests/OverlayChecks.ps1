param([Parameter(Mandatory)][string]$Distribution)
$ErrorActionPreference='Stop'
$dir=Join-Path ([IO.Path]::GetTempPath()) ('biggoose-overlay-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($dir)
try{
 if(Get-Process GamePP,GPPPlatform -ErrorAction SilentlyContinue){throw 'Exit Game++ before running this isolated check.'}
 $csc="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
 Copy-Item "$Distribution/Biggoose.exe" "$dir\Biggoose.exe"
 @"
using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using System.IO;
class Probe {
 [STAThread] static void Main(){
    try{Test();}catch(Exception e){while(e!=null){Console.WriteLine(e.Message);e=e.InnerException;}Environment.ExitCode=1;} } static void Test(){
    var t=Assembly.LoadFrom("Biggoose.exe").GetType("Launcher",true);
    var check=t.GetMethod("CheckOverlay",BindingFlags.Static|BindingFlags.NonPublic);
    Func<bool> run=()=> (bool)check.Invoke(null,new object[]{null});
    if(!run())throw new Exception("clean");
    string root=Path.Combine("launcher-data",System.Security.Principal.WindowsIdentity.GetCurrent().User.Value);
    Directory.CreateDirectory(root);
    foreach(string action in new[]{"Cancel","Wait","Continue anyway"}){
        bool zh=action=="Wait";
        File.WriteAllText(Path.Combine(root,"launch.ini"),"[launch]\r\nlanguage="+(zh?"zh-CN":"en"));
        using(var child=Process.Start("GamePP.exe"))
        using(var timer=new Timer{Interval=150}){
            try{
                int ticks=0;
                bool seen=false;
                timer.Tick+=(s,e)=>{
                    var f=Application.OpenForms[0];
                    if(++ticks>30){f.Close();return;}
                    if(ticks==1)Console.WriteLine(f.Text);seen=f.Text.Contains(zh?"游戏加加":"Game++");
                    if(zh){if(!child.HasExited)child.Kill();return;}
                    foreach(Control c in f.Controls)if(c.Text==action){((Button)c).PerformClick();return;}
                };
                timer.Start();
                bool ok=run();
                timer.Stop();
                if(!seen||ok!=(action!="Cancel")||ticks>30||(!zh&&child.HasExited))throw new Exception(action+" ticks="+ticks+" ok="+ok+" seen="+seen);
                if(action=="Continue anyway"&&!run())throw new Exception("session");
                Console.WriteLine("PASS "+action);
            }finally{if(!child.HasExited)child.Kill();child.WaitForExit();}
        }
    }
 }
}
"@ | Set-Content "$dir\Probe.cs" -Encoding utf8BOM
 'class Stub{static void Main(){System.Threading.Thread.Sleep(15000);}}'|Set-Content "$dir\Stub.cs"
 & $csc /nologo /target:winexe "/out:$dir\GamePP.exe" "$dir\Stub.cs"
 if($LASTEXITCODE){throw 'Stub compile'}
 & $csc /nologo /platform:x64 /r:System.Windows.Forms.dll "/out:$dir\Probe.exe" "$dir\Probe.cs"
 if($LASTEXITCODE){throw 'Probe compile'}
 Push-Location $dir
 try{ & ./Probe.exe; if($LASTEXITCODE){throw 'Probe failed'} }finally{Pop-Location}
}finally{
 if([IO.Path]::GetFileName($dir) -match '^biggoose-overlay-[a-f0-9]{32}$' -and (Split-Path $dir) -eq [IO.Path]::GetTempPath().TrimEnd('\')){Remove-Item -LiteralPath $dir -Recurse -Force}
}
