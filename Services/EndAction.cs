using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace Sahran.Services;

/// <summary>What the PC does once the timer runs out.</summary>
public enum EndAction
{
    None,
    Sleep,
    Hibernate,
    Shutdown,
    Restart,
}

internal static class EndActions
{
    public static string Name(EndAction action) => action switch
    {
        EndAction.Sleep => "سكون",
        EndAction.Hibernate => "سبات",
        EndAction.Shutdown => "إطفاء",
        EndAction.Restart => "إعادة تشغيل",
        _ => "لا شيء",
    };

    /// <summary>Hibernate can be switched off on a machine (<c>powercfg /h off</c>).</summary>
    public static bool IsAvailable(EndAction action) => action switch
    {
        EndAction.Hibernate => IsPwrHibernateAllowed(),
        _ => true,
    };

    public static void Run(EndAction action)
    {
        switch (action)
        {
            case EndAction.Sleep:
                // Modern Standby PCs have no S3 sleep to call; they fall asleep once the display goes off.
                if (IsPwrSuspendAllowed())
                    Forms.Application.SetSuspendState(Forms.PowerState.Suspend, false, false);
                else
                    DisplayPower.TurnOff();
                break;
            case EndAction.Hibernate:
                Forms.Application.SetSuspendState(Forms.PowerState.Hibernate, false, false);
                break;
            case EndAction.Shutdown:
                RunShutdownTool("/s /t 0");
                break;
            case EndAction.Restart:
                RunShutdownTool("/r /t 0");
                break;
        }
    }

    private static void RunShutdownTool(string arguments)
    {
        var tool = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
        Process.Start(new ProcessStartInfo(tool, arguments) { CreateNoWindow = true, UseShellExecute = false });
    }

    [DllImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool IsPwrSuspendAllowed();

    [DllImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool IsPwrHibernateAllowed();
}
