namespace ImageGallery.Services;

public class MultipartFormParser
{
    public static List<MultipartFile> Parse(Stream body, string contentType)
    {
        var boundary = ExtractBoundary(contentType);
        if (boundary == null) return [];

        using var reader = new StreamReader(body);
        var content = reader.ReadToEnd();
        var parts = content.Split($"--{boundary}");

        var files = new List<MultipartFile>();

        foreach (var part in parts)
        {
            if (part.Contains("Content-Disposition") && part.Contains("filename"))
            {
                var file = ParseFilePart(part);
                if (file != null) files.Add(file);
            }
        }

        return files;
    }

    private static string? ExtractBoundary(string contentType)
    {
        var idx = contentType.IndexOf("boundary=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var bound = contentType[(idx + 9)..].Trim();
        if (bound.EndsWith('"')) bound = bound.Trim('"');
        return bound;
    }

    private static MultipartFile? ParseFilePart(string part)
    {
        var lines = part.Split('\n');
        string? filename = null;
        string? name = null;
        var dataStart = -1;

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim('\r');
            if (line.StartsWith("Content-Disposition"))
            {
                var nameMatch = System.Text.RegularExpressions.Regex.Match(line, @"name=""([^""]*)""");
                if (nameMatch.Success) name = nameMatch.Groups[1].Value;

                var fileMatch = System.Text.RegularExpressions.Regex.Match(line, @"filename=""([^""]*)""");
                if (fileMatch.Success) filename = fileMatch.Groups[1].Value;
            }

            if (string.IsNullOrEmpty(line.Trim()))
            {
                dataStart = i + 1;
                break;
            }
        }

        if (filename == null || dataStart < 0 || dataStart >= lines.Length)
            return null;

        var dataLines = lines[dataStart..];
        var data = string.Join("\n", dataLines);
        var bytes = System.Text.Encoding.UTF8.GetBytes(data.TrimEnd('\r', '\n', '-'));

        // Remove trailing \r\n-- if present
        var end = bytes.Length;
        while (end > 0 && (bytes[end - 1] == '-' || bytes[end - 1] == '\r' || bytes[end - 1] == '\n'))
            end--;
        if (end < bytes.Length && bytes[Math.Max(0, end - 1)] == '-')
            end--;

        var trimmed = new byte[Math.Max(0, end)];
        Array.Copy(bytes, trimmed, trimmed.Length);

        return new MultipartFile
        {
            FileName = Path.GetFileName(filename),
            Name = name ?? "",
            Content = trimmed
        };
    }
}

public class MultipartFile
{
    public string FileName { get; set; } = "";
    public string Name { get; set; } = "";
    public byte[] Content { get; set; } = [];
    public long ContentLength => Content.Length;
    public Stream InputStream => new MemoryStream(Content);
}