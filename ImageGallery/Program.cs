using ImageGallery.Services;

var auth = new AuthService();
var server = new WebServer(auth);
var tray = new TrayService();

tray.OnExit += () =>
{
    server.Stop();
    tray.Dispose();
    Environment.Exit(0);
};

server.Start();
tray.Initialize();

Log("Приложение запущено");

Application.Run();

static void Log(string message)
{
    var logPath = Path.Combine(AppContext.BaseDirectory, "app.log");
    File.AppendAllText(logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}\n");
}