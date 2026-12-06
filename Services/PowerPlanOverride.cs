using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using static Sahran.Native.NativeMethods;

namespace Sahran.Services;

/// <summary>
/// Temporarily changes a few values of the active power plan. The original values are written
/// to disk before anything changes, so they come back on <see cref="Restore"/>, on exit, or on
/// the next start after a crash.
/// </summary>
internal sealed class PowerPlanOverride
{
    public sealed record Target(Guid Group, Guid Setting, uint Value);

    private sealed record SavedValue(Guid Group, Guid Setting, uint Ac, uint Dc);
    private sealed record SavedState(Guid Scheme, List<SavedValue> Values);

    private static readonly Guid ButtonsGroup = new("4f971e89-eebd-4455-a8de-9e59040e7347");
    private static readonly Guid SleepGroup = new("238c9fa8-0aad-41ed-83f4-97be242c8f20");
    private static readonly Guid VideoGroup = new("7516b95f-f776-4464-8c53-06167f40cc99");

    private readonly string _stateFile;
    private readonly Target[] _targets;
    private readonly string _what;

    private PowerPlanOverride(string stateFile, Target[] targets, string what)
    {
        _stateFile = stateFile;
        _targets = targets;
        _what = what;
    }

    /// <summary>Lid close, power button and sleep button do nothing; away mode allowed.</summary>
    public static PowerPlanOverride ForButtons() => new("power-buttons.json", new[]
    {
        new Target(ButtonsGroup, new Guid("5ca83367-6e45-459f-a27b-476b1d01c936"), 0), // lid close action
        new Target(ButtonsGroup, new Guid("7648efa3-dd9c-4e3e-b566-50f929386280"), 0), // power button action
        new Target(ButtonsGroup, new Guid("96996bc0-ad50-47ec-923b-6f41874dd9eb"), 0), // sleep button action
        new Target(SleepGroup, new Guid("25dfa149-5dd1-4736-b5ab-e8a37b5b8187"), 1),   // allow away mode
    }, "أزرار الطاقة");

    /// <summary>"Hibernate after" is set to Never, so a sleeping PC never drops into hibernation.</summary>
    public static PowerPlanOverride ForHibernate() => new("power-hibernate.json", new[]
    {
        new Target(SleepGroup, new Guid("9d7815a6-7ee4-497e-8888-515a05f02364"), 0),
    }, "إعداد السبات");

    /// <summary>Display brightness to 0 (and adaptive brightness off, so a light sensor can't raise it again).</summary>
    public static PowerPlanOverride ForBlackout() => new("power-brightness.json", new[]
    {
        new Target(VideoGroup, new Guid("aded5e82-b909-4619-9949-f5d71dac0bcb"), 0), // display brightness
        new Target(VideoGroup, new Guid("fbd9aa66-9553-4097-ba44-ed6e9d65eab8"), 0), // adaptive brightness
    }, "سطوع الشاشة");

    public static void RecoverFromCrash()
    {
        ForButtons().Restore();
        ForHibernate().Restore();
        ForBlackout().Restore();
    }

    private string StatePath => Path.Combine(AppPaths.DataDir, _stateFile);

    public bool TryApply([NotNullWhen(false)] out string? error)
    {
        error = null;
        if (File.Exists(StatePath)) return true;

        if (!TryGetActiveScheme(out var scheme))
        {
            error = "تعذّرت قراءة خطة الطاقة الحالية.";
            return false;
        }

        var saved = new List<SavedValue>();
        foreach (var target in _targets)
        {
            var group = target.Group;
            var setting = target.Setting;
            if (PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref group, ref setting, out uint ac) != 0) continue;

            // Desktops may have no battery values; mirror the mains value so both stay consistent.
            if (PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref group, ref setting, out uint dc) != 0) dc = ac;
            saved.Add(new SavedValue(target.Group, target.Setting, ac, dc));
        }

        if (saved.Count == 0)
        {
            error = $"هذا الجهاز لا يعرض {_what}.";
            return false;
        }

        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(new SavedState(scheme, saved)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = $"تعذّر حفظ نسخة من {_what}، فلم يُغيَّر شيء.";
            return false;
        }

        foreach (var value in saved)
        {
            uint wanted = Array.Find(_targets, t => t.Setting == value.Setting)!.Value;
            if (!Write(scheme, value.Group, value.Setting, wanted, wanted))
            {
                Restore();
                error = $"رفض Windows تعديل {_what}. شغّل سهران كمسؤول ثم أعد المحاولة.";
                return false;
            }
        }

        ReapplyActiveScheme();
        return true;
    }

    public void Restore()
    {
        SavedState? state;
        try
        {
            if (!File.Exists(StatePath)) return;
            state = JsonSerializer.Deserialize<SavedState>(File.ReadAllText(StatePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return;
        }

        if (state is not null)
        {
            foreach (var value in state.Values)
                Write(state.Scheme, value.Group, value.Setting, value.Ac, value.Dc);
            ReapplyActiveScheme();
        }

        try { File.Delete(StatePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool Write(Guid scheme, Guid group, Guid setting, uint ac, uint dc)
    {
        return PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref group, ref setting, ac) == 0 &
               PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref group, ref setting, dc) == 0;
    }

    /// <summary>Written values only take effect once the active scheme is set again.</summary>
    private static void ReapplyActiveScheme()
    {
        if (TryGetActiveScheme(out var active))
            PowerSetActiveScheme(IntPtr.Zero, ref active);
    }

    private static bool TryGetActiveScheme(out Guid scheme)
    {
        scheme = Guid.Empty;
        if (PowerGetActiveScheme(IntPtr.Zero, out var pointer) != 0 || pointer == IntPtr.Zero)
            return false;

        scheme = Marshal.PtrToStructure<Guid>(pointer);
        LocalFree(pointer);
        return true;
    }
}
