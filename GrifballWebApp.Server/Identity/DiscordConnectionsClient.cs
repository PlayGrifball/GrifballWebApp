using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GrifballWebApp.Server.Identity;

/// <summary>An Xbox account connected to someone's Discord, as Discord says: its id, and its name (the gamertag).</summary>
public record DiscordXboxConnection(string Id, string Name);

public interface IDiscordConnectionsClient
{
    /// <summary>
    /// The Xbox connection Discord has verified for the person who gave this access token (the <c>connections</c> scope), the
    /// first when there are several; null when there is none. Throws when Discord can't be asked.
    /// </summary>
    Task<DiscordXboxConnection?> VerifiedXboxAsync(string accessToken, CancellationToken ct = default);
}

/// <inheritdoc/>
/// <remarks>GET /users/@me/connections: https://docs.discord.com/developers/resources/user</remarks>
public class DiscordConnectionsClient : IDiscordConnectionsClient
{
    public const string Endpoint = "https://discord.com/api/v10/users/@me/connections";
    public const string XboxType = "xbox";

    private readonly HttpClient _http;

    public DiscordConnectionsClient(HttpClient http) => _http = http;

    public async Task<DiscordXboxConnection?> VerifiedXboxAsync(string accessToken, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await _http.SendAsync(request, ct);
        // The status alone: the body is the person's connections, and the token is never logged
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Discord refused to list the connections: {(int)response.StatusCode}");

        var connections = await response.Content.ReadFromJsonAsync<List<Connection>>(ct) ?? [];
        return connections
            .Where(c => c is { Type: XboxType, Verified: true, Revoked: not true } && !string.IsNullOrWhiteSpace(c.Id) && !string.IsNullOrWhiteSpace(c.Name))
            .Select(c => new DiscordXboxConnection(c.Id!, c.Name!))
            .FirstOrDefault();
    }

    private sealed class Connection
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("type")] public string? Type { get; set; }
        [JsonPropertyName("verified")] public bool Verified { get; set; }
        [JsonPropertyName("revoked")] public bool? Revoked { get; set; }
    }
}
