namespace ImageGallery.Services;

public class TrayService : IDisposable
{
    private NotifyIcon? _icon;
    private ContextMenuStrip? _menu;

    public void Initialize()
    {
        _menu = new ContextMenuStrip();
        var exitItem = new ToolStripMenuItem("Выход");
        exitItem.Click += (_, _) => OnExit?.Invoke();
        _menu.Items.Add(exitItem);

        _icon = new NotifyIcon
        {
            Text = "ImageGallery - порт 5000",
            ContextMenuStrip = _menu,
            Visible = true
        };

        using var bmp = new System.Drawing.Bitmap(16, 16);
        using var g = System.Drawing.Graphics.FromImage(bmp);
        g.Clear(System.Drawing.Color.DodgerBlue);
        var hIcon = bmp.GetHicon();
        _icon.Icon = System.Drawing.Icon.FromHandle(hIcon);
    }

    public event Action? OnExit;

    public void Dispose()
    {
        if (_icon != null) _icon.Visible = false;
        _icon?.Dispose();
        _menu?.Dispose();
    }
}