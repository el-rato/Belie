using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WallpaperProfiles.Infrastructure;

internal sealed record WallhavenTag(int Id, string Name);
internal sealed record WallhavenWallpaper(string Id, string Resolution, string Category, long FileSize,
    Uri ImageUrl, Uri ThumbnailUrl, IReadOnlyList<WallhavenTag> Tags, string Uploader, string Purity = "sfw")
{
    public string Name => "Wallhaven · " + Id;
    public string Caption => $"{Resolution} · {Category}" + (Purity == "sfw" ? "" : " · " + Purity.ToUpperInvariant());
    public Uri PageUrl => new($"https://wallhaven.cc/w/{Id}");
}
internal sealed record WallhavenPage(IReadOnlyList<WallhavenWallpaper> Wallpapers, int CurrentPage, int LastPage, int Total);

internal sealed class WallhavenClient
{
    private static readonly HttpClient SharedHttp = CreateHttpClient();
    private static readonly SemaphoreSlim ApiGate = new(1);
    private static DateTimeOffset _nextApiRequest;
    private readonly HttpClient _http;
    private readonly bool _throttle;
    private const long MaxDownloadBytes = 100 * 1024 * 1024;

    /// <summary>Wallhaven purity filters: three flags for SFW, sketchy and NSFW, e.g. "100" or "111".</summary>
    public const string SafeOnly = "100";

    /// <summary>The person's own Wallhaven API key. Wallhaven only returns NSFW results with one.</summary>
    public string ApiKey { get; set; } = "";

    public static bool IsValidPurity(string? purity) => purity is { Length: 3 } && purity.All(c => c is '0' or '1') && purity != "000";
    public static bool IncludesNsfw(string purity) => IsValidPurity(purity) && purity[2] == '1';
    public static bool IsValidApiKey(string? key) => key != null && Regex.IsMatch(key, "\\A[A-Za-z0-9]{16,64}\\z");

    public WallhavenClient(HttpClient? http = null, bool throttle = true)
    {
        _http = http ?? SharedHttp;
        _throttle = throttle;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Belie/2.3 (Wallpaper marketplace)");
        return client;
    }

    public async Task<WallhavenPage> SearchAsync(string query, string sorting, string minimumResolution,
        int page, CancellationToken token, bool landscapeOnly = false, string purity = SafeOnly, string seed = "")
    {
        // A shuffle keeps its order across pages only with the same seed; a new seed is a new shuffle.
        if (sorting == "random" && !IsValidSeed(seed)) throw new ArgumentException("A shuffle needs a six letter seed.", nameof(seed));
        if (!IsValidPurity(purity)) throw new ArgumentException("Unsupported content filter.", nameof(purity));
        if (IncludesNsfw(purity) && !IsValidApiKey(ApiKey))
            throw new InvalidOperationException("NSFW wallpapers need your Wallhaven API key. Add it with Wallhaven API key.");
        if (page < 1) throw new ArgumentOutOfRangeException(nameof(page));
        if (sorting is not ("relevance" or "date_added" or "favorites" or "toplist" or "random"))
            throw new ArgumentException("Unsupported sort order.", nameof(sorting));
        if (minimumResolution is not ("" or "1920x1080" or "2560x1440" or "3840x2160"))
            throw new ArgumentException("Unsupported resolution.", nameof(minimumResolution));
        var url = $"https://wallhaven.cc/api/v1/search?purity={purity}&categories=111&order=desc"
            + $"&q={Uri.EscapeDataString(query.Trim())}&sorting={sorting}&page={page}&topRange=1M"
            + (minimumResolution.Length > 0 ? "&atleast=" + minimumResolution : "")
            + (landscapeOnly ? "&ratios=landscape" : "")
            + (sorting == "random" ? "&seed=" + seed : "");
        using var json = await GetJsonAsync(url, token);
        var root = json.RootElement;
        var meta = root.GetProperty("meta");
        var wallpapers = root.GetProperty("data").EnumerateArray()
            .Where(item => IsSupported(item, purity)).Select(ParseWallpaper)
            .Where(wallpaper => !landscapeOnly || IsLandscape(wallpaper.Resolution)).ToArray();
        return new(wallpapers, meta.GetProperty("current_page").GetInt32(),
            meta.GetProperty("last_page").GetInt32(), meta.GetProperty("total").GetInt32());
    }

    /// <summary>Wallhaven's shuffle seed: six letters or digits.</summary>
    public static bool IsValidSeed(string seed) => seed.Length == 6 && seed.All(char.IsAsciiLetterOrDigit);

