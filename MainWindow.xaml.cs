using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Sahran.Native;
using Sahran.Services;

namespace Sahran;

public partial class MainWindow : Window
{
    private const double DialDiameter = 220;
    private const double RingThickness = 6;
    private const int ExtendMinutes = 15;
    private const int WarningSeconds = 60;
    private const string ShutdownBlockReason = "سهران يُبقي الحاسوب يعمل. أوقف السهر من نافذته أولاً.";

    private static readonly CultureInfo Arabic = new("ar-IQ");

    private readonly AppSettings _settings = AppSettings.Load();
    private readonly PowerGuard _guard = new();
    private readonly PowerPlanOverride _buttons = PowerPlanOverride.ForButtons();
    private readonly PowerPlanOverride _hibernate = PowerPlanOverride.ForHibernate();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<Line> _ticks = new();
    private readonly TrayIcon _tray;
    private readonly Storyboard _breathing;

    private readonly PowerGuard _screenOffHold = new();
    private readonly ScreenBlackout _blackout = new();
    private IntPtr _displayNotification;
    private bool _screenOffHolding;
    private bool _screenWentOff;

    private IntPtr _hwnd;
    private bool _active;
    private bool _breathingOn;
    private bool _loadingUi;
    private bool _exiting;
    private bool _cleanedUp;
    private bool _trayHintShown;
    private DateTime _startedAt;
    private DateTime? _endsAt;

    /// <summary>Set during the last minute before the end action runs; pressing the lamp cancels it.</summary>
    private DateTime? _warnEndsAt;

    public MainWindow()
    {
        InitializeComponent();

        _tray = new TrayIcon();
        _tray.OpenRequested += ShowFromTray;
        _tray.ToggleRequested += Toggle;
        _tray.ScreenOffRequested += () => _ = TurnScreenOffAsync();
        _tray.StatusProvider = BuildTrayStatus;

        _blackout.Ended += () => ReleaseScreenOffHold("عادت الشاشة");
        ScreenOffButton.ToolTip = DisplayPower.IsModernStandby
            ? "يعتّم الشاشة تماماً ويخفض السطوع إلى الصفر، ولا ينام الحاسوب. حرّك الماوس أو اضغط أي مفتاح لتعود"
            : "يطفئ الشاشة فوراً ويبقى الحاسوب شغالاً. حرّك الماوس أو اضغط أي مفتاح لتعود";
        _tray.ExitRequested += ExitApp;

        _clock.Tick += (_, _) => OnClockTick();
        _breathing = BuildBreathing();

        // The air only moves while someone can see it.
        IsVisibleChanged += (_, _) => UpdateAirRunning();
        StateChanged += (_, _) => UpdateAirRunning();

        DrawTicks();
        LoadSettingsIntoUi();
        UpdateUi();
    }

    private void UpdateAirRunning() =>
        Air.IsRunning = IsVisible && WindowState != WindowState.Minimized && SystemParameters.ClientAreaAnimation;

    private int SelectedMinutes =>
        DurationChips.Children.OfType<RadioButton>()
            .Where(chip => chip.IsChecked == true)
            .Select(chip => int.Parse((string)chip.Tag, CultureInfo.InvariantCulture))
            .DefaultIfEmpty(60)
            .First();

    private EndAction SelectedEndAction =>
        EndActionChips.Children.OfType<RadioButton>()
            .Where(chip => chip.IsChecked == true)
            .Select(chip => Enum.Parse<EndAction>((string)chip.Tag))
            .DefaultIfEmpty(EndAction.None)
            .First();

    private bool IsCustom => SelectedMinutes < 0;

    /// <summary>Anything but "بلا حد": a preset or a typed time.</summary>
    private bool IsTimed => SelectedMinutes != 0;

    private CustomMode SelectedCustomMode => CustomUntilChip.IsChecked == true ? CustomMode.Until : CustomMode.For;

