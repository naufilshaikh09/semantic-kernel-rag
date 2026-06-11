namespace SemanticRag.Api.Configuration;

public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>"OpenAI" or "AzureOpenAI"</summary>
    public string Provider { get; init; } = "OpenAI";

    public OpenAiOptions OpenAI { get; init; } = new();
    public AzureOpenAiOptions AzureOpenAI { get; init; } = new();
    public VectorStoreOptions VectorStore { get; init; } = new();
}

public sealed class OpenAiOptions
{
    /// <summary>Set via user secrets: Ai:OpenAI:ApiKey</summary>
    public string ApiKey { get; init; } = string.Empty;
    public string ChatModel { get; init; } = "gpt-4o";
    public string EmbeddingModel { get; init; } = "text-embedding-3-small";
}

public sealed class AzureOpenAiOptions
{
    /// <summary>Set via user secrets: Ai:AzureOpenAI:ApiKey</summary>
    public string ApiKey { get; init; } = string.Empty;
    public string Endpoint { get; init; } = string.Empty;
    public string ChatDeployment { get; init; } = "gpt-4o";
    public string EmbeddingDeployment { get; init; } = "text-embedding-3-small";
}

public sealed class VectorStoreOptions
{
    /// <summary>"InMemory" (default) or "Qdrant"</summary>
    public string Provider { get; init; } = "InMemory";
}
