using GrifballWebApp.Application.Identity;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GrifballWebApp.Server.Identity;

public interface IDiscordConnectionsClient
{
    /// <summary>
    /// The Xbox connections Discord has verified for the person who gave this access token (the <c>connections</c> scope), in
    /// Discord's order; empty when there are none. Throws when Discord can't be asked.
    /// </summary>
    Task<IReadOnlyList<DiscordXboxConnection>> VerifiedXboxesAsync(string accessToken, CancellationToken ct = default);
}

/// <inheritdoc/>
/// <remarks>GET /users/@me/connections: https://docs.discord.com/developers/resources/user</remarks>
public partial class DiscordConnectionsClient : IDiscordConnectionsClient
{
    public const string Endpoint = "https://discord.com/api/v10/users/@me/connections";
    public const string XboxType = "xbox";

    private readonly HttpClient _http;
    private readonly ILogger<DiscordConnectionsClient> _logger;

    public DiscordConnectionsClient(HttpClient http, ILogger<DiscordConnectionsClient> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<IReadOnlyList<DiscordXboxConnection>> VerifiedXboxesAsync(string accessToken, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await _http.SendAsync(request, ct);
        // The status alone: the access token is never logged
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Discord refused to list the connections: {(int)response.StatusCode}");

        var entries = await response.Content.ReadFromJsonAsync<List<JsonElement>>(ct) ?? [];
        var connections = entries.Select(e => (Json: e, Connection: e.Deserialize<Connection>())).ToList();
        LogConnections(connections);
        return connections
            .Select(c => c.Connection)
            .Where(c => c is { Type: XboxType, Verified: true, Revoked: not true } && !string.IsNullOrWhiteSpace(c.Id) && !string.IsNullOrWhiteSpace(c.Name))
            .Select(c => new DiscordXboxConnection(c!.Id!, c.Name!))
            .ToList();
    }

    /// <summary>
    /// Verbose on purpose while we learn what Discord says of an Xbox connection: each Xbox entry whole, as Discord gave it
    /// (anything named like a token left out), and only the types of the others.
    /// </summary>
    private void LogConnections(List<(JsonElement Json, Connection? Connection)> connections)
    {
        if (!_logger.IsEnabled(LogLevel.Information))
            return;
        var types = string.Join(", ", connections.Select(c => c.Connection?.Type));
        LogListed(connections.Count, types);
        foreach (var (json, _) in connections.Where(c => c.Connection?.Type == XboxType))
        {
            var fields = json.EnumerateObject()
                .Where(p => !p.Name.Contains("token", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(p => p.Name, p => p.Value);
            var entry = JsonSerializer.Serialize(fields);
            LogXboxEntry(entry);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Discord listed {Count} connections, of types: {Types}")]
    private partial void LogListed(int count, string types);

    [LoggerMessage(Level = LogLevel.Information, Message = "Discord Xbox connection as Discord gave it: {Connection}")]
    private partial void LogXboxEntry(string connection);

    private sealed class Connection
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("type")] public string? Type { get; set; }
        [JsonPropertyName("verified")] public bool Verified { get; set; }
        [JsonPropertyName("revoked")] public bool? Revoked { get; set; }
    }
}
