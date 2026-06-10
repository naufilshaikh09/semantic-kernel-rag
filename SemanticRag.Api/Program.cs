using Microsoft.SemanticKernel;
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
    // TODO: add AzureOpenAI embedding generator when implementing RAG indexing
}
else
{
    kernelBuilder.AddOpenAIChatCompletion(
        modelId: aiOptions.OpenAI.ChatModel,
        apiKey: aiOptions.OpenAI.ApiKey);
    // TODO: add OpenAI embedding generator when implementing RAG indexing
}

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
