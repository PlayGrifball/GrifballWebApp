using Microsoft.Extensions.AI;
using OllamaSharp.Models.Chat;

namespace GrifballWebApp.Infrastructure.Chat;

/// <summary>
/// Tells Ollama whether to think before it answers (<see cref="ChatModels.OllamaThinkKey"/>, or a listed model's Think). Through the
/// request's own field: <see cref="ChatOptions.Reasoning"/> has no plain "yes", which some models take and no level.
/// </summary>
public sealed class OllamaThink(IChatClient inner, string think) : DelegatingChatClient(inner)
{
    public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
        => base.GetResponseAsync(messages, Thinking(options), cancellationToken);

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
        => base.GetStreamingResponseAsync(messages, Thinking(options), cancellationToken);

    private ChatOptions Thinking(ChatOptions? options)
    {
        var told = options?.Clone() ?? new ChatOptions();
        told.RawRepresentationFactory = _ => new ChatRequest { Think = bool.TryParse(think, out var on) ? on : new ThinkValue(think) };
        return told;
    }
}
