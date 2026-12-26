using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace JamesDSP.Core;

public sealed class UpdateSettings
{
    public bool AutoCheckOnStartup { get; set; } = true;
    public string UpdateFeedUrl { get; set; } = UpdateManager.DefaultUpdateFeedUrl;
    public string SkippedVersion { get; set; } = "";
    public DateTime? SnoozeUntilUtc { get; set; }
    public DateTime? LastCheckedUtc { get; set; }
}

public sealed record UpdateReleaseInfo(
    string Version,
    string TagName,
    string Title,
    string ReleaseNotes,
    DateTimeOffset? PublishedAt,
    string HtmlUrl,
    string DownloadUrl,
    string ExpectedSha256,
    long FileSizeBytes);

public enum UpdateCheckStatus
{
    UpdateAvailable,
    UpToDate,
    Skipped,
    Snoozed,
    NotConfigured,
    Error
}

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    string CurrentVersion,
    UpdateReleaseInfo? LatestRelease,
    string Message,
    string MessageCode = "",
    string MessageDetail = "");

public static class UpdateManager
{
    public const string DefaultUpdateFeedUrl = "Ling-san/JamesDSP-Windows";
    public const string ErrorCodeDataKey = "JamesDspUpdateErrorCode";
    public const string ErrorDetailDataKey = "JamesDspUpdateErrorDetail";

    private static T WithCode<T>(T ex, string code, string detail = "") where T : Exception
    {
        ex.Data[ErrorCodeDataKey] = code;
        if (!string.IsNullOrEmpty(detail))
            ex.Data[ErrorDetailDataKey] = detail;
        return ex;
    }

    public static (string Code, string Detail) GetErrorInfo(Exception ex)
    {
        string code = ex.Data[ErrorCodeDataKey] as string ?? "";
        string detail = ex.Data[ErrorDetailDataKey] as string ?? ex.Message;
        return (code, detail);
    }
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    private static readonly Regex GitHubSlugRegex = new(
        @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$",
        RegexOptions.Compiled);

    private static readonly Regex GitHubUrlRegex = new(
        @"^https?://(?:www\.)?github\.com/([A-Za-z0-9_.-]+)/([A-Za-z0-9_.-]+?)(?:\.git)?(?:/.*)?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Sha256InNotesRegex = new(
        @"(?i)(?:sha-?256\s*[:=]\s*)([0-9a-f]{64})",
        RegexOptions.Compiled);

    private static readonly HttpClient CheckHttpClient = CreateHttpClient(TimeSpan.FromSeconds(12));
    private static readonly HttpClient DownloadHttpClient = CreateHttpClient(TimeSpan.FromMinutes(5));

    private static HttpClient CreateHttpClient(TimeSpan timeout)
    {
        var client = new HttpClient { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.Clear();
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("JamesDSP-Windows", GetCurrentAppVersion()));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public static string GetCurrentAppVersion(Assembly? entryAssembly = null)
    {
        var asm = entryAssembly ?? Assembly.GetEntryAssembly() ?? typeof(UpdateManager).Assembly;
        var infoAttr = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoAttr))
        {
            var normalized = NormalizeVersion(infoAttr);
            if (!string.IsNullOrWhiteSpace(normalized))
                return normalized;
        }

        var ver = asm.GetName().Version;
        if (ver != null)
        {
            int build = ver.Build >= 0 ? ver.Build : 0;
            return $"{ver.Major}.{ver.Minor}.{build}";
        }

