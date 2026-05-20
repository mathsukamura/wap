using System.Text.RegularExpressions;

namespace Wap.Socket;

public static partial class LinkPreviewGenerator
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    public static async Task<LinkPreview?> GenerateAsync(string url)
    {
        try
        {
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                url = $"https://{url}";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("User-Agent", "WhatsApp/2.23");
            request.Headers.Add("Accept", "text/html");

            var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode) return null;

            var contentType = response.Content.Headers.ContentType?.MediaType ?? "";
            if (!contentType.Contains("html")) return null;

            var html = await ReadLimitedAsync(response, 64 * 1024);
            return ParseHtml(url, html);
        }
        catch
        {
            return null;
        }
    }

    public static string? ExtractFirstUrl(string text)
    {
        var match = UrlPattern().Match(text);
        return match.Success ? match.Value : null;
    }

    private static LinkPreview ParseHtml(string url, string html)
    {
        var title = ExtractMeta(html, "og:title")
            ?? ExtractMeta(html, "twitter:title")
            ?? ExtractTagContent(html, "title");

        var description = ExtractMeta(html, "og:description")
            ?? ExtractMeta(html, "twitter:description")
            ?? ExtractMeta(html, "description");

        var imageUrl = ExtractMeta(html, "og:image")
            ?? ExtractMeta(html, "twitter:image");

        var canonicalUrl = ExtractMeta(html, "og:url") ?? url;
        var siteName = ExtractMeta(html, "og:site_name");

        if (title == null && description == null)
            return null!;

        return new LinkPreview
        {
            Url = url,
            CanonicalUrl = canonicalUrl,
            Title = Decode(title ?? ""),
            Description = Decode(description ?? ""),
            ThumbnailUrl = imageUrl,
            SiteName = siteName
        };
    }

    private static string? ExtractMeta(string html, string property)
    {
        var q = "\"";
        var patterns = new[]
        {
            $"property={q}{property}{q}\\s+content={q}([^{q}]*?){q}",
            $"name={q}{property}{q}\\s+content={q}([^{q}]*?){q}",
            $"content={q}([^{q}]*?){q}\\s+property={q}{property}{q}",
            $"content={q}([^{q}]*?){q}\\s+name={q}{property}{q}"
        };

        foreach (var pattern in patterns)
        {
            var match = Regex.Match(html, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (match.Success && match.Groups[1].Value.Length > 0)
                return match.Groups[1].Value;
        }

        return null;
    }

    private static string? ExtractTagContent(string html, string tag)
    {
        var match = Regex.Match(html, $"<{tag}[^>]*>([^<]+)</{tag}>", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }

    private static string Decode(string html) =>
        System.Net.WebUtility.HtmlDecode(html).Trim();

    private static async Task<string> ReadLimitedAsync(HttpResponseMessage response, int maxBytes)
    {
        using var stream = await response.Content.ReadAsStreamAsync();
        var buffer = new byte[maxBytes];
        var totalRead = 0;

        while (totalRead < maxBytes)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(totalRead, maxBytes - totalRead));
            if (read == 0) break;
            totalRead += read;
        }

        return System.Text.Encoding.UTF8.GetString(buffer, 0, totalRead);
    }

    [GeneratedRegex(@"https?://[^\s<>""']+", RegexOptions.Compiled)]
    private static partial Regex UrlPattern();
}

public class LinkPreview
{
    public string Url { get; set; } = "";
    public string CanonicalUrl { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string? ThumbnailUrl { get; set; }
    public string? SiteName { get; set; }
}
