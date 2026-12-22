using System.Text.Json;
using System.Threading.RateLimiting;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using IneMcpServer;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;

var transport = args.Contains("--http") ? "http"
    : args.Contains("--stdio") ? "stdio"
    : (Environment.GetEnvironmentVariable("MCP_TRANSPORT") ?? "stdio").Trim().ToLowerInvariant();

switch (transport)
{
    case "stdio":
        await RunStdioAsync();
        return 0;
    case "http":
        await RunHttpAsync();
        return 0;
    default:
        Console.Error.WriteLine($"MCP_TRANSPORT='{transport}' no es válido: usa 'stdio' o 'http'.");
        return 1;
}

async Task RunStdioAsync()
{
    // ContentRoot fijo: el cliente MCP lanza el proceso desde cualquier carpeta, y no hay que
    // leer el appsettings.json que pueda haber en ella.
    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory });
    // stdout es el canal del protocolo: todos los registros van a stderr.
    builder.Logging.AddConsole(console => console.LogToStandardErrorThreshold = LogLevel.Trace);
    builder.Services.AddIneMcpServer(builder.Configuration).WithStdioServerTransport();
    await builder.Build().RunAsync();
}

async Task RunHttpAsync()
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
    builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = 256 * 1024);
    builder.Services.AddIneMcpServer(builder.Configuration)
        .WithHttpTransport(http => http.SessionMode = HttpServerSessionMode.Stateless);

    if (!string.IsNullOrEmpty(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
        builder.Services.AddOpenTelemetry().UseAzureMonitor().WithMetrics(metrics => metrics.AddMeter(IneTelemetry.MeterName));

    builder.Services.AddRateLimiter(limiter =>
    {
        limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        limiter.AddPolicy("mcp", context => RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = context.RequestServices.GetRequiredService<IOptions<IneOptions>>().Value.RequestsPerMinute,
                Window = TimeSpan.FromMinutes(1),
            }));
    });

    var app = builder.Build();
    app.Use(RejectForeignOrigins);
    app.UseRateLimiter();
    app.Use(RejectBadRequests);
    app.MapGet("/health", () => new { status = "ok", service = "ine-mcp-dotnet", version = IneServices.Version });
    app.MapMcp("/mcp").RequireRateLimiting("mcp");
    await app.RunAsync();
}

// El SDK de MCP deja escapar una excepción, y con ella un 500, si el cuerpo no es JSON.
static async Task RejectBadRequests(HttpContext context, RequestDelegate next)
{
    if (HttpMethods.IsPost(context.Request.Method) && !context.Request.HasJsonContentType())
    {
        context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
        return;
    }
    try
    {
        await next(context);
    }
    catch (JsonException) when (!context.Response.HasStarted)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
    }
}

// Rechaza peticiones de navegadores desde orígenes no autorizados, como pide la especificación
// de MCP contra el «DNS rebinding». Los clientes que no son navegadores no envían Origin.
static Task RejectForeignOrigins(HttpContext context, RequestDelegate next)
{
    var origin = context.Request.Headers.Origin.ToString();
    var options = context.RequestServices.GetRequiredService<IOptions<IneOptions>>().Value;
    var allowed = origin.Length == 0 ||
        options.AllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase) ||
        (Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.IsLoopback);
    if (allowed)
        return next(context);

    context.Response.StatusCode = StatusCodes.Status403Forbidden;
    return Task.CompletedTask;
}
