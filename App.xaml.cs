using System.Threading;
using System.Windows;
using Sahran.Native;
using Sahran.Services;

namespace Sahran;

public partial class App : Application
{
    private const string InstanceName = @"Local\Sahran.SingleInstance";
    private const string ShowSignalName = @"Local\Sahran.ShowWindow";

    private Mutex? _instance;
    private EventWaitHandle? _showSignal;
    private MainWindow? _main;

    protected override void OnStartup(StartupEventArgs e)
    {
        _instance = new Mutex(true, InstanceName, out bool isFirst);
        if (!isFirst)
        {
            // Already running (probably hidden in the tray): bring that window forward instead.
            if (EventWaitHandle.TryOpenExisting(ShowSignalName, out var signal))
                signal.Set();
            Shutdown();
            return;
        }

        base.OnStartup(e);
        Controls.FocusVisual.Register();

        // Be the first app Windows asks when the session is ending.
        NativeMethods.SetProcessShutdownParameters(0x3FF, 0);

        // If a previous run was killed while the power buttons were overridden, put them back.
        PowerPlanOverride.RecoverFromCrash();

        _main = new MainWindow();
        _main.Show();

        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        ThreadPool.RegisterWaitForSingleObject(_showSignal,
            (_, _) => Dispatcher.InvokeAsync(() => _main.ShowFromTray()),
            null, Timeout.Infinite, false);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        _main?.HandleSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _main?.CleanUp();
        _showSignal?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
