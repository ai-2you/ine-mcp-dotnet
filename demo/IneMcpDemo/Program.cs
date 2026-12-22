using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Helpers.Beta;
using Anthropic.Models.Beta.Messages;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

// Demo local: un chat con Claude conectado al servidor MCP y un explorador de sus herramientas.
// Las credenciales de Claude se quedan en este proceso; el navegador nunca las ve.

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});
builder.WebHost.UseUrls("http://localhost:5080");
// Solo uso local: rechaza otros nombres de host, y con ellos el «DNS rebinding».
builder.Configuration["AllowedHosts"] = "localhost;127.0.0.1";
var app = builder.Build();

var model = Environment.GetEnvironmentVariable("ANTHROPIC_MODEL") is { Length: > 0 } custom ? custom : "claude-opus-5-6";
await using var mcp = await ConnectAsync();
var tools = await mcp.ListToolsAsync();
var conversations = new ConcurrentDictionary<string, BetaMessageThread>();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/status", () => new
{
    model,
    server = $"{mcp.ServerInfo?.Name} {mcp.ServerInfo?.Version}",
    tools = tools.Select(tool => new { tool.Name, tool.Title, tool.Description, inputSchema = tool.JsonSchema }),
});

app.MapPost("/api/tools/{name}", async (string name, Dictionary<string, JsonElement> arguments, CancellationToken cancellationToken) =>
{
    if (tools.All(tool => tool.Name != name))
        return Results.NotFound();
    var (text, isError) = await CallToolAsync(name, arguments, cancellationToken);
    return Results.Ok(new { text, isError });
});

// Respuesta en NDJSON, un evento por línea, para mostrar cada herramienta según se usa.
app.MapPost("/api/chat", async (ChatRequest request, HttpContext context) =>
{
    context.Response.ContentType = "application/x-ndjson; charset=utf-8";
    var events = Channel.CreateUnbounded<object>();
    var turn = Task.Run(async () =>
    {
        try
        {
            await RunTurnAsync(request, events.Writer, context.RequestAborted);
        }
        catch (Exception error) when (!context.RequestAborted.IsCancellationRequested)
        {
            app.Logger.LogError(error, "Ha fallado el turno del chat");
            events.Writer.TryWrite(new { type = "error", text = Explain(error) });
        }
        finally
        {
            events.Writer.Complete();
        }
    });

    await foreach (var item in events.Reader.ReadAllAsync(context.RequestAborted))
    {
        await context.Response.WriteAsync(JsonSerializer.Serialize(item, JsonSerializerOptions.Web) + "\n", context.RequestAborted);
        await context.Response.Body.FlushAsync(context.RequestAborted);
    }
    await turn;
});

await app.StartAsync();
Console.WriteLine($"Demo lista en http://localhost:5080 (modelo {model})");
await app.WaitForShutdownAsync();

BetaMessageThread NewConversation() =>
    // Sin argumentos: usa ANTHROPIC_API_KEY o la sesión de «ant auth login».
    new AnthropicClient().Beta.Messages.Thread(new ThreadCreateParams
    {
        Model = model,
        MaxTokens = 16000,
        System = $"""
            {mcp.ServerInstructions}

            You are the chat of a local demo. Today is {DateTime.Now:yyyy-MM-dd}. Keep answers short: the figures first,
            then period, unit and source link. Format with simple Markdown (bold, lists, tables, links).
            If the question is not about official statistics of Spain, say briefly what you can help with.
            """,
        Messages = [],
        OutputConfig = new BetaOutputConfig { Effort = Effort.Medium },
        CacheControl = new BetaCacheControlEphemeral(),
        // Si el modelo rechaza una petición por seguridad, la API puede reintentarla con otro.
        Fallbacks = new Default(),
        Betas = ["server-side-fallback-2026-07-01"],
        UnsupportedRequestBehavior = BetaUnsupportedRequestBehavior.ContinueUnthreaded,
    });

