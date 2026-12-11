using System.Diagnostics;
using System.Drawing;

namespace FusionLauncher;

internal sealed class MainForm : Form
{
    private static readonly Color Background = LauncherTheme.Canvas;
    private static readonly Color Card = LauncherTheme.Surface;
    private static readonly Color Field = LauncherTheme.Field;
    private static readonly Color TextColor = LauncherTheme.Text;
    private static readonly Color Muted = LauncherTheme.Muted;
    private static readonly Color Accent = LauncherTheme.Accent;
    private static readonly Color Good = LauncherTheme.Mint;
    private const string AuthorDouyinUrl = "https://www.douyin.com/user/MS4wLjABAAAATO5Wju92pT87ItOwPL5Hs1a9SkYasJk5gDbdOpp6YgdnMTQSV_jOE2AP7qY0OZeJ?from_tab_name=main&is_search=0&list_name=follow&nt=0";
    private const string BaiduGameUrl = "https://pan.baidu.com/s/1ObcBJAJQarkWYhfxdBkrtA?pwd=ng69";
    private const string QuarkGameUrl = "https://pan.quark.cn/s/166b2928069d";
    private readonly string root;
    private readonly string? classicPresetText;
    private readonly string? settingsFile;
    private readonly TextBox gameDirectory = new();
    private readonly Label hardwareText = new();
    private readonly Label recommendationText = new();
    private readonly Label recommendationDetail = new();
    private readonly Label statusText = new();
    private readonly Label gameHint = new();
    private readonly Label renderPreview = new();
    private readonly Label cacheStatus = new();
    private readonly TextBox diagnosticText = new();
    private string? currentDiagnostic;
    private readonly CheckBox worldSmithEnabled = new();
    private readonly CheckBox gpuCrashDiagnostics = new();
    private readonly CheckBox skipIntro = new();
    private readonly Button launchButton = Button("启动游戏", true);
    private Button? applyRecommendationButton;
    private readonly ComboBox languageChoice = new NoWheelComboBox();
    private readonly Dictionary<string, ComboBox> inputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ComboBox> titleInputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ComboBox> controlInputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBox> keyInputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> keyResets = new(StringComparer.Ordinal);
    private readonly HashSet<string> titleTouched = new(StringComparer.Ordinal);
    private readonly TextBox controlsEditor = new();
    private bool controlsEditorDirty;
    private bool syncingControls;
    private bool syncingSettings = true;
    private bool updatingGenerationChoices;
    private bool cacheDiscoveryRunning;
    private readonly System.Windows.Forms.Timer saveDelay = new() { Interval = 450 };
    private readonly System.Windows.Forms.Timer gameCheckDelay = new() { Interval = 350 };
    private LauncherSettings settings;
    private Hardware? hardware;
    private Recommendation? recommendation;
    private GpuCompatibility? gpuCompatibility;
    private int gpuCheckVersion;

    internal int InputCount => inputs.Count + titleInputs.Count;

