using System.Text;
using System.Text.RegularExpressions;

namespace JamesDSP.Core;

public enum FeedbackKind
{
    BugReport,
    FeatureSuggestion,
    General
}

public sealed record FeedbackDiagnostics(
    string AppVersion,
    string OsVersion,
    string UiLanguage,
    bool ApoLive,
    bool DllRegistered,
    uint SampleRate,
    uint Channels,
    uint LastProcessUs,
    string InstalledMode,
    string ActiveModulesSummary,
    string DefaultEndpointName);

public static class FeedbackHelper
{
    public const string GitHubRepoSlug = UpdateManager.DefaultUpdateFeedUrl;
    public const string IssuesUrl = "https://github.com/Ling-san/JamesDSP-Windows/issues";
    public const string NewIssueChooseUrl = "https://github.com/Ling-san/JamesDSP-Windows/issues/new/choose";

    private const int MaxUrlLength = 1900;

    private static readonly Regex UserProfilePathRegex = new(
        @"(?i)((?:[A-Z]:|\\\\[^\\/\r\n]+(?:\\[A-Z]\$)?)[\\/]Users[\\/])([^\\/\r\n]+)",
        RegexOptions.Compiled);

    public static string SanitizeForPublicDiagnostics(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return string.Empty;

        string scrubbed = UserProfilePathRegex.Replace(raw, "$1<user>");
        var sb = new StringBuilder(scrubbed.Length);
        foreach (char c in scrubbed)
        {
            if (c == '\r' || c == '\n' || c == '\t' || !char.IsControl(c))
                sb.Append(c);
        }
        return sb.ToString();
    }

    public static string BuildDiagnosticsMarkdown(FeedbackDiagnostics diag)
    {
        ArgumentNullException.ThrowIfNull(diag);

        string apoState = diag.ApoLive
            ? "Live"
            : diag.DllRegistered
                ? "Registered (Idle)"
                : "Not Registered";

        string appVersion = SanitizeForPublicDiagnostics(diag.AppVersion).Trim();
        string osVersion = SanitizeForPublicDiagnostics(diag.OsVersion).Trim();
        string uiLanguage = SanitizeForPublicDiagnostics(diag.UiLanguage).Trim();
        string mode = SanitizeForPublicDiagnostics(diag.InstalledMode).Trim();
        string endpoint = SanitizeForPublicDiagnostics(diag.DefaultEndpointName).Trim();
        string modules = SanitizeForPublicDiagnostics(diag.ActiveModulesSummary).Trim();

        var sb = new StringBuilder(384);
        sb.AppendLine($"- App Version: v{(string.IsNullOrEmpty(appVersion) ? "unknown" : appVersion)}");
        sb.AppendLine($"- OS: {(string.IsNullOrEmpty(osVersion) ? "unknown" : osVersion)}");
        sb.AppendLine($"- UI Language: {(string.IsNullOrEmpty(uiLanguage) ? "unknown" : uiLanguage)}");
        sb.AppendLine($"- APO State: {apoState}");
        sb.AppendLine($"- Mode: {(string.IsNullOrEmpty(mode) ? "N/A" : mode)}");
        if (diag.ApoLive)
        {
            sb.AppendLine($"- Audio Format: {diag.SampleRate} Hz / {diag.Channels}ch / {diag.LastProcessUs} us");
        }
        sb.AppendLine($"- Default Endpoint: {(string.IsNullOrEmpty(endpoint) ? "N/A" : endpoint)}");
        sb.Append($"- Active DSP Modules: {(string.IsNullOrEmpty(modules) ? "None" : modules)}");
        return sb.ToString();
    }

