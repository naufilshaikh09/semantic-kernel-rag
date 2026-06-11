#pragma warning disable SKEXP0001  // InMemory vector store is experimental
#pragma warning disable CS0618     // AddOpenAITextEmbeddingGeneration is obsolete but stable

using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Connectors.InMemory;
using Scalar.AspNetCore;
using SemanticRag.Api.Configuration;
using SemanticRag.Api.Endpoints;
using SemanticRag.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

var aiOptions = builder.Configuration
    .GetSection(AiOptions.SectionName)
    .Get<AiOptions>() ?? new AiOptions();

var kernelBuilder = builder.Services.AddKernel();

if (aiOptions.Provider.Equals("AzureOpenAI", StringComparison.OrdinalIgnoreCase))
{
    kernelBuilder.AddAzureOpenAIChatCompletion(
        deploymentName: aiOptions.AzureOpenAI.ChatDeployment,
        endpoint: aiOptions.AzureOpenAI.Endpoint,
        apiKey: aiOptions.AzureOpenAI.ApiKey);

    kernelBuilder.AddAzureOpenAITextEmbeddingGeneration(
        deploymentName: aiOptions.AzureOpenAI.EmbeddingDeployment,
        endpoint: aiOptions.AzureOpenAI.Endpoint,
        apiKey: aiOptions.AzureOpenAI.ApiKey);
}
else
{
    kernelBuilder.AddOpenAIChatCompletion(
        modelId: aiOptions.OpenAI.ChatModel,
        apiKey: aiOptions.OpenAI.ApiKey);

    kernelBuilder.AddOpenAITextEmbeddingGeneration(
        modelId: aiOptions.OpenAI.EmbeddingModel,
        apiKey: aiOptions.OpenAI.ApiKey);
}

// Vector store and RAG services
builder.Services.AddSingleton<InMemoryVectorStore>();
builder.Services.AddSingleton<DocumentRegistry>();
builder.Services.AddSingleton<ITextExtractor, PlainTextExtractor>();
builder.Services.AddSingleton<ITextExtractor, PdfTextExtractor>();
builder.Services.AddScoped<IRagService, RagService>();

var allowedOrigins = builder.Configuration
    .GetSection("AllowedOrigins")
    .Get<string[]>() ?? ["http://localhost:5173"];

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod());
});

builder.Services.AddOpenApi();

// Allow uploads up to 50 MB
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = 50 * 1024 * 1024;
});
builder.WebHost.ConfigureKestrel(k =>
{
    k.Limits.MaxRequestBodySize = 50 * 1024 * 1024;
});

var app = builder.Build();

app.UseCors();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapChatEndpoints();
app.MapDocumentEndpoints();
app.MapDefaultEndpoints();

app.Run();
