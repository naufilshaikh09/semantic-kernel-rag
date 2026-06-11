#pragma warning disable SKEXP0001  // InMemory vector store is experimental
#pragma warning disable MEVD9001   // IVectorStore is experimental
#pragma warning disable CS0618    // ITextEmbeddingGenerationService is obsolete but stable

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.VectorData;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Embeddings;
using SemanticRag.Api.Configuration;
using SemanticRag.Api.Models;

namespace SemanticRag.Api.Services;

public record HistoryMessage(string Role, string Content);

public abstract record StreamChunk;
public record SourcesChunk(List<SourceReference> Sources) : StreamChunk;
public record TextChunk(string Delta) : StreamChunk;
public record ErrorChunk(string Message) : StreamChunk;
public record SourceReference(string DocumentName, int ChunkIndex, int PageNumber, string Excerpt, double Score);

public interface IRagService
{
    IAsyncEnumerable<StreamChunk> StreamChatAsync(string message, IReadOnlyList<HistoryMessage>? history = null, CancellationToken ct = default);
    Task<(string Reply, IReadOnlyList<SourceReference> Sources)> ChatAsync(string message, IReadOnlyList<HistoryMessage>? history = null, CancellationToken ct = default);
    Task<int> IndexDocumentAsync(string name, IReadOnlyList<PagedTextSegment> segments, CancellationToken ct = default);
    Task<bool> DeleteDocumentAsync(string name, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetDocumentNamesAsync(CancellationToken ct = default);
}

public sealed class RagService : IRagService
{
    private const string CollectionName = "documents";
    private const string NoContextReply =
        "Sorry, I don't have knowledge about that based on the uploaded documents.";

    private readonly IChatCompletionService _chat;
    private readonly ITextEmbeddingGenerationService _embedder;
    private readonly VectorStore _vectorStore;
    private readonly DocumentRegistry _registry;
    private readonly RagOptions _opts;
    private readonly ILogger<RagService> _logger;

    public RagService(
        Kernel kernel,
        VectorStore vectorStore,
        DocumentRegistry registry,
        IOptions<RagOptions> opts,
        ILogger<RagService> logger)
    {
        _chat = kernel.GetRequiredService<IChatCompletionService>();
        _embedder = kernel.GetRequiredService<ITextEmbeddingGenerationService>();
        _vectorStore = vectorStore;
        _registry = registry;
        _opts = opts.Value;
        _logger = logger;
    }

