using Google;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Sheets.v4;
using Microsoft.Extensions.Configuration;

namespace GrifballWebApp.Infrastructure.Excel;

/// <summary>A Google Sheets workbook's tabs, read with the Sheets API.</summary>
public interface IGoogleSheetTabs
{
    /// <summary>The workbook's tabs' gids by name; null when the API refuses it (a sheet the account can't open, one gone).</summary>
    Task<Dictionary<string, string>?> Gids(string spreadsheetID, CancellationToken ct);
}

/// <summary>
/// <see cref="IGoogleSheetTabs"/> through the service account the export to Google Sheets uses (<c>GoogleSheets:Key</c>,
/// <see cref="ExcelService"/>): registered only where that key is set. A sheet anyone with its link can view is open to it.
/// </summary>
public sealed class GoogleSheetTabs(SheetsService sheets) : IGoogleSheetTabs
{
    /// <summary>A Sheets API client signed in as the service account whose key file <paramref name="keyPath"/> is.</summary>
    public static SheetsService ServiceFor(string keyPath)
    {
        // A service account's key file: read as that type only, not whatever credential the file says it is
        var credential = CredentialFactory.FromFile<ServiceAccountCredential>(keyPath)
            .ToGoogleCredential()
            .CreateScoped(SheetsService.Scope.Spreadsheets);
        return new SheetsService(new Google.Apis.Services.BaseClientService.Initializer { HttpClientInitializer = credential });
    }

    /// <summary>The service account's key file, when the configuration names one that is there (the chart names its path even when
    /// an optional secret isn't mounted).</summary>
    public static string? KeyPath(IConfiguration configuration)
        => configuration.GetValue<string>("GoogleSheets:Key") is { } path && !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? path : null;

    public async Task<Dictionary<string, string>?> Gids(string spreadsheetID, CancellationToken ct)
    {
        var request = sheets.Spreadsheets.Get(spreadsheetID);
        // Only each tab's ID and name, not its cells
        request.Fields = "sheets.properties(sheetId,title)";
        try
        {
            var spreadsheet = await request.ExecuteAsync(ct);
            var gids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var properties in (spreadsheet.Sheets ?? []).Select(s => s.Properties).OfType<Google.Apis.Sheets.v4.Data.SheetProperties>())
                // The API leaves out a field at its default: no sheetId is the first tab's 0
                if (properties.Title is { } title)
                    gids.TryAdd(title, (properties.SheetId ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture));
            return gids;
        }
        catch (GoogleApiException)
        {
            return null;
        }
    }
}
