namespace SemanticRag.Api.Services;

public static class TextChunker
{
    /// <summary>
    /// Splits text into fixed-size character chunks with overlap.
    /// Tries to break at whitespace boundaries when possible.
    /// </summary>
    public static IReadOnlyList<string> Chunk(string text, int chunkSize = 800, int overlap = 150)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];

        var chunks = new List<string>();
        int start = 0;

        while (start < text.Length)
        {
            int end = Math.Min(start + chunkSize, text.Length);

            // Try to break at a word boundary instead of mid-word
            if (end < text.Length && !char.IsWhiteSpace(text[end]))
            {
                int lastSpace = text.LastIndexOf(' ', end, end - start);
                if (lastSpace > start) end = lastSpace;
            }

            chunks.Add(text[start..end].Trim());
            start += chunkSize - overlap;
        }

        return chunks.Where(c => c.Length > 0).ToList();
    }
}