        return "1.0.0";
    }

    public static UpdateSettings LoadSettings()
    {
        string path = JamesDspPaths.UpdateSettingsPath;
        if (!File.Exists(path))
            return new UpdateSettings();

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF');
            return JsonSerializer.Deserialize<UpdateSettings>(json, JsonOptions) ?? new UpdateSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new UpdateSettings();
        }
    }

    public static void SaveSettings(UpdateSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string dir = JamesDspPaths.UserLocalDirectory;
        Directory.CreateDirectory(dir);
        string path = JamesDspPaths.UpdateSettingsPath;
        string tmp = path + ".tmp";
        string json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(tmp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmp, path, overwrite: true);
    }

    public static string NormalizeVersion(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string s = raw.Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
            s = s[1..];
        int plusIdx = s.IndexOf('+');
        if (plusIdx >= 0)
            s = s[..plusIdx];
        return s.Trim();
    }

    public static int CompareVersions(string versionA, string versionB)
    {
        string a = NormalizeVersion(versionA);
        string b = NormalizeVersion(versionB);

        var (coreA, preA) = SplitCoreAndPrerelease(a);
        var (coreB, preB) = SplitCoreAndPrerelease(b);

        var partsA = ParseNumericSegments(coreA);
        var partsB = ParseNumericSegments(coreB);
        int maxLen = Math.Max(partsA.Length, partsB.Length);
        for (int i = 0; i < maxLen; i++)
        {
            int segA = i < partsA.Length ? partsA[i] : 0;
            int segB = i < partsB.Length ? partsB[i] : 0;
            int cmp = segA.CompareTo(segB);
            if (cmp != 0) return cmp;
        }

        bool hasPreA = !string.IsNullOrEmpty(preA);
        bool hasPreB = !string.IsNullOrEmpty(preB);
        if (!hasPreA && !hasPreB) return 0;
        if (!hasPreA && hasPreB) return 1;
        if (hasPreA && !hasPreB) return -1;
        return string.Compare(preA, preB, StringComparison.OrdinalIgnoreCase);
    }

    private static (string Core, string Prerelease) SplitCoreAndPrerelease(string v)
    {
        int dashIdx = v.IndexOf('-');
        if (dashIdx < 0) return (v, "");
        return (v[..dashIdx], v[(dashIdx + 1)..]);
    }

    private static int[] ParseNumericSegments(string core)
    {
        if (string.IsNullOrWhiteSpace(core)) return [0];
        string[] raw = core.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var result = new int[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            string digits = new(raw[i].TakeWhile(char.IsDigit).ToArray());
            result[i] = int.TryParse(digits, out int val) ? val : 0;
        }
        return result;
    }

    public static string ResolveFeedTarget(string rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput)) return "";
        string s = rawInput.Trim().Trim('"');

        if (s.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            return s;

        if (Path.IsPathRooted(s))
            return s;

        if (GitHubSlugRegex.IsMatch(s))
            return $"https://api.github.com/repos/{s}/releases/latest";

        var ghMatch = GitHubUrlRegex.Match(s);
        if (ghMatch.Success)
        {
            string owner = ghMatch.Groups[1].Value;
            string repo = ghMatch.Groups[2].Value;
            return $"https://api.github.com/repos/{owner}/{repo}/releases/latest";
        }

        if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return s;
        }

        return s;
    }

    public static UpdateReleaseInfo ParseReleaseJson(string json, string sourceLocation)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw WithCode(new FormatException("Update manifest is empty."), "manifest_empty");

        string cleanJson = json.TrimStart('\uFEFF').Trim();
        using var doc = JsonDocument.Parse(cleanJson);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw WithCode(new FormatException("Update manifest root must be a JSON object."), "manifest_not_object");

        string tagName = GetStringCI(root, "tag_name");
        string rawVersion = GetStringCI(root, "version");
        if (string.IsNullOrWhiteSpace(rawVersion))
            rawVersion = tagName;

        string version = NormalizeVersion(rawVersion);
        if (string.IsNullOrWhiteSpace(version))
            throw WithCode(new FormatException("Update manifest is missing a valid version or tag_name."), "manifest_missing_version");

        if (string.IsNullOrWhiteSpace(tagName))
            tagName = "v" + version;

        string title = GetStringCI(root, "name");
        if (string.IsNullOrWhiteSpace(title))
            title = GetStringCI(root, "title");
        if (string.IsNullOrWhiteSpace(title))
            title = $"JamesDSP for Windows {version}";

        string notes = GetStringCI(root, "notes");
        if (string.IsNullOrWhiteSpace(notes))
            notes = GetStringCI(root, "body");
        if (string.IsNullOrWhiteSpace(notes))
            notes = GetStringCI(root, "release_notes");

        DateTimeOffset? publishedAt = null;
        string pubStr = GetStringCI(root, "published_at");
        if (!string.IsNullOrWhiteSpace(pubStr) && DateTimeOffset.TryParse(pubStr, out var dto))
            publishedAt = dto;

        string htmlUrl = GetStringCI(root, "html_url");
        if (string.IsNullOrWhiteSpace(htmlUrl))
            htmlUrl = GetStringCI(root, "release_url");

        string downloadUrl = GetStringCI(root, "download_url");
        long fileSizeBytes = GetInt64CI(root, "size_bytes");
        if (fileSizeBytes <= 0)
            fileSizeBytes = GetInt64CI(root, "size");

        if (string.IsNullOrWhiteSpace(downloadUrl) && TryGetPropertyCI(root, "assets", out var assets) &&
            assets.ValueKind == JsonValueKind.Array)
        {
            (downloadUrl, fileSizeBytes) = SelectBestInstallerAsset(assets);
        }

        if (!string.IsNullOrWhiteSpace(downloadUrl))
            downloadUrl = ResolveRelativeUrl(downloadUrl, sourceLocation);

        string expectedSha256 = GetStringCI(root, "sha256").Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(expectedSha256) && !string.IsNullOrWhiteSpace(notes))
        {
            var shaMatch = Sha256InNotesRegex.Match(notes);
            if (shaMatch.Success)
                expectedSha256 = shaMatch.Groups[1].Value.ToLowerInvariant();
        }

        return new UpdateReleaseInfo(
            Version: version,
            TagName: tagName,
            Title: title,
            ReleaseNotes: notes,
            PublishedAt: publishedAt,
            HtmlUrl: htmlUrl,
            DownloadUrl: downloadUrl,
            ExpectedSha256: expectedSha256,
            FileSizeBytes: fileSizeBytes);
    }

    private static (string DownloadUrl, long SizeBytes) SelectBestInstallerAsset(JsonElement assets)
    {
        string bestUrl = "";
        long bestSize = 0;
        int bestScore = -1;

        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object) continue;
            string name = GetStringCI(asset, "name");
            string url = GetStringCI(asset, "browser_download_url");
            if (string.IsNullOrWhiteSpace(url)) continue;
            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                !url.Split('?')[0].EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int score = 1;
            if (name.Contains("setup", StringComparison.OrdinalIgnoreCase)) score += 10;
            if (name.Contains("x64", StringComparison.OrdinalIgnoreCase)) score += 5;

            if (score > bestScore)
            {
                bestScore = score;
                bestUrl = url;
                bestSize = GetInt64CI(asset, "size");
            }
        }

        return (bestUrl, bestSize);
    }

    private static string ResolveRelativeUrl(string downloadUrl, string sourceLocation)
    {
        string trimmed = downloadUrl.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var absUri) &&
            (absUri.Scheme is "http" or "https" or "file"))
        {
            return trimmed;
        }
        if (Path.IsPathRooted(trimmed))
            return trimmed;

        if (Uri.TryCreate(sourceLocation, UriKind.Absolute, out var srcUri))
        {
            if (srcUri.Scheme is "http" or "https")
                return new Uri(srcUri, trimmed).AbsoluteUri;
            if (srcUri.IsFile)
            {
                string? dir = Path.GetDirectoryName(srcUri.LocalPath);
                if (!string.IsNullOrWhiteSpace(dir))
                    return Path.GetFullPath(Path.Combine(dir, trimmed));
            }
        }
        else if (Path.IsPathRooted(sourceLocation))
        {
            string? dir = Path.GetDirectoryName(sourceLocation);
            if (!string.IsNullOrWhiteSpace(dir))
                return Path.GetFullPath(Path.Combine(dir, trimmed));
        }

        return trimmed;
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        bool manualCheck,
        UpdateSettings? settingsOverride = null,
        CancellationToken ct = default)
    {
        string normCurrent = NormalizeVersion(currentVersion);
        if (string.IsNullOrWhiteSpace(normCurrent)) normCurrent = "1.0.0";

        var settings = settingsOverride ?? LoadSettings();
        if (!manualCheck && !settings.AutoCheckOnStartup)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.UpToDate,
                normCurrent,
                null,
                "Startup auto-update check is disabled.",
                MessageCode: "auto_check_disabled");
        }

        string target = ResolveFeedTarget(settings.UpdateFeedUrl);
        if (string.IsNullOrWhiteSpace(target))
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.NotConfigured,
                normCurrent,
                null,
                "Update feed URL is not configured.",
                MessageCode: "not_configured");
        }

        try
        {
            string json = await FetchJsonAsync(target, ct).ConfigureAwait(false);
            settings.LastCheckedUtc = DateTime.UtcNow;
            if (settingsOverride == null)
                SaveSettings(settings);

            var release = ParseReleaseJson(json, target);
            int cmp = CompareVersions(release.Version, normCurrent);
            if (cmp <= 0)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.UpToDate,
                    normCurrent,
                    release,
                    $"You are up to date (v{normCurrent}).",
                    MessageCode: "up_to_date",
                    MessageDetail: normCurrent);
            }

            if (!manualCheck)
            {
                if (!string.IsNullOrWhiteSpace(settings.SkippedVersion) &&
                    CompareVersions(settings.SkippedVersion, release.Version) == 0)
                {
                    return new UpdateCheckResult(
                        UpdateCheckStatus.Skipped,
                        normCurrent,
                        release,
                        $"Skipped version v{release.Version}.",
                        MessageCode: "skipped",
                        MessageDetail: release.Version);
                }

                if (settings.SnoozeUntilUtc.HasValue && settings.SnoozeUntilUtc.Value > DateTime.UtcNow)
                {
                    string until = settings.SnoozeUntilUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                    return new UpdateCheckResult(
                        UpdateCheckStatus.Snoozed,
                        normCurrent,
                        release,
                        $"Update reminder snoozed until {until}.",
                        MessageCode: "snoozed",
                        MessageDetail: until);
                }
            }

            return new UpdateCheckResult(
                UpdateCheckStatus.UpdateAvailable,
                normCurrent,
                release,
                $"Update available: v{release.Version} (current v{normCurrent}).",
                MessageCode: "update_available",
                MessageDetail: release.Version);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.Error,
                normCurrent,
                null,
                "Update check cancelled.",
                MessageCode: "cancelled");
        }
        catch (TaskCanceledException)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.Error,
                normCurrent,
                null,
                "Update check timed out.",
                MessageCode: "timeout");
        }
        catch (HttpRequestException ex)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.Error,
                normCurrent,
                null,
                $"Network request failed: {ex.Message}",
                MessageCode: "http_error",
                MessageDetail: ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            var (code, detail) = GetErrorInfo(ex);
            return new UpdateCheckResult(
                UpdateCheckStatus.Error,
                normCurrent,
                null,
                ex.Message,
                MessageCode: string.IsNullOrEmpty(code) ? "invalid_operation" : code,
                MessageDetail: detail);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException)
        {
            var (code, detail) = GetErrorInfo(ex);
            return new UpdateCheckResult(
                UpdateCheckStatus.Error,
                normCurrent,
                null,
                $"Failed to parse update feed: {ex.Message}",
                MessageCode: string.IsNullOrEmpty(code) ? "parse_error" : code,
                MessageDetail: detail);
        }
    }

    private static async Task<string> FetchJsonAsync(string target, CancellationToken ct)
    {
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.IsFile)
        {
            string localPath = uri.LocalPath;
            if (!File.Exists(localPath))
                throw WithCode(new FileNotFoundException($"Local update manifest not found: {localPath}", localPath), "manifest_not_found", localPath);
            return await File.ReadAllTextAsync(localPath, Encoding.UTF8, ct).ConfigureAwait(false);
        }

        if (Path.IsPathRooted(target))
        {
            if (!File.Exists(target))
                throw WithCode(new FileNotFoundException($"Local update manifest not found: {target}", target), "manifest_not_found", target);
            return await File.ReadAllTextAsync(target, Encoding.UTF8, ct).ConfigureAwait(false);
        }

        if (!Uri.TryCreate(target, UriKind.Absolute, out var httpUri) ||
            (httpUri.Scheme != "http" && httpUri.Scheme != "https"))
        {
            throw WithCode(new FormatException($"Unsupported update feed URL: {target}"), "unsupported_feed_url", target);
        }

        using var resp = await CheckHttpClient.GetAsync(httpUri, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
            throw WithCode(new InvalidOperationException("Update feed returned HTTP 404 (not found)."), "http_404");
        if (resp.StatusCode == HttpStatusCode.Forbidden)
            throw WithCode(new InvalidOperationException("Update feed returned HTTP 403 (possible GitHub API rate limit)."), "http_403");
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    public static async Task<string> DownloadInstallerAsync(
        UpdateReleaseInfo release,
        IProgress<(double Percent, long DownloadedBytes, long TotalBytes)>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (string.IsNullOrWhiteSpace(release.DownloadUrl))
            throw WithCode(new InvalidOperationException("This release does not provide a direct installer download URL."), "no_download_url");

        string urlNoQuery = release.DownloadUrl.Split('?')[0];
        if (!urlNoQuery.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw WithCode(new InvalidOperationException("Only .exe installers are permitted for security reasons."), "only_exe_allowed");

        Directory.CreateDirectory(JamesDspPaths.UpdatesCacheDirectory);
        string rawFileName = Path.GetFileName(urlNoQuery);
        string safeFileName = SanitizeFileName(rawFileName, $"JamesDSP_Windows_Setup_{NormalizeVersion(release.Version)}_x64.exe");
        string finalPath = Path.Combine(JamesDspPaths.UpdatesCacheDirectory, safeFileName);
        string partPath = finalPath + ".part";

        try
        {
            if (TryResolveLocalPath(release.DownloadUrl, out string localSrc))
            {
                if (!File.Exists(localSrc))
                    throw WithCode(new FileNotFoundException($"Local installer not found: {localSrc}", localSrc), "installer_not_found", localSrc);

                await CopyWithProgressAsync(localSrc, partPath, progress, ct).ConfigureAwait(false);
            }
            else if (Uri.TryCreate(release.DownloadUrl, UriKind.Absolute, out var httpUri) &&
                     (httpUri.Scheme == "http" || httpUri.Scheme == "https"))
            {
                await DownloadHttpWithProgressAsync(httpUri, partPath, release.FileSizeBytes, progress, ct).ConfigureAwait(false);
            }
            else
            {
                throw WithCode(new InvalidOperationException($"Unsupported installer download URL: {release.DownloadUrl}"), "unsupported_download_url", release.DownloadUrl);
            }

            await ValidateInstallerFileAsync(partPath, release.ExpectedSha256, ct).ConfigureAwait(false);
            File.Move(partPath, finalPath, overwrite: true);
            return finalPath;
        }
        catch
        {
            TryDeleteFile(partPath);
            throw;
        }
    }

    private static bool TryResolveLocalPath(string source, out string localPath)
    {
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.IsFile)
        {
            localPath = uri.LocalPath;
            return true;
        }
        if (Path.IsPathRooted(source))
        {
            localPath = source;
            return true;
        }
        localPath = "";
        return false;
    }

    private static async Task CopyWithProgressAsync(
        string srcPath,
        string dstPath,
        IProgress<(double Percent, long DownloadedBytes, long TotalBytes)>? progress,
        CancellationToken ct)
    {
        await using var src = new FileStream(srcPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        await using var dst = new FileStream(dstPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true);
        await CopyStreamWithProgressAsync(src, dst, src.Length, progress, ct).ConfigureAwait(false);
    }

    private static async Task DownloadHttpWithProgressAsync(
        Uri httpUri,
        string dstPath,
        long fallbackTotalBytes,
        IProgress<(double Percent, long DownloadedBytes, long TotalBytes)>? progress,
        CancellationToken ct)
    {
        using var resp = await DownloadHttpClient.GetAsync(httpUri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? fallbackTotalBytes;
        await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = new FileStream(dstPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true);
        await CopyStreamWithProgressAsync(src, dst, total, progress, ct).ConfigureAwait(false);
    }

    private static async Task CopyStreamWithProgressAsync(
        Stream src,
        Stream dst,
        long totalBytes,
        IProgress<(double Percent, long DownloadedBytes, long TotalBytes)>? progress,
        CancellationToken ct)
    {
        byte[] buffer = new byte[65536];
        long totalRead = 0;
        int read;
        while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            totalRead += read;
            double pct = totalBytes > 0 ? Math.Clamp(totalRead * 100.0 / totalBytes, 0.0, 100.0) : -1.0;
            progress?.Report((pct, totalRead, totalBytes));
        }
        await dst.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task ValidateInstallerFileAsync(string path, string expectedSha256, CancellationToken ct)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists || fi.Length < 2)
            throw WithCode(new InvalidDataException("Downloaded installer is empty or corrupted."), "installer_empty");

        await using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            byte[] magic = new byte[2];
            int n = await fs.ReadAsync(magic, ct).ConfigureAwait(false);
            if (n < 2 || magic[0] != 0x4D || magic[1] != 0x5A) // "MZ"
                throw WithCode(new InvalidDataException("Downloaded file is not a valid Windows executable (missing MZ header)."), "installer_bad_header");
        }

        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
            byte[] hash = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
            string actualHex = Convert.ToHexString(hash).ToLowerInvariant();
            string expectedHex = expectedSha256.Trim().ToLowerInvariant();
            if (!string.Equals(actualHex, expectedHex, StringComparison.Ordinal))
                throw WithCode(
                    new InvalidDataException($"Installer SHA-256 verification failed.\nExpected: {expectedHex}\nActual: {actualHex}"),
                    "installer_sha_mismatch",
                    $"{expectedHex}|{actualHex}");
        }
    }

    public static void LaunchInstaller(string installerPath)
    {
        if (string.IsNullOrWhiteSpace(installerPath) || !File.Exists(installerPath))
            throw WithCode(new FileNotFoundException("Downloaded installer not found.", installerPath), "installer_not_found", installerPath ?? "");

        Process.Start(new ProcessStartInfo(installerPath)
        {
            UseShellExecute = true
        });
    }

    private static string SanitizeFileName(string name, string fallback)
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        string clean = sb.ToString().Trim();
        return string.IsNullOrWhiteSpace(clean) ? fallback : clean;
    }

    private static bool TryGetPropertyCI(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
            return true;
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static string GetStringCI(JsonElement obj, string name)
    {
        if (TryGetPropertyCI(obj, name, out var el) && el.ValueKind == JsonValueKind.String)
            return el.GetString() ?? "";
        return "";
    }

    private static long GetInt64CI(JsonElement obj, string name)
    {
        if (TryGetPropertyCI(obj, name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out long v))
            return v;
        return 0;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
            // Best-effort cleanup of temp partial file after failure.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of temp partial file after failure.
        }
    }
}
