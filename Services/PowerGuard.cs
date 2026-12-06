using System;
using System.Collections.Generic;
using Sahran.Native;
using static Sahran.Native.NativeMethods;

namespace Sahran.Services;

/// <summary>
/// Keeps Windows from sleeping, hibernating or turning the display off on idle.
/// Uses both a named power request (shows up in <c>powercfg /requests</c>) and
/// SetThreadExecutionState, so either mechanism alone is enough to hold the machine.
/// </summary>
internal sealed class PowerGuard : IDisposable
{
    private const string Reason = "سهران: إبقاء الحاسوب مستيقظاً";

    private readonly HashSet<PowerRequestType> _held = new();
    private IntPtr _request;

    public void Apply(bool keepSystem, bool keepDisplay)
    {
        EnsureRequest();
        Hold(PowerRequestType.SystemRequired, keepSystem);
        Hold(PowerRequestType.ExecutionRequired, keepSystem);
        // Away mode only takes effect when the power plan allows it; it turns a "sleep"
        // into "display off, audio muted, still running". Harmless when unsupported.
        Hold(PowerRequestType.AwayModeRequired, keepSystem);
        Hold(PowerRequestType.DisplayRequired, keepDisplay);

        var flags = ExecutionState.Continuous;
        if (keepSystem) flags |= ExecutionState.SystemRequired | ExecutionState.AwayModeRequired;
        if (keepDisplay) flags |= ExecutionState.DisplayRequired;

        // Away mode is rejected on machines that don't support it; retry without it.
        if (SetThreadExecutionState(flags) == 0)
            SetThreadExecutionState(flags & ~ExecutionState.AwayModeRequired);
    }

    public void Release()
    {
        foreach (var type in _held)
            PowerClearRequest(_request, type);
        _held.Clear();
        SetThreadExecutionState(ExecutionState.Continuous);
    }

    public void Dispose()
    {
        Release();
        if (_request != IntPtr.Zero)
        {
            CloseHandle(_request);
            _request = IntPtr.Zero;
        }
    }

    private void EnsureRequest()
    {
        if (_request != IntPtr.Zero) return;

        var context = new ReasonContext
        {
            Version = 0,
            Flags = POWER_REQUEST_CONTEXT_SIMPLE_STRING,
            SimpleReasonString = Reason,
        };
        var handle = PowerCreateRequest(ref context);
        _request = handle == new IntPtr(-1) ? IntPtr.Zero : handle;
    }

    private void Hold(PowerRequestType type, bool on)
    {
        if (_request == IntPtr.Zero) return;

        if (on && !_held.Contains(type))
        {
            if (PowerSetRequest(_request, type)) _held.Add(type);
        }
        else if (!on && _held.Remove(type))
        {
            PowerClearRequest(_request, type);
        }
    }
}
