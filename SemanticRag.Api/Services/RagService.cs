using Microsoft.SemanticKernel;

namespace SemanticRag.Api.Services;

public interface IRagService
{
    IAsyncEnumerable<string> StreamChatAsync(string message, CancellationToken ct = default);
    Task<string> ChatAsync(string message, CancellationToken ct = default);
    Task IndexDocumentAsync(string name, string content, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetDocumentNamesAsync(CancellationToken ct = default);
}

public sealed class RagService : IRagService
{
    private readonly Kernel _kernel;
    private readonly ILogger<RagService> _logger;

    public RagService(Kernel kernel, ILogger<RagService> logger)
    {
        _kernel = kernel;
        _logger = logger;
    }

    public async IAsyncEnumerable<string> StreamChatAsync(
        string message,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        _logger.LogInformation("StreamChat: {Message}", message);

        await foreach (var chunk in _kernel.InvokePromptStreamingAsync(BuildPrompt(message), cancellationToken: ct))
        {
            yield return chunk.ToString();
        }
    }

    public async Task<string> ChatAsync(string message, CancellationToken ct = default)
    {
        _logger.LogInformation("Chat: {Message}", message);

        var result = await _kernel.InvokePromptAsync(BuildPrompt(message), cancellationToken: ct);
        return result.ToString();
    }

    public Task IndexDocumentAsync(string name, string content, CancellationToken ct = default)
    {
        // TODO: chunk content, generate embeddings, upsert into vector store
        _logger.LogInformation("IndexDocument (stub): {Name} ({Length} chars)", name, content.Length);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> GetDocumentNamesAsync(CancellationToken ct = default)
    {
        // TODO: query vector store for distinct document names
        return Task.FromResult<IReadOnlyList<string>>(["(No documents indexed yet — RAG logic is a placeholder)"]);
    }

    private static string BuildPrompt(string message) =>
        $"""
        You are a helpful RAG assistant. Answer the following question clearly and concisely.
        Note: document retrieval context will be injected here in a future implementation.

        Question: {message}
        """;
}
