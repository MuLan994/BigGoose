[CmdletBinding()]param([Parameter(Mandatory)][string]$Distribution,[switch]$CheckBrowser)
$ErrorActionPreference='Stop'
$base=[IO.Path]::GetFullPath("$PSScriptRoot/../../build-temp")
$test=Join-Path $base ('browser-check-'+[guid]::NewGuid().ToString('N'))
$oldProfile=$env:WEBVIEW2_USER_DATA_FOLDER
try {
    [void][IO.Directory]::CreateDirectory("$test/launcher")
    $env:WEBVIEW2_USER_DATA_FOLDER=Join-Path $test 'profile'
    Copy-Item -LiteralPath "$Distribution/Biggoose.exe" -Destination "$test/Renamed.exe"
    # Intentionally no .config, adjacent managed SDK DLLs or game. Exercise
    # the actual packaged assembly from a separate .NET Framework process.
    $source=Join-Path $test 'Probe.cs'
    [IO.File]::WriteAllText($source,@'
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
class Probe {
    const BindingFlags Static=BindingFlags.NonPublic|BindingFlags.Static;
    [STAThread] static int Main(string[] args) {
        try {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            var app=Assembly.Load(File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Renamed.exe")));
            var bootstrap=app.GetType("LauncherEntry",true);
            bool render=args[0]=="render";
            if(args[0]!="missing"){
                bootstrap.GetMethod("InstallBrowserFallback",Static).Invoke(null,null);
            }
            if(args[0]=="embedded"){
                var resolve=bootstrap.GetMethod("ResolveBrowser",Static);
                foreach(string bad in new[]{"Unrelated","Microsoft.Web.WebView2.Core","Microsoft.Web.WebView2.WinForms, Version=1.0.0.0, Culture=neutral, PublicKeyToken=2a8ab48044d2601e"}){
                    if(resolve.Invoke(null,new object[]{null,new ResolveEventArgs(bad)})!=null)throw new Exception("Unexpected resolution");
                }
                int loaded=0;
                foreach(var r in app.GetReferencedAssemblies().Where(r=>r.Name.StartsWith("Microsoft.Web.WebView2."))){
                    var dll=Assembly.Load(r);
                    if(dll.FullName!=r.FullName||dll.Location.Length!=0)throw new Exception("Wrong embedded dependency");
                    loaded++;
                }
                if(loaded!=2)throw new Exception("Expected both managed dependencies");
            }
            var launcher=app.GetType("Launcher",true);
            bool update=args[0]=="update";
            if(update)launcher.GetField("probeId",Static).SetValue(null,Guid.NewGuid().ToString("N"));
            using(var form=(Form)Activator.CreateInstance(launcher)){
                form.ShowInTaskbar=false;
                form.Opacity=0;
                form.Width-=10;
                form.Show();
                bool rendered=false;
                for(int i=0;i<(render ? 1500 : 80);i++){
                    Application.DoEvents();
                    if(form.IsDisposed)break;
                    if(form.Controls.OfType<FlowLayoutPanel>().Any())break;
                    if(render){
                        var view=form.Controls.Cast<Control>().FirstOrDefault(c=>c.GetType().Name=="WebView2");
                        if(view!=null){
                            var core=view.GetType().GetProperty("CoreWebView2").GetValue(view,null);
                            if(core!=null && (string)core.GetType().GetProperty("DocumentTitle").GetValue(core,null)=="Recovery probe"){
                                rendered=true;break;
                            }
                        }
                    }
                    System.Threading.Thread.Sleep(10);
                }
                if(update){
                    if(!form.IsDisposed)throw new Exception("Failed update probe must close instead of accepting basic mode");
                    Console.WriteLine("PASS: incomplete update rejected");
                    return 0;
                }
                form.Width+=10;
                Application.DoEvents();
                if(render){
                    if(!rendered)throw new Exception("Expected WebView2 to render with embedded DLLs");
                }else{
                    if(!form.Controls.OfType<FlowLayoutPanel>().Any())throw new Exception("Expected native recovery");
                    if(form.Controls.Find("play",true).Single().Enabled)throw new Exception("Unsafe launch without setup");
                }
                form.Close();
                if(render) {
                    // A Progress<int> callback can be delivered after Form.Close().
                    form.Dispose();
                    launcher.GetMethod("PostBrowserMessage",BindingFlags.NonPublic|BindingFlags.Instance)
                        .Invoke(form,new object[]{new {@event="updateProgress",percent=100}});
                }
            }
            Console.WriteLine("PASS: resize and WebView2 recovery, " + args[0]);
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
'@)
    $csc=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $exe=Join-Path $test 'Probe.exe'
    & $csc /nologo /platform:x64 /optimize+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/out:$exe" $source
    if($LASTEXITCODE){throw 'WebView recovery test compilation failed.'}
    & $exe embedded
    if($LASTEXITCODE){throw 'Embedded WebView2 recovery failed.'}
    # Pass the file preflight but supply neither SDK DLL nor a resolver.
    foreach($file in 'launcher/index.html','launcher/app.js','WebView2Loader.dll'){
        Copy-Item -LiteralPath "$Distribution/$file" -Destination "$test/$file"
    }
    & $exe missing
    if($LASTEXITCODE){throw 'Unresolved browser dependency escaped the native fallback.'}
    [IO.File]::WriteAllText("$test/launcher/index.html",'')
    & $exe empty
    if($LASTEXITCODE){throw 'A truncated interface did not open basic mode.'}
    & $exe update
    if($LASTEXITCODE){throw 'A corrupted update was accepted.'}
    if($CheckBrowser){
        # No game, setup scan, remote request or package JS in this isolated browser probe.
        [IO.File]::WriteAllText("$test/launcher/index.html",'<title>Recovery probe</title>')
        & $exe render
        if($LASTEXITCODE){throw 'Browser could not render with embedded SDK components.'}
    }
} finally {
    $env:WEBVIEW2_USER_DATA_FOLDER=$oldProfile
    if ((Test-Path -LiteralPath $test) -and (Split-Path -Parent (Resolve-Path -LiteralPath $test).Path) -eq $base -and
        [IO.Path]::GetFileName($test) -match '^browser-check-[a-f0-9]{32}$' -and
        !((Get-Item -LiteralPath $test).Attributes -band [IO.FileAttributes]::ReparsePoint)){
        Remove-Item -LiteralPath $test -Recurse -Force
    }
}
