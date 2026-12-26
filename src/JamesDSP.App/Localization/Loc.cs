using System.Windows;

namespace JamesDSP.App;

public static class Loc
{
    public static string CurrentLanguage { get; private set; } = "zh-CN";

    public static bool IsEnglish =>
        string.Equals(CurrentLanguage, "en-US", StringComparison.OrdinalIgnoreCase);

    public static void ApplyLanguage(string effectiveLang)
    {
        string normalized = string.Equals(effectiveLang, "en-US", StringComparison.OrdinalIgnoreCase)
            ? "en-US"
            : "zh-CN";

        var app = System.Windows.Application.Current;
        if (app == null)
        {
            CurrentLanguage = normalized;
            return;
        }

        var uri = new Uri($"pack://application:,,,/Localization/Strings.{normalized}.xaml", UriKind.Absolute);
        var nextDict = new ResourceDictionary { Source = uri };

        var merged = app.Resources.MergedDictionaries;
        for (int i = merged.Count - 1; i >= 0; i--)
        {
            var src = merged[i].Source?.OriginalString;
            if (!string.IsNullOrEmpty(src) &&
                src.Contains("Localization/Strings.", StringComparison.OrdinalIgnoreCase))
            {
                merged.RemoveAt(i);
            }
        }

        merged.Insert(0, nextDict);
        CurrentLanguage = normalized;
    }

    public static string T(string key, string? fallback = null)
    {
        var app = System.Windows.Application.Current;
        if (app != null && app.TryFindResource(key) is string s)
            return s;
        return fallback ?? key;
    }

    public static string F(string key, params object[] args)
    {
        string template = T(key);
        if (args.Length == 0)
            return template;

        try
        {
            return string.Format(template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }
}
