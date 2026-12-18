namespace GamingMonitor.Ui;

using GamingMonitor.Infrastructure;
using Microsoft.Win32;
using Serilog;
using System.Reflection;
using System.Runtime.InteropServices;

public partial class SettingsForm : Form
{
    private static readonly Color BgColor = Color.FromArgb(32, 32, 32);
    private static readonly Color PanelColor = Color.FromArgb(45, 45, 45);
    private static readonly Color TextColor = Color.FromArgb(243, 243, 243);
    private static readonly Color SecondaryColor = Color.FromArgb(160, 160, 160);
    private static readonly Color AccentColor = Color.FromArgb(76, 194, 255);
    private static readonly Color GamingColor = Color.FromArgb(108, 203, 95);

    private readonly Func<StateSnapshot> _getState;
    private readonly TrackBar _thresholdSlider;
    private readonly Label _valueLabel;
    private readonly TrackBar _afkSlider;
    private readonly Label _afkValueLabel;
    private readonly TrackBar _shutdownSlider;
    private readonly Label _shutdownValueLabel;
    private static readonly int[] ShutdownMinuteOptions = { 1, 2, 5, 10 };
    private readonly Label _stateDot;
    private readonly Label _stateLabel;
    private readonly Label _stateDetail;
    private readonly Label _gpuLoadValue;
    private readonly ToolTip _toolTip;
    private readonly System.Windows.Forms.Timer _refreshTimer;
    private NativeMethods.LowLevelMouseProc? _mouseHookProc;
    private IntPtr _mouseHook = IntPtr.Zero;

    public SettingsForm(Func<StateSnapshot> getState)
    {
        _getState = getState;

        // All sizes below are in 96-DPI pixels while fonts are in points
        // (already DPI-sized). Without DPI autoscaling the text grew at
        // 125-150% but the layout did not, cutting off the footer.
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(360, 440);
        BackColor = BgColor;
        ForeColor = TextColor;
        TopMost = true;
        ShowInTaskbar = false;
        KeyPreview = true;

        // Header
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 84,
            BackColor = BgColor
        };

        _stateDot = new Label
        {
            Text = "●",
            Location = new Point(20, 14),
            AutoSize = true,
            Font = new Font("Segoe UI", 15, FontStyle.Regular),
            ForeColor = SecondaryColor,
            BackColor = BgColor
        };

        var titleLabel = new Label
        {
            Text = "Gaming Monitor",
            Location = new Point(44, 12),
            AutoSize = true,
            Font = new Font("Segoe UI", 15, FontStyle.Bold),
            ForeColor = TextColor,
            BackColor = BgColor
        };

        _stateLabel = new Label
        {
            Location = new Point(20, 52),
            AutoSize = true,
            // Game names can contain '&': show it, not a mnemonic underline.
            UseMnemonic = false,
            Font = new Font("Segoe UI", 11, FontStyle.Regular),
            ForeColor = TextColor,
            BackColor = BgColor
        };

        _stateDetail = new Label
        {
            // No Anchor.Right here: the header panel has no final width yet
            // when children are added, so anchoring throws the label off-screen.
            // The form is not resizable, fixed coordinates are safe.
            Location = new Point(170, 52),
            Size = new Size(170, 22),
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Segoe UI", 9, FontStyle.Regular),
            ForeColor = SecondaryColor,
            BackColor = BgColor
        };

        header.Controls.Add(titleLabel);
        header.Controls.Add(_stateDot);
        header.Controls.Add(_stateLabel);
        header.Controls.Add(_stateDetail);

        // Current GPU load row
        var gpuCaption = new Label
        {
            Text = "GPU load",
            AutoSize = true,
            Font = new Font("Segoe UI", 10, FontStyle.Regular),
            ForeColor = SecondaryColor,
            BackColor = BgColor,
            Margin = Padding.Empty
        };

