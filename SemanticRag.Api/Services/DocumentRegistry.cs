using System.Collections.Concurrent;

namespace SemanticRag.Api.Services;

/// <summary>
/// Singleton in-memory registry of indexed document names.
/// Survives across scoped requests since documents persist in the InMemoryVectorStore.
/// </summary>
public sealed class DocumentRegistry
{
    private readonly ConcurrentDictionary<string, byte> _names = new(StringComparer.OrdinalIgnoreCase);

    public void Register(string name) => _names[name] = 0;

    public IReadOnlyList<string> GetAll() => [.. _names.Keys.Order()];

    public bool HasDocuments => !_names.IsEmpty;
}
