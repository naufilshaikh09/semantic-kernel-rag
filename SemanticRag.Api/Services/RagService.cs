#pragma warning disable SKEXP0001  // InMemory vector store is experimental
#pragma warning disable MEVD9001   // IVectorStore is experimental
#pragma warning disable CS0618    // ITextEmbeddingGenerationService is obsolete but stable

using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.VectorData;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Embeddings;
using SemanticRag.Api.Models;

namespace SemanticRag.Api.Services;

public record HistoryMessage(string Role, string Content);

public abstract record StreamChunk;
public record SourcesChunk(List<SourceReference> Sources) : StreamChunk;
public record TextChunk(string Delta) : StreamChunk;
public record SourceReference(string DocumentName, int ChunkIndex, int PageNumber, string Excerpt);

public interface IRagService
{
    IAsyncEnumerable<StreamChunk> StreamChatAsync(string message, IReadOnlyList<HistoryMessage>? history = null, CancellationToken ct = default);
    Task<(string Reply, IReadOnlyList<SourceReference> Sources)> ChatAsync(string message, IReadOnlyList<HistoryMessage>? history = null, CancellationToken ct = default);
    Task IndexDocumentAsync(string name, IReadOnlyList<PagedTextSegment> segments, CancellationToken ct = default);
    Task<bool> DeleteDocumentAsync(string name, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetDocumentNamesAsync(CancellationToken ct = default);
}

public sealed class RagService : IRagService
{
    private const string CollectionName = "documents";
    private const int TopK = 6;
    private const int MaxContextTokens = 3000;
    private const double MinRelevanceScore = 0.3;
    private const string NoContextReply =
        "Sorry, I don't have knowledge about that based on the uploaded documents.";

    private readonly IChatCompletionService _chat;
    private readonly ITextEmbeddingGenerationService _embedder;
    private readonly VectorStore _vectorStore;
    private readonly DocumentRegistry _registry;
    private readonly ILogger<RagService> _logger;

    public RagService(
        Kernel kernel,
        VectorStore vectorStore,
        DocumentRegistry registry,
        ILogger<RagService> logger)
    {
        _chat = kernel.GetRequiredService<IChatCompletionService>();
        _embedder = kernel.GetRequiredService<ITextEmbeddingGenerationService>();
        _vectorStore = vectorStore;
        _registry = registry;
        _logger = logger;
    }

    public async IAsyncEnumerable<StreamChunk> StreamChatAsync(
        string message,
        IReadOnlyList<HistoryMessage>? history = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        _logger.LogInformation("StreamChat: {Message}", message);
        var (chatHistory, isStatic, staticReply, sources) = await BuildChatHistoryAsync(message, history, ct);

        yield return new SourcesChunk(sources);

        if (isStatic)
        {
            yield return new TextChunk(staticReply);
            yield break;
        }

        await foreach (var delta in _chat.GetStreamingChatMessageContentsAsync(chatHistory, cancellationToken: ct))
            yield return new TextChunk(delta.Content ?? string.Empty);
    }

    public async Task<(string Reply, IReadOnlyList<SourceReference> Sources)> ChatAsync(
        string message,
        IReadOnlyList<HistoryMessage>? history = null,
        CancellationToken ct = default)
    {
        _logger.LogInformation("Chat: {Message}", message);
        var (chatHistory, isStatic, staticReply, sources) = await BuildChatHistoryAsync(message, history, ct);

        if (isStatic)
            return (staticReply, sources);

        var result = await _chat.GetChatMessageContentAsync(chatHistory, cancellationToken: ct);
        return (result.Content ?? string.Empty, sources);
    }

    public async Task IndexDocumentAsync(string name, IReadOnlyList<PagedTextSegment> segments, CancellationToken ct = default)
    {
        if (_registry.IsRegistered(name))
            throw new InvalidOperationException($"Document '{name}' is already indexed. Delete it first to re-upload.");

        var annotatedChunks = TextChunker.ChunkPaged(segments);
        _logger.LogInformation("Indexing document: {Name} ({ChunkCount} chunks)", name, annotatedChunks.Count);

        if (annotatedChunks.Count == 0)
        {
            _logger.LogWarning("Document {Name} produced no chunks — skipping", name);
            return;
        }

        var contents = annotatedChunks.Select(c => c.Content).ToList();
        var embeddings = await _embedder.GenerateEmbeddingsAsync(contents, cancellationToken: ct);
        var collection = _vectorStore.GetCollection<Guid, DocumentChunk>(CollectionName);
        await collection.EnsureCollectionExistsAsync(ct);

        var chunkIds = new List<Guid>(annotatedChunks.Count);
        for (int i = 0; i < annotatedChunks.Count; i++)
        {
            var id = Guid.NewGuid();
            chunkIds.Add(id);
            await collection.UpsertAsync(new DocumentChunk
            {
                Id = id,
                DocumentName = name,
                Content = annotatedChunks[i].Content,
                ChunkIndex = i,
                PageNumber = annotatedChunks[i].PageNumber,
                StartOffset = annotatedChunks[i].StartOffset,
                Embedding = embeddings[i]
            }, cancellationToken: ct);
        }

        _registry.Register(name, chunkIds);
        _logger.LogInformation("Indexed {Name}: {ChunkCount} chunks stored", name, annotatedChunks.Count);
    }

