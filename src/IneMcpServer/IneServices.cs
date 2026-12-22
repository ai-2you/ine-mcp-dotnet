using System.Net;
using System.Reflection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using Polly;

namespace IneMcpServer;

public static class IneServices
{
    private const long MaxResponseBytes = 64 * 1024 * 1024;

    public static string Version { get; } =
        typeof(IneServices).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    private const string Instructions = """
        Official statistics of Spain from INE (Instituto Nacional de Estadística). This is an unofficial client of its public API.

        Flow: ine_select_operation -> ine_select_multiple_tables -> ine_select_multiple_table_groups ->
        ine_select_multiple_values -> ine_select_multiple_table_data. Each step returns the ids the next one needs;
        skip steps whose ids you already have. Search in Spanish: INE publishes its labels in Spanish.

        - Never invent ids, filters or figures, and never fill gaps from memory.
        - Errors with "retryable": true are INE failures, not missing data. Follow "nextStep".
        - In the answer, state the exact period and unit, and cite "Fuente: INE, www.ine.es" with source.tableUrl and,
          when present, source.tableLastUpdated.
          Make clear that the interpretation is yours, not INE's. Answer in the user's language.
        """;

    /// <summary>Registra el cliente del INE y las herramientas, igual para los dos transportes.</summary>
    public static IMcpServerBuilder AddIneMcpServer(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<IneOptions>().Bind(configuration.GetSection(IneOptions.SectionName))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddMetrics();
        services.AddMemoryCache();
        services.AddOptions<Microsoft.Extensions.Caching.Memory.MemoryCacheOptions>()
            .Configure<IOptions<IneOptions>>((cache, ine) => cache.SizeLimit = ine.Value.CacheSizeMegabytes * 1024L * 1024L);
        services.AddSingleton<IneTelemetry>();
        services.AddSingleton<IneApiClient>();
        services.AddSingleton<IneCatalog>();
        services.AddSingleton<IneTools>();

        services.AddHttpClient(IneApiClient.HttpClientName, (provider, client) =>
            {
                var options = provider.GetRequiredService<IOptions<IneOptions>>().Value;
                client.BaseAddress = new Uri(options.BaseUrl.ToString().TrimEnd('/') + "/");
                client.Timeout = TimeSpan.FromSeconds(options.TotalTimeoutSeconds);
                client.MaxResponseContentBufferSize = MaxResponseBytes;
                client.DefaultRequestHeaders.UserAgent.ParseAdd($"ine-mcp-dotnet/{Version}");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                AllowAutoRedirect = false, // Una redirección no debe sacar al servidor del INE.
            })
            .AddResilienceHandler("ine", (pipeline, context) =>
            {
                var options = context.ServiceProvider.GetRequiredService<IOptions<IneOptions>>().Value;
                if (options.MaxRetries > 0)
                {
                    pipeline.AddRetry(new HttpRetryStrategyOptions
                    {
                        MaxRetryAttempts = options.MaxRetries,
                        BackoffType = DelayBackoffType.Exponential,
                        UseJitter = true,
                        Delay = TimeSpan.FromSeconds(1),
                        ShouldHandle = arguments => ValueTask.FromResult(IsTransient(arguments.Outcome)),
                    });
                }
                // Dentro del reintento, para no ocupar un hueco mientras se espera al siguiente intento.
                pipeline.AddConcurrencyLimiter(options.MaxConcurrency, queueLimit: 200);
                pipeline.AddTimeout(TimeSpan.FromSeconds(options.AttemptTimeoutSeconds));
            });

        return services.AddMcpServer(server =>
            {
                server.ServerInfo = new Implementation { Name = "ine-mcp-dotnet", Title = "INE (no oficial)", Version = Version };
                server.ServerInstructions = Instructions;
            })
            .WithTools<IneTools>();
    }

    /// <summary>
    /// El 500 queda fuera a propósito: el INE lo usa también para identificadores que no
    /// reconoce, y repetir esa petición no la arregla.
    /// </summary>
    private static bool IsTransient(Outcome<HttpResponseMessage> outcome) =>
        outcome.Exception is HttpRequestException or Polly.Timeout.TimeoutRejectedException ||
        outcome.Result?.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
}
