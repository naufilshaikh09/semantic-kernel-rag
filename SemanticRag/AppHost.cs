var builder = DistributedApplication.CreateBuilder(args);

var api = builder.AddProject<Projects.SemanticRag_Api>("semanticrag-api")
    .WithExternalHttpEndpoints();

builder.AddNpmApp("semanticrag-frontend", "../react-frontend", "dev")
    .WithHttpEndpoint(port: 5173, env: "VITE_PORT")
    .WithExternalHttpEndpoints()
    .WithEnvironment("VITE_API_URL", api.GetEndpoint("http"));

builder.Build().Run();