    /// <summary>The end action only applies to a timed session, never to "until I stop it".</summary>
    private EndAction PlannedEndAction => IsTimed ? SelectedEndAction : EndAction.None;

    /// <summary>When a session started at <paramref name="from"/> would end; false if the typed time can't be read.</summary>
    private bool TryPlanEnd(DateTime from, out DateTime? end)
    {
        end = null;
        int minutes = SelectedMinutes;
        if (minutes == 0) return true;
        if (minutes > 0)
        {
            end = from.AddMinutes(minutes);
            return true;
        }
        if (!TimeInput.TryResolve(SelectedCustomMode, CustomTimeBox.Text, from, out var at)) return false;
        end = at;
        return true;
    }

    private bool BlocksShutdown => _active && BlockShutdownToggle.IsChecked == true;

    // ---------- Window plumbing ----------

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        if (!Backdrop.TryApplyAcrylic(this))
            Tint.Background = (Brush)FindResource("NightSolidBrush");

        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);

        // Tells us when the screen goes off and comes back, to know when the sleep hold can end.
        var displayState = NativeMethods.GuidConsoleDisplayState;
        _displayNotification = NativeMethods.RegisterPowerSettingNotification(_hwnd, ref displayState, 0);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != NativeMethods.WM_POWERBROADCAST) return IntPtr.Zero;

        switch (wParam.ToInt32())
        {
            case NativeMethods.PBT_POWERSETTINGCHANGE:
                // POWERBROADCAST_SETTING: a GUID, a length, then the value (0 off, 1 on, 2 dimmed).
                if (Marshal.PtrToStructure<Guid>(lParam) == NativeMethods.GuidConsoleDisplayState)
                    OnDisplayStateChanged(Marshal.ReadInt32(lParam, Marshal.SizeOf<Guid>() + sizeof(uint)));
                break;

            case NativeMethods.PBT_APMRESUMEAUTOMATIC when _active:
                // A user-initiated sleep or hibernate (Start menu, Win+X) can't be vetoed by an app.
                // If it happened anyway, say so honestly instead of pretending it was prevented.
                Log("عاد الحاسوب من سكون طلبه المستخدم مباشرة", alert: true);
                break;
        }
        return IntPtr.Zero;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        base.OnClosing(e);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void HideToTray()
    {
        Hide();
        if (_trayHintShown) return;
        _trayHintShown = true;
        _tray.Notify("سهران ما زال يعمل",
            _active ? "السهر مستمر في الخلفية. انقر الهلال بجانب الساعة لفتح النافذة."
                    : "انقر الهلال بجانب الساعة لفتح النافذة.");
    }

    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public void ExitApp()
    {
        _exiting = true;
        CleanUp();
        Close();
        Application.Current.Shutdown();
    }

    /// <summary>Releases every hold on the system. Safe to call more than once.</summary>
    public void CleanUp()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        _clock.Stop();
        _guard.Dispose();
        _blackout.Stop();
        _screenOffHold.Dispose();
        if (_displayNotification != IntPtr.Zero)
            NativeMethods.UnregisterPowerSettingNotification(_displayNotification);
        _buttons.Restore();
        _hibernate.Restore();
        SetShutdownBlock(false);
        _tray.Dispose();
    }

    // ---------- Session end ----------

    public void HandleSessionEnding(SessionEndingCancelEventArgs e)
    {
        if (!BlocksShutdown)
        {
            // Let Windows go, but put the power plan back first.
            Stop("أُغلق Windows");
            return;
        }

        e.Cancel = true;
        // Windows lists the apps holding up shutdown only if they have a visible window.
        ShowFromTray();
        Log(e.ReasonSessionEnding == ReasonSessionEnding.Logoff
                ? "حُجبت محاولة تسجيل خروج"
                : "حُجبت محاولة إطفاء أو إعادة تشغيل",
            alert: true);
    }

    private void SetShutdownBlock(bool on)
    {
        if (_hwnd == IntPtr.Zero) return;
        if (on) NativeMethods.ShutdownBlockReasonCreate(_hwnd, ShutdownBlockReason);
        else NativeMethods.ShutdownBlockReasonDestroy(_hwnd);
    }

    // ---------- Awake on / off ----------

    private void LampButton_Click(object sender, RoutedEventArgs e) => Toggle();

    private void Toggle()
    {
        if (!_active) Start();
        else if (_warnEndsAt is not null) Stop($"ألغيتَ {EndActions.Name(SelectedEndAction)} وتوقف السهر");
        else Stop();
    }

    private void Start()
    {
        if (!ArmTimer())
        {
            Log("اكتب وقتاً صحيحاً في خانة الوقت المخصص", alert: true);
            CustomTimeBox.Focus();
            return;
        }
        _active = true;
        ApplyGuards();
        _clock.Start();
        Log(_endsAt is DateTime end ? $"بدأ السهر حتى {FormatClock(end)}" : "بدأ السهر بلا حد");
        UpdateUi();
    }

    private void Stop(string reason = "توقف السهر")
    {
        if (!_active) return;
        _active = false;
        _warnEndsAt = null;
        _clock.Stop();
        _guard.Release();
        _buttons.Restore();
        _hibernate.Restore();
        SetShutdownBlock(false);
        Log(reason);
        UpdateUi();
    }

    /// <summary>Starts the countdown from now. Leaves the current one alone if the typed time is invalid.</summary>
    private bool ArmTimer()
    {
        var now = DateTime.Now;
        if (!TryPlanEnd(now, out var end)) return false;
        _startedAt = now;
        _warnEndsAt = null;
        _endsAt = end;
        return true;
    }

    private void ApplyGuards()
    {
        _guard.Apply(KeepSystemToggle.IsChecked == true, KeepDisplayToggle.IsChecked == true);
        SetShutdownBlock(BlockShutdownToggle.IsChecked == true);
        ApplyPlanOverride(_buttons, OverrideButtonsToggle);
        ApplyPlanOverride(_hibernate, BlockHibernateToggle);
    }

    /// <summary>Applies or restores one power-plan change; if Windows refuses, the switch goes back off and says why.</summary>
    private void ApplyPlanOverride(PowerPlanOverride plan, CheckBox toggle)
    {
        if (toggle.IsChecked != true)
        {
            plan.Restore();
            return;
        }
        if (plan.TryApply(out var error)) return;

        _loadingUi = true;
        toggle.IsChecked = false;
        _loadingUi = false;
        SaveSettings();
        Log(error, alert: true);
    }

    // ---------- Screen off ----------

    private async void ScreenOff_Click(object sender, RoutedEventArgs e) => await TurnScreenOffAsync();

    /// <summary>
    /// Turns the display off and nothing else. The PC is held awake while the screen is dark
    /// (otherwise Windows soon treats it as idle and sleeps), and let go once the screen is back.
    /// </summary>
    private async Task TurnScreenOffAsync()
    {
        // A second press while this one is running would only repeat the command.
        if (_screenOffHolding) return;
        _screenOffHolding = true;
        _screenWentOff = false;

        // On Modern Standby a real display-off is the sleep transition itself, so the screen is
        // darkened instead: black covers and brightness 0, with the display left on for Windows.
        bool darken = DisplayPower.IsModernStandby;

        _screenOffHold.Apply(keepSystem: true, keepDisplay: darken);
        // "Keep the screen on" must not fight an explicit request to turn it off.
        if (!darken && _active && KeepDisplayToggle.IsChecked == true)
            _guard.Apply(KeepSystemToggle.IsChecked == true, false);

        Log(darken ? "تُعتَّم الشاشة بالكامل، والحاسوب لا ينام" : "تُطفأ الشاشة فقط، والحاسوب يبقى شغالاً");

        // Let the hand leave the mouse first, or its last movement would wake the screen at once.
        await Task.Delay(1000);

        if (darken)
        {
            try
            {
                _blackout.Start(out var brightnessError);
                if (brightnessError is not null)
                    Log($"{brightnessError} الشاشة معتّمة بلا خفض للسطوع", alert: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                _blackout.Stop();
                ReleaseScreenOffHold("تعذّر تعتيم الشاشة", alert: true);
            }
            return; // ends when the user touches the keyboard or mouse
        }

        DisplayPower.TurnOff();

        if (_displayNotification == IntPtr.Zero)
        {
            // Without screen-state events there's no way to tell when it returns, so don't hold forever.
            await Task.Delay(TimeSpan.FromMinutes(10));
            ReleaseScreenOffHold(null);
            return;
        }

        // If Windows never reports the screen going off, don't keep the PC awake for nothing.
        await Task.Delay(8000);
        if (_screenOffHolding && !_screenWentOff)
            ReleaseScreenOffHold("تعذّر إطفاء الشاشة", alert: true);
    }

    private void OnDisplayStateChanged(int state)
    {
        if (state == 0)
        {
            _screenWentOff = true;
            return;
        }
        if (_screenOffHolding && _screenWentOff)
            ReleaseScreenOffHold("عادت الشاشة");
    }

    private void ReleaseScreenOffHold(string? message, bool alert = false)
    {
        if (!_screenOffHolding) return;
        _screenOffHolding = false;
        _screenOffHold.Release();
        if (_active)
            _guard.Apply(KeepSystemToggle.IsChecked == true, KeepDisplayToggle.IsChecked == true);
        if (message is not null) Log(message, alert);
    }

    // ---------- Tray menu ----------

    private TrayStatus BuildTrayStatus()
    {
        if (_warnEndsAt is DateTime warnEnd)
        {
            return new TrayStatus(true,
                $"{EndActions.Name(SelectedEndAction)} بعد {FormatCountdown(Remaining(warnEnd))}",
                "ما زال بإمكانك الإلغاء قبل أن ينفَّذ",
                "إلغاء الإجراء وإيقاف السهر",
                "يبقى الحاسوب شغالاً كما هو");
        }

        if (_active)
        {
            var detail = _endsAt is DateTime end
                ? $"باقي {FormatCountdown(Remaining(end))} · حتى {FormatClock(end)}"
                : "بلا حد، حتى توقفه بنفسك";
            return new TrayStatus(true, "سهران يسهر الآن", detail,
                "إيقاف السهر", "يرجع الحاسوب لإعدادات الطاقة المعتادة");
        }

        var length = SelectedMinutes switch
        {
            0 => "بلا حد حتى توقفه",
            < 0 => "بالوقت المخصص الذي كتبته",
            var minutes => $"لمدة {TimeInput.FormatSpan(TimeSpan.FromMinutes(minutes))}",
        };
        return new TrayStatus(false, "متوقف", "حاسوبك يتبع إعدادات الطاقة المعتادة",
            "بدء السهر", length);
    }

    private void OnClockTick()
    {
        var now = DateTime.Now;

        if (_warnEndsAt is DateTime warnEnd)
        {
            if (now >= warnEnd) RunEndAction();
            else UpdateDial();
            return;
        }

        if (_endsAt is DateTime end && now >= end)
        {
            if (PlannedEndAction == EndAction.None)
            {
                Stop("انتهى المؤقت");
                _tray.Notify("انتهى السهر", "عاد الحاسوب إلى إعدادات الطاقة المعتادة.");
            }
            else
            {
                BeginWarning();
            }
            return;
        }
        UpdateDial();
    }

    /// <summary>One minute's notice before the PC switches off, with the guards still holding.</summary>
    private void BeginWarning()
    {
        _warnEndsAt = DateTime.Now.AddSeconds(WarningSeconds);
        var name = EndActions.Name(SelectedEndAction);
        ShowFromTray();
        _tray.Notify($"{name} بعد دقيقة", "اضغط المصباح في نافذة سهران للإلغاء، أو مدّد السهر.");
        Log($"{name} بعد دقيقة — اضغط المصباح للإلغاء", alert: true);
        UpdateUi();
    }

    private void RunEndAction()
    {
        // Read the choice now, so switching to "لا شيء" during the warning also cancels.
        var action = PlannedEndAction;
        if (action == EndAction.None)
        {
            Stop("انتهى المؤقت");
            return;
        }

        // Drop every guard first: our own shutdown block would otherwise stop the action.
        Stop($"بدأ {EndActions.Name(action)}");
        try
        {
            EndActions.Run(action);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log($"تعذّر تنفيذ {EndActions.Name(action)}: {ex.Message}", alert: true);
        }
    }

    private void Extend_Click(object sender, RoutedEventArgs e)
    {
        if (_endsAt is not DateTime end) return;

        if (_warnEndsAt is not null)
        {
            // Rescued from the last minute: a fresh 15 minutes from now.
            _warnEndsAt = null;
            _startedAt = DateTime.Now;
            _endsAt = _startedAt.AddMinutes(ExtendMinutes);
        }
        else
        {
            _endsAt = end.AddMinutes(ExtendMinutes);
        }
        Log($"مُدّد السهر حتى {FormatClock(_endsAt.Value)}");
        UpdateUi();
    }

    // ---------- Settings ----------

    private void LoadSettingsIntoUi()
    {
        _loadingUi = true;
        KeepSystemToggle.IsChecked = _settings.KeepSystem;
        KeepDisplayToggle.IsChecked = _settings.KeepDisplay;
        BlockShutdownToggle.IsChecked = _settings.BlockShutdown;
        BlockHibernateToggle.IsChecked = _settings.BlockHibernate;
        OverrideButtonsToggle.IsChecked = _settings.OverrideButtons;

        var chips = DurationChips.Children.OfType<RadioButton>().ToList();
        var selected = chips.FirstOrDefault(c => (string)c.Tag == _settings.DurationMinutes.ToString(CultureInfo.InvariantCulture))
                       ?? chips.First(c => (string)c.Tag == "60");
        selected.IsChecked = true;

        CustomTimeBox.Text = _settings.CustomText;
        (_settings.CustomMode == CustomMode.Until ? CustomUntilChip : CustomForChip).IsChecked = true;

        foreach (var chip in EndActionChips.Children.OfType<RadioButton>())
        {
            var action = Enum.Parse<EndAction>((string)chip.Tag);
            if (!EndActions.IsAvailable(action))
            {
                chip.IsEnabled = false;
                ToolTipService.SetShowOnDisabled(chip, true);
                chip.ToolTip = "السبات معطّل في هذا الجهاز. فعّله بالأمر powercfg /h on في طرفية بصلاحيات المسؤول.";
            }
            chip.IsChecked = action == (EndActions.IsAvailable(_settings.EndAction) ? _settings.EndAction : EndAction.None);
        }
        _loadingUi = false;
    }

    private void SaveSettings()
    {
        _settings.KeepSystem = KeepSystemToggle.IsChecked == true;
        _settings.KeepDisplay = KeepDisplayToggle.IsChecked == true;
        _settings.BlockShutdown = BlockShutdownToggle.IsChecked == true;
        _settings.BlockHibernate = BlockHibernateToggle.IsChecked == true;
        _settings.OverrideButtons = OverrideButtonsToggle.IsChecked == true;
        _settings.DurationMinutes = SelectedMinutes;
        _settings.EndAction = SelectedEndAction;
        _settings.CustomMode = SelectedCustomMode;
        _settings.CustomText = CustomTimeBox.Text.Trim();
        _settings.Save();
    }

    private void EndAction_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        SaveSettings();
        if (_warnEndsAt is not null && PlannedEndAction == EndAction.None)
        {
            Stop("أُلغي الإجراء وانتهى السهر");
            return;
        }
        if (_active && _endsAt is not null)
            Log(PlannedEndAction == EndAction.None
                ? "لن يحدث شيء عند انتهاء المدة"
                : $"{EndActions.Name(PlannedEndAction)} عند {FormatClock(_endsAt.Value)}");
        UpdateUi();
    }

    private void Guard_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        SaveSettings();
        if (_active) ApplyGuards();
        UpdateUi();
    }

    private void Duration_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        SaveSettings();
        if (IsCustom)
        {
            // The field was collapsed until now; focus it once it has been laid out.
            Dispatcher.InvokeAsync(() => { CustomTimeBox.Focus(); CustomTimeBox.SelectAll(); }, DispatcherPriority.Input);
        }
        if (_active) Rearm();
        UpdateUi();
    }

    /// <summary>A new duration or typed time while awake restarts the countdown from now.</summary>
    private void Rearm()
    {
        if (!ArmTimer())
        {
            Log("اكتب الوقت المخصص ثم اضغط Enter", alert: true);
            return;
        }
        Log(_endsAt is DateTime end ? $"السهر الآن حتى {FormatClock(end)}" : "السهر الآن بلا حد");
    }

    private void CustomMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        SaveSettings();
        if (_active && IsCustom) Rearm();
        UpdateUi();
        CustomTimeBox.Focus();
    }

    private void CustomTimeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        CustomPlaceholder.Visibility = CustomTimeBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_loadingUi) return;
        SaveSettings();
        UpdateCustomPreview();
    }

    private void CustomTimeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (!_active) Start();
        else
        {
            Rearm();
            UpdateUi();
        }
    }

    /// <summary>Echoes back how the typed time was understood, or says it wasn't.</summary>
    private void UpdateCustomPreview()
    {
        bool until = SelectedCustomMode == CustomMode.Until;
        CustomPlaceholder.Text = until ? "11:30 م" : "1:30";

        var now = DateTime.Now;
        if (CustomTimeBox.Text.Trim().Length == 0)
        {
            CustomPreview.Text = until
                ? "اكتب ساعة الانتهاء: 11:30 م أو 23:30 أو 7 ص"
                : "اكتب المدة: 1:30 تعني ساعة ونصف، و 90 تعني 90 دقيقة";
            CustomPreview.Foreground = Res("InkFaintBrush");
        }
        else if (TimeInput.TryResolve(SelectedCustomMode, CustomTimeBox.Text, now, out var end))
        {
            CustomPreview.Text = until
                ? $"بعد {TimeInput.FormatSpan(end - now)} · الساعة {FormatClock(end)}{DayNote(end)}"
                : $"{TimeInput.FormatSpan(end - now)} · حتى الساعة {FormatClock(end)}{DayNote(end)}";
            CustomPreview.Foreground = Res("InkDimBrush");
        }
        else
        {
            CustomPreview.Text = until
                ? "لم أفهم الساعة. جرّب 11:30 م أو 23:30"
                : "لم أفهم المدة. جرّب 1:30 أو 90 (حتى 7 أيام)";
            CustomPreview.Foreground = Res("AlertBrush");
        }
    }

    private static string DayNote(DateTime end) =>
        end.Date == DateTime.Today ? "" : end.Date == DateTime.Today.AddDays(1) ? " غداً" : $" يوم {end.ToString("dddd", Arabic)}";

    // ---------- Drawing ----------

    private void UpdateUi()
    {
        bool warning = _warnEndsAt is not null;
        LampFace.Fill = Res(warning ? "LampWarnFill" : _active ? "LampOnFill" : "LampOffFill");
        Progress.Stroke = Res(warning ? "AlertBrush" : "LampBrush");
        EndActionChips.IsEnabled = IsTimed;
        EndActionHint.Text = IsTimed ? "" : "تعمل مع مدة محددة فقط";
        CustomPanel.Visibility = IsCustom ? Visibility.Visible : Visibility.Collapsed;
        if (IsCustom) UpdateCustomPreview();
        LampIcon.Fill = Res(_active ? "OnLampInkBrush" : "LampBrush");
        BigText.Foreground = Res(_active ? "OnLampInkBrush" : "InkBrush");
        SmallText.Foreground = Res(_active ? "OnLampInkSoftBrush" : "InkDimBrush");
        Ambient.Opacity = _active ? 1.0 : 0.2;
        SetAirWarmth(_active ? 1 : 0);
        ExtendButton.Visibility = _active && _endsAt is not null ? Visibility.Visible : Visibility.Collapsed;
        LampButton.ToolTip = _active ? "إيقاف السهر" : "بدء السهر";
        System.Windows.Automation.AutomationProperties.SetName(LampButton, _active ? "إيقاف السهر" : "بدء السهر");
        StatusLine.Text = DescribeState();
        SetBreathing(_active);
        _tray.SetState(_active, TrayText());
        UpdateDial();
    }

    private void UpdateDial()
    {
        if (!_active)
        {
            SetFaceText("مُطفأ", "اضغط لتبدأ السهر", digits: false);
            SetRing(0);
            return;
        }

        if (_endsAt is not DateTime end)
        {
            SetFaceText("∞", "سهران بلا توقف", digits: true);
            SetRing(1);
            return;
        }

        if (_warnEndsAt is DateTime warnEnd)
        {
            var warnLeft = Remaining(warnEnd);
            SetFaceText(FormatCountdown(warnLeft), $"{EndActions.Name(SelectedEndAction)} · اضغط للإلغاء", digits: true);
            SetRing(warnLeft.TotalSeconds / WarningSeconds);
            return;
        }

        var left = Remaining(end);
        var total = end - _startedAt;
        var action = PlannedEndAction;
        var caption = action == EndAction.None
            ? $"حتى {FormatClock(end)}"
            : $"{EndActions.Name(action)} عند {FormatClock(end)}";
        SetFaceText(FormatCountdown(left), caption, digits: true);
        SetRing(total.TotalSeconds > 0 ? left.TotalSeconds / total.TotalSeconds : 0);
    }

    private static TimeSpan Remaining(DateTime until)
    {
        var left = until - DateTime.Now;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        return TimeSpan.FromSeconds(Math.Ceiling(left.TotalSeconds));
    }

    private void SetFaceText(string big, string small, bool digits)
    {
        BigText.Text = big;
        BigText.FontFamily = Res<FontFamily>(digits ? "DigitFont" : "BodyFont");
        BigText.FontWeight = digits ? FontWeights.SemiBold : FontWeights.Bold;
        BigText.FlowDirection = digits ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
        SmallText.Text = small;
    }

    /// <summary>Fills the ring and lights the minute ticks for the share of time still left.</summary>
    private void SetRing(double fraction)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        double units = Math.PI * (DialDiameter - RingThickness) / RingThickness;

        Progress.Visibility = fraction > 0.002 ? Visibility.Visible : Visibility.Hidden;
        Progress.StrokeDashArray = fraction >= 0.999 ? null : new DoubleCollection { fraction * units, units + 1 };

        var lit = Res("TickLitBrush");
        var dim = Res("TickBrush");
        for (int i = 0; i < _ticks.Count; i++)
            _ticks[i].Stroke = _active && i < fraction * _ticks.Count ? lit : dim;
    }

    private void DrawTicks()
    {
        double c = DialDiameter / 2;
        for (int i = 0; i < 60; i++)
        {
            bool major = i % 5 == 0;
            double angle = i * Math.PI / 30;
            double inner = major ? 86 : 91;
            const double outer = 97;
            var tick = new Line
            {
                X1 = c + inner * Math.Sin(angle),
                Y1 = c - inner * Math.Cos(angle),
                X2 = c + outer * Math.Sin(angle),
                Y2 = c - outer * Math.Cos(angle),
                StrokeThickness = major ? 2 : 1,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Stroke = Res("TickBrush"),
            };
            _ticks.Add(tick);
            Ticks.Children.Add(tick);
        }
    }

    private Storyboard BuildBreathing()
    {
        var pulse = new DoubleAnimation(0.28, 0.62, TimeSpan.FromSeconds(2.8))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Storyboard.SetTarget(pulse, Glow);
        Storyboard.SetTargetProperty(pulse, new PropertyPath(OpacityProperty));
        var storyboard = new Storyboard();
        storyboard.Children.Add(pulse);
        return storyboard;
    }

    private double _airWarmthTarget = -1;

    /// <summary>The air warms up over a second or so when the lamp lights, and cools when it goes out.</summary>
    private void SetAirWarmth(double target)
    {
        if (target == _airWarmthTarget) return;
        bool first = _airWarmthTarget < 0;
        _airWarmthTarget = target;

        if (first || !SystemParameters.ClientAreaAnimation)
        {
            Air.BeginAnimation(Controls.AirLayer.WarmthProperty, null);
            Air.Warmth = target;
            return;
        }
        Air.BeginAnimation(Controls.AirLayer.WarmthProperty,
            new DoubleAnimation(target, TimeSpan.FromSeconds(1.4)) { EasingFunction = new SineEase() });
    }

    private void SetBreathing(bool on)
    {
        if (on == _breathingOn) return;
        _breathingOn = on;

        if (!on)
        {
            _breathing.Stop(this);
            Glow.Opacity = 0;
        }
        else if (SystemParameters.ClientAreaAnimation)
        {
            _breathing.Begin(this, true);
        }
        else
        {
            Glow.Opacity = 0.45; // reduced motion: a steady glow
        }
    }

    // ---------- Text ----------

    private string DescribeState()
    {
        if (!_active)
        {
            return PlannedEndAction == EndAction.None
                ? "حاسوبك يتبع إعدادات الطاقة المعتادة"
                : $"عند انتهاء المدة: {EndActions.Name(PlannedEndAction)}";
        }

        if (_warnEndsAt is not null)
            return $"{EndActions.Name(SelectedEndAction)} بعد أقل من دقيقة — مدّد أو اضغط المصباح للإلغاء";

        var parts = new List<string>();
        if (KeepSystemToggle.IsChecked == true) parts.Add("لا سكون");
        if (BlockHibernateToggle.IsChecked == true) parts.Add("لا سبات");
        if (KeepDisplayToggle.IsChecked == true) parts.Add("الشاشة مضاءة");
        if (BlockShutdownToggle.IsChecked == true) parts.Add("الإطفاء محجوب");
        if (OverrideButtonsToggle.IsChecked == true) parts.Add("أزرار الطاقة معطّلة");
        return parts.Count == 0 ? "لا حماية مفعّلة — فعّل خياراً من الأسفل" : string.Join("  ·  ", parts);
    }

    private string TrayText()
    {
        if (!_active) return "سهران — متوقف";
        if (_endsAt is not DateTime end) return "سهران — بلا حد";
        return PlannedEndAction == EndAction.None
            ? $"سهران — حتى {FormatClock(end)}"
            : $"سهران — {EndActions.Name(PlannedEndAction)} عند {FormatClock(end)}";
    }

    private void Log(string text, bool alert = false)
    {
        LogText.Text = $"{FormatClock(DateTime.Now)}  ·  {text}";
        LogText.Foreground = Res(alert ? "AlertBrush" : "InkDimBrush");
        LogDot.Fill = Res(alert ? "AlertBrush" : _active ? "LampBrush" : "InkFaintBrush");
        if (alert && !IsVisible) _tray.Notify("سهران", text);
    }

    private static string FormatClock(DateTime time) => time.ToString("h:mm tt", Arabic);

    private static string FormatCountdown(TimeSpan t) =>
        t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes:00}:{t.Seconds:00}";

    private Brush Res(string key) => (Brush)FindResource(key);

    private T Res<T>(string key) => (T)FindResource(key);
}
