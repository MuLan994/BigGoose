namespace FusionLauncher;

internal enum OperationStage { Searching, Counting, Moving, Copying, Verifying, Finishing }

internal sealed record OperationProgress(OperationStage Stage, int Completed = 0, int Total = 0,
    long BytesCompleted = 0, long BytesTotal = 0);

internal sealed class OperationProgressDialog : Form
{
    private readonly Label stage = new();
    private readonly Label detail = new();
    private readonly ProgressBar bar = new();
    private bool finished;

    private OperationProgressDialog(string title)
    {
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ControlBox = false;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(510, 170);
        BackColor = LauncherTheme.Canvas;
        ForeColor = LauncherTheme.Text;
        Font = new Font("Microsoft YaHei UI", 10.5f);
        stage.SetBounds(25, 22, 460, 34);
        stage.ForeColor = LauncherTheme.Text;
        stage.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
        detail.SetBounds(25, 109, 460, 38);
        detail.ForeColor = LauncherTheme.Muted;
        bar.SetBounds(25, 71, 460, 20);
        bar.Style = ProgressBarStyle.Marquee;
        bar.MarqueeAnimationSpeed = 25;
        Controls.Add(stage);
        Controls.Add(bar);
        Controls.Add(detail);
        FormClosing += (_, e) => { if (!finished) e.Cancel = true; };
        UpdateProgress(new OperationProgress(OperationStage.Searching));
    }

    internal static T Run<T>(Form owner, string title, Func<IProgress<OperationProgress>, Task<T>> operation)
    {
        using var dialog = new OperationProgressDialog(title);
        T? result = default;
        Exception? error = null;
        dialog.Shown += async (_, _) =>
        {
            var progress = new Progress<OperationProgress>(dialog.UpdateProgress);
            try { result = await operation(progress); }
            catch (Exception ex) { error = ex; }
            finally
            {
                dialog.finished = true;
                dialog.Close();
            }
        };
        dialog.ShowDialog(owner);
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return result!;
    }

    internal static bool SmokeTest()
    {
        using var owner = new Form { ShowInTaskbar = false, Opacity = 0 };
        owner.Show();
        try
        {
            var result = Run(owner, "Progress test", progress => Task.Run(async () =>
            {
                progress.Report(new OperationProgress(OperationStage.Copying, 1, 2, 1024, 2048));
                await Task.Delay(120);
                progress.Report(new OperationProgress(OperationStage.Verifying, 2, 2, 2048, 2048));
                return 42;
            }));
            using var closingTest = new OperationProgressDialog("Closing test");
            var closeBlocked = false;
            closingTest.Shown += (_, _) =>
            {
                closingTest.Close();
                closeBlocked = closingTest.Visible;
                closingTest.finished = true;
                closingTest.Close();
            };
            closingTest.ShowDialog(owner);
            return result == 42 && closeBlocked;
        }
        finally { owner.Close(); }
    }

    private void UpdateProgress(OperationProgress value)
    {
        if (IsDisposed) return;
        stage.Text = (LauncherLocale.English, value.Stage) switch
        {
            (true, OperationStage.Searching) => "Searching for old caches…",
            (true, OperationStage.Counting) => "Counting files…",
            (true, OperationStage.Moving) => "Moving cache…",
            (true, OperationStage.Copying) => "Copying files…",
            (true, OperationStage.Verifying) => "Verifying copied files…",
            (true, _) => "Finishing…",
            (false, OperationStage.Searching) => "正在搜索旧缓存…",
            (false, OperationStage.Counting) => "正在统计文件…",
            (false, OperationStage.Moving) => "正在移动缓存…",
            (false, OperationStage.Copying) => "正在复制文件…",
            (false, OperationStage.Verifying) => "正在校验复制结果…",
            _ => "正在完成…"
        };
        if (value.Total > 0)
        {
            if (bar.Style != ProgressBarStyle.Continuous) bar.Style = ProgressBarStyle.Continuous;
            bar.Maximum = 1000;
            bar.Value = Math.Clamp((int)((long)value.Completed * 1000 / value.Total), 0, 1000);
            detail.Text = LauncherLocale.English
                ? $"{value.Completed:N0} / {value.Total:N0} files" + ByteDetail(value)
                : $"{value.Completed:N0} / {value.Total:N0} 个文件" + ByteDetail(value);
        }
        else
        {
            if (bar.Style != ProgressBarStyle.Marquee) bar.Style = ProgressBarStyle.Marquee;
            detail.Text = value.Completed > 0
                ? (LauncherLocale.English, value.Stage) switch
                {
                    (true, OperationStage.Counting) => $"Counted {value.Completed:N0} files",
                    (false, OperationStage.Counting) => $"已统计 {value.Completed:N0} 个文件",
                    (true, _) => $"Checked {value.Completed:N0} folders",
                    _ => $"已检查 {value.Completed:N0} 个目录"
                }
                : LauncherLocale.English ? "Please wait; this window closes when the task finishes."
                    : "请稍候，操作完成后此窗口会自动关闭。";
        }
    }

    private static string ByteDetail(OperationProgress value) => value.BytesTotal <= 0 ? "" :
        $" · {value.BytesCompleted / (1L << 20):N0} / {value.BytesTotal / (1L << 20):N0} MiB";
}