    public static string BuildGitHubIssueUrl(
        FeedbackKind kind,
        FeedbackDiagnostics diag,
        string? title = null,
        string? extraDescription = null)
    {
        ArgumentNullException.ThrowIfNull(diag);

        if (kind == FeedbackKind.General)
            return NewIssueChooseUrl;

        string baseUrl = kind == FeedbackKind.BugReport
            ? $"https://github.com/{GitHubRepoSlug}/issues/new?template=bug_report.yml&labels=bug"
            : $"https://github.com/{GitHubRepoSlug}/issues/new?template=feature_request.yml&labels=enhancement";

        string descParam = kind == FeedbackKind.BugReport ? "description" : "problem";
        string envText = TruncateClean(BuildDiagnosticsMarkdown(diag), 900);
        string titleText = string.IsNullOrWhiteSpace(title)
            ? string.Empty
            : TruncateClean(SanitizeForPublicDiagnostics(title).Trim(), 160);
        string descText = string.IsNullOrWhiteSpace(extraDescription)
            ? string.Empty
            : TruncateClean(SanitizeForPublicDiagnostics(extraDescription).Trim(), 900);

        string Assemble(string t, string d, string e)
        {
            var sb = new StringBuilder(baseUrl);
            sb.Append("&environment=").Append(Uri.EscapeDataString(e));
            if (!string.IsNullOrEmpty(t))
                sb.Append("&title=").Append(Uri.EscapeDataString(t));
            if (!string.IsNullOrEmpty(d))
                sb.Append('&').Append(descParam).Append('=').Append(Uri.EscapeDataString(d));
            return sb.ToString();
        }

        string url = Assemble(titleText, descText, envText);
        while (url.Length > MaxUrlLength)
        {
            if (descText.Length > 0 && descText.Length >= envText.Length && descText.Length >= titleText.Length)
            {
                descText = ShrinkByRatio(descText, url.Length - MaxUrlLength);
            }
            else if (envText.Length > 0 && envText.Length >= titleText.Length)
            {
                envText = ShrinkByRatio(envText, url.Length - MaxUrlLength);
            }
            else if (titleText.Length > 0)
            {
                titleText = ShrinkByRatio(titleText, url.Length - MaxUrlLength);
            }
            else
            {
                break;
            }
            url = Assemble(titleText, descText, envText);
        }

        return url;
    }

    public static string BuildCrashReportUrl(string appVersion, Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);

        string sanitizedMessage = SanitizeForPublicDiagnostics(ex.Message).Replace('\r', ' ').Replace('\n', ' ').Trim();
        string truncatedMsg = TruncateClean(sanitizedMessage, 80);
        string title = $"[Crash] {ex.GetType().Name}: {truncatedMsg}";

        string stack = SanitizeForPublicDiagnostics(ex.StackTrace);
        if (stack.Length > 600)
            stack = TruncateClean(stack, 600);

        var desc = new StringBuilder(768);
        desc.AppendLine("Unhandled exception occurred in JamesDSP for Windows.");
        desc.AppendLine();
        desc.AppendLine($"Type: `{ex.GetType().FullName ?? ex.GetType().Name}`");
        desc.AppendLine($"Message: {SanitizeForPublicDiagnostics(ex.Message)}");
        if (!string.IsNullOrWhiteSpace(stack))
        {
            desc.AppendLine();
            desc.AppendLine("Stack trace:");
            desc.AppendLine("```");
            desc.AppendLine(stack);
            desc.Append("```");
        }

        var diag = new FeedbackDiagnostics(
            AppVersion: appVersion,
            OsVersion: Environment.OSVersion.VersionString,
            UiLanguage: System.Globalization.CultureInfo.CurrentUICulture.Name,
            ApoLive: false,
            DllRegistered: false,
            SampleRate: 0,
            Channels: 0,
            LastProcessUs: 0,
            InstalledMode: "N/A",
            ActiveModulesSummary: "Unknown (crash path)",
            DefaultEndpointName: "N/A");

        return BuildGitHubIssueUrl(FeedbackKind.BugReport, diag, title, desc.ToString());
    }

    private static string TruncateClean(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxChars)
            return text;
        if (maxChars <= 0)
            return string.Empty;

        int cut = maxChars;
        if (cut > 0 && cut < text.Length && char.IsHighSurrogate(text[cut - 1]))
            cut--;
        return text[..cut];
    }

    private static string ShrinkByRatio(string text, int overflowChars)
    {
        if (text.Length == 0) return string.Empty;
        int reduce = Math.Max(8, Math.Min(text.Length, (overflowChars / 3) + 16));
        int nextLen = Math.Max(0, text.Length - reduce);
        return TruncateClean(text, nextLen);
    }
}