    /// <summary>A fresh seed, for a new shuffle.</summary>
    public static string NewSeed()
    {
        const string letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        return string.Create(6, 0, (span, _) => { for (var i = 0; i < span.Length; i++) span[i] = letters[Random.Shared.Next(letters.Length)]; });
    }

    private static bool IsLandscape(string resolution)
    {
        var dimensions = resolution.Split('x');
        return dimensions.Length == 2 && int.TryParse(dimensions[0], out var width)
            && int.TryParse(dimensions[1], out var height) && height > 0 && width > height;
    }

    public async Task<WallhavenWallpaper> GetWallpaperAsync(string id, CancellationToken token, string purity = SafeOnly)
    {
        ValidateId(id);
        using var json = await GetJsonAsync("https://wallhaven.cc/api/v1/w/" + id, token);
        var data = json.RootElement.GetProperty("data");
        if (!IsValidPurity(purity) || !IsSupported(data, purity)) throw new InvalidDataException("This wallpaper is not available in the marketplace.");
        var result = ParseWallpaper(data);
        if (result.Id != id) throw new InvalidDataException("Wallhaven returned a different wallpaper.");
        return result;
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken token)
    {
        if (_throttle) await ApiGate.WaitAsync(token);
        try
        {
            if (_throttle)
            {
                var delay = _nextApiRequest - DateTimeOffset.UtcNow;
                if (delay > TimeSpan.Zero) await Task.Delay(delay, token);
                _nextApiRequest = DateTimeOffset.UtcNow.AddSeconds(2);
            }
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            // Sent as a header, never in the address, so the key stays out of logs and history.
            if (IsValidApiKey(ApiKey)) request.Headers.Add("X-API-Key", ApiKey);
            using var response = await _http.SendAsync(request, token);
            if (_throttle && response.StatusCode == HttpStatusCode.TooManyRequests)
                _nextApiRequest = DateTimeOffset.UtcNow.AddMinutes(1);
            CheckResponse(response);
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            return await JsonDocument.ParseAsync(stream, cancellationToken: token);
        }
        finally { if (_throttle) ApiGate.Release(); }
    }

    public async Task<byte[]> GetThumbnailAsync(Uri url, CancellationToken token)
    {
        ValidateMediaUrl(url, "th.wallhaven.cc");
        return await GetImageAsync(url, 5 * 1024 * 1024, token);
    }

    public async Task<byte[]> GetPreviewAsync(Uri url, CancellationToken token)
    {
        ValidateMediaUrl(url, "w.wallhaven.cc");
        return await GetImageAsync(url, MaxDownloadBytes, token);
    }

