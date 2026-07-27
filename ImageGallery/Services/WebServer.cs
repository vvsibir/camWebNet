using System.Net;
using System.Text;

namespace ImageGallery.Services;

public class WebServer : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly AuthService _auth;
    private readonly string _folder1;
    private readonly string _folder2;
    private const int Port = 5000;
    private static readonly string[] ImageExts = [".jpg", ".jpeg", ".png", ".gif", ".bmp"];

    public WebServer(AuthService auth)
    {
        _auth = auth;
        var baseDir = AppContext.BaseDirectory;
        _folder1 = Path.Combine(baseDir, "Images1");
        _folder2 = Path.Combine(baseDir, "Images2");
        Directory.CreateDirectory(_folder1);
        Directory.CreateDirectory(_folder2);
        EnsureSampleImages();
    }

    public void Start()
    {
        _listener.Prefixes.Add($"http://localhost:{Port}/");
        _listener.Start();
        Log($"Сервер запущен на http://localhost:{Port}");
        ThreadPool.QueueUserWorkItem(_ => AcceptLoop());
    }

    public void Stop()
    {
        try { _listener.Stop(); } catch { }
    }

    private void AcceptLoop()
    {
        while (_listener.IsListening)
        {
            try
            {
                var ctx = _listener.GetContext();
                ThreadPool.QueueUserWorkItem(_ => HandleRequest(ctx));
            }
            catch (HttpListenerException) { break; }
            catch (Exception ex) { Log($"Ошибка: {ex.Message}"); }
        }
    }

    private void HandleRequest(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        res.Headers.Add("Access-Control-Allow-Origin", "*");

        try
        {
            var path = req.Url?.AbsolutePath?.Trim('/') ?? "";
            var method = req.HttpMethod;

            if (RequiresAuth(path) && _auth.ExtractToken(req) == null)
            {
                ServeLoginPage(res, "Требуется авторизация");
                return;
            }

            switch (method, path)
            {
                case ("GET", "" or ""):
                    ServeLoginPage(res, null);
                    break;
                case ("POST", "login"):
                    HandleLogin(req, res);
                    break;
                case ("GET", "main"):
                    ServeMainPage(req, res);
                    break;
                case ("GET", "images1"):
                    ServeGalleryPage(res, _folder1, "Images1", "1");
                    break;
                case ("GET", "images2"):
                    ServeGalleryPage(res, _folder2, "Images2", "2");
                    break;
                case ("GET", "settings"):
                    ServeSettingsPage(req, res);
                    break;
                case ("POST", "upload1"):
                    HandleUpload(req, res, _folder1);
                    break;
                case ("POST", "upload2"):
                    HandleUpload(req, res, _folder2);
                    break;
                case ("POST", "delete1"):
                    HandleDelete(req, res, _folder1);
                    break;
                case ("POST", "delete2"):
                    HandleDelete(req, res, _folder2);
                    break;
                case ("GET", "random1"):
                    ServeRandomImage(res, _folder1);
                    break;
                case ("GET", "random2"):
                    ServeRandomImage(res, _folder2);
                    break;
                case ("GET", string p) when p.StartsWith("image1/"):
                    ServeFile(res, _folder1, p[7..]);
                    break;
                case ("GET", string p) when p.StartsWith("image2/"):
                    ServeFile(res, _folder2, p[7..]);
                    break;
                default:
                    ServeLoginPage(res, null);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log($"Ошибка обработки: {ex.Message}");
            ServeError(res, 500, "Внутренняя ошибка сервера");
        }
    }

    private static bool RequiresAuth(string path)
    {
        return path is not ("" or "login") && !path.StartsWith("random") && !path.StartsWith("image");
    }

    private void HandleLogin(HttpListenerRequest req, HttpListenerResponse res)
    {
        var body = new StreamReader(req.InputStream).ReadToEnd();
        var dict = ParseForm(body);
        var password = dict.GetValueOrDefault("password");

        try
        {
            var token = _auth.Login(password ?? "");
            _auth.SetTokenCookie(res, token);
            res.StatusCode = 302;
            res.Headers.Add("Location", $"/main?token={token}");
            res.Close();
        }
        catch (UnauthorizedAccessException)
        {
            ServeLoginPage(res, "Неверный пароль");
        }
    }

    private void ServeLoginPage(HttpListenerResponse res, string? error)
    {
        var html = string.Format("""
        <!DOCTYPE html>
        <html>
        <head><title>Вход</title>{0}</head>
        <body>
            <div class="container login-box">
                <h2>Вход в систему</h2>
                {1}
                <form method="post" action="/login">
                    <input type="password" name="password" placeholder="Введите пароль" required>
                    <button type="submit">Войти</button>
                </form>
            </div>
        </body>
        </html>
        """, Css, error != null ? $"<p class='error'>{error}</p>" : "");
        SendHtml(res, html);
    }

    private void ServeMainPage(HttpListenerRequest req, HttpListenerResponse res)
    {
        var token = _auth.ExtractToken(req) ?? "";
        var html = string.Format("""
        <!DOCTYPE html>
        <html>
        <head><title>Главная</title>{0}</head>
        <body>
            <div class="container">
                <h2>Главная страница</h2>
                <div class="links">
                    <a href="http://localhost:8080" target="_blank" class="btn">Камера (внешний сервер)</a>
                    <a href="/images1?token={1}" class="btn">Изображения - папка 1</a>
                    <a href="/images2?token={1}" class="btn">Изображения - папка 2</a>
                    <a href="/settings?token={1}" class="btn btn-settings">Настройки</a>
                </div>
            </div>
        </body>
        </html>
        """, Css, token);
        SendHtml(res, html);
    }

    private void ServeGalleryPage(HttpListenerResponse res, string folder, string title, string folderKey)
    {
        var files = GetImages(folder);

        var html = "<!DOCTYPE html>\n<html>\n<head><title>" + title + "</title>" + Css + "</head>\n<body>\n";
        html += "<div class=\"container\">\n<h2>" + title + "</h2>\n";
        html += "<a href=\"/main\" class=\"btn btn-back\">&larr; На главную</a>\n";
        html += "<div class=\"gallery-controls\">\n<button onclick=\"loadRandom()\" class=\"btn\">Следующее изображение</button>\n</div>\n";
        html += "<div id=\"imageContainer\" class=\"image-container\">\n";

        if (files.Length == 0)
        {
            html += "<p class='empty'>Изображения не найдены</p>";
        }
        else
        {
            var rnd = files[Random.Shared.Next(files.Length)];
            html += "<img src=\"/image" + folderKey + "/" + Uri.EscapeDataString(rnd);
            html += "\" alt=\"Image\" class=\"gallery-image\" id=\"galleryImg\">";
        }

        html += "</div>\n</div>\n<script>\nasync function loadRandom() {\n";
        html += "    const resp = await fetch('/random" + folderKey + "');\n";
        html += "    if (resp.ok) {\n        const blob = await resp.blob();\n";
        html += "        const url = URL.createObjectURL(blob);\n";
        html += "        document.getElementById('galleryImg').src = url;\n    }\n}\n</script>\n";
        html += "</body>\n</html>";

        SendHtml(res, html);
    }

    private void ServeRandomImage(HttpListenerResponse res, string folder)
    {
        var files = GetImages(folder);
        if (files.Length == 0)
        {
            ServeError(res, 404, "Изображения не найдены");
            return;
        }
        var file = files[Random.Shared.Next(files.Length)];
        ServeFile(res, folder, file);
    }

    private void ServeSettingsPage(HttpListenerRequest req, HttpListenerResponse res)
    {
        var token = _auth.ExtractToken(req) ?? "";

        var html = "<!DOCTYPE html>\n<html>\n<head><title>Настройки</title>" + Css + "</head>\n<body>\n";
        html += "<div class=\"container\">\n<h2>Настройки</h2>\n";
        html += "<a href=\"/main?token=" + token + "\" class=\"btn btn-back\">&larr; На главную</a>\n";

        html += SettingsSection("Images1", _folder1, "upload1", "delete1", "image1", token);
        html += SettingsSection("Images2", _folder2, "upload2", "delete2", "image2", token);

        html += "</div>\n</body>\n</html>";
        SendHtml(res, html);
    }

    private string SettingsSection(string name, string folder, string uploadAction, string deleteAction, string imagePrefix, string token)
    {
        var files = GetImages(folder);
        var sb = new StringBuilder();
        sb.Append("<div class=\"settings-section\">");
        sb.AppendFormat("<h3>{0}</h3>", name);

        sb.AppendFormat("""
            <div class="upload-form">
                <form method="post" action="/{0}?token={1}" enctype="multipart/form-data">
                    <input type="file" name="file" accept="image/jpeg,image/png,image/gif,image/bmp" required>
                    <button type="submit" class="btn">Загрузить</button>
                </form>
            </div>
            <div class="file-list">
        """, uploadAction, token);

        foreach (var file in files)
        {
            var ext = Path.GetExtension(file).ToLower();
            if (ImageExts.Contains(ext))
            {
                sb.Append("<div class=\"file-item\">");
                sb.AppendFormat("<img src=\"/{0}/{1}?token={2}\" class=\"thumb\" alt=\"{3}\">",
                    imagePrefix, Uri.EscapeDataString(file), token, file);
                sb.AppendFormat("<span class=\"file-name\">{0}</span>", file);
                sb.AppendFormat("""
                    <form method="post" action="/{0}?token={1}" style="display:inline" onsubmit="return confirm('Удалить {2}?')">
                        <input type="hidden" name="filename" value="{2}">
                        <button type="submit" class="btn btn-delete">Удалить</button>
                    </form>
                </div>
                """, deleteAction, token, file);
            }
        }

        if (files.Length == 0)
            sb.Append("<p class='empty'>Файлы отсутствуют</p>");

        sb.Append("""
            </div>
        </div>
        """);
        return sb.ToString();
    }

    private void HandleUpload(HttpListenerRequest req, HttpListenerResponse res, string folder)
    {
        var token = _auth.ExtractToken(req);
        if (token == null)
        {
            ServeLoginPage(res, "Требуется авторизация");
            return;
        }

        var files = MultipartFormParser.Parse(req.InputStream, req.ContentType ?? "");
        var file = files.FirstOrDefault();
        if (file == null)
        {
            ServeError(res, 400, "Файл не выбран");
            return;
        }

        var ext = Path.GetExtension(file.FileName).ToLower();
        if (!ImageExts.Contains(ext))
        {
            ServeError(res, 400, "Неподдерживаемый формат. Разрешены: jpg, jpeg, png, gif, bmp");
            return;
        }

        if (file.ContentLength > 10 * 1024 * 1024)
        {
            ServeError(res, 400, "Файл слишком большой. Максимум 10 МБ");
            return;
        }

        var dest = Path.Combine(folder, file.FileName);
        File.WriteAllBytes(dest, file.Content);

        Log($"Загружен файл: {file.FileName} в {Path.GetFileName(folder)}");
        res.StatusCode = 302;
        res.Headers.Add("Location", $"/settings?token={token}");
        res.Close();
    }

    private void HandleDelete(HttpListenerRequest req, HttpListenerResponse res, string folder)
    {
        var token = _auth.ExtractToken(req);
        if (token == null)
        {
            ServeLoginPage(res, "Требуется авторизация");
            return;
        }

        var body = new StreamReader(req.InputStream).ReadToEnd();
        var dict = ParseForm(body);
        var filename = dict.GetValueOrDefault("filename");

        if (string.IsNullOrEmpty(filename))
        {
            ServeError(res, 400, "Имя файла не указано");
            return;
        }

        var path = Path.Combine(folder, filename);
        if (File.Exists(path))
        {
            File.Delete(path);
            Log($"Удалён файл: {filename} из {Path.GetFileName(folder)}");
        }

        res.StatusCode = 302;
        res.Headers.Add("Location", $"/settings?token={token}");
        res.Close();
    }

    private static string[] GetImages(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        return Directory.GetFiles(folder)
            .Where(f => ImageExts.Contains(Path.GetExtension(f).ToLower()))
            .Select(Path.GetFileName)
            .Where(f => f != null)
            .Cast<string>()
            .ToArray();
    }

    private static void ServeFile(HttpListenerResponse res, string folder, string filename)
    {
        var path = Path.Combine(folder, filename);
        if (!File.Exists(path))
        {
            ServeError(res, 404, "Файл не найден");
            return;
        }

        var ext = Path.GetExtension(filename).ToLower();
        var mime = ext switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".gif" => "image/gif",
            ".bmp" => "image/bmp",
            _ => "application/octet-stream"
        };

        res.ContentType = mime;
        res.ContentLength64 = new FileInfo(path).Length;
        using var fs = File.OpenRead(path);
        fs.CopyTo(res.OutputStream);
        res.OutputStream.Close();
    }

    private static void ServeError(HttpListenerResponse res, int code, string message)
    {
        var html = $"<html><head><title>Ошибка</title>{Css}</head><body><div class='container'><h2>Ошибка {code}</h2><p>{message}</p></div></body></html>";
        res.StatusCode = code;
        SendHtml(res, html);
    }

    private static void SendHtml(HttpListenerResponse res, string html)
    {
        var bytes = Encoding.UTF8.GetBytes(html);
        res.ContentType = "text/html; charset=utf-8";
        res.ContentLength64 = bytes.Length;
        res.OutputStream.Write(bytes);
        res.OutputStream.Close();
    }

    private static Dictionary<string, string> ParseForm(string body)
    {
        return body.Split('&')
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1]));
    }

    private void EnsureSampleImages()
    {
        EnsureSampleImage(_folder1, "sample1.png", Color.SteelBlue, "Sample 1");
        EnsureSampleImage(_folder2, "sample2.png", Color.SeaGreen, "Sample 2");
    }

    private static void EnsureSampleImage(string folder, string name, Color color, string text)
    {
        var path = Path.Combine(folder, name);
        if (File.Exists(path)) return;
        using var bmp = new System.Drawing.Bitmap(320, 200);
        using var g = System.Drawing.Graphics.FromImage(bmp);
        g.Clear(color);
        using var font = new System.Drawing.Font("Arial", 16, System.Drawing.FontStyle.Bold);
        using var brush = new System.Drawing.SolidBrush(System.Drawing.Color.White);
        var size = g.MeasureString(text, font);
        g.DrawString(text, font, brush,
            (bmp.Width - size.Width) / 2,
            (bmp.Height - size.Height) / 2);
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static void Log(string message)
    {
        var logPath = Path.Combine(AppContext.BaseDirectory, "app.log");
        File.AppendAllText(logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}\n");
    }

    private static readonly string Css = """
    <style>
        * { margin:0; padding:0; box-sizing:border-box; }
        body { font-family: Segoe UI, Arial, sans-serif; background: #f0f2f5; color: #333; }
        .container { max-width: 900px; margin: 40px auto; padding: 20px; }
        .login-box { max-width: 360px; text-align: center; }
        h2 { color: #1a5276; margin-bottom: 20px; }
        h3 { color: #2c3e50; margin: 20px 0 10px; }
        .error { color: #e74c3c; margin-bottom: 15px; }
        .empty { color: #999; font-style: italic; }
        input, button { padding: 10px 16px; font-size: 14px; border-radius: 4px; border: 1px solid #ccc; }
        input[type=text], input[type=password], input[type=file] { width: 100%; margin-bottom: 10px; }
        button, .btn {
            display: inline-block; padding: 10px 20px; font-size: 14px;
            background: #2980b9; color: #fff; border: none; border-radius: 4px;
            text-decoration: none; cursor: pointer; transition: background .2s;
        }
        button:hover, .btn:hover { background: #1a5276; }
        .btn-back { background: #7f8c8d; }
        .btn-back:hover { background: #5d6d7e; }
        .btn-settings { background: #27ae60; }
        .btn-settings:hover { background: #1e8449; }
        .btn-delete { background: #e74c3c; padding: 4px 10px; font-size: 12px; }
        .btn-delete:hover { background: #c0392b; }
        .links { display: flex; flex-direction: column; gap: 10px; }
        .links .btn { text-align: center; }
        .gallery-controls { margin: 20px 0; text-align: center; }
        .image-container { text-align: center; }
        .gallery-image { max-width: 100%; max-height: 70vh; border-radius: 8px; box-shadow: 0 2px 8px rgba(0,0,0,.15); }
        .settings-section {
            background: #fff; border: 1px solid #ddd; border-radius: 8px;
            padding: 20px; margin-bottom: 20px;
        }
        .upload-form { margin-bottom: 20px; padding-bottom: 20px; border-bottom: 1px solid #eee; }
        .file-list { display: flex; flex-direction: column; gap: 8px; }
        .file-item {
            display: flex; align-items: center; gap: 12px;
            padding: 8px; background: #f8f9fa; border-radius: 4px;
        }
        .thumb { width: 60px; height: 45px; object-fit: cover; border-radius: 3px; }
        .file-name { flex: 1; font-size: 13px; word-break: break-all; }
    </style>
    """;

    public void Dispose()
    {
        Stop();
        ((IDisposable)_listener).Dispose();
    }
}