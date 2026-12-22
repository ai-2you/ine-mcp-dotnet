using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Polly.RateLimiting;
using Polly.Timeout;

namespace IneMcpServer;

/// <summary>
/// Cliente de solo lectura de la API JSON del INE. Los reintentos, la concurrencia y el tiempo
/// por intento están en la canalización HTTP que configura <see cref="IneServices"/>.
/// </summary>
public sealed class IneApiClient(
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    IOptions<IneOptions> options,
    IneTelemetry telemetry,
    ILogger<IneApiClient> logger)
{
    public const string HttpClientName = "ine";
    private const int PageSize = 500;
    private const int MaxPages = 50;

    private readonly IneOptions _options = options.Value;

    public Task<IReadOnlyList<JsonElement>> GetOperationsAsync(CancellationToken cancellationToken) =>
        GetAllPagesAsync("OPERACIONES_DISPONIBLES", cancellationToken);

    public Task<IReadOnlyList<JsonElement>> GetTablesAsync(string operationId, CancellationToken cancellationToken) =>
        GetAllPagesAsync($"TABLAS_OPERACION/{operationId}", cancellationToken);

    public async Task<IReadOnlyList<JsonElement>> GetGroupsAsync(string tableId, CancellationToken cancellationToken) =>
        AsList(await GetAsync($"GRUPOS_TABLA/{tableId}", MetadataTtl, cancellationToken));

    /// <remarks>
    /// Se pide <c>det=0</c> porque es el nivel en el que cada valor trae <c>FK_Variable</c>,
    /// imprescindible para construir los filtros <c>tv</c>.
    /// </remarks>
    public async Task<IReadOnlyList<JsonElement>> GetValuesAsync(string tableId, string groupId, CancellationToken cancellationToken) =>
        AsList(await GetAsync($"VALORES_GRUPOSTABLA/{tableId}/{groupId}?det=0", MetadataTtl, cancellationToken));

    /// <summary>Datos de una tabla. Nunca se guardan en caché.</summary>
    public Task<JsonElement> GetDataAsync(string tableId, string queryString, CancellationToken cancellationToken) =>
        GetAsync($"DATOS_TABLA/{tableId}?{queryString}", TimeSpan.Zero, cancellationToken);

    private TimeSpan CatalogTtl => TimeSpan.FromMinutes(_options.CatalogCacheMinutes);
    private TimeSpan MetadataTtl => TimeSpan.FromMinutes(_options.MetadataCacheMinutes);

    private async Task<IReadOnlyList<JsonElement>> GetAllPagesAsync(string path, CancellationToken cancellationToken)
    {
        var items = new List<JsonElement>();
        string? previous = null;
        for (var page = 1; page <= MaxPages; page++)
        {
            var current = await GetAsync($"{path}?page={page}", CatalogTtl, cancellationToken);
            var pageItems = AsList(current);
            if (pageItems.Count == 0)
                break;

            // Si el INE ignorase 'page', repetiría la misma página sin fin.
            var first = pageItems[0].GetRawText();
            if (first == previous)
                break;

            previous = first;
            items.AddRange(pageItems);
            if (pageItems.Count < PageSize)
                break;
        }
        return items;
    }

    private async Task<JsonElement> GetAsync(string pathAndQuery, TimeSpan ttl, CancellationToken cancellationToken)
    {
        var endpoint = pathAndQuery.Split('/', '?')[0];
        if (ttl > TimeSpan.Zero)
        {
            var hit = cache.TryGetValue(pathAndQuery, out JsonElement cached);
            telemetry.CacheRequest(endpoint, hit);
            if (hit)
                return cached;
        }

        var started = Stopwatch.GetTimestamp();
        try
        {
            var body = await SendAsync(pathAndQuery, cancellationToken);
            var json = Parse(body);
            // Una respuesta vacía puede ser un fallo pasajero: no se fija en la caché.
            if (ttl > TimeSpan.Zero && AsList(json).Count > 0)
                cache.Set(pathAndQuery, json, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl, Size = body.Length });
            return json;
        }
        catch (IneException error)
        {
            telemetry.Error(endpoint, error.Code);
            logger.LogWarning("El INE ha fallado en {Endpoint}: {Code} (HTTP {Status})", endpoint, error.Code, error.Status);
            throw;
        }
        finally
        {
            telemetry.Duration(endpoint, Stopwatch.GetElapsedTime(started));
        }
    }

    private async Task<byte[]> SendAsync(string pathAndQuery, CancellationToken cancellationToken)
    {
        try
        {
            using var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.GetAsync(pathAndQuery, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw FromStatus(response.StatusCode);
            return await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }
        catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw new IneException(IneErrorCodes.TooLarge, "La respuesta del INE supera el tamaño que admite el servidor.",
                nextStep: "Add tv filters or request fewer periods.");
        }
        catch (HttpRequestException)
        {
            throw Upstream(IneErrorCodes.Unavailable, "No se puede conectar con la API del INE.");
        }
        catch (RateLimiterRejectedException)
        {
            throw Upstream(IneErrorCodes.RateLimited, "Hay demasiadas peticiones al INE en espera.");
        }
        catch (Exception error) when (error is TimeoutRejectedException ||
                                      (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw Upstream(IneErrorCodes.Timeout, "La API del INE ha tardado demasiado en responder.");
        }
    }

    private static JsonElement Parse(byte[] body)
    {
        JsonElement json;
        try
        {
            json = JsonElement.Parse(body);
        }
        catch (JsonException)
        {
            throw Upstream(IneErrorCodes.InvalidResponse, "La API del INE ha devuelto una respuesta que no es JSON.");
        }

        // El INE rechaza las consultas voluminosas con HTTP 200 y un objeto {"status": "..."}.
        if (json.ValueKind == JsonValueKind.Object && !json.TryGetProperty("Data", out _) &&
            json.TryGetProperty("status", out var status))
        {
            throw new IneException(IneErrorCodes.TooLarge, $"El INE no ha devuelto datos: «{status}».", status: 200,
                nextStep: "The request is probably too large: add tv filters or request fewer periods.");
        }
        return json;
    }

    private static IneException FromStatus(HttpStatusCode statusCode)
    {
        var status = (int)statusCode;
        return status switch
        {
            429 => Upstream(IneErrorCodes.RateLimited, "El INE está limitando el número de peticiones.", status),
            500 => Upstream(IneErrorCodes.UpstreamError, "El INE no ha podido responder a la petición (HTTP 500).", status),
            > 500 or 408 => Upstream(IneErrorCodes.Unavailable, $"La API del INE no está disponible (HTTP {status}).", status),
            _ => new IneException(IneErrorCodes.UpstreamError, $"El INE ha rechazado la petición (HTTP {status}).", status: status),
        };
    }

    private static IneException Upstream(string code, string message, int? status = null) =>
        new(code, message, retryable: true, status: status,
            nextStep: "This is an INE failure, not missing data. Repeat this call once; if it fails again, tell the user the INE API is temporarily unavailable.");

    private static IReadOnlyList<JsonElement> AsList(JsonElement json) =>
        json.ValueKind == JsonValueKind.Array ? [.. json.EnumerateArray()] : [];
}