        _gpuLoadValue = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Font = new Font("Segoe UI", 11, FontStyle.Bold),
            ForeColor = TextColor,
            BackColor = BgColor,
            Margin = Padding.Empty
        };

        // Threshold row: caption on the left, value and info badge on the right
        var thresholdCaption = new Label
        {
            Text = "GPU activity threshold",
            AutoSize = true,
            Font = new Font("Segoe UI", 10, FontStyle.Regular),
            ForeColor = SecondaryColor,
            BackColor = BgColor,
            Margin = Padding.Empty
        };

        _valueLabel = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Font = new Font("Segoe UI", 11, FontStyle.Bold),
            ForeColor = AccentColor,
            BackColor = BgColor,
            Margin = Padding.Empty
        };

        var infoLabel = new Label
        {
            Text = "\U0001F6C8", // U+1F6C8, present in Segoe UI Symbol
            AutoSize = true,
            Font = new Font("Segoe UI Symbol", 10, FontStyle.Regular),
            ForeColor = SecondaryColor,
            BackColor = BgColor,
            Cursor = Cursors.Hand,
            Margin = new Padding(6, 0, 0, 0)
        };

        var captionFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = BgColor,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        captionFlow.Controls.Add(thresholdCaption);
        captionFlow.Controls.Add(infoLabel);

        _toolTip = new ToolTip
        {
            InitialDelay = 200,
            ReshowDelay = 100,
            AutoPopDelay = 10000,
            ShowAlways = true
        };
        _toolTip.SetToolTip(infoLabel, "'Gaming' status is triggered when GPU load exceeds this value.");

        _thresholdSlider = new TrackBar
        {
            Minimum = (int)AppSettings.MinGpuThresholdPercent,
            Maximum = (int)AppSettings.MaxGpuThresholdPercent,
            TickFrequency = 5,
            LargeChange = 10,
            SmallChange = 5,
            Value = (int)AppSettings.GpuThresholdPercent,
            Dock = DockStyle.Fill,
            BackColor = BgColor,
            Margin = new Padding(0, 4, 0, 0)
        };
        _thresholdSlider.Scroll += ThresholdSlider_Scroll;

        // Footer
        var versionLabel = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Font = new Font("Segoe UI", 9, FontStyle.Regular),
            ForeColor = SecondaryColor,
            BackColor = BgColor,
            Margin = Padding.Empty
        };
        Version? appVersion = Assembly.GetExecutingAssembly().GetName().Version;
        versionLabel.Text = appVersion != null ? $"v{appVersion.Major}.{appVersion.Minor}.{appVersion.Build}" : "v?";

        var closeButton = new Button
        {
            Text = "Close",
            Size = new Size(76, 30),
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty,
            FlatStyle = FlatStyle.Flat,
            BackColor = PanelColor,
            ForeColor = TextColor,
            Font = new Font("Segoe UI", 9, FontStyle.Regular)
        };
        closeButton.FlatAppearance.BorderColor = Color.FromArgb(80, 80, 80);
        closeButton.Click += (s, e) => Close();

        var notificationsCheck = new CheckBox
        {
            Text = "Show state notifications",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Font = new Font("Segoe UI", 9, FontStyle.Regular),
            ForeColor = TextColor,
            BackColor = BgColor,
            Margin = Padding.Empty,
            Checked = AppSettings.ShowStateNotifications
        };
        notificationsCheck.CheckedChanged += (s, e) => AppSettings.ShowStateNotifications = notificationsCheck.Checked;

        var autoStartCheck = new CheckBox
        {
            Text = "Start with Windows",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Font = new Font("Segoe UI", 9, FontStyle.Regular),
            ForeColor = TextColor,
            BackColor = BgColor,
            Margin = Padding.Empty,
            Checked = AutoStart.IsEnabled()
        };
        autoStartCheck.CheckedChanged += (s, e) => AutoStart.SetEnabled(autoStartCheck.Checked);

        // Body grid: captions on the left, values right-aligned in one column
        var afkCaption = new Label
        {
            Text = "AFK timeout",
            AutoSize = true,
            Font = new Font("Segoe UI", 10, FontStyle.Regular),
            ForeColor = SecondaryColor,
            BackColor = BgColor,
            Margin = Padding.Empty
        };

        var afkInfo = new Label
        {
            Text = "\U0001F6C8", // U+1F6C8, present in Segoe UI Symbol
            AutoSize = true,
            Font = new Font("Segoe UI Symbol", 10, FontStyle.Regular),
            ForeColor = SecondaryColor,
            BackColor = BgColor,
            Cursor = Cursors.Hand,
            Margin = new Padding(6, 0, 0, 0)
        };

        var afkFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = BgColor,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        afkFlow.Controls.Add(afkCaption);
        afkFlow.Controls.Add(afkInfo);
        _toolTip.SetToolTip(afkInfo, "Forces 'Idle' from 'Gaming' after period without keyboard, mouse or gamepad input.");

        _afkValueLabel = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Font = new Font("Segoe UI", 11, FontStyle.Bold),
            ForeColor = AccentColor,
            BackColor = BgColor,
            Margin = Padding.Empty
        };

        _afkSlider = new TrackBar
        {
            Minimum = 1,
            Maximum = 7,
            TickFrequency = 1,
            LargeChange = 1,
            SmallChange = 1,
            Value = AfkSliderPosition(AppSettings.AfkTimeoutMinutes),
            Dock = DockStyle.Fill,
            BackColor = BgColor,
            Margin = new Padding(0, 4, 0, 0)
        };
        _afkSlider.Scroll += AfkSlider_Scroll;

        var shutdownCaption = new Label
        {
            Text = "PC off after download",
            AutoSize = true,
            Font = new Font("Segoe UI", 10, FontStyle.Regular),
            ForeColor = SecondaryColor,
            BackColor = BgColor,
            Margin = Padding.Empty
        };

        var shutdownInfo = new Label
        {
            Text = "\U0001F6C8", // U+1F6C8, present in Segoe UI Symbol
            AutoSize = true,
            Font = new Font("Segoe UI Symbol", 10, FontStyle.Regular),
            ForeColor = SecondaryColor,
            BackColor = BgColor,
            Cursor = Cursors.Hand,
            Margin = new Padding(6, 0, 0, 0)
        };

        var shutdownFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = BgColor,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        shutdownFlow.Controls.Add(shutdownCaption);
        shutdownFlow.Controls.Add(shutdownInfo);
        _toolTip.SetToolTip(shutdownInfo, "When downloads finish, wait this long in silence, then shut the PC down. Any input cancels it.");

        _shutdownValueLabel = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Font = new Font("Segoe UI", 11, FontStyle.Bold),
            ForeColor = AccentColor,
            BackColor = BgColor,
            Margin = Padding.Empty
        };

        _shutdownSlider = new TrackBar
        {
            Minimum = 1,
            Maximum = ShutdownMinuteOptions.Length + 1,
            TickFrequency = 1,
            LargeChange = 1,
            SmallChange = 1,
            Value = ShutdownSliderPosition(AppSettings.ShutdownGraceMinutes),
            Dock = DockStyle.Fill,
            BackColor = BgColor,
            Margin = new Padding(0, 4, 0, 0)
        };
        _shutdownSlider.Scroll += ShutdownSlider_Scroll;

        var grid = new TableLayoutPanel
        {
            Location = new Point(20, 96),
            Size = new Size(320, 334),
            ColumnCount = 2,
            RowCount = 10,
            BackColor = BgColor,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 38f));

        grid.Controls.Add(gpuCaption, 0, 0);
        grid.Controls.Add(_gpuLoadValue, 1, 0);
        grid.Controls.Add(captionFlow, 0, 1);
        grid.Controls.Add(_valueLabel, 1, 1);
        grid.Controls.Add(_thresholdSlider, 0, 2);
        grid.SetColumnSpan(_thresholdSlider, 2);
        grid.Controls.Add(afkFlow, 0, 3);
        grid.Controls.Add(_afkValueLabel, 1, 3);
        grid.Controls.Add(_afkSlider, 0, 4);
        grid.SetColumnSpan(_afkSlider, 2);
        grid.Controls.Add(shutdownFlow, 0, 5);
        grid.Controls.Add(_shutdownValueLabel, 1, 5);
        grid.Controls.Add(_shutdownSlider, 0, 6);
        grid.SetColumnSpan(_shutdownSlider, 2);
        grid.Controls.Add(notificationsCheck, 0, 7);
        grid.SetColumnSpan(notificationsCheck, 2);
        grid.Controls.Add(autoStartCheck, 0, 8);
        grid.SetColumnSpan(autoStartCheck, 2);
        grid.Controls.Add(versionLabel, 0, 9);
        grid.Controls.Add(closeButton, 1, 9);

        Controls.Add(header);
        Controls.Add(grid);
        ResumeLayout(false);
        PerformLayout();

        UpdateValueLabel();
        UpdateAfkValueLabel();
        UpdateShutdownValueLabel();
        UpdateStatus();

        _refreshTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _refreshTimer.Tick += RefreshTimer_Tick;
        _refreshTimer.Start();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int CS_DROPSHADOW = 0x00020000;
            CreateParams cp = base.CreateParams;
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        // Position near the tray, above the taskbar
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        // Never above the top edge, even on a short screen.
        int margin = LogicalToDeviceUnits(16);
        Location = new Point(
            Math.Max(area.Left, area.Right - Width - margin),
            Math.Max(area.Top, area.Bottom - Height - margin));

        ApplyRoundedCorners();

        // Dismiss when clicking anywhere outside the flyout
        _mouseHookProc = MouseHookCallback;
        _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseHookProc, NativeMethods.GetModuleHandle(null), 0);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ApplyRoundedCorners();
    }

    private void ApplyRoundedCorners()
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        IntPtr region = NativeMethods.CreateRoundRectRgn(0, 0, Width + 1, Height + 1, 12, 12);
        Region?.Dispose();
        Region = Region.FromHrgn(region);
        NativeMethods.DeleteObject(region);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        // IsHandleCreated: BeginInvoke throws once the handle is gone, and an
        // exception must never escape a native hook callback.
        if (nCode >= 0 && !IsDisposed && IsHandleCreated &&
            (wParam == (IntPtr)NativeMethods.WM_LBUTTONDOWN || wParam == (IntPtr)NativeMethods.WM_RBUTTONDOWN || wParam == (IntPtr)NativeMethods.WM_MBUTTONDOWN))
        {
            NativeMethods.POINT pt = Marshal.PtrToStructure<NativeMethods.POINT>(lParam);
            if (!Bounds.Contains(pt.X, pt.Y))
            {
                try
                {
                    BeginInvoke(Close);
                }
                catch (InvalidOperationException)
                {
                    // Handle destroyed between the check and the call.
                }
            }
        }

        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        // Flyout behavior: close when focus moves elsewhere
        Close();
        base.OnDeactivate(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            Close();
        }
        base.OnKeyDown(e);
    }

    private void ThresholdSlider_Scroll(object? sender, EventArgs e)
    {
        // Snap to 5% steps, since mouse drag can stop on any value
        int snapped = (int)Math.Round(_thresholdSlider.Value / 5.0) * 5;
        snapped = Math.Clamp(snapped, _thresholdSlider.Minimum, _thresholdSlider.Maximum);
        if (snapped != _thresholdSlider.Value)
        {
            _thresholdSlider.Value = snapped;
        }

        AppSettings.GpuThresholdPercent = snapped;
        UpdateValueLabel();
    }

    /// <summary>
    /// Maps AFK timeout minutes to slider position: 1-6 hours, 7 means Never.
    /// </summary>
    private static int AfkSliderPosition(int minutes)
    {
        if (minutes <= 0)
        {
            return 7;
        }

        return Math.Clamp((int)Math.Round(minutes / 60.0), 1, 6);
    }

    private void AfkSlider_Scroll(object? sender, EventArgs e)
    {
        AppSettings.AfkTimeoutMinutes = _afkSlider.Value >= 7 ? 0 : _afkSlider.Value * 60;
        UpdateAfkValueLabel();
    }

    private void UpdateAfkValueLabel()
    {
        _afkValueLabel.Text = AppSettings.AfkTimeoutMinutes <= 0
            ? "Never"
            : $"{AppSettings.AfkTimeoutMinutes / 60}h";
    }

    /// <summary>
    /// Maps shutdown grace minutes to slider position: 1, 2, 5, 10, Never.
    /// </summary>
    private static int ShutdownSliderPosition(int minutes)
    {
        if (minutes <= 0)
        {
            return ShutdownMinuteOptions.Length + 1;
        }

        int best = 0;
        for (int i = 1; i < ShutdownMinuteOptions.Length; i++)
        {
            if (Math.Abs(ShutdownMinuteOptions[i] - minutes) < Math.Abs(ShutdownMinuteOptions[best] - minutes))
            {
                best = i;
            }
        }

        return best + 1;
    }

    private void ShutdownSlider_Scroll(object? sender, EventArgs e)
    {
        AppSettings.ShutdownGraceMinutes = _shutdownSlider.Value > ShutdownMinuteOptions.Length
            ? 0
            : ShutdownMinuteOptions[_shutdownSlider.Value - 1];
        UpdateShutdownValueLabel();
    }

    private void UpdateShutdownValueLabel()
    {
        _shutdownValueLabel.Text = AppSettings.ShutdownGraceMinutes <= 0
            ? "Never"
            : $"{AppSettings.ShutdownGraceMinutes}m";
    }

    private void RefreshTimer_Tick(object? sender, EventArgs e)
    {
        UpdateStatus();
    }

    private void UpdateValueLabel()
    {
        _valueLabel.Text = $"{AppSettings.GpuThresholdPercent:F0}%";
    }

    private static string FormatDuration(DateTime since)
    {
        TimeSpan elapsed = DateTime.Now - since;
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        int hours = (int)elapsed.TotalHours;
        return hours > 0
            ? $"{hours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
            : $"{elapsed.Minutes}:{elapsed.Seconds:00}";
    }

    private void UpdateStatus()
    {
        StateSnapshot snapshot = _getState();
        _stateLabel.Text = snapshot.State == AppState.Idle ? "Idle" : snapshot.Reason;
        _stateDot.ForeColor = snapshot.State switch
        {
            AppState.Gaming => GamingColor,
            AppState.Downloading => AccentColor,
            _ => SecondaryColor
        };
        _stateDetail.Text = FormatDuration(snapshot.Since);
        _toolTip.SetToolTip(_stateDetail, $"{snapshot.State} · Since {snapshot.Since:HH:mm}");
        _toolTip.SetToolTip(_stateLabel, $"{snapshot.State} · Since {snapshot.Since:HH:mm}");

        _gpuLoadValue.Text = $"{snapshot.GpuUtilization:F0}%";
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (_mouseHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        _refreshTimer.Stop();
        _refreshTimer.Dispose();
        if (AppSettings.Save())
        {
            Log.Information($"[Settings] GPU threshold set to {AppSettings.GpuThresholdPercent:F0}%.");
        }
        base.OnFormClosed(e);
    }

    /// <summary>
    /// Windows autostart via HKCU Run key.
    /// </summary>
    private static class AutoStart
    {
        private const string ValueName = "GamingMonitor";
        private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

        public static bool IsEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                string? value = key?.GetValue(ValueName) as string;
                string? exe = Environment.ProcessPath;
                return !string.IsNullOrEmpty(value) &&
                    !string.IsNullOrEmpty(exe) &&
                    value.Trim('"').Equals(exe, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static void SetEnabled(bool enabled)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
                if (key == null)
                {
                    return;
                }

                if (enabled)
                {
                    string? exe = Environment.ProcessPath;
                    if (!string.IsNullOrEmpty(exe))
                    {
                        key.SetValue(ValueName, $"\"{exe}\"");
                        Log.Information("[Settings] Autostart enabled.");
                    }
                }
                else
                {
                    key.DeleteValue(ValueName, false);
                    Log.Information("[Settings] Autostart disabled.");
                }
            }
            catch (Exception ex)
            {
                Log.Error($"[Settings ERROR] Failed to update autostart: {ex.Message}");
            }
        }
    }

}
