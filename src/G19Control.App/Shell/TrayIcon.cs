using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using G19Control.App.Localization;

namespace G19Control.App.Shell;

/// <summary>
/// Tray icon for the running app. Uses the WinForms <see cref="NotifyIcon"/> that ships with the
/// Windows Desktop runtime, so no extra package is needed.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _notify;
    private readonly Icon _icon;
    private readonly ToolStripMenuItem _autostartItem;
    private readonly ToolStripMenuItem _openItem;
    private readonly ToolStripMenuItem _editorItem;
    private readonly ToolStripMenuItem _exitItem;

    public TrayIcon(bool autostart)
    {
        _icon = CreateIcon();

        _openItem = new ToolStripMenuItem { Text = UiLanguage.T("Fenster öffnen") };
        _openItem.Click += (_, _) => OpenRequested?.Invoke();
        _editorItem = new ToolStripMenuItem { Text = UiLanguage.T("Makro-Editor") };
        _editorItem.Click += (_, _) => EditorRequested?.Invoke();
        _autostartItem = new ToolStripMenuItem { CheckOnClick = true, Checked = autostart };
        _autostartItem.Click += (_, _) => AutostartChanged?.Invoke(_autostartItem.Checked);
        _exitItem = new ToolStripMenuItem { Text = UiLanguage.T("Beenden") };
        _exitItem.Click += (_, _) => ExitRequested?.Invoke();

        var menu = new ContextMenuStrip();
        menu.Items.Add(_openItem);
        menu.Items.Add(_editorItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_autostartItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_exitItem);
        UiLanguage.Changed += RefreshTexts;
        RefreshTexts();

        _notify = new NotifyIcon
        {
            Icon = _icon,
            Text = "G19 Control",
            Visible = true,
            ContextMenuStrip = menu,
        };

        _notify.DoubleClick += (_, _) => OpenRequested?.Invoke();
    }

    public event Action? OpenRequested;

    public event Action? EditorRequested;

    public event Action? ExitRequested;

    public event Action<bool>? AutostartChanged;

    public void SetAutostart(bool enabled) => _autostartItem.Checked = enabled;

    public void ShowMessage(string title, string text) =>
        _notify.ShowBalloonTip(2500, title, text, ToolTipIcon.Info);

    private void RefreshTexts()
    {
        _openItem.Text = UiLanguage.T("Fenster öffnen");
        _editorItem.Text = UiLanguage.T("Makro-Editor");
        _autostartItem.Text = UiLanguage.T("Mit Windows starten");
        _exitItem.Text = UiLanguage.T("Beenden");
    }

    /// <summary>Draws a small dark tile with a cyan "G" so the icon needs no file on disk.</summary>
    private static Icon CreateIcon()
    {
        using var bitmap = new Bitmap(32, 32);

        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            graphics.Clear(Color.FromArgb(0x1B, 0x1B, 0x1F));

            using var background = new SolidBrush(Color.FromArgb(0x4F, 0xC3, 0xF7));
            graphics.FillEllipse(background, 2, 2, 28, 28);

            using var font = new Font("Segoe UI", 17, FontStyle.Bold, GraphicsUnit.Pixel);
            using var text = new SolidBrush(Color.FromArgb(0x14, 0x14, 0x18));
            var size = graphics.MeasureString("G", font);
            graphics.DrawString("G", font, text, (32 - size.Width) / 2, (32 - size.Height) / 2);
        }

        var handle = bitmap.GetHicon();

        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    public void Dispose()
    {
        UiLanguage.Changed -= RefreshTexts;
        _notify.Visible = false;
        _notify.Dispose();
        _icon.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);
}
