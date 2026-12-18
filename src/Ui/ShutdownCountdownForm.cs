namespace GamingMonitor.Ui;

using GamingMonitor.Infrastructure;
using System.Media;

/// <summary>
/// Always-on-top window for the final shutdown countdown. Toasts are
/// silently held back by Do Not Disturb / Focus Assist, a plain window is
/// not. Shown without taking focus, so it never eats keystrokes.
/// </summary>
public sealed class ShutdownCountdownForm : Form
{
    private static readonly Color BgColor = Color.FromArgb(32, 32, 32);
    private static readonly Color PanelColor = Color.FromArgb(45, 45, 45);
    private static readonly Color TextColor = Color.FromArgb(243, 243, 243);
    private static readonly Color SecondaryColor = Color.FromArgb(160, 160, 160);
    private static readonly Color WarningColor = Color.FromArgb(255, 185, 0);

    private readonly long _endsAtMs;
    private readonly Action _cancel;
    private readonly Label _countdownLabel;
    private readonly System.Windows.Forms.Timer _timer;

    /// <param name="endsAtMs">Countdown end on the Environment.TickCount64 scale.</param>
    /// <param name="cancel">Cancels the shutdown. Called on the UI thread.</param>
    public ShutdownCountdownForm(long endsAtMs, Action cancel)
    {
        _endsAtMs = endsAtMs;
        _cancel = cancel;

        // Sizes in 96-DPI pixels, scaled like the settings flyout.
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;

        Text = "Gaming Monitor - shutdown";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(360, 150);
        BackColor = BgColor;
        ForeColor = TextColor;
        TopMost = true;
        ShowInTaskbar = true;

        var titleLabel = new Label
        {
            Text = "Download finished. Shutting down.",
            Location = new Point(20, 16),
            AutoSize = true,
            Font = new Font("Segoe UI", 11, FontStyle.Bold),
            ForeColor = WarningColor,
            BackColor = BgColor
        };

        _countdownLabel = new Label
        {
            Location = new Point(20, 48),
            AutoSize = true,
            Font = new Font("Segoe UI", 15, FontStyle.Regular),
            ForeColor = TextColor,
            BackColor = BgColor
        };

        var hintLabel = new Label
        {
            Text = "Gaming Monitor",
            Location = new Point(20, 112),
            AutoSize = true,
            Font = new Font("Segoe UI", 9, FontStyle.Regular),
            ForeColor = SecondaryColor,
            BackColor = BgColor
        };

        var cancelButton = new Button
        {
            Text = "Cancel",
            Location = new Point(244, 104),
            Size = new Size(96, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = PanelColor,
            ForeColor = TextColor,
            Font = new Font("Segoe UI", 10, FontStyle.Bold)
        };
        cancelButton.FlatAppearance.BorderColor = WarningColor;
        cancelButton.Click += (s, e) =>
        {
            _cancel();
            Close();
        };

        Controls.Add(titleLabel);
        Controls.Add(_countdownLabel);
        Controls.Add(hintLabel);
        Controls.Add(cancelButton);
        ResumeLayout(false);
        PerformLayout();

        UpdateCountdown();
        _timer = new System.Windows.Forms.Timer { Interval = 250 };
        _timer.Tick += (s, e) => UpdateCountdown();
        _timer.Start();
    }

    // Visible on top without stealing focus from whatever has it.
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int CS_DROPSHADOW = 0x00020000;
            const int WS_EX_TOPMOST = 0x00000008;
            CreateParams cp = base.CreateParams;
            cp.ClassStyle |= CS_DROPSHADOW;
            cp.ExStyle |= WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        // Bottom-right of the primary screen, above the taskbar, where
        // toasts normally appear.
        var area = Screen.PrimaryScreen?.WorkingArea ?? Screen.GetWorkingArea(this);
        int margin = LogicalToDeviceUnits(16);
        Location = new Point(
            Math.Max(area.Left, area.Right - Width - margin),
            Math.Max(area.Top, area.Bottom - Height - margin));

        ApplyRoundedCorners();

        try
        {
            SystemSounds.Exclamation.Play();
        }
        catch { }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Stop();
        _timer.Dispose();
        base.OnFormClosed(e);
    }

    private void UpdateCountdown()
    {
        long remainingMs = _endsAtMs - Environment.TickCount64;
        _countdownLabel.Text = remainingMs > 0
            ? $"Shutdown in {(int)Math.Ceiling(remainingMs / 1000.0)} s"
            : "Shutting down...";
    }

    private void ApplyRoundedCorners()
    {
        int radius = LogicalToDeviceUnits(16);
        IntPtr region = NativeMethods.CreateRoundRectRgn(0, 0, Width + 1, Height + 1, radius, radius);
        if (region == IntPtr.Zero)
        {
            return;
        }

        try
        {
            Region = Region.FromHrgn(region);
        }
        finally
        {
            NativeMethods.DeleteObject(region);
        }
    }
}
