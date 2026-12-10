namespace FusionLauncher;

internal sealed class LauncherInstance : IDisposable
{
    private readonly Mutex mutex;
    private readonly EventWaitHandle activation;
    private Task? listener;
    private volatile bool stopping;

    private LauncherInstance(Mutex mutex, EventWaitHandle activation)
    {
        this.mutex = mutex;
        this.activation = activation;
    }

    internal static LauncherInstance? TryAcquire(string name = "BigGoose.Launcher")
    {
        // Keep the event ready before acquiring the mutex: a second process can
        // signal even while the first one is still constructing its window.
        var activation = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}.Activate");
        var mutex = new Mutex(true, $@"Local\{name}.Mutex", out var created);
        var ownsMutex = created;
        if (!created)
        {
            try { ownsMutex = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { ownsMutex = true; }
        }
        if (ownsMutex) return new LauncherInstance(mutex, activation);

        activation.Set();
        mutex.Dispose();
        activation.Dispose();
        return null;
    }

    internal bool WaitForActivation(TimeSpan timeout) => activation.WaitOne(timeout);

    internal void Listen(MainForm form)
    {
        listener = Task.Run(() =>
        {
            while (!stopping)
            {
                if (!activation.WaitOne(250) || stopping) continue;
                try
                {
                    if (form.IsHandleCreated && !form.IsDisposed)
                        form.BeginInvoke((Action)(() =>
                        {
                            if (form.IsDisposed) return;
                            form.Show();
                            form.WindowState = FormWindowState.Normal;
                            form.Activate();
                        }));
                }
                catch (InvalidOperationException) { /* Window closed during handoff. */ }
            }
        });
    }

    public void Dispose()
    {
        stopping = true;
        activation.Set();
        listener?.Wait();
        mutex.ReleaseMutex();
        mutex.Dispose();
        activation.Dispose();
    }
}
