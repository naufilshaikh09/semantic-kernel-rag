using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace SemanticRag.Api.Services;

public interface ITextExtractor
{
    bool CanHandle(string fileName);
    Task<string> ExtractAsync(Stream stream, string fileName, CancellationToken ct = default);
}

public sealed class PlainTextExtractor : ITextExtractor
{
    public bool CanHandle(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext is ".txt" or ".md" or ".csv";
    }

    public async Task<string> ExtractAsync(Stream stream, string fileName, CancellationToken ct = default)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(ct);
    }
}

public sealed class PdfTextExtractor : ITextExtractor
{
    public bool CanHandle(string fileName)
        => Path.GetExtension(fileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    public Task<string> ExtractAsync(Stream stream, string fileName, CancellationToken ct = default)
    {
        // Copy to a MemoryStream — PdfPig needs a seekable stream
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;

        using var pdf = PdfDocument.Open(ms);
        var sb = new StringBuilder();

        foreach (Page page in pdf.GetPages())
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var text = page.Text;
                if (!string.IsNullOrWhiteSpace(text))
                    sb.AppendLine(text);
            }
            catch
            {
                // Skip pages that can't be parsed (images, corrupt data, etc.)
            }
        }

        return Task.FromResult(sb.ToString());
    }
}
