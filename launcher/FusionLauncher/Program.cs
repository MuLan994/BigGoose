using System.Text.Json;

namespace FusionLauncher;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var root = AppContext.BaseDirectory;
        try
        {
            switch (args.FirstOrDefault())
            {
                case "--probe-json":
                    Console.WriteLine(JsonSerializer.Serialize(HardwareProbe.Read()));
                    return 0;
                case "--recommend-json":
                    Console.WriteLine(JsonSerializer.Serialize(Recommender.For(HardwareProbe.Read(), SdkFiles.Detect(root))));
                    return 0;
                case "--ui-smoke":
                    using (var form = new MainForm(root))
                    {
                        if (!form.ChoicesRoundTrip()) throw new InvalidOperationException("设置选项无法正确读回");
                        var fixture = Path.Combine(Path.GetTempPath(), "biggoose-ui-" + Guid.NewGuid().ToString("N") + ".json");
                        try
                        {
                            using var isolated = new MainForm(root, fixture);
                            if (!isolated.AutoSaveRoundTrip()) throw new InvalidOperationException("选项自动保存或滚轮保护未生效");
                            if (!isolated.MovementKeysRoundTrip()) throw new InvalidOperationException("移动按键与 controls.ini 映射不同步");
                            var englishSettings = Path.Combine(Path.GetTempPath(), "biggoose-en-" + Guid.NewGuid().ToString("N") + ".json");
                            try
                            {
                                new LauncherSettings { UiLanguage = "en" }.Save(englishSettings);
                                using var english = new MainForm(root, englishSettings);
                                var untranslated = english.UntranslatedEnglishUi();
                                if (untranslated.Length != 0) throw new InvalidOperationException("English UI contains CJK: " +
                                    string.Join(" | ", untranslated.Select(value => string.Join(" ", value.Select(ch => ((int)ch).ToString("X4"))))));
                            }
                            finally { if (File.Exists(englishSettings)) File.Delete(englishSettings); }
                        }
                        finally { if (File.Exists(fixture)) File.Delete(fixture); }
                        Console.WriteLine($"UI_READY inputs={form.InputCount} size={form.ClientSize.Width}x{form.ClientSize.Height}");
                    }
                    return 0;
                case "--preview":
                    if (args.Length < 2) throw new ArgumentException("--preview requires an output path");
                    var previewSettings = args.Length >= 6
                        ? Path.Combine(Path.GetTempPath(), "biggoose-preview-" + Guid.NewGuid().ToString("N") + ".json") : null;
                    if (previewSettings is not null)
                    {
                        var sample = LauncherSettings.Load();
                        sample.UiLanguage = args[5];
                        sample.Save(previewSettings);
                    }
                    try
                    {
                        using var form = new MainForm(root, previewSettings);
                        if (args.Length >= 4 && int.TryParse(args[2], out var width) && int.TryParse(args[3], out var height))
                            form.ClientSize = new Size(width, height);
                        form.Show();
                        Application.DoEvents();
                        if (args.Length >= 5) form.SelectPreviewPage(args[4]);
                        form.PerformLayout();
                        using var image = new Bitmap(form.Width, form.Height);
                        form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
                        image.Save(args[1]);
                        form.Hide();
                    }
                    finally { if (previewSettings is not null && File.Exists(previewSettings)) File.Delete(previewSettings); }
                    return 0;
                case "--verify-package":
                    LaunchLogic.VerifyPackage(root);
                    Console.WriteLine("PACKAGE_OK");
                    return 0;
                case "--import-dlss":
                    if (args.Length < 2) throw new ArgumentException("--import-dlss requires the local SDK folder");
                    var importedDlss = DlssImporter.Import(args[1], root);
                    Console.WriteLine(JsonSerializer.Serialize(importedDlss));
                    return 0;
                case "--import-fsr":
                    if (args.Length < 2) throw new ArgumentException("--import-fsr requires the local SDK or LARP folder");
                    Console.WriteLine(JsonSerializer.Serialize(GraphicsComponentImporter.ImportFsr(args[1], root)));
                    return 0;
                case "--import-xess":
                    if (args.Length < 2) throw new ArgumentException("--import-xess requires the Intel SDK folder");
                    Console.WriteLine(JsonSerializer.Serialize(GraphicsComponentImporter.ImportXess(args[1], root)));
                    return 0;
                case "--launch-spec":
                    if (args.Length < 2) throw new ArgumentException("--launch-spec requires a settings file");
                    var spec = LaunchLogic.CreateProcess(LauncherSettings.Load(args[1]), root);
                    Console.WriteLine(JsonSerializer.Serialize(new
                    {
                        executable = spec.FileName,
                        arguments = spec.ArgumentList.ToArray(),
                        createNoWindow = spec.CreateNoWindow,
                        windowStyle = spec.WindowStyle.ToString(),
                        environment = spec.Environment
                            .Where(kv => kv.Key.StartsWith("LARP_", StringComparison.Ordinal) ||
                                kv.Key == "FUSION_RETURN_TO_LAUNCHER")
                            .ToDictionary(kv => kv.Key, kv => kv.Value)
                    }));
                    return 0;
                case "--self-test":
                    SelfTest.Run();
                    Console.WriteLine("SELF_TEST_OK");
                    return 0;
                case "--progress-smoke":
                    if (!OperationProgressDialog.SmokeTest()) throw new InvalidOperationException("Progress dialog did not finish");
                    Console.WriteLine("PROGRESS_OK");
                    return 0;
                case "--instance-probe":
                    if (args.Length < 2) throw new ArgumentException("--instance-probe requires a test name");
                    using (var probe = LauncherInstance.TryAcquire(args[1]))
                    {
                        if (probe is null) { Console.WriteLine("SECOND_SIGNALLED"); return 0; }
                        Console.WriteLine("OWNER_READY");
                        return probe.WaitForActivation(TimeSpan.FromSeconds(15)) ? 0 : 1;
                    }
                default:
                    using (var instance = LauncherInstance.TryAcquire())
                    {
                        if (instance is null) return 0;
                        using var form = new MainForm(root, autoDiscoverCache: true);
                        instance.Listen(form);
                        Application.Run(form);
                    }
                    return 0;
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            if (args.Length == 0)
                MessageBox.Show(error.Message, "BigGoose 错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}

internal static class SelfTest
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        Check(TitleSettingCatalog.All.Length == 104 &&
            TitleSettingCatalog.All.Select(x => x.Key).Distinct().Count() == 104,
            "F10 setting catalog is incomplete or contains duplicates");
        Check(TitleSettingLocalization.HasEverySetting() &&
            TitleSettingLocalization.Hidden.All(key => TitleSettingCatalog.All.Any(item => item.Key == key)),
            "title setting translation or hidden-key list is incomplete");
        Check(new LauncherSettings().GpuCrashDiagnostics, "GPU crash diagnostics must be checked by default");
        var rx5700 = GpuCompatibility.Parse("GPU_CAPS barycentrics=0 mesh_shaders=0 dxr_tier=0\nD3D12 host device ready: AMD Radeon RX 5700 XT\n");
        Check(rx5700.WouldExit78 && !rx5700.FullySupported && rx5700.Adapter.Contains("5700 XT"),
            "RX 5700 XT must not receive a playable recommendation");
        var capable = GpuCompatibility.Parse("GPU_CAPS barycentrics=1 mesh_shaders=1 dxr_tier=12\nD3D12 host device ready: RTX test\n");
        Check(!capable.WouldExit78 && capable.FullySupported, "supported GPU preflight");
        var partial = GpuCompatibility.Parse("GPU_CAPS barycentrics=1 mesh_shaders=1 dxr_tier=10\nD3D12 host device ready: test\n");
        Check(!partial.WouldExit78 && !partial.FullySupported, "DXR tier 1.0 is a warning, not exit 78");
        Check(MainForm.UnsupportedDlssFg("NVIDIA GeForce RTX 3060 Ti", "2x", "dlss") &&
            !MainForm.UnsupportedDlssFg("NVIDIA GeForce RTX 3060 Ti", "off", "dlss") &&
            !MainForm.UnsupportedDlssFg("NVIDIA GeForce RTX 4060", "2x", "dlss") &&
            !MainForm.UnsupportedDlssFg("NVIDIA GeForce RTX 3060 Ti", "2x", "fsr"),
            "DLSS frame generation advice must follow the selected GPU and generator");
        Check(FrameGenerationChoices.For("fsr").SequenceEqual(["off", "2x"]) &&
            FrameGenerationChoices.For("ditto").SequenceEqual(["off"]) &&
            FrameGenerationChoices.For("mvfg").Contains("6x") &&
            FrameGenerationChoices.For("dlss").Contains("6x") &&
            FrameGenerationChoices.For("xess").SequenceEqual(["off", "xess-2x", "xess-3x", "xess-4x"]),
            "frame generation choices must reflect each generator's supported range");
        var configFixture = Path.Combine(Path.GetTempPath(), "biggoose-settings-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(configFixture);
            var logFixture = Path.Combine(configFixture, "logs");
            Directory.CreateDirectory(logFixture);
            File.WriteAllText(Path.Combine(logFixture, "run-1-1234.log"),
                "2026-12-10 ERROR host device: unsupported GPU: it does not support mesh shaders\n");
            var unsupportedExit = RunExitDiagnostics.For(78, 1234, logFixture);
            Check(unsupportedExit.Reason.Length > 15 && unsupportedExit.Evidence!.Contains("mesh shaders") &&
                unsupportedExit.LogPath!.EndsWith("run-1-1234.log"), "exit 78 must explain GPU refusal from its own run log");
            File.WriteAllText(Path.Combine(logFixture, "run-1-5678.log"),
                "2026-12-10 ERROR [compute]: device removed: 0x887A0005\n");
            var removedExit = RunExitDiagnostics.For(5, 5678, logFixture);
            Check(removedExit.Evidence!.Contains("0x887A0005") && removedExit.Advice.Length > 15,
                "GPU device removal must give actionable advice");
            Check(!removedExit.FrontMessage.Contains("0x887A") &&
                removedExit.Details.Contains("0x887A0005") &&
                removedExit.FrontMessage.Contains(LauncherLocale.English ? "Troubleshooting" : "故障排查"),
                "front message must be plain language while diagnostics keep the error code");
            File.WriteAllText(Path.Combine(logFixture, "run-1-5680.log"),
                "[advisor] NVIDIA 着色器堆仍为默认 512 MiB（可能导致 0x887A0005 设备丢失崩溃）。\n" +
                "ERROR device removed: 0x887A0005\n");
            var heapExit = RunExitDiagnostics.For(5, 5680, logFixture);
            Check(heapExit.Advice.Contains("2048 MiB") &&
                heapExit.Advice.Contains(LauncherLocale.English ? "Troubleshooting" : "故障排查"),
                "NVIDIA heap warning with actual device loss must point to the in-app 2048 action");
            File.WriteAllText(Path.Combine(logFixture, "run-1-5683.log"),
                "[advisor] NVIDIA 着色器堆仍为默认 512 MiB（可能导致 0x887A0005 设备丢失崩溃）。\n" +
                "dlss frame generation off at the start\n" +
                "ERROR host GPU device removed; no list was in flight and no page fault: the device was removed outside our command lists; device removed: 0x887A0005\n");
            var noPageFaultExit = RunExitDiagnostics.For(5, 5683, logFixture);
            Check(noPageFaultExit.Advice.Contains("2048 MiB") &&
                noPageFaultExit.Advice.Contains(LauncherLocale.English ? "already off" : "原本就处于关闭状态") &&
                noPageFaultExit.Reason.Contains("DRED") &&
                !noPageFaultExit.Reason.Contains(LauncherLocale.English ? "committed memory" : "提交内存"),
                "NVIDIA removal without page fault must not be confused with commit exhaustion or disabled frame generation");
            File.WriteAllText(Path.Combine(logFixture, "run-1-5681.log"),
                "[advisor] NVIDIA 着色器堆仍为默认 512 MiB（可能导致 0x887A0005 设备丢失崩溃）。\n");
            Check(!RunExitDiagnostics.For(5, 5681, logFixture).Reason.Contains("设备丢失"),
                "advisor warning alone must not be mistaken for a device-removed crash");
            File.WriteAllText(Path.Combine(logFixture, "run-1-5682.log"),
                "[advisor] NVIDIA 着色器堆仍为默认 512 MiB（可能导致 0x887A0005 设备丢失崩溃）。\n" +
                "WARN pipelines: Windows commit headroom fell below 4 GiB; headroom_mib=3111\n" +
                "LLVM ERROR: out of memory\n" +
                "WARN host mesh pipeline: refused error=内存资源不足，无法完成此操作。 (0x8007000E)\n" +
                "INFO memory: process 24699 MB private and resident\n");
            var memoryExit = RunExitDiagnostics.For(5, 5682, logFixture);
            Check(memoryExit.Reason.Contains(LauncherLocale.English ? "committed memory" : "提交内存") &&
                memoryExit.Advice.Contains(LauncherLocale.English ? "page file" : "分页文件") &&
                memoryExit.Evidence!.Contains("headroom_mib=3111") &&
                !memoryExit.FrontMessage.Contains("0x8007000E") &&
                !memoryExit.Advice.Contains("设置为 2048 MiB"),
                "pipeline compiler OOM must take precedence over the shader-heap advisor warning");
            File.WriteAllText(Path.Combine(logFixture, "run-1-5679.log"),
                "WARN pipelines: Windows commit headroom fell below 4 GiB; headroom_mib=3061\n" +
                "WARN queues: a wait for a memory value was not met at a present\n" +
                "ERROR device removed: 0x887A0006; a buffer failed: 0x887A0005\n");
            var stalledExit = RunExitDiagnostics.For(5, 5679, logFixture);
            Check(stalledExit.Advice.Contains(LauncherLocale.English ? "page file" : "分页文件") &&
                stalledExit.Evidence!.Contains("headroom_mib=3061") &&
                stalledExit.Evidence.Contains("wait for a memory value"),
                "GPU stall with low commit headroom must retain both clues");
            File.WriteAllText(Path.Combine(logFixture, "run-1-8642.log"),
                "larp: unhandled exception 0xc0000005 at amdxc64.dll+0x861b9f (read 0x8: nothing mapped there)\n");
            var amdCompilerExit = RunExitDiagnostics.For(unchecked((int)0xC0000005), 8642, logFixture);
            Check(amdCompilerExit.Reason.Contains("AMD") && amdCompilerExit.Evidence!.Contains("amdxc64.dll") &&
                amdCompilerExit.Advice.Contains("BigGoose"), "AMD shader compiler crash must be identified from its own log");
            File.WriteAllText(Path.Combine(logFixture, "run-1-2468.log"),
                "2026-12-10 WARN shader: does not translate hash=abc123\n");
            Check(RunExitDiagnostics.For(7, 2468, logFixture).Evidence!.Contains("abc123"),
                "shader translation failure must retain its hash");
            File.WriteAllText(Path.Combine(logFixture, "run-1-1357.log"),
                "2026-12-10 ERROR unexpected runtime failure\n");
            Check(RunExitDiagnostics.For(42, 1357, logFixture).Evidence!.Contains("unexpected runtime failure"),
                "unclassified exit must display the actual error line");
            File.WriteAllText(Path.Combine(logFixture, "run-1-1358.log"),
                "ERROR streamline: ota.cpp:134 Failed to create process C:\\Windows\\nvngx_update.exe\n" +
                "INFO Streamline: DLSS Frame Generation switched \u001b[3mon\u001b[0m=\u001b[0mtrue times=3 code=0 result=\"ok\"\n");
            Check(RunExitDiagnostics.For(42, 1358, logFixture).Evidence is null,
                "a failed driver updater followed by successful DLSS-G must not be blamed for game exit");
            Check(RunExitDiagnostics.For(9, 9999, logFixture).LogPath is null,
                "unknown exits must not borrow a previous run's log");
            var accessViolation = RunExitDiagnostics.For(unchecked((int)0xC0000005), 9999, logFixture);
            Check(accessViolation.Reason.Length > 15 && accessViolation.Details.Contains("0xC0000005") &&
                !accessViolation.FrontMessage.Contains("0xC0000005"),
                "Windows exception exits must show a readable reason and hex code");
            var missingDll = RunExitDiagnostics.For(unchecked((int)0xC0000135), 9999, logFixture);
            Check(missingDll.Advice.Contains("Visual C++") && missingDll.Advice.Contains("ZIP"),
                "missing DLL exit must explain package and external runtime recovery");
            Check(RunExitDiagnostics.For(78, 1234, logFixture,
                DateTime.UtcNow.AddMinutes(1)).LogPath is null,
                "reused process IDs must not attach a log from an older run");
            var settingsPath = Path.Combine(configFixture, "settings.ini");
            File.WriteAllText(settingsPath, "[picture]\nexposure = 0.0 ; keep this comment\ncustom_key = keep\n\n[untested]\n");
            var sample = new LauncherSettings { GameDirectory = configFixture, StreamBudget = "2500" };
            sample.TitleOptions["exposure"] = "+0.5";
            sample.TitleOptions["grass_lod"] = "1.5";
            ConfigurationFiles.SaveOptions(sample, settingsPath);
            var saved = File.ReadAllText(settingsPath);
            Check(saved.Contains("exposure = +0.5 ; keep this comment") &&
                saved.Contains("custom_key = keep") && saved.Contains("grass_lod = 1.5"),
                "launcher option write damaged existing settings");
            sample.TitleOptions["grass_lod"] = "999";
            try { ConfigurationFiles.SaveOptions(sample, settingsPath); throw new InvalidOperationException("invalid title choice accepted"); }
            catch (InvalidDataException) { }
            sample.TitleOptions = Recommender.RecommendedPictureOptions("en");
            ConfigurationFiles.SaveOptions(sample, settingsPath);
            var recommendedFile = File.ReadAllText(settingsPath);
            Check(recommendedFile.Contains("exposure = default ; keep this comment") &&
                recommendedFile.Contains("grass_lod = default") && recommendedFile.Contains("language = en") &&
                recommendedFile.Contains("custom_key = keep"), "recommended settings left old graphics overrides active");
            var controlsPath = Path.Combine(configFixture, "controls.ini");
            ConfigurationFiles.SaveControls(configFixture, "profile = classic\nsensitivity = 1.25\n", controlsPath);
            Check(File.ReadAllText(controlsPath).Contains("sensitivity = 1.25"), "controls not saved");
            var cache = Path.Combine(configFixture, "cache");
            Directory.CreateDirectory(Path.Combine(cache, "pipelines"));
            Directory.CreateDirectory(Path.Combine(cache, "shaders"));
            Directory.CreateDirectory(Path.Combine(cache, "pipelines-imported-keep"));
            File.WriteAllText(Path.Combine(cache, "pipelines", "one.bin"), "one");
            File.WriteAllText(Path.Combine(cache, "pipelines-imported-keep", "old.bin"), "old");
            Check(CacheManager.Measure(cache).Files == 2, "cache size inventory");
            var backup = CacheManager.BackupLocal(cache, Path.Combine(configFixture, "backups"), ensureStopped: false);
            Check(File.Exists(Path.Combine(backup, "pipelines", "one.bin")) &&
                File.Exists(Path.Combine(cache, "pipelines-imported-keep", "old.bin")) &&
                !Directory.Exists(Path.Combine(cache, "shaders")), "local cache reset moved imported data");
            var fakeRoot = Path.Combine(configFixture, "launcher");
            var fakeShaders = Path.Combine(fakeRoot, "bin", "shader-replace");
            Directory.CreateDirectory(fakeShaders);
            File.WriteAllText(Path.Combine(fakeRoot, "bin", "fusion-runtime.exe"), "fixture");
            File.WriteAllText(Path.Combine(fakeShaders, "fixture.dxil"), "fixture");
            File.WriteAllText(Path.Combine(configFixture, "game_scarlett_master.exe"), "fixture");
            var launchSpec = LaunchLogic.CreateProcess(sample, fakeRoot);
            Check(launchSpec.Environment["LARP_PROMPTS"] == "auto" &&
                !launchSpec.Environment.ContainsKey("LARP_SKIP_INTRO"), "default prompt and intro choices");
            sample.Controls = "pad";
            sample.SkipIntro = true;
            var padSpec = LaunchLogic.CreateProcess(sample, fakeRoot);
            Check(padSpec.Environment["LARP_PROMPTS"] == "auto" &&
                padSpec.Environment["LARP_SKIP_INTRO"] == "1", "pad prompts and skip intro must reach runtime");
            sample.PromptStyle = "xbox";
            Check(LaunchLogic.CreateProcess(sample, fakeRoot).Environment["LARP_PROMPTS"] == "xbox",
                "explicit Xbox prompts must remain available");
            sample.PromptStyle = "playstation";
            Check(LaunchLogic.CreateProcess(sample, fakeRoot).Environment["LARP_PROMPTS"] == "playstation",
                "explicit prompt style must override input mode");
            sample.Controls = "auto";
            sample.SkipIntro = false;
            sample.PromptStyle = "auto";
            Check(launchSpec.Environment["FUSION_RETURN_TO_LAUNCHER"] == "1", "game must return to launcher after exit");
            Check(launchSpec.Environment["LARP_CACHE_DIR"] == CacheManager.Root(fakeRoot), "cache should be beside launcher");
            Check(launchSpec.Environment["LARP_DATA_DIR"] == Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FusionLarp", "data"), "saves should remain in user data");
            Check(launchSpec.ArgumentList.SkipWhile(arg => arg != "--stream-budget").Take(2).SequenceEqual(["--stream-budget", "2500"]),
                "streaming budget must reach the in-game runtime");
            Check(GameFileInspector.Inspect(configFixture).CanLaunch, "game without layout manifest should remain launchable");
            var layout = Path.Combine(configFixture, "layout_fixture_xs.xml");
            File.WriteAllText(layout, "<Package><Chunk><FileGroup DestinationPath='\\' Include='game_scarlett_master.exe'/><FileGroup DestinationPath='\\data\\' Include='world.rpf'/></Chunk></Package>");
            var missingGame = GameFileInspector.Inspect(configFixture);
            Check(!missingGame.CanLaunch && missingGame.Missing.Count == 1 && missingGame.Missing[0].EndsWith("world.rpf"),
                "game layout must report a missing archive");
            Directory.CreateDirectory(Path.Combine(configFixture, "data"));
            File.WriteAllText(Path.Combine(configFixture, "data", "world.rpf"), "fixture");
            Check(GameFileInspector.Inspect(configFixture).Verified, "complete game layout should be verified");
            File.WriteAllText(layout, "<Package><Chunk><FileGroup DestinationPath='\\' Include='game_scarlett_master.exe'/><FileGroup DestinationPath='\\data\\' Include='*.rpf'/></Chunk></Package>");
            Check(!GameFileInspector.Inspect(configFixture).Verified && GameFileInspector.Inspect(configFixture).CanLaunch,
                "wildcard layout must not be reported as fully verified");
            File.WriteAllText(Path.Combine(configFixture, "MicrosoftGame.Config"), "<broken");
            Check(!GameFileInspector.Inspect(configFixture).CanLaunch && SaveImporter.TitleId(configFixture) == "00000000",
                "malformed game configuration must be reported without crashing the launcher");
            File.WriteAllText(Path.Combine(configFixture, "MicrosoftGame.Config"), "<Game><TitleId>not-hex</TitleId></Game>");
            Check(!GameFileInspector.Inspect(configFixture).CanLaunch, "invalid game TitleId must be reported");
        }
        finally { if (Directory.Exists(configFixture)) Directory.Delete(configFixture, true); }
        var none = new SdkFiles(false, false, false, false, false);
        var low = new Hardware("Low", 4, 8, "Windows", 1920, 1080, [new Gpu("Integrated", 0, 0x8086)]);
        var lowChoice = Recommender.For(low, none).Settings;
        Check(lowChoice.Console == "series-s" && lowChoice.Resolution == "720p" && lowChoice.FrameRate == "30", "low hardware tier");
        Check(lowChoice.FrameGeneration == "off" && lowChoice.Upscaler == "auto", "missing SDK fallback");
        var middle = new Hardware("Mid", 8, 16, "Windows", 2560, 1440, [new Gpu("RTX mid", 8UL << 30, 0x10DE)]);
        var midChoice = Recommender.For(middle, new SdkFiles(true, false, false, false, false)).Settings;
        Check(midChoice.Console == "series-s" && midChoice.Resolution == "1080p" && midChoice.Upscaler == "dlss", "middle hardware tier");
        Check(midChoice.Reflex == "on" && midChoice.FrameGeneration == "2x" &&
            midChoice.Generator == "mvfg" && midChoice.StreamBudget == "auto", "NVIDIA 8 GiB complete recommendation");
        Check(midChoice.TextureDetail == "1 level down", "8 GiB recommendation must leave room for streaming textures");
        var measuredEight = middle with { Gpus = [new Gpu("RTX 3060 Ti", (ulong)(7.8 * (1UL << 30)), 0x10DE)] };
        Check(Recommender.For(measuredEight, new SdkFiles(true, false, false, false, false)).Settings.StreamBudget == "auto",
            "reported 7.8 GiB VRAM must use the core's live budget tier");
        var ampere = Recommender.For(measuredEight,
            new SdkFiles(true, true, true, false, true) { FsrFg = true }).Settings;
        Check(ampere.Generator == "fsr" && ampere.FrameGeneration == "2x" && ampere.Upscaler == "dlss",
            "RTX 30 must not be recommended unavailable DLSS frame generation");
        var high = new Hardware("High", 16, 32, "Windows", 3840, 2160, [new Gpu("Radeon high", 16UL << 30, 0x1002)]);
        var highChoice = Recommender.For(high, new SdkFiles(false, false, true, false, false)).Settings;
        Check(highChoice.Console == "series-x" && highChoice.Resolution == "1440p" && highChoice.Upscaler == "fsr", "high hardware tier");
        Check(highChoice.Reflex == "off" && highChoice.AntiLag2 == "off", "AMD defaults");
        Check(highChoice.FrameGeneration == "2x" && highChoice.Generator == "mvfg" &&
            highChoice.StreamBudget == "auto", "high VRAM recommendation has a fallback generator");
        var amdWithFsrFg = Recommender.For(high, new SdkFiles(false, false, true, false, false) { FsrFg = true }).Settings;
        Check(amdWithFsrFg.Generator == "fsr" && amdWithFsrFg.FrameGeneration == "2x", "AMD FSR recommendation");
        var smallAmd = high with { Gpus = [new Gpu("Radeon RX 6600", 8UL << 30, 0x1002)] };
        var smallChoice = Recommender.For(smallAmd,
            new SdkFiles(false, false, true, false, true) { FsrFg = true }).Settings;
        Check(smallChoice.Generator == "fsr" && smallChoice.StreamBudget == "auto",
            "8 GiB AMD recommendation uses core VRAM budget and does not select XeSS by default");
        var ada = high with { Gpus = [new Gpu("GeForce RTX 4070", 12UL << 30, 0x10DE)] };
        var adaChoice = Recommender.For(ada, new SdkFiles(true, true, true, false, false) { FsrFg = true }).Settings;
        Check(adaChoice.Console == "series-s" && adaChoice.Generator == "dlss" && adaChoice.StreamBudget == "3000",
            "12 GiB RTX 40 recommendation");
        Check(adaChoice.TextureDetail == "full", "12 GiB recommendation may keep full textures");
        var picture = Recommender.RecommendedPictureOptions("en");
        Check(picture.Count == TitleSettingCatalog.All.Length && picture["language"] == "en" &&
            picture["motion_blur"] == "default" && picture["rt_directional_shadows"] == "default",
            "one-click recommendation must reset previous graphics overrides");
        var lowDisplay = high with { ScreenWidth = 1920, ScreenHeight = 1080 };
        Check(Recommender.For(lowDisplay, none).Settings.Resolution == "1080p", "recommendation respects display resolution");
        Check(RenderBudget.InternalSize("1080p", "dlss", "quality") == (1280, 720), "1080p quality render size");
        Check(RenderBudget.InternalSize("1080p", "fsr", "balanced") == (1120, 624), "1080p balanced render size");
        Check(RenderBudget.InternalSize("1080p", "off", "performance") == (1280, 720), "title upscaler ignores external mode");
        Check(RenderBudget.InternalSize("auto", "dlss", "quality") is null, "automatic output is not guessed");
        var dlssFixture = Path.Combine(Path.GetTempPath(), "fusion-dlss-import-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var sdk = Path.Combine(dlssFixture, "sdk", "bin", "x64");
            Directory.CreateDirectory(sdk);
            var image = new byte[256];
            image[0] = 0x4D; image[1] = 0x5A; image[0x3C] = 0x80;
            image[0x80] = 0x50; image[0x81] = 0x45;
            image[0x84] = 0x64; image[0x85] = 0x86;
            File.WriteAllBytes(Path.Combine(sdk, "nvngx_dlss.dll"), image);
            File.WriteAllText(Path.Combine(sdk, "nvngx_dlss.license.txt"), "fixture license");
            Check(DlssImporter.ResolveSource(Path.Combine(dlssFixture, "sdk")) == sdk, "DLSS SDK root resolution");
            var targetRoot = Path.Combine(dlssFixture, "launcher");
            var imported = DlssImporter.Import(Path.Combine(dlssFixture, "sdk"), targetRoot);
            Check(File.ReadAllBytes(Path.Combine(imported.Directory, "nvngx_dlss.dll")).SequenceEqual(image), "DLSS copy");
            Check(File.Exists(Path.Combine(sdk, "nvngx_dlss.dll")), "DLSS source preserved");
            File.WriteAllBytes(Path.Combine(imported.Directory, "nvngx_dlss.dll"), [9]);
            var replaced = DlssImporter.Import(sdk, targetRoot);
            Check(replaced.BackupDirectory is not null && File.ReadAllBytes(Path.Combine(replaced.BackupDirectory,
                "nvngx_dlss.dll")).SequenceEqual(new byte[] { 9 }), "old DLSS component backup");
            var fsrRoot = Path.Combine(dlssFixture, "old-larp");
            var fsr = Path.Combine(fsrRoot, "bin", "fsr");
            Directory.CreateDirectory(fsr);
            foreach (var name in new[] { "amd_fidelityfx_loader_dx12.dll", "amd_fidelityfx_upscaler_dx12.dll",
                         "amd_fidelityfx_framegeneration_dx12.dll" })
                File.WriteAllBytes(Path.Combine(fsr, name), image);
            Check(GraphicsComponentImporter.ResolveFsrSource(fsrRoot) == fsr, "FSR old LARP source resolution");
            GraphicsComponentImporter.ImportFsr(fsrRoot, targetRoot);
            Check(SdkFiles.Detect(targetRoot).Fsr && SdkFiles.Detect(targetRoot).FsrFg, "FSR three-DLL install");
            File.Delete(Path.Combine(targetRoot, "bin", "fsr", "amd_fidelityfx_upscaler_dx12.dll"));
            Check(!SdkFiles.Detect(targetRoot).Fsr, "FSR loader alone accepted as upscaler");
            var xessRoot = Path.Combine(dlssFixture, "xess-sdk");
            var xess = Path.Combine(xessRoot, "bin");
            Directory.CreateDirectory(xess);
            File.WriteAllBytes(Path.Combine(xess, "libxess_fg.dll"), image);
            File.WriteAllBytes(Path.Combine(xess, "libxell.dll"), image);
            File.WriteAllText(Path.Combine(xessRoot, "LICENSE.txt"), "fixture license");
            GraphicsComponentImporter.ImportXess(xessRoot, targetRoot);
            Check(SdkFiles.Detect(targetRoot).Xess &&
                File.Exists(Path.Combine(targetRoot, "bin", "xess", "LICENSE.txt")), "XeSS pair and license install");
            File.Delete(Path.Combine(xess, "libxell.dll"));
            try { GraphicsComponentImporter.ResolveXessSource(xessRoot); throw new InvalidOperationException("partial XeSS accepted"); }
            catch (FileNotFoundException) { }
            image[0x85] = 0x01;
            File.WriteAllBytes(Path.Combine(sdk, "nvngx_dlss.dll"), image);
            try { DlssImporter.ResolveSource(sdk); throw new InvalidOperationException("x86 DLL accepted"); }
            catch (InvalidDataException) { }
        }
        finally { if (Directory.Exists(dlssFixture)) Directory.Delete(dlssFixture, true); }
        var fixture = Path.Combine(Path.GetTempPath(), "fusion-pipeline-import-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var old = Path.Combine(fixture, "old", "cache", "pipelines");
            try
            {
                CacheManager.CheckDestinationDirectories(Path.Combine(fixture, "new"),
                    Path.Combine(fixture, "outside", "blob"));
                throw new InvalidOperationException("cache destination outside its root accepted");
            }
            catch (InvalidOperationException ex) when (ex.Message == "目标文件不在缓存目录内。") { }
            Directory.CreateDirectory(old);
            File.WriteAllBytes(Path.Combine(old, "created-pipelines.bin"), "VICPSOS1"u8.ToArray());
            File.WriteAllBytes(Path.Combine(old, "created-shaders.bin"), "VICPSHD1"u8.ToArray());
            var blob = Path.Combine(old, "blobs-windows-v1-test", "ab");
            Directory.CreateDirectory(blob);
            File.WriteAllBytes(Path.Combine(blob, "cdef"), [1, 2, 3]);
            Check(PipelineCacheImporter.ResolveSource(Path.Combine(fixture, "old")) == old, "old launcher path resolution");
            var imported = PipelineCacheImporter.Import(Path.Combine(fixture, "old"), Path.Combine(fixture, "new"), ensureStopped: false);
            Check(imported.Files == 3 && File.ReadAllBytes(Path.Combine(imported.Directory,
                "blobs-windows-v1-test", "ab", "cdef")).SequenceEqual(new byte[] { 1, 2, 3 }),
                "pipeline cache copy");
            Check(File.Exists(Path.Combine(old, "created-pipelines.bin")), "old cache remains intact");
            var importedAgain = PipelineCacheImporter.Import(Path.Combine(fixture, "old"), Path.Combine(fixture, "new"), ensureStopped: false);
            Check(importedAgain.Directory == imported.Directory &&
                Directory.GetDirectories(Path.Combine(fixture, "new"), "pipelines-imported-*").Length == 0,
                "repeated import must reuse the same cache directory");
            File.WriteAllBytes(Path.Combine(blob, "cdef"), [4, 5, 6]);
            PipelineCacheImporter.Import(Path.Combine(fixture, "old"), Path.Combine(fixture, "new"), ensureStopped: false);
            Check(File.ReadAllBytes(Path.Combine(imported.Directory, "blobs-windows-v1-test", "ab", "cdef"))
                .SequenceEqual(new byte[] { 4, 5, 6 }), "reimport must overwrite changed blob");
            var legacy = Path.Combine(fixture, "legacy-cache");
            var legacyPipelines = Path.Combine(legacy, "pipelines");
            Directory.CreateDirectory(legacyPipelines);
            File.Copy(Path.Combine(old, "created-pipelines.bin"), Path.Combine(legacyPipelines, "created-pipelines.bin"));
            File.Copy(Path.Combine(old, "created-shaders.bin"), Path.Combine(legacyPipelines, "created-shaders.bin"));
            var legacyShader = Path.Combine(legacy, "shaders", "compiled.bin");
            Directory.CreateDirectory(Path.GetDirectoryName(legacyShader)!);
            File.WriteAllBytes(legacyShader, [8, 9]);
            var migrated = CacheManager.MigrateLegacy(Path.Combine(fixture, "portable"), legacyRoot: legacy, ensureStopped: false);
            Check(migrated.Folders == 2 && !Directory.Exists(legacyPipelines) &&
                !Directory.Exists(Path.Combine(legacy, "shaders")) &&
                File.Exists(Path.Combine(fixture, "portable", "cache", "pipelines", "created-pipelines.bin")) &&
                File.ReadAllBytes(Path.Combine(fixture, "portable", "cache", "shaders", "compiled.bin"))
                    .SequenceEqual(new byte[] { 8, 9 }), "legacy cache migration");
            var scanRoot = Path.Combine(fixture, "search");
            var oldPackage = Path.Combine(scanRoot, "BigGoose-previous");
            var oldPackagePipelines = Path.Combine(oldPackage, "cache", "pipelines");
            Directory.CreateDirectory(Path.Combine(oldPackage, "bin"));
            Directory.CreateDirectory(oldPackagePipelines);
            File.WriteAllText(Path.Combine(oldPackage, "BigGoose.exe"), "fixture");
            File.WriteAllText(Path.Combine(oldPackage, "bin", "fusion-runtime.exe"), "fixture");
            File.Copy(Path.Combine(old, "created-pipelines.bin"), Path.Combine(oldPackagePipelines, "created-pipelines.bin"));
            File.Copy(Path.Combine(old, "created-shaders.bin"), Path.Combine(oldPackagePipelines, "created-shaders.bin"));
            var newPackage = Path.Combine(fixture, "new-package");
            var found = CacheDiscovery.Find(newPackage, [scanRoot],
                oldBigGooseCache: Path.Combine(fixture, "absent"), oldLarpCache: Path.Combine(fixture, "old", "cache"));
            Check(found?.Origin == CacheOrigin.BigGoose && found.CacheRoot == Path.Combine(oldPackage, "cache"),
                "previous BigGoose cache should take priority over LARP");
            CacheManager.MigrateLegacy(newPackage, legacyRoot: found!.CacheRoot, ensureStopped: false);
            Check(!Directory.Exists(oldPackagePipelines) &&
                File.Exists(Path.Combine(newPackage, "cache", "pipelines", "created-pipelines.bin")) &&
                CacheDiscovery.Find(newPackage, [scanRoot], oldBigGooseCache: Path.Combine(fixture, "absent"),
                    oldLarpCache: Path.Combine(fixture, "old", "cache")) is null,
                "owned cache should move once and stop discovery");
            var larpTarget = Path.Combine(fixture, "larp-target");
            var larpFound = CacheDiscovery.Find(larpTarget, [Path.Combine(fixture, "empty-scan")],
                oldBigGooseCache: Path.Combine(fixture, "absent"), oldLarpCache: Path.Combine(fixture, "old", "cache"));
            Check(larpFound?.Origin == CacheOrigin.Larp, "LARP cache fallback discovery");
            PipelineCacheImporter.Import(larpFound!.Pipelines, CacheManager.Root(larpTarget), ensureStopped: false);
            Check(File.Exists(Path.Combine(old, "created-pipelines.bin")) &&
                File.Exists(Path.Combine(larpTarget, "cache", "pipelines", "created-pipelines.bin")),
                "LARP fallback must copy without moving the original");
            File.WriteAllBytes(Path.Combine(old, "created-pipelines.bin"), "BADPSOS1"u8.ToArray());
            try
            {
                PipelineCacheImporter.ResolveSource(old);
                throw new InvalidOperationException("damaged pipeline manifest was accepted");
            }
            catch (InvalidDataException) { }

            var saveGame = Path.Combine(fixture, "save-game");
            Directory.CreateDirectory(saveGame);
            File.WriteAllText(Path.Combine(saveGame, "MicrosoftGame.config"),
                "<Game><TitleId>7952987A</TitleId></Game>");
            var oldTitle = Path.Combine(fixture, "old-saves", "data", "00000000");
            var oldContainer = Path.Combine(oldTitle, "saves", "0000000000000001", "default", "profile~abcd", "v1");
            Directory.CreateDirectory(oldContainer);
            File.WriteAllBytes(Path.Combine(oldContainer, "0"), [1, 2, 3, 4]);
            File.WriteAllBytes(Path.Combine(oldContainer, "manifest"), [1, 2, 3]);
            Directory.CreateDirectory(Path.Combine(oldTitle, "storage"));
            File.WriteAllText(Path.Combine(oldTitle, "storage", "local.dat"), "old local data");
            var newData = Path.Combine(fixture, "new-saves");
            var newTitle = Path.Combine(newData, "7952987A");
            Directory.CreateDirectory(Path.Combine(newTitle, "saves"));
            File.WriteAllText(Path.Combine(newTitle, "saves", "current.dat"), "current save");
            File.WriteAllText(Path.Combine(newTitle, "settings.ini"), "keep settings");
            var savePlan = SaveImporter.Preview(Path.Combine(fixture, "old-saves"), saveGame, newData);
            Check(savePlan.TitleId == "7952987A" && savePlan.Files == 3 && savePlan.ReplacesExisting,
                "save source or title mapping");
            var saveResult = SaveImporter.Import(Path.Combine(fixture, "old-saves"), saveGame,
                destinationRoot: newData, ensureStopped: false);
            Check(File.ReadAllBytes(Path.Combine(newTitle, "saves", "0000000000000001", "default", "profile~abcd", "v1", "0"))
                .SequenceEqual(new byte[] { 1, 2, 3, 4 }), "save blob copy");
            Check(File.ReadAllText(Path.Combine(newTitle, "settings.ini")) == "keep settings", "settings overwritten by save import");
            Check(File.ReadAllText(Path.Combine(oldTitle, "storage", "local.dat")) == "old local data", "old save mutated");
            Check(saveResult.BackupDirectory is not null &&
                File.ReadAllText(Path.Combine(saveResult.BackupDirectory, "saves", "current.dat")) == "current save",
                "existing save backup");
            var settingsOnly = Path.Combine(fixture, "settings-only", "data", "00000000");
            Directory.CreateDirectory(settingsOnly);
            File.WriteAllText(Path.Combine(settingsOnly, "settings.ini"), "not a save");
            try
            {
                SaveImporter.Preview(Path.Combine(fixture, "settings-only"), saveGame, newData);
                throw new InvalidOperationException("settings-only folder was accepted as a save");
            }
            catch (FileNotFoundException) { }
        }
        finally { if (Directory.Exists(fixture)) Directory.Delete(fixture, recursive: true); }
    }
}