    public async IAsyncEnumerable<StreamChunk> StreamChatAsync(
        string message,
        IReadOnlyList<HistoryMessage>? history = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        _logger.LogInformation("StreamChat: {Message}", message);

        BuildResult? build = null;
        string? buildError = null;
        try
        {
            build = await BuildChatHistoryAsync(message, history, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to build chat context");
            buildError = "Failed to retrieve context. Please try again.";
        }

        if (buildError is not null)
        {
            yield return new SourcesChunk([]);
            yield return new ErrorChunk(buildError);
            yield break;
        }

        yield return new SourcesChunk(build!.Sources);

        if (build.IsStatic)
        {
            yield return new TextChunk(build.StaticReply);
            yield break;
        }

        await foreach (var delta in _chat.GetStreamingChatMessageContentsAsync(build.History, cancellationToken: ct)
                                         .WithCancellation(ct))
        {
            yield return new TextChunk(delta.Content ?? string.Empty);
        }
    }

    public async Task<(string Reply, IReadOnlyList<SourceReference> Sources)> ChatAsync(
        string message,
        IReadOnlyList<HistoryMessage>? history = null,
        CancellationToken ct = default)
    {
        _logger.LogInformation("Chat: {Message}", message);
        var build = await BuildChatHistoryAsync(message, history, ct);

        if (build.IsStatic)
            return (build.StaticReply, build.Sources);

        var result = await _chat.GetChatMessageContentAsync(build.History, cancellationToken: ct);
        return (result.Content ?? string.Empty, build.Sources);
    }

    public async Task<int> IndexDocumentAsync(string name, IReadOnlyList<PagedTextSegment> segments, CancellationToken ct = default)
    {
        if (_registry.IsRegistered(name))
            throw new InvalidOperationException($"Document '{name}' is already indexed. Delete it first to re-upload.");

        var annotatedChunks = TextChunker.ChunkPaged(segments);
        _logger.LogInformation("Indexing document: {Name} ({ChunkCount} chunks)", name, annotatedChunks.Count);

        if (annotatedChunks.Count == 0)
        {
            _logger.LogWarning("Document {Name} produced no chunks — skipping", name);
            return 0;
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
        return annotatedChunks.Count;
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

    // ── Core retrieval pipeline ────────────────────────────────────────────────

    private async Task<BuildResult> BuildChatHistoryAsync(
        string message,
        IReadOnlyList<HistoryMessage>? history,
        CancellationToken ct)
    {
        // No documents → answer from general knowledge
        if (!_registry.HasDocuments)
        {
            var directHistory = new ChatHistory(
                "You are a helpful assistant. Answer questions clearly and concisely. " +
                "No documents have been uploaded yet — answer from your general knowledge.");

            AppendHistory(directHistory, history, _opts.HistoryWindow);
            directHistory.AddUserMessage(message);
            return BuildResult.FromHistory(directHistory);
        }

        // Rewrite follow-up questions into standalone queries for better retrieval
        var queryForRetrieval = await ContextualizeQueryAsync(message, history, ct);

        var queryEmbedding = await _embedder.GenerateEmbeddingAsync(queryForRetrieval, cancellationToken: ct);
        var collection = _vectorStore.GetCollection<Guid, DocumentChunk>(CollectionName);
        await collection.EnsureCollectionExistsAsync(ct);

        // Over-fetch candidates, then filter and diversify
        var candidates = new List<(DocumentChunk Chunk, double Score)>();
        await foreach (var result in collection.SearchAsync(queryEmbedding, _opts.CandidateK, cancellationToken: ct))
        {
            if (!result.Score.HasValue || result.Score.Value < _opts.MinRelevanceScore) continue;
            if (string.IsNullOrWhiteSpace(result.Record.Content)) continue;
            candidates.Add((result.Record, result.Score.Value));
        }

        // Sort by score descending, then diversify: cap per-doc contribution
        candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
        var selected = DiversifyAndSelect(candidates, _opts.TopK, _opts.MaxChunksPerDocument);

        if (selected.Count == 0)
            return BuildResult.Static(NoContextReply);

        // Build context, respecting token budget
        var contextParts = new List<string>();
        var sources = new List<SourceReference>();
        int usedTokens = 0;

        // Track (documentName, pageNumber) pairs to deduplicate source pills
        var seenSourceKeys = new HashSet<(string, int)>();

        foreach (var (chunk, score) in selected)
        {
            int chunkTokens = TokenEstimator.Estimate(chunk.Content);
            if (usedTokens + chunkTokens > _opts.MaxContextTokens) break;

            contextParts.Add(chunk.Content);
            usedTokens += chunkTokens;

            var key = (chunk.DocumentName, chunk.PageNumber);
            if (seenSourceKeys.Add(key))
            {
                var excerpt = chunk.Content[..Math.Min(150, chunk.Content.Length)];
                sources.Add(new SourceReference(
                    chunk.DocumentName,
                    chunk.ChunkIndex,
                    chunk.PageNumber,
                    excerpt,
                    Math.Round(score, 3)));
            }
        }

        if (contextParts.Count == 0)
            return BuildResult.Static(NoContextReply);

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

        AppendHistory(chatHistory, history, _opts.HistoryWindow);
        chatHistory.AddUserMessage(message);

        return BuildResult.FromHistory(chatHistory, sources);
    }

    /// <summary>
    /// When there is conversation history, makes a cheap LLM call to rewrite the follow-up
    /// into a standalone question. Falls back to the original message on any failure.
    /// </summary>
    private async Task<string> ContextualizeQueryAsync(
        string message,
        IReadOnlyList<HistoryMessage>? history,
        CancellationToken ct)
    {
        if (history is null || history.Count == 0)
            return message;

        try
        {
            var contextualizeHistory = new ChatHistory(
                "Given a conversation history and a follow-up question, rewrite the follow-up into a " +
                "self-contained standalone question that includes all context needed to search a document. " +
                "Output ONLY the rewritten question — no explanation, no prefix, no punctuation changes beyond what is needed.");

            foreach (var h in history.TakeLast(6))
                AppendHistoryMessage(contextualizeHistory, h);

            contextualizeHistory.AddUserMessage($"Follow-up: {message}");

            var result = await _chat.GetChatMessageContentAsync(contextualizeHistory, cancellationToken: ct);
            var rewritten = result.Content?.Trim();

            if (!string.IsNullOrWhiteSpace(rewritten) && rewritten != message)
            {
                _logger.LogDebug("Query rewritten: '{Original}' → '{Rewritten}'", message, rewritten);
                return rewritten;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Query contextualization failed, using original message");
        }

        return message;
    }

    /// <summary>
    /// From sorted candidates (score desc), select up to topK chunks while capping
    /// the number of chunks taken from any single document.
    /// </summary>
    private static List<(DocumentChunk Chunk, double Score)> DiversifyAndSelect(
        List<(DocumentChunk Chunk, double Score)> sortedCandidates,
        int topK,
        int maxPerDoc)
    {
        var result = new List<(DocumentChunk, double)>(topK);
        var docCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in sortedCandidates)
        {
            if (result.Count >= topK) break;

            var docName = candidate.Chunk.DocumentName;
            docCounts.TryGetValue(docName, out var count);
            if (count >= maxPerDoc) continue;

            result.Add(candidate);
            docCounts[docName] = count + 1;
        }

        return result;
    }

    private static void AppendHistory(ChatHistory history, IReadOnlyList<HistoryMessage>? messages, int window)
    {
        if (messages is null) return;
        foreach (var h in messages.TakeLast(window))
            AppendHistoryMessage(history, h);
    }

    private static void AppendHistoryMessage(ChatHistory history, HistoryMessage msg)
    {
        if (msg.Role.Equals("user", StringComparison.OrdinalIgnoreCase))
            history.AddUserMessage(msg.Content);
        else
            history.AddAssistantMessage(msg.Content);
    }

    private sealed record BuildResult(
        ChatHistory History,
        bool IsStatic,
        string StaticReply,
        List<SourceReference> Sources)
    {
        public static BuildResult FromHistory(ChatHistory h, List<SourceReference>? sources = null)
            => new(h, false, string.Empty, sources ?? []);

        public static BuildResult Static(string reply)
            => new(new ChatHistory(), true, reply, []);
    }
}