async Task RunTurnAsync(ChatRequest request, ChannelWriter<object> events, CancellationToken cancellationToken)
{
    // Se trabaja sobre una copia: si el turno falla a medias, la conversación sigue como estaba.
    var thread = conversations.TryGetValue(request.ConversationId, out var previous) ? previous.Fork() : NewConversation();
    thread.Append(new BetaUserMessageParam { Content = request.Message });

    long input = 0, output = 0;
    await foreach (var message in thread.ToolRunner([.. tools.Select(tool => Runnable(tool, events))], maxIterations: 20)
                       .WithCancellation(cancellationToken))
    {
        input += message.Usage.InputTokens + (message.Usage.CacheReadInputTokens ?? 0) + (message.Usage.CacheCreationInputTokens ?? 0);
        output += message.Usage.OutputTokens;
        foreach (var block in message.Content)
            if (block.TryPickText(out var text) && !string.IsNullOrWhiteSpace(text.Text))
                events.TryWrite(new { type = "text", text = text.Text });
    }

    var stop = thread.LastMessage?.StopReason?.Raw();
    if (stop == "end_turn")
        conversations[request.ConversationId] = thread;
    else
        events.TryWrite(new
        {
            type = "error",
            text = stop switch
            {
                "refusal" => "Claude ha rechazado esta petición.",
                "max_tokens" => "La respuesta se ha cortado por longitud. Prueba con una pregunta más concreta.",
                _ => "Claude no ha terminado la respuesta. Prueba con una pregunta más concreta.",
            },
        });
    events.TryWrite(new { type = "done", input, output });
}

BetaRunnableTool Runnable(McpClientTool tool, ChannelWriter<object> events) => new()
{
    Name = tool.Name,
    Definition = new BetaTool
    {
        Name = tool.Name,
        Description = tool.Description,
        InputSchema = InputSchema.FromRawUnchecked(tool.JsonSchema.Deserialize<Dictionary<string, JsonElement>>()!),
    },
    Run = async (call, cancellationToken) =>
    {
        events.TryWrite(new { type = "tool_call", id = call.ID, name = tool.Name, title = tool.Title, input = call.Input });
        var (text, isError) = await CallToolAsync(tool.Name, call.Input, cancellationToken);
        events.TryWrite(new { type = "tool_result", id = call.ID, text, isError });
        return isError ? throw new BetaToolError(text) : (BetaToolResultBlockParamContent)text;
    },
};

async Task<(string Text, bool IsError)> CallToolAsync(
    string name, IReadOnlyDictionary<string, JsonElement> arguments, CancellationToken cancellationToken)
{
    var result = await mcp.CallToolAsync(name, arguments.ToDictionary(item => item.Key, item => (object?)item.Value), cancellationToken: cancellationToken);
    return (string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text)), result.IsError == true);
}

// Por defecto lanza el servidor de este repositorio por stdio; con MCP_URL usa uno remoto y,
// si está protegido, MCP_TOKEN es su token de acceso.
static async Task<McpClient> ConnectAsync()
{
    IClientTransport transport = Environment.GetEnvironmentVariable("MCP_URL") is { Length: > 0 } url
        ? new HttpClientTransport(new()
        {
            Endpoint = new Uri(url),
            AdditionalHeaders = Environment.GetEnvironmentVariable("MCP_TOKEN") is { Length: > 0 } token
                ? new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" }
                : null,
        })
        : new StdioClientTransport(new()
        {
            Name = "ine",
            Command = "dotnet",
            Arguments = [Path.Combine(AppContext.BaseDirectory, "IneMcpServer.dll"), "--stdio"],
        });
    return await McpClient.CreateAsync(transport);
}

static string Explain(Exception error) => error switch
{
    AnthropicUnauthorizedException or AnthropicForbiddenException => "Faltan las credenciales de Claude o no son válidas. Ejecuta «ant auth login» o define ANTHROPIC_API_KEY y repite la pregunta.",
    AnthropicRateLimitException => "Has alcanzado el límite de peticiones de Claude. Espera un momento y repite la pregunta.",
    AnthropicApiException api => $"La API de Claude ha devuelto un error: {api.Message}",
    AnthropicIOException or HttpRequestException => "No se puede conectar con la API de Claude. Revisa la conexión.",
    _ => "Ha fallado la demo. El detalle está en la consola donde la has arrancado.",
};

internal sealed record ChatRequest(string ConversationId, string Message);
