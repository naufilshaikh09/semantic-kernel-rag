# SemanticRag

A RAG (Retrieval-Augmented Generation) chat application built with:

- **.NET Aspire** — orchestration, telemetry, service discovery
- **Semantic Kernel** — LLM abstraction (OpenAI primary, Azure OpenAI optional)
- **ASP.NET Core** — minimal API with SSE streaming
- **React 19 + Vite + TypeScript** — dark-themed chat UI
- **Tailwind CSS v4** — styling

> **Note:** RAG logic (document chunking, embedding, vector retrieval) is scaffolded as stubs. The chat endpoint calls the AI directly. RAG implementation is planned for a future phase.

---

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Node.js 20+](https://nodejs.org/) with npm
- An **OpenAI API key** (or Azure OpenAI credentials)

---

## First-time Setup

### 1. Set your OpenAI API key

```bash
cd SemanticRag.Api
dotnet user-secrets set "Ai:OpenAI:ApiKey" "sk-your-key-here"
cd ..
```

### 2. Install npm dependencies

```bash
cd react-frontend
npm install
cd ..
```

### 3. Restore .NET packages

```bash
dotnet restore
```

---

## Running the Application

Run everything via the Aspire AppHost — it starts the API and React dev server together:

```bash
cd SemanticRag
dotnet run
```

The Aspire dashboard will open automatically. Both services show in the dashboard with their logs.

| Service | URL |
|---|---|
| Aspire dashboard | https://localhost:17181 |
| React frontend | http://localhost:5173 |
| API Reference (Scalar) | http://localhost:5123/scalar/v1 |
| API health check | http://localhost:5123/health |

> **Note:** The exact API port is dynamically assigned by Aspire. `5123` is the default from `launchSettings.json` when running the API directly. Vite proxies `/api` to the correct URL automatically.

---

## Testing the API

### Health check

```bash
curl http://localhost:5123/health
# {"status":"Healthy","totalDuration":"...","entries":{"self":{"data":{},...}}}
```

### Non-streaming chat

```bash
curl -X POST http://localhost:5123/api/chat \
  -H "Content-Type: application/json" \
  -d '{"message": "What is retrieval-augmented generation?"}'
# {"reply":"RAG is a technique that..."}
```

### Streaming chat (SSE)

```bash
curl -N "http://localhost:5123/api/chat/stream?message=Hello"
# data: Hello
# data: !
# data:  How
# ...
# data: [DONE]
```

### List documents

```bash
curl http://localhost:5123/api/documents
# ["(No documents indexed yet — RAG logic is a placeholder)"]
```

### Upload a document (stub)

```bash
echo "This is a test document about RAG systems." > /tmp/test.txt
curl -X POST http://localhost:5123/api/documents/upload \
  -F "file=@/tmp/test.txt"
# 202 Accepted: {"fileName":"test.txt","status":"Queued (stub — indexing not yet implemented)"}
```

### API Reference (Scalar)

Open `http://localhost:5123/scalar/v1` to explore and test all endpoints interactively.

---

## Using the React UI

1. Open `http://localhost:5173`
2. Type a message in the input box and press **Enter** (or click Send)
3. The response streams in token-by-token
4. Click **Upload document** in the sidebar to test the upload stub
5. Click **Stop** (square icon) during streaming to cancel the request
6. Click **Clear chat** to reset the conversation

---

## Switching to Azure OpenAI

1. In `SemanticRag.Api/appsettings.json`, change the provider:

```json
{
  "Ai": {
    "Provider": "AzureOpenAI"
  }
}
```

2. Set your Azure credentials as user secrets:

```bash
cd SemanticRag.Api
dotnet user-secrets set "Ai:AzureOpenAI:ApiKey" "your-azure-key"
dotnet user-secrets set "Ai:AzureOpenAI:Endpoint" "https://your-resource.openai.azure.com/"
```

3. Optionally update deployment names in `appsettings.json`:

```json
{
  "Ai": {
    "AzureOpenAI": {
      "ChatDeployment": "your-gpt4o-deployment-name",
      "EmbeddingDeployment": "your-embedding-deployment-name"
    }
  }
}
```

---

## Project Structure

```
SemanticRag/
├── SemanticRag/                    Aspire AppHost (orchestrator)
│   ├── AppHost.cs                  Registers API + React frontend
│   └── SemanticRag.csproj
│
├── SemanticRag.ServiceDefaults/    Shared Aspire defaults
│   ├── Extensions.cs               AddServiceDefaults(), OpenTelemetry, health checks
│   └── SemanticRag.ServiceDefaults.csproj
│
├── SemanticRag.Api/                ASP.NET Core Web API
│   ├── Configuration/
│   │   └── AiOptions.cs            Provider config model
│   ├── Endpoints/
│   │   ├── ChatEndpoints.cs        POST /api/chat, GET /api/chat/stream
│   │   └── DocumentEndpoints.cs    GET /api/documents, POST /api/documents/upload
│   ├── Services/
│   │   └── RagService.cs           IRagService + stub implementation
│   └── Program.cs                  App startup, DI, SK registration
│
├── react-frontend/                 React + Vite + TypeScript
│   └── src/
│       ├── api/client.ts           Typed API client (fetch + SSE)
│       ├── hooks/useChat.ts        Streaming chat state hook
│       ├── components/
│       │   ├── chat/               ChatWindow, MessageBubble, ChatInput
│       │   ├── documents/          DocumentUpload (React Query)
│       │   └── layout/             Sidebar, Header
│       └── types/index.ts          Message, Conversation interfaces
│
└── README.md
```

---

## Aspire Dashboard

The Aspire dashboard provides:
- **Logs** — real-time logs from API and frontend
- **Traces** — distributed traces showing HTTP requests and outbound calls to OpenAI
- **Metrics** — request counts, latency histograms
- **Resources** — start/stop/restart individual services

Access it at: `https://localhost:17181` (you may need to accept the self-signed certificate)

---

## Next Steps (RAG Implementation)

The following are stubbed and ready for implementation:

1. **`RagService.IndexDocumentAsync`** — parse uploaded files, chunk text, generate embeddings with `ITextEmbeddingGenerationService`, upsert into the `InMemoryVectorStore`
2. **`RagService.StreamChatAsync` / `ChatAsync`** — retrieve top-k relevant chunks from the vector store, inject them as context into the Semantic Kernel prompt
3. **`DocumentEndpoints` upload** — add proper text extraction (PDF, DOCX) before indexing
4. **Vector store** — replace `InMemoryVectorStore` with a persistent store (Qdrant, PostgreSQL with pgvector, Azure AI Search) for production use
