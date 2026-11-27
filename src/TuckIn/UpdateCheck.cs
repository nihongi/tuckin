using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace TuckIn;

/// <summary>A file of a release that TuckIn can download: its name, size and SHA-256 as GitHub records them.</summary>
internal sealed record ReleaseFile(string Name, long Size, string Sha256, string Url);

internal enum UpdateStatus
{
    Newer,
    Latest,
    Error,
}

internal enum UpdateError
{
    None,
    Network,
    Timeout,
    RateLimit,
    Http,
    BadResponse,
}

internal sealed record UpdateResult(UpdateStatus Status, string Current, string? Latest = null,
    ReleaseFile? Installer = null, ReleaseFile? Portable = null, UpdateError Error = UpdateError.None, string? Detail = null);

/// <summary>Thrown when a download fails; the partly downloaded file has been deleted.</summary>
internal sealed class UpdateDownloadException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Checks GitHub for a newer release and downloads its files (not used by the Microsoft Store version).
/// - Only the version number (tag_name) and the size and SHA-256 (digest) of the files are taken from
///   the response. The pages and downloads are at addresses built from the fixed repository address
///   and the version number, never from addresses in the response.
/// - Drafts and pre-releases are not returned by /releases/latest.
/// - The system proxy settings are used (HttpClient on Windows follows them, including automatic configuration).
/// </summary>
internal static class UpdateCheck
{
    public const string RepoUrl = "https://github.com/nihongi/tuckin";
    private const string LatestApi = "https://api.github.com/repos/nihongi/tuckin/releases/latest";
    private const int MaxResponse = 1024 * 1024;           // the response is a few KB
    private const long MaxFile = 1024L * 1024 * 1024;      // the files are about 50 MB

    /// <summary>The page of the latest release, for "ダウンロードページを開く".</summary>
    public const string LatestPage = RepoUrl + "/releases/latest";

    public static string InstallerName(string version) => $"TuckIn-{version}-setup.exe";

    public static string PortableName(string version) => $"TuckIn-{version}-portable.exe";

    /// <summary>A development build can be pointed at a local test server.</summary>
    private static string? DevOverride(string variable) =>
        Distribution.IsDevelopmentBuild ? Environment.GetEnvironmentVariable(variable) : null;

    private static string ApiUrl => DevOverride("TUCKIN_UPDATE_URL") ?? LatestApi;

    private static string DownloadBase => DevOverride("TUCKIN_UPDATE_DL") ?? RepoUrl + "/releases/download/";

