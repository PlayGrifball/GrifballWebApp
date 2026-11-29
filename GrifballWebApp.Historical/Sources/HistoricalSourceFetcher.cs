using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Infrastructure.Excel;

namespace GrifballWebApp.Historical.Sources;

public sealed record FetchedContent(byte[] Content, string ContentType);

/// <summary>A download that didn't give the source's content (an error status, a sign-in page, nothing).</summary>
public sealed class HistoricalFetchException(string message) : Exception(message);

/// <summary>
/// Downloads a source the way it is published: a Google Sheets workbook as its xlsx export (one tab's gviz CSV when the
/// export is refused and the catalog names that tab), a page or channel at its URL, a Wayback capture at its permanent
/// URL. Anonymous, like a visitor: only what the sheets' owners share publicly.
/// </summary>
public partial class HistoricalSourceFetcher
{
    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private readonly HttpClient _http;

    public HistoricalSourceFetcher(HttpClient http)
    {
        _http = http;
    }

    /// <summary>The client a refresh downloads with (and a copy of the archive, HistoricalArchive.Test): a User-Agent of its own,
    /// 2 minutes a download, 64 MB at most.</summary>
    public static void Configure(HttpClient client)
    {
        client.Timeout = TimeSpan.FromMinutes(2);
        client.MaxResponseContentBufferSize = 64 * 1024 * 1024;
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GrifballWebApp/1.0 (historical archive)");
    }

    public static string ExportUrl(string sheetKey) => $"https://docs.google.com/spreadsheets/d/{sheetKey}/export?format=xlsx";

    public static string CsvUrl(string sheetKey, string? gid) => $"https://docs.google.com/spreadsheets/d/{sheetKey}/gviz/tq?tqx=out:csv{(gid is null ? "" : $"&gid={gid}")}";

    public static string WaybackUrl(string timestamp, string url) => $"https://web.archive.org/web/{timestamp}id_/{url}";

    /// <summary>The workbook's editor page, as a visitor opens it.</summary>
    public static string EditUrl(string sheetKey) => $"https://docs.google.com/spreadsheets/d/{sheetKey}/edit";

    /// <summary>
    /// A workbook's tabs' gids by name from its editor page, as a visitor opens it: the one place an Excel file in Drive gives
    /// them (the Sheets API refuses Office files, and their CSV export answers 400). Not an API: the page embeds each tab, hidden
    /// ones too, as <c>[4,0,"gid",[{"1":[[0,0,"name"]</c> in a JSON string of its own, which Google may change. Null when the page
    /// has none (a sheet not shared, a page changed).
    /// </summary>
    public async Task<Dictionary<string, string>?> PageTabGids(string sheetKey, CancellationToken ct)
    {
        var (_, html, type) = await Get(EditUrl(sheetKey), ct);
        if (html is null || !type.Contains("html", StringComparison.OrdinalIgnoreCase))
            return null;
        var gids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (System.Text.RegularExpressions.Match tab in PageTab().Matches(System.Text.Encoding.UTF8.GetString(html)))
            if (Unescaped(tab.Groups["name"].Value) is { Length: > 0 } name)
                gids.TryAdd(name, tab.Groups["gid"].Value);
        return gids.Count > 0 ? gids : null;
    }

    /// <summary>A tab's name as the page writes it: escaped twice (a JSON string in a JSON string). Null for one that isn't.</summary>
    private static string? Unescaped(string escaped)
    {
        try
        {
            var once = System.Text.Json.JsonSerializer.Deserialize<string>($"\"{escaped}\"");
            return once is null ? null : System.Text.Json.JsonSerializer.Deserialize<string>($"\"{once}\"");
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public async Task<FetchedContent> Fetch(HistoricalSource source, CancellationToken ct)
    {
        switch (source.Kind)
        {
            case HistoricalSourceKind.GoogleSheet:
                var key = source.SheetKey ?? throw new HistoricalFetchException("no sheet key");
                var (status, xlsx, _) = await Get(ExportUrl(key), ct);
                if (xlsx is not null && SheetWorkbook.IsZip(xlsx))
                    return new FetchedContent(xlsx, XlsxContentType);
                if (source.CsvSheetName is not null)
                    return await Csv(key, source.Gid, ct);
                throw new HistoricalFetchException($"the xlsx export answered {status}");
            case HistoricalSourceKind.GoogleSheetCsv:
                return await Csv(source.SheetKey ?? throw new HistoricalFetchException("no sheet key"), source.Gid, ct);
            case HistoricalSourceKind.Wayback:
                return await Page(WaybackUrl(source.WaybackTimestamp ?? throw new HistoricalFetchException("no capture timestamp"), source.Url), ct);
            default:
                return await Page(source.Url, ct);
        }
    }

    private async Task<FetchedContent> Csv(string sheetKey, string? gid, CancellationToken ct)
    {
        var (status, csv, type) = await Get(CsvUrl(sheetKey, gid), ct);
        // A private sheet answers with its sign-in page
        if (csv is null || csv.Length == 0 || type.Contains("html", StringComparison.OrdinalIgnoreCase))
            throw new HistoricalFetchException($"the CSV export answered {status}{(type.Length > 0 ? $" ({type})" : "")}");
        return new FetchedContent(csv, "text/csv");
    }

    private async Task<FetchedContent> Page(string url, CancellationToken ct)
    {
        var (status, content, type) = await Get(url, ct);
        if (content is null || content.Length == 0)
            throw new HistoricalFetchException($"answered {status}");
        return new FetchedContent(content, type.Length > 0 ? type : "text/html");
    }

    /// <summary>The status, the body when it succeeded (null otherwise) and its content type.</summary>
    private async Task<(int Status, byte[]? Content, string ContentType)> Get(string url, CancellationToken ct)
    {
        using var response = await _http.GetAsync(url, ct);
        var type = response.Content.Headers.ContentType?.MediaType ?? "";
        // Google sends a private sheet's visitors to its sign-in page
        if (!response.IsSuccessStatusCode || response.RequestMessage?.RequestUri?.Host.StartsWith("accounts.", StringComparison.OrdinalIgnoreCase) == true)
            return ((int)response.StatusCode, null, type);
        return ((int)response.StatusCode, await response.Content.ReadAsByteArrayAsync(ct), type);
    }

    // [4,0,\"gid\",[{\"1\":[[0,0,\"name\"] as the page writes it: the name up to its unescaped closing quote
    [System.Text.RegularExpressions.GeneratedRegex(@"\[\d+,0,\\""(?<gid>\d+)\\"",\[\{\\""1\\"":\[\[0,0,\\""(?<name>(?:\\\\\\""|\\\\.|[^\\""])*?)\\""\]")]
    private static partial System.Text.RegularExpressions.Regex PageTab();
}
