using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace KisayolBot.Services;

/// <summary>
/// Sistem tepsisi (bildirim alanı) ikonu ve sağ tık menüsünü yönetir.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _openItem;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly ToolStripMenuItem _exitItem;

    private readonly Icon _activeIcon;
    private readonly Icon _pausedIcon;
    private bool _balloonShownOnce;

    public TrayIconService(bool initialPaused, bool initialStartupEnabled)
    {
        _activeIcon = CreateTrayIcon(Color.FromArgb(34, 197, 94), Color.FromArgb(79, 140, 255));
        _pausedIcon = CreateTrayIcon(Color.FromArgb(245, 158, 11), Color.FromArgb(100, 116, 139));

        _openItem = new ToolStripMenuItem("Paneli Aç")
        {
            Font = new Font(Control.DefaultFont, FontStyle.Bold)
        };
        _pauseItem = new ToolStripMenuItem();
        _startupItem = new ToolStripMenuItem("Başlangıçta Otomatik Başlat");
        _exitItem = new ToolStripMenuItem("Çıkış");

        _openItem.Click += (_, _) => OpenPanelRequested?.Invoke();
        _pauseItem.Click += (_, _) => TogglePauseRequested?.Invoke();
        _startupItem.Click += (_, _) => ToggleStartupRequested?.Invoke();
        _exitItem.Click += (_, _) => ExitRequested?.Invoke();

        _menu = new ContextMenuStrip();
        _menu.Items.AddRange(
        [
            _openItem,
            _pauseItem,
            _startupItem,
            new ToolStripSeparator(),
            _exitItem
        ]);

        _notifyIcon = new NotifyIcon
        {
            ContextMenuStrip = _menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                OpenPanelRequested?.Invoke();
            }
        };

        _notifyIcon.DoubleClick += (_, _) => OpenPanelRequested?.Invoke();

        UpdateState(initialPaused, initialStartupEnabled);
    }

    public event Action? OpenPanelRequested;
    public event Action? TogglePauseRequested;
    public event Action? ToggleStartupRequested;
    public event Action? ExitRequested;

    public void UpdateState(bool isPaused, bool startupEnabled)
    {
        _pauseItem.Text = isPaused ? "Devam Et" : "Duraklat";
        _startupItem.Checked = startupEnabled;
        _notifyIcon.Icon = isPaused ? _pausedIcon : _activeIcon;
        _notifyIcon.Text = isPaused
            ? "Kısayol Bot (Duraklatıldı)"
            : "Kısayol Bot (Aktif)";
    }

    public void ShowMinimizedBalloonOnce()
    {
        if (_balloonShownOnce)
        {
            return;
        }

        _balloonShownOnce = true;
        _notifyIcon.ShowBalloonTip(
            2500,
            "Kısayol Bot arka planda çalışıyor",
            "Kısayollarınız aktif. Paneli açmak için tepsi ikonuna tıklayın.",
            ToolTipIcon.Info);
    }

    private static Icon CreateTrayIcon(Color accentColor, Color baseColor)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(24, 29, 40));
            g.FillEllipse(bgBrush, 1, 1, 30, 30);

            using var borderPen = new Pen(baseColor, 2.2f);
            g.DrawEllipse(borderPen, 2, 2, 28, 28);

            // Yıldırım / hızlı yapıştırma sembolü
            using var boltBrush = new SolidBrush(Color.White);
            var boltPoints = new[]
            {
                new PointF(17.5f, 6.5f),
                new PointF(10.5f, 17f),
                new PointF(15.5f, 17f),
                new PointF(14.0f, 25.5f),
                new PointF(21.5f, 14.5f),
                new PointF(16.5f, 14.5f)
            };
            g.FillPolygon(boltBrush, boltPoints);

            // Sağ alt durum noktası
            using var statusBrush = new SolidBrush(accentColor);
            g.FillEllipse(statusBrush, 21, 21, 9, 9);
            using var statusRing = new Pen(Color.FromArgb(18, 21, 28), 1.5f);
            g.DrawEllipse(statusRing, 21, 21, 9, 9);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            Win32Native.DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _activeIcon.Dispose();
        _pausedIcon.Dispose();
    }
}