    private async Task<byte[]> GetImageAsync(Uri url, long limit, CancellationToken token)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        CheckResponse(response);
        using var output = new MemoryStream();
        await CopyImageAsync(response, output, limit, null, token);
        return output.ToArray();
    }

    /// <summary>Where <see cref="DownloadAsync"/> saves a wallpaper in <paramref name="folder"/>, or null for one it cannot save.</summary>
    public static string? DownloadPath(WallhavenWallpaper wallpaper, string folder)
    {
        var extension = Path.GetExtension(wallpaper.ImageUrl.AbsolutePath).ToLowerInvariant();
        return extension is ".jpg" or ".jpeg" or ".png" ? Path.Combine(folder, "wallhaven-" + wallpaper.Id + extension) : null;
    }

    public async Task<string> DownloadAsync(WallhavenWallpaper wallpaper, string folder,
        IProgress<int>? progress, CancellationToken token)
    {
        ValidateId(wallpaper.Id);
        ValidateMediaUrl(wallpaper.ImageUrl, "w.wallhaven.cc");
        var extension = Path.GetExtension(wallpaper.ImageUrl.AbsolutePath).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png"))
            throw new InvalidDataException("This image format is not supported.");
        Directory.CreateDirectory(folder);
        var destination = DownloadPath(wallpaper, folder)!;
        // Reuse a completed download without overwriting a user's existing file.
        if (File.Exists(destination)) return destination;
        var temporary = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".part");
        try
        {
            using var response = await _http.GetAsync(wallpaper.ImageUrl, HttpCompletionOption.ResponseHeadersRead, token);
            CheckResponse(response);
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                await CopyImageAsync(response, output, MaxDownloadBytes, progress, token);
            token.ThrowIfCancellationRequested();
            // Decode before committing so an error page or damaged image never enters the library.
            await Task.Run(() =>
            {
                using var input = File.OpenRead(temporary);
                var image = new System.Windows.Media.Imaging.BitmapImage();
                image.BeginInit();
                image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 32;
                image.StreamSource = input;
                image.EndInit();
                image.Freeze();
            }, token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: false);
            return destination;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static async Task CopyImageAsync(HttpResponseMessage response, Stream output, long limit,
        IProgress<int>? progress, CancellationToken token)
    {
        var length = response.Content.Headers.ContentLength;
        if (length > limit) throw new InvalidDataException("This wallpaper is too large to download.");
        var type = response.Content.Headers.ContentType?.MediaType;
        if (type is not ("image/jpeg" or "image/png" or "application/octet-stream"))
            throw new InvalidDataException("The website did not return a supported image. Try again later.");
        await using var input = await response.Content.ReadAsStreamAsync(token);
        var header = new byte[8];
        var headerLength = 0;
        while (headerLength < header.Length)
        {
            var count = await input.ReadAsync(header.AsMemory(headerLength), token);
            if (count == 0) break;
            headerLength += count;
        }
        var jpeg = headerLength >= 3 && header[0] == 0xff && header[1] == 0xd8 && header[2] == 0xff;
        var png = headerLength == 8 && header.AsSpan().SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        if (!jpeg && !png) throw new InvalidDataException("The website returned an invalid image.");
        await output.WriteAsync(header.AsMemory(0, headerLength), token);
        long received = headerLength;
        var buffer = new byte[81920];
        int read;
        var lastPercent = -1;
        while ((read = await input.ReadAsync(buffer, token)) > 0)
        {
            received += read;
            if (received > limit) throw new InvalidDataException("This wallpaper is too large to download.");
            await output.WriteAsync(buffer.AsMemory(0, read), token);
            var percent = length > 0 ? (int)Math.Min(100, received * 100 / length.Value) : 0;
            if (percent != lastPercent) { progress?.Report(percent); lastPercent = percent; }
        }
        if (length.HasValue && received != length.Value) throw new InvalidDataException("The download was incomplete. Please try again.");
        progress?.Report(100);
    }

    private static bool IsSupported(JsonElement item, string purity)
    {
        var index = item.GetProperty("purity").GetString() switch { "sfw" => 0, "sketchy" => 1, "nsfw" => 2, _ => -1 };
        return index >= 0 && purity[index] == '1' && IsSupportedFile(item);
    }

    private static bool IsSupportedFile(JsonElement item) => item.GetProperty("file_type").GetString() is "image/jpeg" or "image/png";

    private static WallhavenWallpaper ParseWallpaper(JsonElement item)
    {
        var id = item.GetProperty("id").GetString()!;
        ValidateId(id);
        var image = new Uri(item.GetProperty("path").GetString()!);
        var thumbnail = new Uri(item.GetProperty("thumbs").GetProperty("large").GetString()!);
        ValidateMediaUrl(image, "w.wallhaven.cc");
        ValidateMediaUrl(thumbnail, "th.wallhaven.cc");
        var tags = item.TryGetProperty("tags", out var values)
            ? values.EnumerateArray().Select(t => new WallhavenTag(t.GetProperty("id").GetInt32(), t.GetProperty("name").GetString()!)).ToArray()
            : Array.Empty<WallhavenTag>();
        var uploader = item.TryGetProperty("uploader", out var user) ? user.GetProperty("username").GetString() ?? "" : "";
        return new(id, item.GetProperty("resolution").GetString()!, item.GetProperty("category").GetString()!,
            item.GetProperty("file_size").GetInt64(), image, thumbnail, tags, uploader, item.GetProperty("purity").GetString()!);
    }

    private static void ValidateId(string id)
    {
        if (!Regex.IsMatch(id, "\\A[a-z0-9]{6}\\z")) throw new InvalidDataException("Invalid Wallhaven wallpaper ID.");
    }

    private static void ValidateMediaUrl(Uri url, string host)
    {
        if (!url.IsAbsoluteUri || url.Scheme != "https" || url.Host != host || !url.IsDefaultPort || url.UserInfo.Length > 0)
            throw new InvalidDataException("Wallhaven returned an unexpected image address.");
    }

    private static void CheckResponse(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new HttpRequestException("Wallhaven is receiving too many requests. Wait a minute, then retry.");
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new HttpRequestException("Wallhaven did not accept your API key. Check it in Wallhaven API key.");
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Wallhaven is currently blocking the connection. Please try again later.");
        response.EnsureSuccessStatusCode();
    }
}