    public static string CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        })
        {
            Timeout = Timeout.InfiniteTimeSpan, // the check has its own time limit; a download may take long
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"TuckIn/{CurrentVersion}");
        return client;
    }

    /// <summary>"1.2.3" or "v1.2.3" as a version; anything else is null.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (text == null) return null;
        string s = text.Trim();
        if (s.StartsWith('v')) s = s[1..];
        var parts = s.Split('.');
        if (parts.Length != 3) return null;
        var numbers = new int[3];
        for (int i = 0; i < 3; i++)
        {
            if (parts[i].Length is 0 or > 6 || !parts[i].All(char.IsAsciiDigit)) return null;
            numbers[i] = int.Parse(parts[i]);
        }
        return new Version(numbers[0], numbers[1], numbers[2]);
    }

    public static async Task<UpdateResult> CheckAsync(CancellationToken cancel)
    {
        string current = CurrentVersion;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        string body;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                return new UpdateResult(UpdateStatus.Error, current, Error: UpdateError.RateLimit, Detail: ((int)response.StatusCode).ToString());
            if (!response.IsSuccessStatusCode)
                return new UpdateResult(UpdateStatus.Error, current, Error: UpdateError.Http, Detail: ((int)response.StatusCode).ToString());
            if (response.Content.Headers.ContentLength > MaxResponse)
                return new UpdateResult(UpdateStatus.Error, current, Error: UpdateError.BadResponse);
            body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (body.Length > MaxResponse) return new UpdateResult(UpdateStatus.Error, current, Error: UpdateError.BadResponse);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return new UpdateResult(UpdateStatus.Error, current, Error: UpdateError.Timeout);
        }
        catch (HttpRequestException ex)
        {
            return new UpdateResult(UpdateStatus.Error, current, Error: UpdateError.Network, Detail: ex.Message);
        }
        return ParseRelease(body, current, DownloadBase);
    }

    /// <summary>Reads the response of /releases/latest (separate from the network part, for testing).</summary>
    public static UpdateResult ParseRelease(string json, string current, string downloadBase)
    {
        var bad = new UpdateResult(UpdateStatus.Error, current, Error: UpdateError.BadResponse);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return bad;
            if (IsTrue(root, "draft") || IsTrue(root, "prerelease")) return bad;
            if (!root.TryGetProperty("tag_name", out var tagElement) || tagElement.ValueKind != JsonValueKind.String) return bad;
            string tag = tagElement.GetString()!.Trim();
            if (ParseVersion(tag) is not { } latest || ParseVersion(current) is not { } now) return bad;
            string version = $"{latest.Major}.{latest.Minor}.{latest.Build}";
            if (latest <= now) return new UpdateResult(UpdateStatus.Latest, current, version);

            var assets = root.TryGetProperty("assets", out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().ToList()
                : new List<JsonElement>();
            ReleaseFile? Find(string name)
            {
                var found = assets.Where(x => x.ValueKind == JsonValueKind.Object && x.TryGetProperty("name", out var n)
                    && n.ValueKind == JsonValueKind.String && n.GetString() == name).ToList();
                if (found.Count != 1) return null;
                if (!found[0].TryGetProperty("size", out var s) || !s.TryGetInt64(out long size) || size <= 0 || size > MaxFile) return null;
                if (!found[0].TryGetProperty("digest", out var d) || d.ValueKind != JsonValueKind.String) return null;
                string digest = d.GetString()!;
                if (!digest.StartsWith("sha256:", StringComparison.Ordinal)) return null;
                string hash = digest["sha256:".Length..];
                if (hash.Length != 64 || !hash.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f')) return null;
                return new ReleaseFile(name, size, hash, downloadBase + Uri.EscapeDataString(tag) + "/" + name);
            }
            return new UpdateResult(UpdateStatus.Newer, current, version, Find(InstallerName(version)), Find(PortableName(version)));
        }
        catch (JsonException)
        {
            return bad;
        }
    }

    private static bool IsTrue(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    /// <summary>
    /// Downloads <paramref name="file"/> to <paramref name="target"/> (through "target.part"), and keeps it
    /// only if its size and SHA-256 match what GitHub records for the release.
    /// </summary>
    public static async Task DownloadAsync(ReleaseFile file, string target, IProgress<long> progress, CancellationToken cancel)
    {
        string part = target + ".part";
        try
        {
            using (var response = await Http.GetAsync(file.Url, HttpCompletionOption.ResponseHeadersRead, cancel))
            {
                if (!response.IsSuccessStatusCode)
                    throw new UpdateDownloadException(T($"ダウンロードできませんでした(HTTP {(int)response.StatusCode})。",
                        $"The download failed (HTTP {(int)response.StatusCode})."));
                using var source = await response.Content.ReadAsStreamAsync(cancel);
                using var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None);
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                long total = 0;
                long lastReport = 0;
                int read;
                while ((read = await ReadWithStallLimitAsync(source, buffer, cancel)) > 0)
                {
                    total += read;
                    if (total > file.Size) throw new UpdateDownloadException(SizeMismatch());
                    await output.WriteAsync(buffer.AsMemory(0, read), cancel);
                    sha.AppendData(buffer, 0, read);
                    if (total - lastReport >= 256 * 1024 || total == file.Size)
                    {
                        progress.Report(total);
                        lastReport = total;
                    }
                }
                if (total != file.Size) throw new UpdateDownloadException(SizeMismatch());
                string hash = Convert.ToHexStringLower(sha.GetHashAndReset());
                if (hash != file.Sha256)
                    throw new UpdateDownloadException(T("ダウンロードしたファイルが、GitHub に記録されているもの(SHA-256)と一致しません。ファイルは削除しました。",
                        "The downloaded file does not match the one recorded on GitHub (SHA-256). It has been deleted."));
            }
            File.Move(part, target, overwrite: true);
        }
        catch (Exception ex)
        {
            try { File.Delete(part); } catch (Exception) { /* cleaned up at the next start */ }
            if (ex is UpdateDownloadException or OperationCanceledException) throw;
            throw new UpdateDownloadException(T($"ダウンロードできませんでした。\n{ex.Message}", $"The download failed.\n{ex.Message}"), ex);
        }

        static string SizeMismatch() => T("ダウンロードしたファイルの大きさが、GitHub に記録されているものと違います。ファイルは削除しました。",
            "The downloaded file is not the size recorded on GitHub. It has been deleted.");
    }

    /// <summary>Reads, giving up when no data arrives for a minute (a dropped connection can otherwise wait forever).</summary>
    private static async Task<int> ReadWithStallLimitAsync(Stream source, byte[] buffer, CancellationToken cancel)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stall.CancelAfter(TimeSpan.FromMinutes(1));
        try
        {
            return await source.ReadAsync(buffer, stall.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new UpdateDownloadException(T("ダウンロードが止まったままになったので、中止しました。", "The download stalled and was stopped."));
        }
    }

    /// <summary>The message for a failed check.</summary>
    public static string Describe(UpdateResult r) => r.Error switch
    {
        UpdateError.Timeout => T("GitHub から応答がありませんでした。インターネットへの接続を確かめてください。",
            "GitHub did not answer. Check your internet connection."),
        UpdateError.RateLimit => T($"GitHub が、いまは確認を受け付けませんでした(HTTP {r.Detail})。しばらくしてから、もう一度確認してください。",
            $"GitHub did not accept the check right now (HTTP {r.Detail}). Try again later."),
        UpdateError.Http => T($"GitHub から、思わぬ応答がありました(HTTP {r.Detail})。", $"GitHub gave an unexpected answer (HTTP {r.Detail})."),
        UpdateError.BadResponse => T("GitHub からの応答を読み取れませんでした。", "The answer from GitHub could not be read."),
        _ => T($"GitHub に接続できませんでした。インターネットへの接続やプロキシの設定を確かめてください。\n{r.Detail}",
            $"Could not connect to GitHub. Check your internet connection and proxy settings.\n{r.Detail}"),
    };
}
