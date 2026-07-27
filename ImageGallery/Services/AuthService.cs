using System.Net;

namespace ImageGallery.Services;

public class AuthService
{
    private const string Password = "fafaza5431";
    private readonly HashSet<string> _validTokens = [];

    public string? ValidateToken(string? token)
    {
        return token != null && _validTokens.Contains(token) ? token : null;
    }

    public string Login(string password)
    {
        if (password != Password)
            throw new UnauthorizedAccessException("Неверный пароль");

        var token = Guid.NewGuid().ToString("N");
        _validTokens.Add(token);
        return token;
    }

    public string? ExtractToken(HttpListenerRequest request)
    {
        var token = request.QueryString["token"];
        if (!string.IsNullOrEmpty(token) && _validTokens.Contains(token))
            return token;

        var cookie = request.Cookies["auth_token"];
        if (cookie != null && _validTokens.Contains(cookie.Value))
            return cookie.Value;

        return null;
    }

    public void SetTokenCookie(HttpListenerResponse response, string token)
    {
        var cookie = new Cookie("auth_token", token)
        {
            HttpOnly = true,
            Path = "/"
        };
        response.Cookies.Add(cookie);
    }
}