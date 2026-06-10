using System.Text;
using SemanticRag.Api.Services;

namespace SemanticRag.Api.Endpoints;

public static class ChatEndpoints
{
    public static IEndpointRouteBuilder MapChatEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/chat").WithTags("Chat");

        group.MapPost("/", async (ChatRequest req, IRagService rag, CancellationToken ct) =>
        {
            var reply = await rag.ChatAsync(req.Message, ct);
            return Results.Ok(new ChatResponse(reply));
        })
        .WithName("Chat")
        .WithSummary("Send a message and receive a complete response");

        group.MapGet("/stream", (string message, IRagService rag, HttpContext ctx, CancellationToken ct) =>
        {
            ctx.Response.Headers.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Response.Headers.Connection = "keep-alive";

            return Results.Stream(async stream =>
            {
                await foreach (var chunk in rag.StreamChatAsync(message, ct))
                {
                    var line = $"data: {chunk}\n\n";
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(line), ct);
                    await stream.FlushAsync(ct);
                }
                await stream.WriteAsync("data: [DONE]\n\n"u8.ToArray(), ct);
                await stream.FlushAsync(ct);
            }, "text/event-stream");
        })
        .WithName("ChatStream")
        .WithSummary("Stream a chat response via SSE");

        return app;
    }
}

public record ChatRequest(string Message);
public record ChatResponse(string Reply);