    internal static bool UnsupportedDlssFg(string gpuName, string? generation, string? generator) =>
        generation is not (null or "off") && generator == "dlss" &&
        System.Text.RegularExpressions.Regex.IsMatch(gpuName, @"\bRTX\s*(20|30)\d{2}\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    internal void SelectPreviewPage(string name)
    {
        static IEnumerable<Control> Descendants(Control root)
        {
            foreach (Control child in root.Controls)
            {
                yield return child;
                foreach (var nested in Descendants(child)) yield return nested;
            }
        }
        var button = Descendants(this).OfType<Button>().FirstOrDefault(button => button.Text == LauncherLocale.T(name))
            ?? throw new ArgumentException($"未找到页面：{name}");
        button.PerformClick();
    }

    internal bool ChoicesRoundTrip()
    {
        var wasSyncing = syncingSettings;
        syncingSettings = true;
        try
        {
        foreach (var (key, combo) in inputs)
        {
            combo.SelectedIndex = combo.Items.Count - 1;
            var expected = (combo.SelectedItem as SettingChoice)?.Value;
            var actual = typeof(LauncherSettings).GetProperty(key)?.GetValue(ReadSettings()) as string;
            if (expected != actual) return false;
        }
        foreach (var (key, combo) in titleInputs)
        {
            combo.SelectedIndex = combo.Items.Count - 1;
            var expected = (combo.SelectedItem as SettingChoice)?.Value;
            if (ReadSettings().TitleOptions.GetValueOrDefault(key) != expected) return false;
        }
        worldSmithEnabled.Checked = true;
        if (!ReadSettings().WorldSmithEnabled)
            return false;
        gpuCrashDiagnostics.Checked = true;
        if (!ReadSettings().GpuCrashDiagnostics) return false;
        ShowSettings(settings);
        return true;
        }
        finally { syncingSettings = wasSyncing; }
    }

    internal bool AutoSaveRoundTrip()
    {
        if (settingsFile is null || !inputs.Values.All(combo => combo is NoWheelComboBox) ||
            !titleInputs.Values.All(combo => combo is NoWheelComboBox) ||
            !controlInputs.Values.All(combo => combo is NoWheelComboBox)) return false;
        var choice = inputs[nameof(LauncherSettings.FrameRate)];
        choice.SelectedItem = choice.Items.Cast<SettingChoice>().First(item => item.Value == "60");
        return ((NoWheelComboBox)choice).IgnoresWheel() && LauncherSettings.Load(settingsFile).FrameRate == "60";
    }

    internal bool MovementKeysRoundTrip()
    {
        var input = keyInputs["move_up"];
        controlsEditor.Text = UpsertIniValue(controlsEditor.Text, "move_up", "Z");
        var changed = ReadIniValue(controlsEditor.Text, "move_up") == "Z" &&
            input.Text == "Z" && IsChangedKey("move_up", input.Text);
        controlsEditor.Text = UpsertIniValue(controlsEditor.Text, "move_up", "W");
        var synced = input.Text == "W" && !IsChangedKey("move_up", input.Text);
        return changed && synced && CapturedKey(Keys.A) == "A" &&
            CapturedKey(Keys.NumPad7) == "Num7" && CapturedKey(Keys.OemQuestion) == "Slash";
    }

    internal string[] UntranslatedEnglishUi()
    {
        if (!LauncherLocale.English) return ["English locale is not active"];
        static IEnumerable<Control> Descendants(Control parent)
        {
            foreach (Control control in parent.Controls)
            {
                yield return control;
                foreach (var nested in Descendants(control)) yield return nested;
            }
        }
        var values = Descendants(this)
            .Where(control => control is System.Windows.Forms.Label or System.Windows.Forms.Button or CheckBox)
            .Select(control => control.Text)
            .Concat(Descendants(this).OfType<HeroPanel>().SelectMany(hero => new[] { hero.Heading, hero.Subtitle }))
            .Concat(Descendants(this).OfType<ComboBox>()
                .SelectMany(combo => combo.Items.Cast<object>().Select(item => item.ToString() ?? "")));
        return values.Where(value => System.Text.RegularExpressions.Regex.IsMatch(value, "[\u4e00-\u9fff]"))
            .Distinct(StringComparer.Ordinal).ToArray();
    }

    internal MainForm(string packageRoot, string? settingsPath = null, bool autoDiscoverCache = false)
    {
        root = packageRoot;
        var presetPath = Path.Combine(root, "controls.example.ini");
        classicPresetText = File.Exists(presetPath) ? File.ReadAllText(presetPath) : null;
        settingsFile = settingsPath;
        settings = LauncherSettings.Load(settingsPath);
        LauncherLocale.Use(settings.UiLanguage);
        launchButton.Text = LauncherLocale.T("启动游戏");
        Text = $"BigGoose {Application.ProductVersion}";
        ClientSize = new Size(1220, 820);
        MinimumSize = new Size(1020, 720);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Background;
        ForeColor = TextColor;
        Font = new Font("Microsoft YaHei UI", 11f);
        // Transparent backgrounds so field labels never show the system Control-colour
        // rectangle behind their text on the dark cards.
        hardwareText.BackColor = Color.Transparent;
        recommendationText.BackColor = Color.Transparent;
        recommendationDetail.BackColor = Color.Transparent;
        statusText.BackColor = Color.Transparent;
        gameHint.BackColor = Color.Transparent;
        cacheStatus.BackColor = Color.Transparent;
        saveDelay.Tick += (_, _) => { saveDelay.Stop(); PersistSettings(); };
        gameCheckDelay.Tick += (_, _) => { gameCheckDelay.Stop(); UpdateGameHint(); };
        FormClosing += (_, _) => { if (saveDelay.Enabled) PersistSettings(); };
        FormClosed += (_, _) => { saveDelay.Dispose(); gameCheckDelay.Dispose(); };
        BuildInterface();
        ShowSettings(settings);
        UpdateGameHint();
        UpdateCacheStatus();
        DetectHardware();
        syncingSettings = false;
        Shown += async (_, _) => await CheckGpuAsync();
        if (autoDiscoverCache) Shown += async (_, _) => await DetectCacheAsync(automatic: true);
    }

    private static Label Label(string text, float size = 11f, bool bold = false, Color? color = null)
        => new()
        {
            Text = LauncherLocale.T(text),
            ForeColor = color ?? TextColor,
            BackColor = Color.Transparent,
            Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleLeft
        };

    private static SoftButton Button(string text, bool primary = false)
        => new()
        {
            Text = LauncherLocale.T(text),
            IsPrimary = primary,
            BackColor = primary ? Accent : Card,
            ForeColor = primary ? Background : TextColor,
            Height = 40,
            Font = new Font("Microsoft YaHei UI", 11f, primary ? FontStyle.Bold : FontStyle.Regular)
        };

    private static Panel CardPanel(int height)
        => new SoftPanel { Height = height, Dock = DockStyle.Top, Padding = new Padding(16) };

    private void BuildInterface()
    {
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 76, BackColor = LauncherTheme.Sidebar, Padding = new Padding(24, 14, 24, 14) };
        statusText.ForeColor = Muted;
        statusText.Font = new Font("Microsoft YaHei UI", 10.5f);
        statusText.Text = LauncherLocale.T("设置选定后自动保存，下次启动游戏生效。");
        statusText.Dock = DockStyle.Fill;
        statusText.TextAlign = ContentAlignment.MiddleLeft;
        launchButton.Dock = DockStyle.Right;
        launchButton.Width = 190;
        launchButton.Font = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Bold);
        launchButton.Click += (_, _) => StartGame();
        skipIntro.Text = LauncherLocale.T("跳过片头");
        skipIntro.AutoSize = true;
        skipIntro.Dock = DockStyle.Right;
        skipIntro.Padding = new Padding(0, 0, 16, 0);
        skipIntro.ForeColor = TextColor;
        skipIntro.Font = new Font("Microsoft YaHei UI", 10.5f);
        skipIntro.CheckedChanged += (_, _) => PersistSettings();
        footer.Controls.Add(statusText);
        footer.Controls.Add(skipIntro);
        footer.Controls.Add(launchButton);
        Controls.Add(footer);

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 18, 18, 12) };
        Controls.Add(body);
        body.BringToFront();
        BuildSettingsPanel(body);
    }

    private void BuildHardwarePanel(FlowLayoutPanel host)
    {
        var hardwareCard = CardPanel(158);
        hardwareCard.Dock = DockStyle.None;
        hardwareCard.Width = 650;
        hardwareCard.Controls.Add(Label("本机配置", 14, true).WithBounds(18, 11, 260, 30));
        hardwareText.ForeColor = TextColor;
        hardwareText.Font = new Font("Microsoft YaHei UI", 11f);
        hardwareText.SetBounds(18, 46, 600, 98);
        hardwareText.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        hardwareCard.Controls.Add(hardwareText);
        var refresh = Button("重新检测硬件");
        refresh.SetBounds(420, 11, 210, 39);
        refresh.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        hardwareCard.Resize += (_, _) => refresh.Left = hardwareCard.ClientSize.Width - refresh.Width - 18;
        refresh.Click += (_, _) => DetectHardware();
        hardwareCard.Controls.Add(refresh);
        host.Controls.Add(hardwareCard);

        var recommendationCard = CardPanel(239);
        recommendationCard.Dock = DockStyle.None;
        recommendationCard.Width = 650;
        recommendationCard.Controls.Add(Label("推荐设置", 14, true).WithBounds(18, 11, 260, 30));
        recommendationText.ForeColor = Muted;
        recommendationText.Font = new Font("Microsoft YaHei UI", 10.5f);
        recommendationText.SetBounds(18, 59, 285, 164);
        recommendationCard.Controls.Add(recommendationText);
        recommendationDetail.ForeColor = Muted;
        recommendationDetail.Font = new Font("Microsoft YaHei UI", 10.5f);
        recommendationDetail.SetBounds(320, 59, 300, 164);
        recommendationCard.Controls.Add(recommendationDetail);
        recommendationCard.Resize += (_, _) =>
        {
            recommendationText.Width = Math.Max(250, (recommendationCard.ClientSize.Width - 54) / 2);
            recommendationDetail.Left = recommendationText.Right + 18;
            recommendationDetail.Width = Math.Max(250, recommendationCard.ClientSize.Width - recommendationDetail.Left - 18);
        };
        var apply = Button("应用推荐设置", true);
        applyRecommendationButton = apply;
        apply.SetBounds(390, 11, 240, 39);
        apply.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        recommendationCard.Resize += (_, _) => apply.Left = recommendationCard.ClientSize.Width - apply.Width - 18;
        apply.Click += (_, _) => ApplyRecommendation();
        recommendationCard.Controls.Add(apply);
        host.Controls.Add(recommendationCard);

    }

    private void BuildSettingsPanel(Panel host)
    {
        var settingsArea = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        settingsArea.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 238));
        settingsArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        settingsArea.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        host.Controls.Add(settingsArea);
        var navigation = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = LauncherTheme.Sidebar,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(14, 21, 14, 12),
            Margin = new Padding(0, 0, 16, 0)
        };
        var brand = new BrandMark { Size = new Size(194, 52), Margin = new Padding(0, 0, 0, 8), SubText = $"FUSION CONTROL · {Application.ProductVersion}" };
        navigation.Controls.Add(brand);
        var navShell = new SoftPanel { Dock = DockStyle.Fill, BackColor = LauncherTheme.Sidebar, Margin = new Padding(0, 0, 16, 0), CornerRadius = 15 };
        navigation.Margin = Padding.Empty;
        navigation.Dock = DockStyle.Fill;
        var languagePanel = new Panel { Dock = DockStyle.Bottom, Height = 92, BackColor = LauncherTheme.Sidebar, Padding = new Padding(14, 4, 14, 10) };
        languagePanel.Controls.Add(Label("界面语言", 10.5f, true, Muted).WithBounds(14, 2, 190, 25));
        languageChoice.DropDownStyle = ComboBoxStyle.DropDownList;
        languageChoice.BackColor = Field;
        languageChoice.ForeColor = TextColor;
        languageChoice.FlatStyle = FlatStyle.Flat;
        languageChoice.Font = new Font("Microsoft YaHei UI", 10.5f);
        StyleCombo(languageChoice);
        languageChoice.Items.AddRange(new[]
        {
            new SettingChoice("system", LauncherLocale.T("跟随系统")),
            new SettingChoice("zh-CN", LauncherLocale.T("简体中文")),
            new SettingChoice("en", "English")
        });
        languageChoice.SetBounds(14, 32, 194, 34);
        languageChoice.SelectedIndexChanged += (_, _) => ChangeLanguage();
        languagePanel.Controls.Add(languageChoice);
        navShell.Controls.Add(navigation);
        navShell.Controls.Add(languagePanel);
        settingsArea.Controls.Add(navShell, 0, 0);
        var pageHost = new Panel { Dock = DockStyle.Fill, BackColor = Background, Margin = Padding.Empty };
        settingsArea.Controls.Add(pageHost, 1, 0);
        var sections = new List<(SoftButton Button, Panel Page)>();
        void AddSection(string title, (Panel Page, FlowLayoutPanel Content) page)
        {
            page.Page.Dock = DockStyle.Fill;
            page.Page.Visible = false;
            pageHost.Controls.Add(page.Page);
            var button = Button(title);
            button.Width = 194;
            button.Height = 61;
            button.Margin = new Padding(0, 0, 0, 5);
            button.IsNavigation = true;
            button.Glyph = sections.Count switch { 0 => "⌂", 1 => "◈", 2 => "◎", 3 => "✧", 4 => "⊕", _ => "▣" };
            button.Click += (_, _) => SelectSection(button, page.Page);
            navigation.Controls.Add(button);
            sections.Add((button, page.Page));
        }
        void SelectSection(SoftButton active, Panel page)
        {
            foreach (var section in sections)
            {
                section.Page.Visible = section.Page == page;
                section.Button.IsSelected = section.Button == active;
                section.Button.Font = new Font("Microsoft YaHei UI", 11f,
                    section.Button == active ? FontStyle.Bold : FontStyle.Regular);
                section.Button.Invalidate();
            }
            page.BringToFront();
        }

        var home = NewPage("首页");
        var homeHero = home.Page.Controls.OfType<HeroPanel>().Single();
        var followAuthor = Button("关注作者抖音");
        followAuthor.SetBounds(0, 32, 164, 38);
        followAuthor.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        homeHero.Controls.Add(followAuthor);
        homeHero.Resize += (_, _) => followAuthor.Left = homeHero.ClientSize.Width - followAuthor.Width - 20;
        followAuthor.Left = homeHero.ClientSize.Width - followAuthor.Width - 20;
        followAuthor.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(AuthorDouyinUrl) { UseShellExecute = true }); }
            catch (Exception ex) { ShowError(LauncherLocale.English ? $"Could not open the author's Douyin page: {ex.Message}" : $"无法打开作者抖音主页：{ex.Message}"); }
        };
        var gameCard = CardPanel(160);
        gameCard.Dock = DockStyle.None;
        gameCard.Width = 650;
        gameCard.Margin = new Padding(0, 0, 0, 10);
        var gameTitle = Label("选择游戏目录", 12.5f, true);
        gameTitle.SetBounds(18, 8, 250, 28);
        gameCard.Controls.Add(gameTitle);
        gameDirectory.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        gameDirectory.BackColor = Field;
        gameDirectory.ForeColor = TextColor;
        gameDirectory.BorderStyle = BorderStyle.FixedSingle;
        gameDirectory.AutoSize = false;
        gameDirectory.Font = new Font("Microsoft YaHei UI", 9.5f);
        gameDirectory.SetBounds(18, 42, 475, 38);
        var pathTip = new ToolTip { AutoPopDelay = 12000, InitialDelay = 400 };
        pathTip.SetToolTip(gameDirectory, "悬停查看完整游戏目录");
        gameDirectory.TextChanged += (_, _) =>
        {
            pathTip.SetToolTip(gameDirectory, string.IsNullOrEmpty(gameDirectory.Text) ? "未指定游戏目录" : gameDirectory.Text);
            launchButton.Enabled = false;
            gameHint.Text = LauncherLocale.English ? "Checking the game folder…" : "正在检查游戏目录…";
            gameCheckDelay.Stop(); gameCheckDelay.Start();
            ScheduleSave();
        };
        gameCard.Controls.Add(gameDirectory);
        var browse = Button("浏览…");
        browse.Anchor = AnchorStyles.Right | AnchorStyles.Top;
        browse.SetBounds(505, 42, 116, 38);
        browse.Click += (_, _) => BrowseGame();
        gameCard.Controls.Add(browse);
        gameCard.Resize += (_, _) => gameDirectory.Width = Math.Max(180, gameCard.ClientSize.Width - 164);
        gameCard.Resize += (_, _) => browse.Left = gameCard.ClientSize.Width - 134;
        gameHint.ForeColor = Muted;
        gameHint.Font = new Font("Microsoft YaHei UI", 10.5f);
        gameHint.SetBounds(18, 82, 550, 25);
        gameHint.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        gameCard.Controls.Add(gameHint);
        var checkGame = Button("检测游戏文件");
        checkGame.SetBounds(18, 113, 170, 39);
        checkGame.Click += (_, _) => ShowGameFileReport();
        gameCard.Controls.Add(checkGame);
        var checkCache = Button("手动检测缓存");
        checkCache.SetBounds(203, 113, 170, 39);
        checkCache.Click += async (_, _) => await DetectCacheAsync(automatic: false);
        gameCard.Controls.Add(checkCache);
        home.Content.Controls.Add(gameCard);
        var gameLinks = CardPanel(102);
        gameLinks.Dock = DockStyle.None;
        gameLinks.Width = 650;
        gameLinks.Margin = new Padding(0, 0, 0, 10);
        gameLinks.Controls.Add(Label("获取游戏本体", 12.5f, true).WithBounds(18, 8, 350, 28));
        var baiduLink = Button("百度网盘（提取码 ng69）");
        baiduLink.SetBounds(18, 45, 244, 40);
        baiduLink.Click += (_, _) => OpenGameLink(BaiduGameUrl);
        gameLinks.Controls.Add(baiduLink);
        var quarkLink = Button("夸克网盘");
        quarkLink.SetBounds(276, 45, 190, 40);
        quarkLink.Click += (_, _) => OpenGameLink(QuarkGameUrl);
        gameLinks.Controls.Add(quarkLink);
        home.Content.Controls.Add(gameLinks);
        BuildHardwarePanel(home.Content);
        AddSection("首页 · 启动", home);

        var picture = NewPage("画面与性能");
        var previewCard = new SoftPanel { Height = 87, Width = 610, BackColor = LauncherTheme.Sidebar,
            Margin = new Padding(0, 0, 0, 7), DrawBorder = false };
        renderPreview.BackColor = LauncherTheme.Sidebar;
        renderPreview.ForeColor = Good;
        renderPreview.Font = new Font("Microsoft YaHei UI", 10.5f);
        renderPreview.Dock = DockStyle.Fill;
        renderPreview.Padding = new Padding(16, 7, 12, 7);
        previewCard.Controls.Add(renderPreview);
        picture.Content.Controls.Add(previewCard);
        AddGroup(picture.Content, "显示与资源");
        AddChoice(picture, nameof(LauncherSettings.Console), "主机档位", "决定游戏使用的 Series S / X 资源档位", ["series-s", "series-x"]);
        AddChoice(picture, nameof(LauncherSettings.Resolution), "输出分辨率", "较高分辨率会增加显存与 GPU 压力", ["auto", "720p", "936p", "1080p", "1440p", "4k", "3440x1440", "5120x1440"]);
        AddChoice(picture, nameof(LauncherSettings.FrameRate), "帧率上限", "限制原生帧率，不会自动提高实际性能", ["30", "40", "60"]);
        AddChoice(picture, nameof(LauncherSettings.TextureDetail), "纹理细节", "显存不足时可降低一级或两级", ["full", "1 level down", "2 levels down"]);
        AddChoice(picture, nameof(LauncherSettings.StreamBudget), "纹理流预算", "限制流式资源占用，显存较小时减少卡顿和设备丢失风险", ["auto", "1500", "2000", "2500", "3000", "4000", "6000"]);
        AddGroup(picture.Content, "超分与帧生成");
        AddChoice(picture, nameof(LauncherSettings.Upscaler), "超分算法", "DLSS、FSR 与 DittoSR 组件已随包提供", ["auto", "off", "dlss", "fsr", "dittosr"]);
        AddChoice(picture, nameof(LauncherSettings.UpscalerScale), "超分质量", "仅在指定外部超分算法时生效", ["native", "ultra quality", "quality", "balanced", "performance", "ultra performance"]);
        AddChoice(picture, nameof(LauncherSettings.Generator), "帧生成器", "先选择生成器，再选择可用倍率", ["auto", "dlss", "fsr", "mvfg", "ditto", "xess"]);
        var generatorNote = Label("自动模式按运行时可用性选择 DLSS → FSR → MVFG。DLSS：NVIDIA RTX 40/50；FSR：NVIDIA/AMD/Intel，最高 2x；MVFG：各品牌显卡，最高 6x；随包 DittoSR 仅支持超分；XeSS：兼容显卡，最高 4x。", 10f, color: Muted);
        generatorNote.Width = 610;
        generatorNote.Height = 90;
        picture.Content.Controls.Add(generatorNote);
        AddChoice(picture, nameof(LauncherSettings.FrameGeneration), "帧生成倍率", "可选倍率随帧生成器变化；实际效果需实机验证", FrameGenerationChoices.For("auto"));
        AddChoice(picture, nameof(LauncherSettings.DlssBackend), "DLSS 帧生成后端", "选择 DLSS 帧生成器后可切换；Streamline 使用随包的 NVIDIA 组件与 Reflex 帧呈现", ["ngx", "streamline"]);
        AddChoice(picture, nameof(LauncherSettings.MvfgGhost), "MVFG 抗重影强度", "仅在选择 MVFG 帧生成时生效；数值越高越抑制快速转视角拖影，也可能产生边缘空洞。", ["0", "25", "50", "75", "100"]);
        var generationNote = Label("快速转视角有重影或复杂场景掉帧时，可先关闭帧生成对照。", 10.5f, color: Muted);
        generationNote.Width = 610;
        generationNote.Height = 55;
        picture.Content.Controls.Add(generationNote);
        AddGroup(picture.Content, "更多画面选项");
        var existingPicture = new HashSet<string>(StringComparer.Ordinal)
        {
            "resolution", "frame_rate", "texture_detail", "upscaler", "upscaler_mode",
            "frame_generation", "frame_generator", "reflex", "antilag2"
        };
        foreach (var option in TitleSettingCatalog.All.Where(option =>
            !option.Experimental && !existingPicture.Contains(option.Key) && !TitleSettingLocalization.Hidden.Contains(option.Key)))
            AddTitleChoice(picture, option);
        AddSection("画面与性能", picture);

        var input = NewPage("输入与延迟");
        AddGroup(input.Content, "响应与设备");
        AddChoice(input, nameof(LauncherSettings.Controls), "输入方式", "自动、键鼠或手柄", ["auto", "mnk", "pad"]);
        AddChoice(input, nameof(LauncherSettings.PromptStyle), "游戏内按键图标", "默认在启动时检测手柄类型；也可固定图标避免设备识别变化", ["auto", "xbox", "playstation", "keys"]);
        AddChoice(input, nameof(LauncherSettings.SdlController), "SDL3 手柄兼容", "随包提供；开启后支持更多手柄，但会替代原生 PlayStation HID 读取", ["off", "on"]);
        AddChoice(input, nameof(LauncherSettings.Reflex), "NVIDIA Reflex", "仅 NVIDIA 显卡有效", ["off", "on", "boost"]);
        AddChoice(input, nameof(LauncherSettings.AntiLag2), "AMD Anti-Lag 2", "需支持该接口的 AMD 驱动", ["off", "on"]);
        AddChoice(input, nameof(LauncherSettings.Adapter), "运行显卡", "多显卡设备可指定适配器；自动按系统偏好选择", ["auto"]);
        AddGroup(input.Content, "键鼠与驾驶");
        AddControlChoice(input, "sensitivity", "鼠标灵敏度", "鼠标视角移动速度", ["0.2", "0.35", "0.5", "0.75", "1.0", "1.25", "1.5", "2.0", "3.0"]);
        AddControlChoice(input, "invert_y", "反转垂直视角", "反转鼠标上下移动", ["0", "1"]);
        AddControlChoice(input, "wheel_invert", "反转滚轮", "反转武器轮盘滚动方向", ["0", "1"]);
        AddControlChoice(input, "vehicle_auto_center", "载具镜头回正", "开启、延迟回正或关闭", ["1", "auto", "0"]);
        AddControlChoice(input, "keyboard_driving", "键盘驾驶", "用 WASD 控制载具", ["0", "1"]);
        AddGroup(input.Content, "移动按键");
        AddKeyBinding(input, "move_up", "向前 / 油门", "步行向前；键盘驾驶开启时用于油门");
        AddKeyBinding(input, "move_down", "向后 / 刹车", "步行向后；键盘驾驶开启时用于刹车");
        AddKeyBinding(input, "move_left", "向左 / 左转", "步行横移或载具左转");
        AddKeyBinding(input, "move_right", "向右 / 右转", "步行横移或载具右转");
        AddGroup(input.Content, "常用动作按键");
        foreach (var (key, title, description) in new (string, string, string)[]
        {
            ("sprint", "跳跃 / 确认", "对应手柄 A 键"),
            ("jump", "近战", "对应手柄 X 键"),
            ("reload", "下蹲 / 返回", "车内左 Ctrl 返回/收手机；右 Ctrl 后仰"),
            ("enter_vehicle", "进入 / 离开载具", "对应手柄 Y 键"),
            ("interact", "互动", "按当前预设映射"),
            ("weapon_wheel", "武器轮盘", "按当前预设映射"),
            ("cover", "掩体", "按当前预设映射"),
            ("crouch", "冲刺 / 喇叭", "对应手柄左摇杆按下"),
            ("look_behind", "向后看", "按当前预设映射"),
            ("handbrake", "手刹", "按当前预设映射")
        }) AddKeyBinding(input, key, title, description);
        var expandControls = Button("展开高级按键与手柄映射");
        expandControls.Width = 650;
        expandControls.Margin = new Padding(0, 10, 0, 10);
        input.Content.Controls.Add(expandControls);
        var controlsHelp = Label("下方是完整按键配置。上面的常用选项会同步到配置；编辑其他按键时每行使用 key = value。", 10.5f, color: Muted);
        controlsHelp.Width = 650;
        controlsHelp.Height = 54;
        controlsHelp.Visible = false;
        input.Content.Controls.Add(controlsHelp);
        var classicPreset = AddToolButton(input.Content, "载入经典键位预设（替换下方编辑内容）", () =>
        {
            var example = Path.Combine(root, "controls.example.ini");
            if (!File.Exists(example)) throw new FileNotFoundException("缺少 controls.example.ini");
            controlsEditor.Text = File.ReadAllText(example);
            return Task.CompletedTask;
        });
        var modernPreset = AddToolButton(input.Content, "载入现代键位预设（替换下方编辑内容）", () =>
        {
            controlsEditor.Text = "profile = modern\n";
            return Task.CompletedTask;
        });
        classicPreset.Visible = false;
        modernPreset.Visible = false;
        controlsEditor.Multiline = true;
        controlsEditor.ScrollBars = ScrollBars.Both;
        controlsEditor.WordWrap = false;
        controlsEditor.AcceptsReturn = true;
        controlsEditor.AcceptsTab = false;
        controlsEditor.Font = new Font("Consolas", 10.5f);
        controlsEditor.ForeColor = TextColor;
        controlsEditor.BackColor = Field;
        controlsEditor.BorderStyle = BorderStyle.FixedSingle;
        controlsEditor.Width = 650;
        controlsEditor.Height = 440;
        controlsEditor.Margin = new Padding(0, 0, 0, 10);
        controlsEditor.Visible = false;
        controlsEditor.TextChanged += (_, _) =>
        {
            if (syncingControls) return;
            controlsEditorDirty = true;
            SyncQuickControls();
            ScheduleSave();
        };
        input.Content.Controls.Add(controlsEditor);
        expandControls.Click += (_, _) =>
        {
            var open = !controlsEditor.Visible;
            controlsHelp.Visible = open;
            classicPreset.Visible = open;
            modernPreset.Visible = open;
            controlsEditor.Visible = open;
            expandControls.Text = LauncherLocale.T(open ? "收起高级按键与手柄映射" : "展开高级按键与手柄映射");
        };
        AddSection("输入与延迟", input);

        var advanced = NewPage("实验画质");
        var advancedNote = Label("以下参数来自核心原有 F10“未验证”页。默认保持游戏原值；改动可能增加显存占用或引起画面问题。", 10.5f, color: Muted);
        advancedNote.Width = 650;
        advancedNote.Height = 62;
        advanced.Content.Controls.Add(advancedNote);
        AddGroup(advanced.Content, "高级画面参数");
        foreach (var option in TitleSettingCatalog.All.Where(option =>
            option.Experimental && !TitleSettingLocalization.Hidden.Contains(option.Key)))
            AddTitleChoice(advanced, option);
        AddSection("实验画质", advanced);

        var problems = NewPage("故障排查");
        var problemIntro = Label("模型缺失、闪退或帧生成无效时，先查看最近一次运行日志。这里仅摘录错误线索，不会自动改动游戏设置。", 10.5f, color: Muted);
        problemIntro.Width = 650;
        problemIntro.Height = 60;
        problems.Content.Controls.Add(problemIntro);
        diagnosticText.Multiline = true;
        diagnosticText.ReadOnly = true;
        diagnosticText.ScrollBars = ScrollBars.Both;
        diagnosticText.WordWrap = true;
        diagnosticText.Width = 650;
        diagnosticText.Height = 340;
        diagnosticText.BackColor = Card;
        diagnosticText.ForeColor = TextColor;
        diagnosticText.Font = new Font("Microsoft YaHei UI", 10.5f);
        diagnosticText.Margin = new Padding(0, 0, 0, 12);
        problems.Content.Controls.Add(diagnosticText);
        diagnosticText.Text = ReadDiagnosticText();
        AddToolButton(problems.Content, "刷新最近运行日志", async () =>
        {
            var clues = await Task.Run(ReadLatestLogClues);
            diagnosticText.Text = FormatDiagnosticText(clues);
            statusText.Text = LauncherLocale.English ? "Loaded clues from the latest run log." : "已读取最近运行日志中的错误线索。";
        });
        AddToolButton(problems.Content, "打开日志目录", () =>
        {
            var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FusionLarp", "logs");
            Directory.CreateDirectory(logs);
            Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true, ArgumentList = { logs } });
            return Task.CompletedTask;
        });
        AddToolButton(problems.Content, "打包诊断日志", async () => await RunCoreToolAsync("zip-logs"));
        AddToolButton(problems.Content, "校验启动器文件", VerifyPackageAsync);
        AddGroup(problems.Content, "NVIDIA 着色器堆");
        var shaderHeapNote = Label("日志提示默认 512 MiB 时，可检查当前值。2048 MiB 适合显存较充裕的 NVIDIA 显卡；8 GiB 显卡需留意显存压力。修改驱动配置需要管理员授权，重启游戏后生效。", 10f, color: Muted);
        shaderHeapNote.Width = 610;
        shaderHeapNote.Height = 75;
        problems.Content.Controls.Add(shaderHeapNote);
        var shaderHeapStatus = Label("尚未检查驱动设置。", 10.5f, color: Muted);
        shaderHeapStatus.Width = 610;
        shaderHeapStatus.Height = 42;
        problems.Content.Controls.Add(shaderHeapStatus);
        AddToolButton(problems.Content, "检查当前着色器堆", async () => shaderHeapStatus.Text = await ReadNvidiaShaderHeapAsync());
        AddToolButton(problems.Content, "设置为 2048 MiB（管理员）", async () =>
        {
            await SetNvidiaShaderHeapAsync(false);
            shaderHeapStatus.Text = await ReadNvidiaShaderHeapAsync();
        });
        AddSection("故障排查", problems);

        var tools = NewPage("工具");
        AddGroup(tools.Content, "附加功能");
        var trainer = new SoftPanel { Height = 94, Width = 610, Margin = new Padding(0, 0, 0, 10) };
        worldSmithEnabled.Text = LauncherLocale.T("启用 WorldSmith 修改器（游戏中按 F8）");
        worldSmithEnabled.ForeColor = TextColor;
        worldSmithEnabled.Font = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold);
        worldSmithEnabled.SetBounds(16, 8, 470, 32);
        trainer.Controls.Add(worldSmithEnabled);
        var trainerNote = Label("已内置到融合核心 · 仅单人游戏 · worldsmith by worldsmithh · 开启后游戏中按 F8。",
            10f, color: Muted).WithBounds(16, 44, 570, 34);
        trainerNote.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        trainer.Controls.Add(trainerNote);
        tools.Content.Controls.Add(trainer);
        worldSmithEnabled.CheckedChanged += (_, _) => PersistSettings();
        var diagnostics = new SoftPanel { Height = 86, Width = 610, Margin = new Padding(0, 0, 0, 10) };
        gpuCrashDiagnostics.Text = LauncherLocale.T("下次启动记录 GPU 崩溃详情（DRED）");
        gpuCrashDiagnostics.ForeColor = TextColor;
        gpuCrashDiagnostics.Font = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold);
        gpuCrashDiagnostics.SetBounds(16, 8, 500, 32);
        diagnostics.Controls.Add(gpuCrashDiagnostics);
        var diagnosticNote = Label("运行日志自动保存；DRED 适合排查设备移除，可能影响性能。", 10f, color: Muted)
            .WithBounds(16, 44, 570, 30);
        diagnosticNote.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        diagnostics.Controls.Add(diagnosticNote);
        tools.Content.Controls.Add(diagnostics);
        gpuCrashDiagnostics.CheckedChanged += (_, _) => PersistSettings();
        AddGroup(tools.Content, "迁移旧数据");
        cacheStatus.ForeColor = Muted;
        cacheStatus.Font = new Font("Microsoft YaHei UI", 10.5f);
        cacheStatus.Height = 68;
        cacheStatus.Width = 610;
        cacheStatus.Padding = new Padding(12, 5, 12, 5);
        cacheStatus.Margin = new Padding(0, 0, 0, 10);
        cacheStatus.BackColor = Card;
        tools.Content.Controls.Add(cacheStatus);
        AddToolButton(tools.Content, "手动检测缓存", () => DetectCacheAsync(automatic: false));
        AddToolButton(tools.Content, "导入旧 LARP 管线缓存…", ImportOldPipelinesAsync);
        AddToolButton(tools.Content, "恢复默认缓存", RestoreDefaultCacheAsync);
        AddToolButton(tools.Content, "备份并重建本机缓存", RebuildLocalCacheAsync);
        AddToolButton(tools.Content, "导入旧 LARP 游戏存档…", ImportOldSavesAsync);
        AddSection("工具与组件", tools);
        SelectSection(sections[0].Button, sections[0].Page);
    }

    private static (Panel Page, FlowLayoutPanel Content) NewPage(string name)
    {
        var page = new Panel { Name = name, BackColor = Background, ForeColor = TextColor };
        var content = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(2, 12, 4, 10)
        };
        page.Controls.Add(content);
        var hero = new HeroPanel { Dock = DockStyle.Top, Height = 112, Margin = Padding.Empty,
            Heading = LauncherLocale.T(name) };
        var subtitle = name switch
        {
            "首页" => "确认游戏目录，查看设备建议，然后开始游戏。",
            "画面与性能" => "从基础画面到帧生成，按自己的设备调整。",
            "输入与延迟" => "调整操作手感、响应速度和按键映射。",
            "实验画质" => "保留默认值，或逐项尝试尚未验证的画面参数。",
            "故障排查" => "从最近的运行日志中定位问题。",
            _ => "管理迁移、诊断和附加功能。"
        };
        hero.Subtitle = LauncherLocale.T(subtitle);
        page.Controls.Add(hero);
        content.Resize += (_, _) =>
        {
            foreach (Control control in content.Controls)
                control.Width = Math.Max(360, content.ClientSize.Width - 25);
        };
        return (page, content);
    }

    private void OpenGameLink(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex)
        {
            ShowError(LauncherLocale.English
                ? $"Could not open the download link: {ex.Message}"
                : $"无法打开下载链接：{ex.Message}");
        }
    }

    private static void AddGroup(FlowLayoutPanel page, string title)
    {
        var heading = Label(title, 12, true, Good);
        heading.Width = 610;
        heading.Height = 38;
        heading.Margin = new Padding(0, 9, 0, 2);
        heading.Padding = new Padding(4, 0, 0, 0);
        page.Controls.Add(heading);
    }

    private void AddTitleChoice((Panel Page, FlowLayoutPanel Content) page, TitleSetting option)
    {
        var localized = TitleSettingLocalization.For(option);
        AddChoice(page, option.Key, LauncherLocale.English ? option.Label : localized.Label,
            LauncherLocale.English ? option.About : localized.About,
            ["default", .. option.Choices], true);
    }

    private void AddControlChoice((Panel Page, FlowLayoutPanel Content) page, string key,
        string title, string description, string[] options)
    {
        var row = new SoftPanel { Height = 98, Width = 610, Margin = new Padding(0, 0, 0, 9) };
        var titleLabel = Label(title, 11.5f, true).WithBounds(16, 12, 250, 31);
        var help = Label(description, 10f, color: Muted).WithBounds(16, 47, 330, 43);
        row.Controls.Add(titleLabel);
        row.Controls.Add(help);
        var combo = new NoWheelComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Field,
            ForeColor = TextColor,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Microsoft YaHei UI", 11f)
        };
        StyleCombo(combo);
        combo.Items.AddRange(options.Select(value => new SettingChoice(value, DisplayControlValue(key, value))).ToArray());
        combo.SetBounds(345, 30, 240, 37);
        combo.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        combo.SelectedIndexChanged += (_, _) =>
        {
            if (!syncingControls && combo.SelectedItem is SettingChoice choice)
                controlsEditor.Text = UpsertIniValue(controlsEditor.Text, key, choice.Value);
        };
        row.Controls.Add(combo);
        row.Resize += (_, _) =>
        {
            combo.Left = row.ClientSize.Width - combo.Width - 16;
            titleLabel.Width = Math.Max(140, combo.Left - 32);
            help.Width = titleLabel.Width;
        };
        page.Content.Controls.Add(row);
        controlInputs[key] = combo;
    }

    private void AddKeyBinding((Panel Page, FlowLayoutPanel Content) page, string key,
        string title, string description)
    {
        var row = new SoftPanel { Height = 98, Width = 610, Margin = new Padding(0, 0, 0, 9) };
        var titleLabel = Label(title, 11.5f, true).WithBounds(16, 12, 310, 31);
        var help = Label(description, 10f, color: Muted).WithBounds(16, 47, 310, 43);
        row.Controls.Add(titleLabel);
        row.Controls.Add(help);
        var input = new TextBox
        {
            ReadOnly = true,
            ShortcutsEnabled = false,
            TextAlign = HorizontalAlignment.Center,
            BackColor = Field,
            ForeColor = TextColor,
            Font = new Font("Microsoft YaHei UI", 11f)
        };
        input.SetBounds(455, 31, 130, 36);
        new ToolTip().SetToolTip(input, LauncherLocale.T("点击后按下要设置的键"));
        input.KeyDown += (_, e) =>
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            var value = CapturedKey(e.KeyCode);
            if (value is not null) controlsEditor.Text = UpsertIniValue(controlsEditor.Text, key, value);
        };
        var reset = Button("恢复默认");
        reset.SetBounds(345, 30, 100, 38);
        reset.Visible = false;
        reset.Click += (_, _) => controlsEditor.Text = UpsertIniValue(controlsEditor.Text, key, DefaultKey(key));
        row.Controls.Add(reset);
        row.Controls.Add(input);
        row.Resize += (_, _) =>
        {
            input.Left = row.ClientSize.Width - input.Width - 16;
            reset.Left = input.Left - reset.Width - 10;
            titleLabel.Width = Math.Max(120, reset.Left - 32);
            help.Width = titleLabel.Width;
        };
        page.Content.Controls.Add(row);
        keyInputs[key] = input;
        keyResets[key] = reset;
    }

    private string DefaultKey(string key)
    {
        if (ReadIniValue(controlsEditor.Text, "profile")?.Equals("classic", StringComparison.OrdinalIgnoreCase) == true &&
            classicPresetText is not null && ReadIniValue(classicPresetText, key) is { } classic)
            return classic;
        return key switch
        {
            "move_up" => "W", "move_down" => "S", "move_left" => "A", "move_right" => "D",
            "sprint" => "Shift", "jump" or "handbrake" => "Space", "reload" => "R",
            "enter_vehicle" => "F", "interact" => "E", "weapon_wheel" => "Tab",
            "cover" => "Q", "crouch" => "Ctrl", "look_behind" => "C",
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, null)
        };
    }

    private bool IsChangedKey(string key, string value) =>
        !value.Equals(DefaultKey(key), StringComparison.OrdinalIgnoreCase);

    private static string? CapturedKey(Keys key)
    {
        if (key >= Keys.A && key <= Keys.Z) return key.ToString();
        if (key >= Keys.D0 && key <= Keys.D9) return ((int)(key - Keys.D0)).ToString();
        if (key >= Keys.NumPad0 && key <= Keys.NumPad9) return "Num" + (int)(key - Keys.NumPad0);
        if (key >= Keys.F1 && key <= Keys.F12) return key.ToString();
        return key switch
        {
            Keys.Space => "Space", Keys.Tab => "Tab", Keys.Enter => "Enter", Keys.Escape => "Esc",
            Keys.Back => "Backspace", Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey => "Shift",
            Keys.ControlKey or Keys.LControlKey or Keys.RControlKey => "Ctrl",
            Keys.Menu or Keys.LMenu or Keys.RMenu => "Alt", Keys.CapsLock => "CapsLock",
            Keys.Up => "Up", Keys.Down => "Down", Keys.Left => "Left", Keys.Right => "Right",
            Keys.Insert => "Insert", Keys.Delete => "Delete", Keys.Home => "Home", Keys.End => "End",
            Keys.PageUp => "PageUp", Keys.PageDown => "PageDown",
            Keys.Multiply => "NumMultiply", Keys.Add => "NumAdd", Keys.Subtract => "NumSubtract",
            Keys.Decimal => "NumDecimal", Keys.Divide => "NumDivide",
            Keys.OemMinus => "Minus", Keys.Oemplus => "Equals", Keys.Oemcomma => "Comma",
            Keys.OemPeriod => "Period", Keys.OemQuestion => "Slash", Keys.OemSemicolon => "Semicolon",
            Keys.OemOpenBrackets => "LBracket", Keys.Oem6 => "RBracket", Keys.Oem5 => "Backslash",
            Keys.Oemtilde => "Grave", Keys.Oem7 => "Quote",
            _ => null
        };
    }

    private static string DisplayControlValue(string key, string value) => LauncherLocale.T((key, value) switch
    {
        ("vehicle_auto_center", "auto") => "延迟回正",
        ("vehicle_auto_center", "1") => "正常回正",
        ("vehicle_auto_center", "0") => "不自动回正",
        (_, "1") => "开启",
        (_, "0") => "关闭",
        ("sensitivity", _) => LauncherLocale.English ? $"{value}×" : $"{value} 倍",
        _ => value
    });

    private static void StyleCombo(ComboBox combo)
    {
        combo.DrawMode = DrawMode.OwnerDrawFixed;
        combo.ItemHeight = 29;
        combo.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            var selected = (e.State & DrawItemState.Selected) != 0;
            using var brush = new SolidBrush(selected ? Accent : Field);
            e.Graphics.FillRectangle(brush, e.Bounds);
            TextRenderer.DrawText(e.Graphics, combo.Items[e.Index]?.ToString() ?? "", combo.Font,
                e.Bounds, TextColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        };
    }

    private sealed class NoWheelComboBox : ComboBox
    {
        internal bool IgnoresWheel()
        {
            var selected = SelectedIndex;
            var message = Message.Create(Handle, 0x020A, (IntPtr)(120 << 16), IntPtr.Zero);
            WndProc(ref message);
            return SelectedIndex == selected;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x020A) return; // WM_MOUSEWHEEL
            base.WndProc(ref m);
        }
    }

    private static string? ReadIniValue(string text, string key)
    {
        string? value = null;
        foreach (var line in text.Split('\n'))
        {
            var plain = line.Split([';', '#'], 2)[0].Trim();
            var pair = plain.Split('=', 2);
            if (pair.Length == 2 && pair[0].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                value = pair[1].Trim();
        }
        return value;
    }

    private static string UpsertIniValue(string text, string key, string value)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        var at = lines.FindLastIndex(line =>
            line.Split('=', 2) is { Length: 2 } pair &&
            pair[0].Trim().Equals(key, StringComparison.OrdinalIgnoreCase));
        if (at < 0) lines.Add($"{key} = {value}");
        else
        {
            var comment = lines[at].IndexOfAny([';', '#']);
            lines[at] = $"{key} = {value}" + (comment >= 0 ? " " + lines[at][comment..] : "");
        }
        return string.Join("\n", lines);
    }

    private void SyncQuickControls()
    {
        syncingControls = true;
        try
        {
            foreach (var (key, combo) in controlInputs)
            {
                var value = ReadIniValue(controlsEditor.Text, key);
                if (key == "vehicle_auto_center")
                    value = value switch { "on" => "1", "off" => "0", _ => value };
                var fallback = key switch
                {
                    "sensitivity" => "1.0", "vehicle_auto_center" or "keyboard_driving" => "1",
                    _ => "0"
                };
                if (value is not null && !combo.Items.Cast<SettingChoice>().Any(item => item.Value == value))
                    combo.Items.Add(new SettingChoice(value, value));
                combo.SelectedItem = combo.Items.Cast<SettingChoice>().FirstOrDefault(item => item.Value == value)
                    ?? combo.Items.Cast<SettingChoice>().First(item => item.Value == fallback);
            }
            foreach (var (key, input) in keyInputs)
            {
                var value = ReadIniValue(controlsEditor.Text, key) ?? DefaultKey(key);
                input.Text = value;
                keyResets[key].Visible = IsChangedKey(key, value);
            }
        }
        finally { syncingControls = false; }
    }

    private void AddChoice((Panel Page, FlowLayoutPanel Content) page, string key,
        string title, string description, string[] options, bool titleOption = false)
    {
        var row = new SoftPanel { Height = 98, Width = 610, Margin = new Padding(0, 0, 0, 9), Tag = titleOption ? key : null };
        var label = Label(title, 11.5f, true);
        label.SetBounds(16, 12, 220, 31);
        row.Controls.Add(label);
        var help = Label(description, 10f, color: Muted);
        help.SetBounds(16, 47, 330, 43);
        new ToolTip().SetToolTip(help, LauncherLocale.T(description));
        row.Controls.Add(help);
        var combo = new NoWheelComboBox
        {
            Name = key,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Field,
            ForeColor = TextColor,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Microsoft YaHei UI", 11f),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        StyleCombo(combo);
        combo.Items.AddRange(options.Select(value => new SettingChoice(value, DisplayValue(key, value))).ToArray());
        combo.SelectedIndexChanged += (_, _) =>
        {
            if (titleOption) titleTouched.Add(key);
            UpdateChoiceAvailability();
            UpdateRenderPreview();
            PersistSettings();
        };
        combo.SetBounds(345, 30, 240, 37);
        row.Resize += (_, _) =>
        {
            combo.Left = row.ClientSize.Width - combo.Width - 16;
            label.Width = Math.Max(100, combo.Left - 32);
            help.Width = label.Width;
        };
        row.Controls.Add(combo);
        page.Content.Controls.Add(row);
        if (titleOption) titleInputs[key] = combo;
        else inputs[key] = combo;
    }

    private void UpdateChoiceAvailability()
    {
        if (inputs.TryGetValue(nameof(LauncherSettings.Upscaler), out var upscaler) &&
            inputs.TryGetValue(nameof(LauncherSettings.UpscalerScale), out var scale))
        {
            var value = (upscaler.SelectedItem as SettingChoice)?.Value;
            scale.Enabled = value is not (null or "auto" or "off");
        }
        if (inputs.TryGetValue(nameof(LauncherSettings.FrameGeneration), out var generation) &&
            inputs.TryGetValue(nameof(LauncherSettings.Generator), out var generator))
        {
            var selectedGenerator = (generator.SelectedItem as SettingChoice)?.Value ?? "auto";
            var allowed = FrameGenerationChoices.For(selectedGenerator);
            var currentOptions = generation.Items.Cast<SettingChoice>().Select(item => item.Value);
            if (!updatingGenerationChoices && !currentOptions.SequenceEqual(allowed))
            {
                updatingGenerationChoices = true;
                try
                {
                    var selected = (generation.SelectedItem as SettingChoice)?.Value;
                    generation.Items.Clear();
                    generation.Items.AddRange(allowed.Select(value => new SettingChoice(value, DisplayValue(nameof(LauncherSettings.FrameGeneration), value))).ToArray());
                    SelectChoice(generation, allowed.Contains(selected, StringComparer.Ordinal) ? selected : "off");
                }
                finally { updatingGenerationChoices = false; }
            }
            var value = (generation.SelectedItem as SettingChoice)?.Value;
            if (inputs.TryGetValue(nameof(LauncherSettings.MvfgGhost), out var ghost))
                ghost.Enabled = value is not (null or "off") && selectedGenerator == "mvfg";
            if (inputs.TryGetValue(nameof(LauncherSettings.DlssBackend), out var backend))
            {
                if (selectedGenerator != "dlss" && (backend.SelectedItem as SettingChoice)?.Value == "streamline")
                    SelectChoice(backend, "ngx");
                backend.Enabled = value is not (null or "off") && selectedGenerator == "dlss";
                if (backend.Enabled && (backend.SelectedItem as SettingChoice)?.Value == "streamline" &&
                    inputs.TryGetValue(nameof(LauncherSettings.Reflex), out var reflex) &&
                    (reflex.SelectedItem as SettingChoice)?.Value == "off")
                    SelectChoice(reflex, "on");
            }
        }
        if (inputs.TryGetValue(nameof(LauncherSettings.Upscaler), out var method))
        {
            var external = (method.SelectedItem as SettingChoice)?.Value is "dlss" or "fsr" or "dittosr";
            foreach (var key in new[] { "scaling_mode", "taa" })
                if (titleInputs.TryGetValue(key, out var dependent)) dependent.Enabled = !external;
        }
        if (titleInputs.TryGetValue("motion_blur", out var blur))
        {
            var enabled = (blur.SelectedItem as SettingChoice)?.Value != "off";
            foreach (var key in new[] { "motion_blur_limit", "motion_blur_scale" })
                if (titleInputs.TryGetValue(key, out var dependent)) dependent.Enabled = enabled;
        }
    }

    private void UpdateRenderPreview()
    {
        if (!inputs.TryGetValue(nameof(LauncherSettings.Resolution), out var resolution) ||
            !inputs.TryGetValue(nameof(LauncherSettings.Upscaler), out var upscaler) ||
            !inputs.TryGetValue(nameof(LauncherSettings.UpscalerScale), out var scale)) return;
        var output = (resolution.SelectedItem as SettingChoice)?.Value;
        var method = (upscaler.SelectedItem as SettingChoice)?.Value;
        var mode = (scale.SelectedItem as SettingChoice)?.Value;
        if (output is null || method is null || mode is null) return;
        var internalSize = RenderBudget.InternalSize(output, method, mode);
        var note = internalSize is { } size
            ? LauncherLocale.English
                ? $"Estimated render {size.Width} × {size.Height} → output {output}\nPress F9 for native frame time, GPU load and VRAM use."
                : $"预计内部渲染 {size.Width} × {size.Height} → 输出 {output}\n按 F9 查看原生帧时间、显卡忙碌度和显存占用，再比较画质。"
            : LauncherLocale.English
                ? "Automatic output or upscaler: the game chooses the render size.\nPress F9 for native frame time, GPU load and VRAM use."
                : "输出或超分为自动模式；内部渲染尺寸由游戏决定。\n按 F9 查看原生帧时间、显卡忙碌度和显存占用。";
        var generation = (inputs.GetValueOrDefault(nameof(LauncherSettings.FrameGeneration))?.SelectedItem as SettingChoice)?.Value;
        var generator = (inputs.GetValueOrDefault(nameof(LauncherSettings.Generator))?.SelectedItem as SettingChoice)?.Value;
        var selectedAdapter = (inputs.GetValueOrDefault(nameof(LauncherSettings.Adapter))?.SelectedItem as SettingChoice)?.Value;
        var gpuName = selectedAdapter is not (null or "auto") ? selectedAdapter : hardware?.BestGpu?.Name ?? "";
        var unsupportedDlssFg = UnsupportedDlssFg(gpuName, generation, generator);
        renderPreview.Text = note + "\n" + (unsupportedDlssFg
            ? LauncherLocale.English
                ? "RTX 20/30 cannot use DLSS Frame Generation; choose FSR or MVFG."
                : "RTX 20/30 不支持 DLSS 帧生成；可尝试 FSR 或 MVFG。"
            : generation is null or "off"
                ? LauncherLocale.English ? "Frame generation is currently off." : "当前帧生成处于关闭状态。"
                : LauncherLocale.English ? "Frame generation requested; verify the result in game." : "已请求帧生成；实际效果请在游戏内验证。");
    }

    private sealed record SettingChoice(string Value, string Display)
    {
        public override string ToString() => Display;
    }

    private static string DisplayValue(string key, string value) => LauncherLocale.T((key, value) switch
    {
        (_, "default") => "保持游戏原值",
        (_, "low") => "低",
        (_, "medium") => "中",
        (_, "high") => "高",
        (_, "ultra") => "极高",
        ("language", "en") => "英语",
        ("language", "de") => "德语",
        ("language", "fr") => "法语",
        ("language", "pl") => "波兰语",
        ("language", "tr") => "土耳其语",
        ("language", "zh-CN") => "简体中文",
        ("language", "zh-TW") => "繁体中文",
        ("language", "es") => "西班牙语",
        ("language", "pt-BR") => "巴西葡萄牙语",
        ("language", "ru") => "俄语",
        ("language", "it") => "意大利语",
        ("hud_placement", "centered") => "居中",
        ("hud_placement", "screen edges") => "屏幕边缘",
        (nameof(LauncherSettings.PromptStyle), "auto") => "跟随输入方式",
        (_, "auto") => "自动选择",
        (_, "off") => "关闭",
        (_, "on") => "开启",
        (nameof(LauncherSettings.Console), "series-s") => "Series S · 平衡",
        (nameof(LauncherSettings.Console), "series-x") => "Series X · 高画质",
        (nameof(LauncherSettings.TextureDetail), "full") => "完整纹理",
        (nameof(LauncherSettings.TextureDetail), "1 level down") => "降低一级",
        (nameof(LauncherSettings.TextureDetail), "2 levels down") => "降低两级",
        (nameof(LauncherSettings.StreamBudget), var mb) => $"{mb} MiB",
        (nameof(LauncherSettings.UpscalerScale), "native") => "原生分辨率",
        (nameof(LauncherSettings.UpscalerScale), "ultra quality") => "极高画质",
        (nameof(LauncherSettings.UpscalerScale), "quality") => "画质优先",
        (nameof(LauncherSettings.UpscalerScale), "balanced") => "平衡",
        (nameof(LauncherSettings.UpscalerScale), "performance") => "性能优先",
        (nameof(LauncherSettings.UpscalerScale), "ultra performance") => "极致性能",
        (nameof(LauncherSettings.Controls), "mnk") => "键盘与鼠标",
        (nameof(LauncherSettings.Controls), "pad") => "手柄",
        (nameof(LauncherSettings.PromptStyle), "xbox") => "Xbox 手柄图标",
        (nameof(LauncherSettings.PromptStyle), "playstation") => "PlayStation 手柄图标",
        (nameof(LauncherSettings.PromptStyle), "keys") => "键盘图标",
        (nameof(LauncherSettings.Reflex), "boost") => "开启 + Boost",
        (nameof(LauncherSettings.MvfgGhost), "0") => "默认（不调整）",
        (nameof(LauncherSettings.Generator), "ditto") => "DittoSR",
        (nameof(LauncherSettings.DlssBackend), "ngx") => LauncherLocale.English ? "Built-in NGX" : "内置 NGX",
        (nameof(LauncherSettings.DlssBackend), "streamline") => "NVIDIA Streamline",
        (nameof(LauncherSettings.Upscaler), "dittosr") => "DittoSR",
        (nameof(LauncherSettings.FrameGeneration), var x) when x.StartsWith("xess-", StringComparison.Ordinal)
            => $"XeSS {x[5..]}",
        (nameof(LauncherSettings.FrameGeneration), var x) => LauncherLocale.English ? $"{x} frame generation" : $"{x} 帧生成",
        (nameof(LauncherSettings.FrameRate), var x) => $"{x} FPS",
        _ => value.ToUpperInvariant()
    });

    private Button AddToolButton(FlowLayoutPanel page, string title, Func<Task> action)
    {
        var button = Button(title);
        button.Width = 500;
        button.Margin = new Padding(0, 0, 0, 14);
        button.Click += async (_, _) =>
        {
            button.Enabled = false;
            try { await action(); }
            catch (Exception ex) { ShowError(ex.Message); }
            finally { button.Enabled = true; }
        };
        page.Controls.Add(button);
        return button;
    }

    private static string ReadLatestLogClues()
    {
        var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FusionLarp", "logs");
        var empty = LauncherLocale.English ? "No run logs yet. Launch the game once, then refresh." : "还没有运行日志。先启动一次游戏，再回来刷新。";
        if (!Directory.Exists(logs)) return empty;
        var latest = Directory.EnumerateFiles(logs, "run-*.log")
            .Select(path => new FileInfo(path))
            .OrderByDescending(file => file.LastWriteTimeUtc).FirstOrDefault();
        if (latest is null) return empty;
        var lines = new Queue<string>(16);
        var rtx30 = false;
        var dlssFgUnavailable = false;
        var frameGenerationOff = false;
        var optionalSdlMissing = false;
        var shaderHeapDefault = false;
        var mvfgActive = false;
        var memoryExhausted = false;
        var lowCommit = false;
        var ignoredStreamBudget = false;
        var streamRefusals = false;
        var driverUpdaterFailed = false;
        var streamlineFgStarted = false;
        var seriesS = false;
        var recentGameplayFps = new Queue<double>(5);
        foreach (var raw in File.ReadLines(latest.FullName))
        {
            var line = System.Text.RegularExpressions.Regex.Replace(raw, "\\x1B\\[[0-9;]*[A-Za-z]", "");
            var fpsMatch = System.Text.RegularExpressions.Regex.Match(line,
                @"larp_gpu::host: (\d+(?:\.\d+)?) fps,.*?(\d+) draws/frame");
            if (fpsMatch.Success && int.Parse(fpsMatch.Groups[2].Value) > 1000 &&
                double.TryParse(fpsMatch.Groups[1].Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var fps))
            {
                if (recentGameplayFps.Count == 5) recentGameplayFps.Dequeue();
                recentGameplayFps.Enqueue(fps);
            }
            if (line.Contains("the budget asked for (--stream-budget) is not below the title's", StringComparison.OrdinalIgnoreCase))
                ignoredStreamBudget = true;
            if (System.Text.RegularExpressions.Regex.IsMatch(line,
                @"streamed memory:\s*[1-9]\d*\s+refusals of", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                streamRefusals = true;
            if (RunExitDiagnostics.IsDriverUpdaterFailure(line)) driverUpdaterFailed = true;
            if (line.Contains("Streamline: DLSS Frame Generation switched on=true", StringComparison.OrdinalIgnoreCase) &&
                line.Contains("result=\"ok\"", StringComparison.OrdinalIgnoreCase)) streamlineFgStarted = true;
            if (line.StartsWith("console", StringComparison.OrdinalIgnoreCase) &&
                line.Contains("Xbox Series S", StringComparison.OrdinalIgnoreCase)) seriesS = true;
            if (line.Contains("selected adapter", StringComparison.OrdinalIgnoreCase) &&
                System.Text.RegularExpressions.Regex.IsMatch(line, @"\bRTX\s*30\d{2}\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                rtx30 = true;
            if (line.Contains("frame generation by DLSS not there", StringComparison.OrdinalIgnoreCase)) dlssFgUnavailable = true;
            if (line.Contains("frame generation off at the start", StringComparison.OrdinalIgnoreCase)) frameGenerationOff = true;
            if (line.Contains("SDL3.dll not loaded", StringComparison.OrdinalIgnoreCase)) optionalSdlMissing = true;
            if (line.Contains("着色器堆仍为默认 512 MiB", StringComparison.OrdinalIgnoreCase)) shaderHeapDefault = true;
            if (line.Contains("MVFG frame generation: on", StringComparison.OrdinalIgnoreCase)) mvfgActive = true;
            if (line.Contains("LLVM ERROR: out of memory", StringComparison.OrdinalIgnoreCase) ||
                (line.Contains("host mesh pipeline: refused", StringComparison.OrdinalIgnoreCase) &&
                 line.Contains("0x8007000E", StringComparison.OrdinalIgnoreCase))) memoryExhausted = true;
            if (line.Contains("Windows commit headroom fell below 4 GiB", StringComparison.OrdinalIgnoreCase)) lowCommit = true;
            if (!new[] { "error", "panic", "failed", "0x887a", "device removed", "not available", "frame generation" }
                .Any(term => line.Contains(term, StringComparison.OrdinalIgnoreCase))) continue;
            if (lines.Count == 16) lines.Dequeue();
            lines.Enqueue(line);
        }
        var hints = new List<string>();
        if (recentGameplayFps.Count >= 3 && recentGameplayFps.All(fps => fps < 30))
            hints.Add(LauncherLocale.English
                ? $"• Recent gameplay averaged about {recentGameplayFps.Average():F0} native FPS. Generated frames cannot make controls update faster. Turn frame generation off for a comparison, {(seriesS ? "try 936p or 720p" : "lower the console preset or resolution")}, and keep Reflex on. Re-enable at 2x only after native FPS improves."
                : $"• 最近游戏场景约 {recentGameplayFps.Average():F0} 原生 FPS。生成帧不能加快操作响应。请先关闭帧生成对照，{(seriesS ? "把输出分辨率降至 936p 或 720p" : "降低主机档位或分辨率")}，并保持 Reflex 开启；原生帧率提高后再尝试 2x。");
        if (ignoredStreamBudget)
            hints.Add(LauncherLocale.English
                ? "• The selected streaming budget exceeds the game's own limit, so this value was ignored. Choose Automatic or a lower value in Graphics & Performance."
                : "• 当前纹理流预算高于游戏自身上限，设置没有生效。请在“画面与性能”中改为“自动”或更低的数值。");
        if (streamRefusals)
            hints.Add(LauncherLocale.English
                ? "• Texture streaming requests were refused. Lower texture detail or the console preset; avoid raising the streaming budget beyond available VRAM."
                : "• 游戏曾拒绝加载部分流式资源。可降低纹理细节或主机档位；不要把纹理流预算设到超过可用显存。");
        if (driverUpdaterFailed && streamlineFgStarted)
            hints.Add(LauncherLocale.English
                ? "• The NVIDIA driver updater could not start, but Streamline later enabled DLSS frame generation. This updater error alone does not explain an exit or input lag."
                : "• NVIDIA 驱动更新器未能启动，但随后 Streamline 已开启 DLSS 帧生成。这条更新器报错本身不能解释退出或操作延迟。");
        if (memoryExhausted)
            hints.Add(LauncherLocale.English
                ? "• The driver ran out of system commit while compiling pipelines. Set the Windows page file to system managed, keep free disk space, close memory-heavy apps, and retry with the current cache. The 512 MiB shader-heap warning alone does not explain this failure."
                : "• 编译管线时系统提交内存不足。请把 Windows 分页文件设为系统管理，确保磁盘有空余空间，关闭占内存的程序，并保留当前缓存重试。仅凭 512 MiB 着色器堆提示不能解释这次故障。");
        else if (lowCommit)
            hints.Add(LauncherLocale.English
                ? "• Windows commit headroom fell below 4 GiB. Check the system-managed page file and close memory-heavy apps."
                : "• Windows 提交内存余量低于 4 GiB。请检查系统管理的分页文件并关闭占内存的程序。");
        if (rtx30 && dlssFgUnavailable)
            hints.Add(LauncherLocale.English
                ? "• RTX 30 supports DLSS upscaling, but not NVIDIA DLSS Frame Generation. Try FSR or MVFG for frame generation."
                : "• RTX 30 可用 DLSS 超分，但不支持 NVIDIA DLSS 帧生成；可尝试 FSR 或 MVFG。");
        if (frameGenerationOff)
            hints.Add(LauncherLocale.English ? "• Frame generation was off at game startup. Enable it on the Graphics page to test it."
                : "• 本次游戏启动时帧生成关闭；要测试它，请在“画面与性能”中开启。");
        if (optionalSdlMissing)
            hints.Add(LauncherLocale.English
                ? "• SDL3 is bundled but off by default. Enable SDL3 controller support under Input & Latency to use it."
                : "• SDL3 已随包提供，默认关闭。需要时在“输入与延迟”中开启 SDL3 手柄兼容。");
        if (shaderHeapDefault && !memoryExhausted)
            hints.Add(LauncherLocale.English
                ? "• NVIDIA shader heap is at the driver's 512 MiB default. Check its current value below; 2048 MiB can be set with administrator access. This warning alone does not establish the crash cause."
                : "• NVIDIA 着色器堆仍为默认 512 MiB。可在下方检查当前值并以管理员权限设置 2048 MiB；此提示本身不能确定闪退原因。");
        if (mvfgActive)
            hints.Add(LauncherLocale.English ? "• MVFG frame generation was active in this run."
                : "• 本次运行已启用 MVFG 帧生成。");
        var summary = hints.Count == 0 ? "" : string.Join("\r\n", hints) + "\r\n\r\n";
        return $"{(LauncherLocale.English ? "Log: " : "日志：")}{latest.Name}\r\n\r\n" + summary + (lines.Count == 0
            ? LauncherLocale.English ? "No common error keywords found. Bundle the logs for full context if the problem continues." : "未发现常见错误关键词。若问题仍存在，请使用“打包诊断日志”保留完整上下文。"
            : string.Join("\r\n", lines));
    }

    private void DetectHardware()
    {
        gpuCheckVersion++;
        gpuCompatibility = null;
        if (applyRecommendationButton is not null) applyRecommendationButton.Enabled = false;
        try
        {
            hardware = HardwareProbe.Read();
            var gpu = hardware.BestGpu;
            var gpuName = gpu?.Name ?? (LauncherLocale.English ? "GPU not detected" : "未检测到显卡");
            hardwareText.Text = LauncherLocale.English
                ? $"GPU  {gpuName}\nVRAM  {(gpu is null ? "Unknown" : $"{gpu.VramGiB:F1} GiB")}    RAM  {hardware.RamGiB:F1} GiB\n" +
                  $"CPU  {hardware.Cpu}\nThreads  {hardware.LogicalProcessors}    Display  {hardware.Display}\nOS  {hardware.Os}"
                : $"显卡  {gpuName}\n显存  {(gpu is null ? "未知" : $"{gpu.VramGiB:F1} GiB")}    内存  {hardware.RamGiB:F1} GiB\n" +
                  $"处理器  {hardware.Cpu}\n线程  {hardware.LogicalProcessors}    屏幕  {hardware.Display}\n系统  {hardware.Os}";
            var sdk = SdkFiles.Detect(root);
            recommendation = Recommender.For(hardware, sdk);
            var recommendedLines = FormatRecommendation(recommendation.Settings);
            recommendationText.Text = string.Join("\n", recommendedLines.Take(7));
            recommendationDetail.Text = string.Join("\n", recommendedLines.Skip(7));
            var choices = new[] { "auto" }.Concat(hardware.Gpus.Select(g => g.Name)).Distinct().ToArray();
            var adapter = inputs[nameof(LauncherSettings.Adapter)];
            var selected = (adapter.SelectedItem as SettingChoice)?.Value ?? settings.Adapter;
            var wasSyncing = syncingSettings;
            syncingSettings = true;
            try
            {
                adapter.Items.Clear();
                adapter.Items.AddRange(choices.Select(value => new SettingChoice(value, DisplayValue(nameof(LauncherSettings.Adapter), value))).ToArray());
                SelectChoice(adapter, choices.Contains(selected) ? selected : "auto");
            }
            finally { syncingSettings = wasSyncing; }
            UpdateRenderPreview();
            statusText.Text = LauncherLocale.English ? "Hardware detected; checking game GPU capabilities…" : "已检测硬件，正在核对游戏所需的显卡能力…";
            if (Visible) _ = CheckGpuAsync();
        }
        catch (Exception ex)
        {
            hardware = null;
            recommendation = null;
            hardwareText.Text = (LauncherLocale.English ? "Hardware detection failed: " : "硬件检测失败：") + ex.Message;
            recommendationText.Text = LauncherLocale.English ? "Could not recommend settings. Configure them manually." : "无法生成硬件推荐，可手动配置。";
            recommendationDetail.Text = "";
        }
    }

    private async Task CheckGpuAsync()
    {
        if (recommendation is null) return;
        var version = gpuCheckVersion;
        try
        {
            var result = await GpuCompatibility.ProbeAsync(root, recommendation.Settings.Adapter);
            if (IsDisposed || version != gpuCheckVersion) return;
            gpuCompatibility = result;
            if (result.WouldExit78)
            {
                recommendationText.Text = LauncherLocale.English
                    ? "No playable recommendation for this GPU."
                    : "此显卡无法生成可运行的推荐配置。";
                recommendationDetail.Text = result.Describe();
                statusText.Text = LauncherLocale.English
                    ? "GPU requirements not met; see Recommended settings for details."
                    : "显卡不满足运行要求；详情见“推荐设置”。";
                applyRecommendationButton!.Enabled = false;
            }
            else
            {
                applyRecommendationButton!.Enabled = true;
                statusText.Text = result.FullySupported
                    ? LauncherLocale.English ? "GPU capabilities verified; the recommendation is ready."
                        : "显卡能力检查通过，可应用推荐设置。"
                    : result.Describe();
            }
        }
        catch (Exception ex)
        {
            if (IsDisposed || version != gpuCheckVersion) return;
            recommendationText.Text = LauncherLocale.English
                ? "GPU preflight failed; no recommendation is available."
                : "显卡能力检查失败，暂不提供推荐配置。";
            recommendationDetail.Text = LauncherLocale.Error(ex.Message);
            statusText.Text = LauncherLocale.Error(ex.Message);
        }
    }

    private static string[] FormatRecommendation(LauncherSettings s) => LauncherLocale.English ?
    [
        $"Console profile: {DisplayValue(nameof(LauncherSettings.Console), s.Console)}",
        $"Output resolution: {s.Resolution}",
        $"Native FPS cap: {s.FrameRate} FPS",
        $"Textures: {DisplayValue(nameof(LauncherSettings.TextureDetail), s.TextureDetail)}",
        $"Streaming budget: {(s.StreamBudget == "auto" ? "Automatic" : s.StreamBudget + " MiB")}",
        $"Upscaler: {DisplayValue(nameof(LauncherSettings.Upscaler), s.Upscaler)}",
        $"Upscaling quality: {DisplayValue(nameof(LauncherSettings.UpscalerScale), s.UpscalerScale)}",
        $"Frame generation: {DisplayValue(nameof(LauncherSettings.Generator), s.Generator)} · {DisplayValue(nameof(LauncherSettings.FrameGeneration), s.FrameGeneration)}",
        $"DLSS generation backend: {DisplayValue(nameof(LauncherSettings.DlssBackend), s.DlssBackend)}",
        $"Input: {DisplayValue(nameof(LauncherSettings.Controls), s.Controls)}",
        $"SDL3 controllers: {DisplayValue(nameof(LauncherSettings.SdlController), s.SdlController)}",
        $"NVIDIA Reflex: {DisplayValue(nameof(LauncherSettings.Reflex), s.Reflex)}",
        $"AMD Anti-Lag 2: {DisplayValue(nameof(LauncherSettings.AntiLag2), s.AntiLag2)}",
        $"GPU: {s.Adapter}",
        "Game graphics: defaults · Keys and tools: unchanged."
    ] : [
        $"主机档位：{DisplayValue(nameof(LauncherSettings.Console), s.Console)}",
        $"输出分辨率：{s.Resolution}",
        $"原生帧率上限：{s.FrameRate} FPS",
        $"纹理：{DisplayValue(nameof(LauncherSettings.TextureDetail), s.TextureDetail)}",
        $"纹理流预算：{(s.StreamBudget == "auto" ? "自动" : s.StreamBudget + " MiB")}",
        $"超分算法：{DisplayValue(nameof(LauncherSettings.Upscaler), s.Upscaler)}",
        $"超分质量：{DisplayValue(nameof(LauncherSettings.UpscalerScale), s.UpscalerScale)}",
        $"帧生成：{DisplayValue(nameof(LauncherSettings.Generator), s.Generator)} · {DisplayValue(nameof(LauncherSettings.FrameGeneration), s.FrameGeneration)}",
        $"DLSS 帧生成后端：{DisplayValue(nameof(LauncherSettings.DlssBackend), s.DlssBackend)}",
        $"输入方式：{DisplayValue(nameof(LauncherSettings.Controls), s.Controls)}",
        $"SDL3 手柄兼容：{DisplayValue(nameof(LauncherSettings.SdlController), s.SdlController)}",
        $"NVIDIA Reflex：{DisplayValue(nameof(LauncherSettings.Reflex), s.Reflex)}",
        $"AMD Anti-Lag 2：{DisplayValue(nameof(LauncherSettings.AntiLag2), s.AntiLag2)}",
        $"运行显卡：{s.Adapter}",
        "游戏画面：恢复默认；键位与工具：保持当前。"
    ];

    private void ApplyRecommendation()
    {
        if (recommendation is null) { ShowError(LauncherLocale.English ? "Detect hardware before applying the recommendation." : "硬件检测未完成，无法应用推荐设置。"); return; }
        if (gpuCompatibility is null) { ShowError(LauncherLocale.English ? "Wait for GPU preflight, then retry." : "请等待显卡能力检查完成后重试。"); return; }
        if (gpuCompatibility.WouldExit78) { ShowError(gpuCompatibility.Describe()); return; }
        var before = ReadSettings();
        var pendingControls = controlsEditorDirty ? controlsEditor.Text : null;
        var recommended = recommendation.Settings.Copy();
        recommended.GameDirectory = before.GameDirectory;
        recommended.UiLanguage = before.UiLanguage;
        recommended.TitleOptions = Recommender.RecommendedPictureOptions(
            before.TitleOptions.GetValueOrDefault("language") ?? LauncherLocale.GameLanguage);
        recommended.PipelineCacheDirectory = settings.PipelineCacheDirectory;
        recommended.WorldSmithEnabled = worldSmithEnabled.Checked;
        recommended.GpuCrashDiagnostics = gpuCrashDiagnostics.Checked;
        recommended.SkipIntro = skipIntro.Checked;
        recommended.PromptStyle = before.PromptStyle;
        ShowSettings(recommended);
        if (pendingControls is not null)
        {
            controlsEditor.Text = pendingControls;
            controlsEditorDirty = true;
        }
        PersistSettings();
        statusText.Text = LauncherLocale.English ? "Complete recommendation saved. Graphics defaults, budget, upscaling and frame generation are set for the next launch." : "完整推荐已保存：画面默认值、流预算、超分和帧生成将于下次启动生效。";
    }

    private void UpdateCacheStatus()
    {
        cacheStatus.Text = LauncherLocale.English
            ? "Pipeline cache: cache\\pipelines beside BigGoose.exe.\nSaves remain under LocalAppData."
            : "管线缓存：启动器旁的 cache\\pipelines。\n存档仍保存在 C 盘用户数据目录。";
    }

    private Task RestoreDefaultCacheAsync()
    {
        var current = ReadSettings();
        current.PipelineCacheDirectory = "";
        current.Save(settingsFile);
        settings = current;
        UpdateCacheStatus();
        statusText.Text = LauncherLocale.English ? "Default local cache restored for the next launch." : "已切回默认本机缓存，下次启动生效。";
        return Task.CompletedTask;
    }

    private async Task DetectCacheAsync(bool automatic)
    {
        if (cacheDiscoveryRunning) return;
        if (CacheDiscovery.HasPipelines(CacheManager.Root(root)))
        {
            statusText.Text = LauncherLocale.English ? "This BigGoose folder already has a pipeline cache." : "当前启动器目录已有管线缓存。";
            return;
        }
        if (automatic && File.Exists(CacheDiscovery.AttemptMarker(root))) return;
        cacheDiscoveryRunning = true;
        launchButton.Enabled = false;
        statusText.Text = LauncherLocale.English ? "Searching for previous pipeline caches…" : "正在搜索以前的管线缓存…";
        var completed = false;
        try
        {
            await Task.Yield();
            var previousPath = settings.PipelineCacheDirectory;
            var candidate = OperationProgressDialog.Run(this,
                LauncherLocale.English ? "Detecting pipeline caches" : "检测管线缓存",
                progress => Task.Run(() => CacheDiscovery.Find(root,
                    previousPipelinePath: previousPath, progress: progress)));
            if (IsDisposed) return;
            if (candidate is null)
                statusText.Text = LauncherLocale.English ? "No previous cache found; the game will create one here." : "未找到旧缓存；游戏会在当前启动器旁生成。";
            else if (candidate.Origin == CacheOrigin.BigGoose)
            {
                statusText.Text = LauncherLocale.English ? "Moving a previous BigGoose cache…" : "正在移动旧 BigGoose 缓存…";
                var moved = OperationProgressDialog.Run(this,
                    LauncherLocale.English ? "Moving BigGoose cache" : "迁移 BigGoose 缓存",
                    progress => Task.Run(() => CacheManager.MigrateLegacy(root,
                        progress: progress, legacyRoot: candidate.CacheRoot)));
                if (IsDisposed) return;
                statusText.Text = LauncherLocale.English
                    ? $"Moved {moved.Folders} BigGoose cache folders here ({moved.Bytes / (1L << 20):N0} MiB)."
                    : $"已将 {moved.Folders} 个 BigGoose 缓存目录移动过来（{moved.Bytes / (1L << 20):N0} MiB）。";
            }
            else
            {
                var prompt = LauncherLocale.English
                    ? $"Found an old LARP pipeline cache:\n{candidate.Pipelines}\n{candidate.Files:N0} files, {candidate.Bytes / (1L << 20):N0} MiB. Copy it to {Path.Combine(CacheManager.Root(root), "pipelines")}? The old LARP cache will remain."
                    : $"找到旧 LARP 管线缓存：\n{candidate.Pipelines}\n{candidate.Files:N0} 个文件，{candidate.Bytes / (1L << 20):N0} MiB。要复制到 {Path.Combine(CacheManager.Root(root), "pipelines")} 吗？旧 LARP 缓存会保留。";
                if (MessageBox.Show(this, prompt, LauncherLocale.English ? "Copy old LARP cache?" : "确认复制旧 LARP 缓存",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    statusText.Text = LauncherLocale.English ? "Copying old LARP cache…" : "正在复制旧 LARP 缓存…";
                    var imported = OperationProgressDialog.Run(this,
                        LauncherLocale.English ? "Copying old LARP cache" : "复制旧 LARP 缓存",
                        progress => Task.Run(() => PipelineCacheImporter.Import(candidate.Pipelines,
                            CacheManager.Root(root), progress)));
                    if (IsDisposed) return;
                    statusText.Text = LauncherLocale.English
                        ? $"Copied {imported.Files:N0} old LARP pipeline files. Original kept."
                        : $"已复制 {imported.Files:N0} 个旧 LARP 管线文件，原缓存保留。";
                }
                else statusText.Text = LauncherLocale.English ? "Old LARP cache was not copied." : "已取消复制旧 LARP 缓存。";
            }
            var current = ReadSettings();
            current.PipelineCacheDirectory = "";
            current.Save(settingsFile);
            settings = current;
            UpdateCacheStatus();
            completed = true;
        }
        catch (Exception ex)
        {
            if (!IsDisposed) statusText.Text = (LauncherLocale.English ? "Cache detection failed: " : "缓存检测失败：") + LauncherLocale.Error(ex.Message);
        }
        finally
        {
            if (completed)
            {
                try { File.WriteAllText(CacheDiscovery.AttemptMarker(root), DateTime.UtcNow.ToString("O")); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            cacheDiscoveryRunning = false;
            if (!IsDisposed) UpdateGameHint();
        }
    }

    private async Task RebuildLocalCacheAsync()
    {
        var cacheRoot = CacheManager.Root(root);
        await Task.Yield();
        var local = OperationProgressDialog.Run(this,
            LauncherLocale.English ? "Checking local cache" : "检查本机缓存",
            _ => Task.Run(() =>
            {
                var pipelines = CacheManager.Measure(Path.Combine(cacheRoot, "pipelines"));
                var shaders = CacheManager.Measure(Path.Combine(cacheRoot, "shaders"));
                return (Files: pipelines.Files + shaders.Files, Bytes: pipelines.Bytes + shaders.Bytes);
            }));
        if (local.Files == 0)
        {
            await RestoreDefaultCacheAsync();
            statusText.Text = LauncherLocale.English ? "Default cache restored; there are no local cache files to rebuild."
                : "已切回默认缓存；当前没有需要重建的本机缓存文件。";
            return;
        }
        var prompt = LauncherLocale.English
            ? $"Back up and rebuild {local.Files:N0} cache files ({local.Bytes / (1L << 20):N0} MiB)? This includes imported pipelines. The next launch may recompile shaders and pipelines."
            : $"备份并重建 {local.Files:N0} 个缓存文件（{local.Bytes / (1L << 20):N0} MiB）？这也包括已导入的管线。下次启动可能重新编译着色器和管线。";
        if (MessageBox.Show(this, prompt, LauncherLocale.English ? "Rebuild local cache" : "重建本机缓存",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        var backupRoot = Path.Combine(root, "cache-backups");
        var backup = OperationProgressDialog.Run(this,
            LauncherLocale.English ? "Backing up local cache" : "备份本机缓存",
            progress => Task.Run(() => CacheManager.BackupLocal(cacheRoot, backupRoot, progress: progress)));
        await RestoreDefaultCacheAsync();
        statusText.Text = LauncherLocale.English ? $"Local cache backed up to {backup}. The next launch rebuilds it."
            : $"本机缓存已备份到 {backup}；下次启动会重建。";
    }

    private async Task ImportDlssAsync()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择已有 DLSS 组件的根目录或 bin\\x64 文件夹"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        statusText.Text = "正在校验并复制 DLSS 组件…";
        var result = await Task.Run(() => DlssImporter.Import(dialog.SelectedPath, root));
        DetectHardware();
        statusText.Text = "DLSS 已导入到启动器 bin\\dlss，可随整个启动器文件夹移动。";
        MessageBox.Show(this,
            "DLSS 超分模型已导入。RTX 3060 Ti 可以先选择“DLSS 超分 + MVFG 2x”测试。" +
            (result.FrameGenerationDll ? "\n同时导入了 DLSS FG DLL，但 NVIDIA 官方帧生成需要 RTX 40/50 系列显卡。" : "") +
            "\n之前出现过设备移除闪退，请先确认普通游戏稳定，再逐级测试插帧。",
            "组件已导入", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task ImportFsrAsync()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择旧 LARP 启动目录、FSR SDK 根目录或三个 AMD DLL 所在文件夹"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        statusText.Text = "正在校验并复制 FSR 组件…";
        var result = await Task.Run(() => GraphicsComponentImporter.ImportFsr(dialog.SelectedPath, root));
        DetectHardware();
        statusText.Text = $"FSR 三个 DLL 已导入 {result.Directory}。";
        MessageBox.Show(this, "FSR 超分与帧生成 DLL 已导入。文件存在不代表当前显卡能运行所有版本；先关闭帧生成测试超分，再从 2x 测试。",
            "FSR 已导入", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task ImportXessAsync()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择 Intel XeSS SDK 根目录或含两个 XeSS DLL 与 LICENSE.txt 的文件夹"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        statusText.Text = "正在校验并复制 XeSS 组件…";
        var result = await Task.Run(() => GraphicsComponentImporter.ImportXess(dialog.SelectedPath, root));
        DetectHardware();
        statusText.Text = $"XeSS 帧生成 DLL 已导入 {result.Directory}。";
        MessageBox.Show(this, "XeSS FG 与 XeLL 已导入。XeSS 在这里是帧生成器，仍须选择 DLSS 或 FSR 等超分；是否生效需按运行日志和实机画面判断。",
            "XeSS 已导入", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task ImportOldPipelinesAsync()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = LauncherLocale.English ? "Select an old LARP cache, pipelines, or launcher folder" : "选择旧 LARP 的 cache、pipelines 或启动器文件夹"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        statusText.Text = LauncherLocale.English ? "Checking old pipeline cache…" : "正在检查旧管线缓存…";
        await Task.Yield();
        var result = OperationProgressDialog.Run(this,
            LauncherLocale.English ? "Importing old LARP cache" : "导入旧 LARP 管线缓存",
            progress => Task.Run(() => PipelineCacheImporter.Import(dialog.SelectedPath,
                CacheManager.Root(root), progress)));
        var current = ReadSettings();
        current.PipelineCacheDirectory = "";
        current.Save(settingsFile);
        settings = current;
        UpdateCacheStatus();
        statusText.Text = result.WindowsBlobScopes == 0
            ? LauncherLocale.English ? "Pipeline list imported, but the old cache has no Windows blobs; pipelines will compile again." : "已导入管线清单，但旧缓存没有 Windows 编译 blob；管线仍需重新编译。"
            : result.MatchingDriverScope == false
                ? LauncherLocale.English ? $"Copied {result.Files} files; GPU or driver differs, so old blobs must be rebuilt." : $"已复制 {result.Files} 个文件；显卡或驱动身份不匹配，旧编译 blob 需要重建。"
                : LauncherLocale.English ? $"Imported {result.Files} files ({result.Bytes / (1L << 20)} MiB); using this cache next launch." : $"已导入 {result.Files} 个文件（{result.Bytes / (1L << 20)} MiB）；下次启动使用该缓存。";
    }

    private async Task ImportOldSavesAsync()
    {
        var game = gameDirectory.Text.Trim();
        if (!File.Exists(Path.Combine(game, "game_scarlett_master.exe")))
            throw new FileNotFoundException(LauncherLocale.English ? "Select the current game folder on Home before importing saves." : "请先在首页选择当前游戏目录，再导入存档。");
        using var dialog = new FolderBrowserDialog
        {
            Description = LauncherLocale.English ? "Select an old LARP data, title ID, saves, or launcher folder" : "选择旧 LARP 的 data、标题 ID、saves 或启动目录"
        };
        if (Directory.Exists(SaveImporter.DefaultOldData))
            dialog.SelectedPath = SaveImporter.DefaultOldData;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        statusText.Text = LauncherLocale.English ? "Checking old saves…" : "正在检查旧存档…";
        await Task.Yield();
        var plan = OperationProgressDialog.Run(this,
            LauncherLocale.English ? "Checking old saves" : "检查旧存档",
            _ => Task.Run(() => SaveImporter.Preview(dialog.SelectedPath, game)));
        var message = LauncherLocale.English
            ? $"Old saves: {plan.SourceTitle}\nDestination: {plan.TargetTitle}\nFiles: {plan.Files}, {plan.Bytes / (1L << 20)} MiB\n\n" +
              (plan.ReplacesExisting ? "Existing saves will be backed up before replacement. Settings are unchanged." : "No current saves found. Old saves and settings will be kept.") + "\n\nImport now?"
            : $"旧存档：{plan.SourceTitle}\n目标：{plan.TargetTitle}\n" +
            $"文件：{plan.Files} 个，{plan.Bytes / (1L << 20)} MiB\n\n" +
            (plan.ReplacesExisting
                ? "目标已有存档；导入时会先备份，再以旧存档替换。设置文件不会改变。"
                : "目标尚无对应存档；旧存档和当前设置文件都会保留。") +
            "\n\n确认导入？";
        if (MessageBox.Show(this, message, LauncherLocale.English ? "Import old game saves" : "确认导入旧游戏存档",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            statusText.Text = LauncherLocale.English ? "Save import cancelled." : "已取消存档导入。";
            return;
        }
        var result = OperationProgressDialog.Run(this,
            LauncherLocale.English ? "Importing old saves" : "导入旧存档",
            progress => Task.Run(() => SaveImporter.Import(dialog.SelectedPath, game, progress)));
        statusText.Text = result.BackupDirectory is null
            ? LauncherLocale.English ? $"Imported {result.Files} save files; old saves remain in place." : $"已导入 {result.Files} 个存档文件；旧存档保留在原位置。"
            : LauncherLocale.English ? $"Imported {result.Files} save files; existing saves backed up to {result.BackupDirectory}" : $"已导入 {result.Files} 个存档文件；原有存档已备份到 {result.BackupDirectory}";
    }

    private void ShowSettings(LauncherSettings source)
    {
        var wasSyncing = syncingSettings;
        syncingSettings = true;
        try
        {
        settings = source.Copy();
        SelectChoice(languageChoice, source.UiLanguage);
        gameDirectory.Text = source.GameDirectory;
        worldSmithEnabled.Checked = source.WorldSmithEnabled;
        gpuCrashDiagnostics.Checked = source.GpuCrashDiagnostics;
        skipIntro.Checked = source.SkipIntro;
        foreach (var (key, combo) in inputs)
        {
            var value = key == nameof(LauncherSettings.Generator) && source.FrameGeneration.StartsWith("xess-", StringComparison.Ordinal)
                ? "xess" : typeof(LauncherSettings).GetProperty(key)!.GetValue(source)?.ToString();
            SelectChoice(combo, value);
        }
        var existing = ConfigurationFiles.ReadOptions(source.GameDirectory);
        foreach (var (key, combo) in titleInputs)
            SelectChoice(combo, source.TitleOptions.GetValueOrDefault(key) ?? existing.GetValueOrDefault(key) ?? "default");
        titleTouched.Clear();
        var controlsPath = ConfigurationFiles.ControlsPath(source.GameDirectory);
        var fallback = Path.Combine(root, "controls.ini");
        var example = Path.Combine(root, "controls.example.ini");
        controlsEditor.Text = File.Exists(controlsPath) ? File.ReadAllText(controlsPath)
            : File.Exists(fallback) ? File.ReadAllText(fallback)
            : File.Exists(example) ? File.ReadAllText(example) : "profile = classic\n";
        SyncQuickControls();
        controlsEditorDirty = false;
        UpdateChoiceAvailability();
        UpdateRenderPreview();
        }
        finally { syncingSettings = wasSyncing; }
    }

    private void ChangeLanguage()
    {
        if (syncingSettings || languageChoice.SelectedItem is not SettingChoice choice) return;
        LauncherLocale.Use(choice.Value);
        if (PersistSettings()) Application.Restart();
    }

    private void ScheduleSave()
    {
        if (syncingSettings) return;
        saveDelay.Stop();
        saveDelay.Start();
    }

    private bool PersistSettings()
    {
        if (syncingSettings || IsDisposed) return false;
        saveDelay.Stop();
        try
        {
            SaveAllSettings(ReadSettings());
            statusText.Text = LauncherLocale.English ? "Settings saved automatically; changes apply on the next launch." : "设置已自动保存；下次启动游戏生效。";
            return true;
        }
        catch (Exception ex)
        {
            statusText.Text = (LauncherLocale.English ? "Auto-save failed: " : "自动保存失败：") + LauncherLocale.Error(ex.Message);
            return false;
        }
    }

    private LauncherSettings ReadSettings()
    {
        var current = settings.Copy();
        current.GameDirectory = gameDirectory.Text.Trim();
        current.UiLanguage = (languageChoice.SelectedItem as SettingChoice)?.Value ?? settings.UiLanguage;
        current.TitleOptions["language"] = LauncherLocale.GameLanguage;
        current.WorldSmithEnabled = worldSmithEnabled.Checked;
        current.GpuCrashDiagnostics = gpuCrashDiagnostics.Checked;
        current.SkipIntro = skipIntro.Checked;
        foreach (var (key, combo) in inputs)
            typeof(LauncherSettings).GetProperty(key)!.SetValue(current, (combo.SelectedItem as SettingChoice)?.Value);
        foreach (var (key, combo) in titleInputs)
            if (titleTouched.Contains(key) || current.TitleOptions.ContainsKey(key))
                current.TitleOptions[key] = (combo.SelectedItem as SettingChoice)?.Value ?? "default";
        return current;
    }

    private void SaveAllSettings(LauncherSettings current)
    {
        if (File.Exists(Path.Combine(current.GameDirectory, "game_scarlett_master.exe")))
        {
            ConfigurationFiles.SaveOptions(current);
            if (controlsEditorDirty)
            {
                ConfigurationFiles.SaveControls(current.GameDirectory, controlsEditor.Text);
                controlsEditorDirty = false;
            }
        }
        else if (controlsEditorDirty)
            throw new InvalidOperationException("请先选择有效的游戏目录，再保存按键配置。");
        current.Save(settingsFile);
        settings = current;
    }

    private static void SelectChoice(ComboBox combo, string? value)
    {
        var match = combo.Items.Cast<SettingChoice>().FirstOrDefault(choice => choice.Value == value);
        combo.SelectedItem = match ?? combo.Items[0];
    }

    private void UpdateGameHint()
    {
        gameCheckDelay.Stop();
        var report = GameFileInspector.Inspect(gameDirectory.Text.Trim());
        gameHint.Text = !report.ExecutableFound
            ? LauncherLocale.English ? "Select the folder containing game_scarlett_master.exe" : "选择包含 game_scarlett_master.exe 的文件夹"
            : report.Error is not null ? LauncherLocale.Error(report.Error)
            : report.Missing.Count > 0 ? LauncherLocale.English
                ? $"Missing {report.Missing.Count} of {report.CheckedFiles} listed files; open the file check."
                : $"布局清单中缺少 {report.Missing.Count}/{report.CheckedFiles} 个文件，请查看检测结果"
            : report.Verified ? LauncherLocale.English
                ? $"✓ {report.CheckedFiles} listed game files found (names and sizes checked)"
                : $"✓ 已找到布局清单中的 {report.CheckedFiles} 个文件（检查名称与大小）"
            : report.LayoutFound ? LauncherLocale.English
                ? $"Checked {report.CheckedFiles} files; {report.UncheckedGroups} wildcard groups need manual review"
                : $"已检查 {report.CheckedFiles} 个文件；{report.UncheckedGroups} 个通配符条目需人工核对"
            : LauncherLocale.English ? "Executable found; no layout manifest to verify other files"
                : "已找到游戏程序；没有布局清单，无法核对其他文件";
        gameHint.ForeColor = report.Verified ? Good : report.CanLaunch ? Muted : LauncherTheme.Gold;
        launchButton.Enabled = report.CanLaunch && !cacheDiscoveryRunning;
        launchButton.BackColor = report.CanLaunch ? Accent : Field;
    }

    private void ShowGameFileReport()
    {
        var report = GameFileInspector.Inspect(gameDirectory.Text.Trim());
        var message = !report.ExecutableFound
            ? LauncherLocale.English ? "Game executable missing or empty." : "缺少游戏程序，或程序文件为空。"
            : report.Error is not null ? LauncherLocale.Error(report.Error)
            : report.Missing.Count > 0 ? (LauncherLocale.English
                ? $"Checked {report.CheckedFiles} files from the layout manifest. Missing or empty ({report.Missing.Count}):\n"
                : $"按布局清单核对 {report.CheckedFiles} 个文件。缺失或空文件（{report.Missing.Count}）：\n")
                + string.Join("\n", report.Missing.Take(30))
                + (report.Missing.Count > 30 ? "\n…" : "")
            : report.Verified ? LauncherLocale.English
                ? $"All {report.CheckedFiles} listed files are present and nonempty. The layout does not provide hashes, so file contents cannot be verified."
                : $"布局清单中的 {report.CheckedFiles} 个文件均存在且非空。清单不含哈希值，无法校验文件内容。"
            : report.LayoutFound ? LauncherLocale.English
                ? $"Checked {report.CheckedFiles} files. {report.UncheckedGroups} wildcard groups could not be verified."
                : $"已检查 {report.CheckedFiles} 个文件。{report.UncheckedGroups} 个通配符条目无法自动核对。"
            : LauncherLocale.English ? "No layout manifest found; only the executable was checked."
                : "没有找到布局清单，目前只能检查游戏程序。";
        MessageBox.Show(this, message, LauncherLocale.T("检测游戏文件"), MessageBoxButtons.OK,
            report.CanLaunch ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        UpdateGameHint();
    }

    private void BrowseGame()
    {
        using var dialog = new FolderBrowserDialog { Description = LauncherLocale.English ? "Select the folder containing game_scarlett_master.exe" : "选择包含 game_scarlett_master.exe 的游戏目录" };
        if (Directory.Exists(gameDirectory.Text)) dialog.SelectedPath = gameDirectory.Text;
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            var current = ReadSettings();
            current.GameDirectory = dialog.SelectedPath;
            ShowSettings(current);
            UpdateGameHint();
            PersistSettings();
        }
    }

    private async void StartGame()
    {
        if (cacheDiscoveryRunning) return;
        launchButton.Enabled = false;
        try
        {
            var current = ReadSettings();
            LaunchLogic.Validate(current, SdkFiles.Detect(root), root);
            statusText.Text = LauncherLocale.English ? "Checking GPU capabilities…" : "正在检查游戏所需的显卡能力…";
            var compatibility = await GpuCompatibility.ProbeAsync(root, current.Adapter);
            if (IsDisposed) return;
            gpuCompatibility = compatibility;
            if (compatibility.WouldExit78)
            {
                ShowError(compatibility.Describe());
                return;
            }
            SaveAllSettings(current);
            var start = LaunchLogic.CreateProcess(current, root);
            var launchedUtc = DateTime.UtcNow;
            var process = Process.Start(start) ?? throw new InvalidOperationException("游戏进程未能启动。");
            statusText.Text = LauncherLocale.English ? "Game running; logs are saved in FusionLarp\\logs." : "游戏运行中；日志保存在 FusionLarp\\logs。";
            Hide();
            _ = RestoreAfterGameAsync(process, launchedUtc);
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally { if (!IsDisposed) UpdateGameHint(); }
    }

    private async Task RestoreAfterGameAsync(Process process, DateTime launchedUtc)
    {
        try
        {
            await process.WaitForExitAsync();
            if (!IsDisposed)
            {
                Show();
                WindowState = FormWindowState.Normal;
                Activate();
                if (process.ExitCode == 0)
                    statusText.Text = LauncherLocale.English ? "Game closed normally." : "游戏已正常关闭。";
                else
                {
                    var report = RunExitDiagnostics.For(process.ExitCode, process.Id,
                        launchedUtc: launchedUtc);
                    currentDiagnostic = report.Details;
                    diagnosticText.Text = ReadDiagnosticText();
                    statusText.Text = LauncherLocale.English ? "Game closed unexpectedly. See Troubleshooting." : "游戏意外关闭，请查看“故障排查”。";
                    MessageBox.Show(this, report.FrontMessage,
                        LauncherLocale.English ? "Game exit diagnosis" : "游戏退出诊断",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                Show();
                ShowError((LauncherLocale.English ? "Error waiting for game exit: " : "等待游戏退出时出错：") + ex.Message);
            }
        }
        finally { process.Dispose(); }
    }

    private async Task VerifyPackageAsync()
    {
        statusText.Text = "正在校验发行包…";
        await Task.Yield();
        OperationProgressDialog.Run(this, LauncherLocale.English ? "Verifying package" : "校验发行包",
            progress => Task.Run(() => { LaunchLogic.VerifyPackage(root, progress); return true; }));
        statusText.Text = "发行包文件 SHA-256 校验通过。";
    }

    private async Task RunCoreToolAsync(string command)
    {
        var exe = Path.Combine(root, "bin", "fusion-runtime.exe");
        if (!File.Exists(exe)) throw new FileNotFoundException("缺少融合核心。", exe);
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(command);
        start.Environment["LARP_DATA_DIR"] = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FusionLarp", "data");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("核心未启动");
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        await Task.WhenAll(outputTask, errorTask);
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new InvalidOperationException(errorTask.Result.Trim());
        statusText.Text = outputTask.Result.Trim().Replace('\n', ' ');
    }

    private async Task SetNvidiaShaderHeapAsync(bool remove)
    {
        if (hardware?.BestGpu?.IsNvidia != true)
            throw new InvalidOperationException(LauncherLocale.English ? "This feature requires an NVIDIA GPU." : "此功能仅适用于 NVIDIA 显卡。");
        var exe = Path.Combine(root, "bin", "fusion-runtime.exe");
        if (!File.Exists(exe)) throw new FileNotFoundException("缺少融合核心。", exe);
        var prompt = LauncherLocale.English
            ? "Set the NVIDIA shader heap to 2048 MiB? This changes the driver profile and requires administrator approval."
            : "将 NVIDIA 着色器堆设置为 2048 MiB？这会修改驱动配置，需要管理员授权。";
        if (MessageBox.Show(this, prompt, "NVIDIA shader heap", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = root,
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            Arguments = remove ? "nv-profile --remove" : "nv-profile --mb 2048"
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException(LauncherLocale.English ? "Driver setting tool did not start." : "未启动驱动设置工具。");
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new InvalidOperationException(LauncherLocale.English
            ? "The NVIDIA driver did not accept the change. Check the driver or retry as administrator."
            : "NVIDIA 驱动未接受更改；请查看驱动状态或以管理员权限重试。");
        statusText.Text = LauncherLocale.English ? "Driver change requested. Restart the game to apply it." : "已请求修改驱动设置；重启游戏后生效。";
    }

    private async Task<string> ReadNvidiaShaderHeapAsync()
    {
        if (hardware?.BestGpu?.IsNvidia != true)
            return LauncherLocale.English ? "No NVIDIA GPU detected." : "未检测到 NVIDIA 显卡。";
        var exe = Path.Combine(root, "bin", "fusion-runtime.exe");
        if (!File.Exists(exe)) throw new FileNotFoundException(LauncherLocale.English ? "Fusion runtime is missing." : "缺少融合核心。", exe);
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            Arguments = "nv-profile"
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("nv-profile did not start");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await Task.WhenAll(output, error, process.WaitForExitAsync());
        if (process.ExitCode != 0) throw new InvalidOperationException(error.Result.Trim());
        var line = output.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(part => part.Contains("fusion-runtime.exe", StringComparison.OrdinalIgnoreCase))?.Trim();
        return line ?? (LauncherLocale.English ? "Driver returned no profile status." : "驱动未返回配置状态。");
    }

    private void ShowError(string message)
    {
        message = LauncherLocale.Error(message);
        var advice = message.Contains("GPU", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("显卡", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("DXR", StringComparison.OrdinalIgnoreCase)
            ? LauncherLocale.English ? "In Graphics & Performance select a compatible discrete GPU, then update its driver outside BigGoose. Graphics settings cannot add missing hardware features."
                : "在“画面与性能”中选择兼容独显，并在启动器外更新驱动。降低画质无法补齐显卡缺少的硬件能力。"
            : message.Contains("file", StringComparison.OrdinalIgnoreCase) ||
              message.Contains("文件", StringComparison.OrdinalIgnoreCase) ||
              message.Contains("DLL", StringComparison.OrdinalIgnoreCase) ||
              message.Contains("缺少", StringComparison.OrdinalIgnoreCase)
                ? LauncherLocale.English ? "In Troubleshooting verify the complete BigGoose package, then check the game files on the Home page. Re-extract the package if a component is missing."
                    : "到“故障排查”校验启动器文件，并在“首页”检查游戏文件；若组件缺失，重新完整解压发行包。"
                : LauncherLocale.English ? "Check the relevant setting, then retry. If it repeats, refresh and bundle the logs in Troubleshooting."
                    : "检查相关设置后重试。若反复发生，到“故障排查”刷新并打包日志。";
        currentDiagnostic = (LauncherLocale.English ? "Operation failed: " : "操作失败：") + message +
            "\r\n\r\n" + (LauncherLocale.English ? "What to do: " : "处理办法：") + advice;
        diagnosticText.Text = ReadDiagnosticText();
        statusText.Text = LauncherLocale.English ? "Could not complete the operation. See Troubleshooting." : "操作未完成，请查看“故障排查”。";
        MessageBox.Show(this, LauncherLocale.English ? "This action could not be completed. Open Troubleshooting for the reason and next steps."
            : "这项操作未能完成。请打开“故障排查”，查看原因和处理办法。",
            LauncherLocale.English ? "Operation failed" : "无法完成操作", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private string ReadDiagnosticText() => FormatDiagnosticText(ReadLatestLogClues());

    private string FormatDiagnosticText(string clues) => currentDiagnostic is null ? clues :
        (LauncherLocale.English ? "Current issue and next steps" : "本次问题与处理办法") +
        "\r\n\r\n" + currentDiagnostic + "\r\n\r\n" + new string('─', 32) + "\r\n\r\n" + clues;
}

internal static class ControlExtensions
{
    internal static T WithBounds<T>(this T control, int x, int y, int width, int height) where T : Control
    {
        control.SetBounds(x, y, width, height);
        return control;
    }
}
