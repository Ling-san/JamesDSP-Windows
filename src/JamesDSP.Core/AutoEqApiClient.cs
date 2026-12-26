using System.Net.Http;
using System.Text.Json;

namespace JamesDSP.Core;

public sealed record AutoEqSearchResult(string Name, string Source, int Rank, long Id)
{
    public override string ToString()
    {
        string src = string.IsNullOrWhiteSpace(Source) ? "" : $"  [{Source}]";
        string rnk = Rank > 0 ? $"  #{Rank}" : "";
        return $"{Name}{src}{rnk}";
    }
}

public sealed record AutoEqSearchResponse(IReadOnlyList<AutoEqSearchResult> Results, bool IsPartial);

public static class AutoEqApiClient
{
    public const string DefaultBaseUrl = "https://aeq.timschneeberger.me/";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("JamesDSP-Windows/1.0");
        return client;
    }

    public static async Task<AutoEqSearchResponse> SearchAsync(
        string query,
        string baseUrl = DefaultBaseUrl,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            return new AutoEqSearchResponse([], false);

        string url = $"{baseUrl.TrimEnd('/')}/results/search/{Uri.EscapeDataString(query.Trim())}";
        using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        bool isPartial = resp.Headers.TryGetValues("X-Partial-Result", out var vals) &&
                         vals.Any(v => v.Trim() == "1");

        string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var list = new List<AutoEqSearchResult>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                string name = el.TryGetProperty("n", out var n) ? n.GetString() ?? "" : "";
                string source = el.TryGetProperty("s", out var s) ? s.GetString() ?? "" : "";
                int rank = el.TryGetProperty("r", out var r) && r.TryGetInt32(out int ri) ? ri : 0;
                long id = el.TryGetProperty("i", out var idEl) && idEl.TryGetInt64(out long lid) ? lid : 0;
                if (id > 0 && !string.IsNullOrWhiteSpace(name))
                    list.Add(new AutoEqSearchResult(name, source, rank, id));
            }
        }
        return new AutoEqSearchResponse(list, isPartial);
    }

    public static async Task<string> GetProfileAsync(
        long id,
        string baseUrl = DefaultBaseUrl,
        CancellationToken ct = default)
    {
        string url = $"{baseUrl.TrimEnd('/')}/results/{id}";
        using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }
}