    public async Task<bool> DeleteDocumentAsync(string name, CancellationToken ct = default)
    {
        var chunkIds = _registry.GetChunkIds(name);
        if (chunkIds.Count == 0) return false;

        var collection = _vectorStore.GetCollection<Guid, DocumentChunk>(CollectionName);
        foreach (var id in chunkIds)
            await collection.DeleteAsync(id, cancellationToken: ct);

        _registry.Unregister(name);
        _logger.LogInformation("Deleted document {Name}: {Count} chunks removed", name, chunkIds.Count);
        return true;
    }

    public Task<IReadOnlyList<string>> GetDocumentNamesAsync(CancellationToken ct = default)
        => Task.FromResult(_registry.GetAll());

    private async Task<(ChatHistory History, bool IsStatic, string StaticReply, List<SourceReference> Sources)> BuildChatHistoryAsync(
        string message,
        IReadOnlyList<HistoryMessage>? history,
        CancellationToken ct)
    {
        var emptySources = new List<SourceReference>();

        if (!_registry.HasDocuments)
        {
            var directHistory = new ChatHistory(
                "You are a helpful assistant. Answer questions clearly and concisely. " +
                "No documents have been uploaded yet — answer from your general knowledge.");

            if (history != null)
                foreach (var h in history.TakeLast(10))
                    AppendHistoryMessage(directHistory, h);

            directHistory.AddUserMessage(message);
            return (directHistory, false, string.Empty, emptySources);
        }

        try
        {
            var queryEmbedding = await _embedder.GenerateEmbeddingAsync(message, cancellationToken: ct);
            var collection = _vectorStore.GetCollection<Guid, DocumentChunk>(CollectionName);
            await collection.EnsureCollectionExistsAsync(ct);
            var searchResults = collection.SearchAsync(queryEmbedding, TopK, cancellationToken: ct);

            var contextParts = new List<string>();
            var sources = new List<SourceReference>();
            int usedTokens = 0;

            await foreach (var result in searchResults.WithCancellation(ct))
            {
                if (result.Score.HasValue && result.Score.Value < MinRelevanceScore) continue;
                if (string.IsNullOrWhiteSpace(result.Record.Content)) continue;

                int chunkTokens = TokenEstimator.Estimate(result.Record.Content);
                if (usedTokens + chunkTokens > MaxContextTokens) break;

                contextParts.Add(result.Record.Content);
                usedTokens += chunkTokens;

                var excerpt = result.Record.Content[..Math.Min(150, result.Record.Content.Length)];
                sources.Add(new SourceReference(
                    result.Record.DocumentName,
                    result.Record.ChunkIndex,
                    result.Record.PageNumber,
                    excerpt));
            }

            if (contextParts.Count == 0)
                return (new ChatHistory(), true, NoContextReply, emptySources);

            var docNames = string.Join(", ", _registry.GetAll());
            var context = string.Join("\n\n---\n\n", contextParts);

            var chatHistory = new ChatHistory(
                $"""
                You are a document assistant. Answer the user's question using ONLY the provided document context.
                Do not use any knowledge outside the documents. If the answer is not found in the context,
                respond with exactly: "Sorry, I don't have knowledge about that based on the uploaded documents."

                Indexed documents: {docNames}

                Context from uploaded documents:
                {context}
                """);

            if (history != null)
                foreach (var h in history.TakeLast(10))
                    AppendHistoryMessage(chatHistory, h);

            chatHistory.AddUserMessage(message);
            return (chatHistory, false, string.Empty, sources);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "RAG retrieval failed");
            return (new ChatHistory(), true, NoContextReply, emptySources);
        }
    }

    private static void AppendHistoryMessage(ChatHistory history, HistoryMessage msg)
    {
        if (msg.Role.Equals("user", StringComparison.OrdinalIgnoreCase))
            history.AddUserMessage(msg.Content);
        else
            history.AddAssistantMessage(msg.Content);
    }
}
