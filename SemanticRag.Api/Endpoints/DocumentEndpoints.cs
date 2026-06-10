using SemanticRag.Api.Services;

namespace SemanticRag.Api.Endpoints;

public static class DocumentEndpoints
{
    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/documents").WithTags("Documents");

        group.MapGet("/", async (IRagService rag, CancellationToken ct) =>
        {
            var names = await rag.GetDocumentNamesAsync(ct);
            return Results.Ok(names);
        })
        .WithName("ListDocuments")
        .WithSummary("List indexed document names");

        group.MapPost("/upload", async (IFormFile file, IRagService rag, CancellationToken ct) =>
        {
            // TODO: extract text from file (PDF, DOCX, etc.) and index with real embeddings
            using var reader = new StreamReader(file.OpenReadStream());
            var content = await reader.ReadToEndAsync(ct);
            await rag.IndexDocumentAsync(file.FileName, content, ct);
            return Results.Accepted($"/api/documents", new { file.FileName, Status = "Queued (stub — indexing not yet implemented)" });
        })
        .WithName("UploadDocument")
        .WithSummary("Upload a document for RAG indexing (stub)")
        .DisableAntiforgery();

        return app;
    }
}
