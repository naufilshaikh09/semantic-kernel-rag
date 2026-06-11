#pragma warning disable SKEXP0001  // InMemory vector store is experimental
#pragma warning disable CS0618    // ITextEmbeddingGenerationService is obsolete but stable

using System.Runtime.CompilerServices;
using Microsoft.Extensions.VectorData;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Connectors.InMemory;
using Microsoft.SemanticKernel.Embeddings;
using SemanticRag.Api.Models;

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
    private const string CollectionName = "documents";
    private const int TopK = 6;
    private const string NoContextReply =
        "Sorry, I don't have knowledge about that based on the uploaded documents.";

    private readonly record struct PromptResult(string Content, bool IsStatic = false);

    private readonly Kernel _kernel;
    private readonly InMemoryVectorStore _vectorStore;
    private readonly DocumentRegistry _registry;
    private readonly ILogger<RagService> _logger;

    public RagService(
        Kernel kernel,
        InMemoryVectorStore vectorStore,
        DocumentRegistry registry,
        ILogger<RagService> logger)
    {
        _kernel = kernel;
        _vectorStore = vectorStore;
        _registry = registry;
        _logger = logger;
    }

    public async IAsyncEnumerable<string> StreamChatAsync(
        string message,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        _logger.LogInformation("StreamChat: {Message}", message);
        var result = await BuildPromptResultAsync(message, ct);

        if (result.IsStatic)
        {
            yield return result.Content;
            yield break;
        }

        await foreach (var chunk in _kernel.InvokePromptStreamingAsync(result.Content, cancellationToken: ct))
            yield return chunk.ToString();
    }

    public async Task<string> ChatAsync(string message, CancellationToken ct = default)
    {
        _logger.LogInformation("Chat: {Message}", message);
        var result = await BuildPromptResultAsync(message, ct);

        if (result.IsStatic)
            return result.Content;

        var response = await _kernel.InvokePromptAsync(result.Content, cancellationToken: ct);
        return response.ToString();
    }

    public async Task IndexDocumentAsync(string name, string content, CancellationToken ct = default)
    {
        _logger.LogInformation("Indexing document: {Name} ({Length} chars)", name, content.Length);

        var embedder = _kernel.Services.GetRequiredService<ITextEmbeddingGenerationService>();
        var chunks = TextChunker.Chunk(content);

        if (chunks.Count == 0)
        {
            _logger.LogWarning("Document {Name} produced no chunks — skipping", name);
            return;
        }

        var embeddings = await embedder.GenerateEmbeddingsAsync(chunks.ToList(), cancellationToken: ct);
        var collection = _vectorStore.GetCollection<Guid, DocumentChunk>(CollectionName);
        await collection.EnsureCollectionExistsAsync(ct);

        for (int i = 0; i < chunks.Count; i++)
        {
            await collection.UpsertAsync(new DocumentChunk
            {
                Id = Guid.NewGuid(),
                DocumentName = name,
                Content = chunks[i],
                ChunkIndex = i,
                Embedding = embeddings[i]
            }, cancellationToken: ct);
        }

        _registry.Register(name);
        _logger.LogInformation("Indexed {Name}: {ChunkCount} chunks stored", name, chunks.Count);
    }

    public Task<IReadOnlyList<string>> GetDocumentNamesAsync(CancellationToken ct = default)
        => Task.FromResult(_registry.GetAll());

    private async Task<PromptResult> BuildPromptResultAsync(string message, CancellationToken ct)
    {
        if (!_registry.HasDocuments)
            return new PromptResult(BuildDirectPrompt(message));

        try
        {
            var embedder = _kernel.Services.GetRequiredService<ITextEmbeddingGenerationService>();
            var queryEmbedding = await embedder.GenerateEmbeddingAsync(message, cancellationToken: ct);

            var collection = _vectorStore.GetCollection<Guid, DocumentChunk>(CollectionName);
            await collection.EnsureCollectionExistsAsync(ct);
            var searchResults = collection.SearchAsync(queryEmbedding, TopK, cancellationToken: ct);

            var contextParts = new List<string>();
            await foreach (var result in searchResults.WithCancellation(ct))
            {
                if (!string.IsNullOrWhiteSpace(result.Record.Content))
                    contextParts.Add(result.Record.Content);
            }

            if (contextParts.Count == 0)
                return new PromptResult(NoContextReply, IsStatic: true);

            var docNames = string.Join(", ", _registry.GetAll());
            return new PromptResult(BuildRagPrompt(string.Join("\n\n---\n\n", contextParts), message, docNames));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "RAG retrieval failed");
            return new PromptResult(NoContextReply, IsStatic: true);
        }
    }

    private static string BuildRagPrompt(string context, string message, string docNames) =>
        $"""
        You are a document assistant. Answer the user's question using ONLY the provided document context.
        Do not use any knowledge outside the documents. If the answer is not found in the context,
        respond with exactly: "Sorry, I don't have knowledge about that based on the uploaded documents."

        Indexed documents: {docNames}

        Context from uploaded documents:
        {context}

        Question: {message}
        """;

    private static string BuildDirectPrompt(string message) =>
        $"""
        You are a helpful assistant. Answer the following question clearly and concisely.
        No documents have been uploaded yet — answer from your general knowledge.

        Question: {message}
        """;
}
