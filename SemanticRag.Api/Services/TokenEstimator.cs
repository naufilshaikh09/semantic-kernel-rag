namespace SemanticRag.Api.Services;

public static class TokenEstimator
{
    /// <summary>
    /// Rough estimate: 1 token ≈ 4 characters for English prose.
    /// </summary>
    public static int Estimate(string text) => (text.Length + 3) / 4;
}
