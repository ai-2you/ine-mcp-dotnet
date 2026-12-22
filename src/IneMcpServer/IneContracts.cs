using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Protocol;

namespace IneMcpServer;

/// <summary>Origen de una respuesta. Los datos llevan además tabla, filtros y periodo.</summary>
public sealed record IneSource(string Api)
{
    public string Institute { get; } = "Instituto Nacional de Estadística";
    public string? OperationId { get; init; }
    public string? OperationName { get; init; }
    public string? TableId { get; init; }
    public string? TableName { get; init; }
    /// <summary>Las condiciones de reutilización del INE piden citarla cuando se conoce.</summary>
    public string? TableLastUpdated { get; init; }
    public string? TableUrl { get; init; }
    public IReadOnlyList<string>? Filters { get; init; }
    public string? Period { get; init; }

    /// <summary>URL pública de una tabla en INEbase.</summary>
    public static string UrlOf(string tableId) => $"https://www.ine.es/jaxiT3/Tabla.htm?t={tableId}";
}

public sealed record IneError(string Code, string Message, bool Retryable, int? Status, string? Identifier, string? NextStep)
{
    public static IneError From(IneException error) =>
        new(error.Code, error.Message, error.Retryable, error.Status, error.Identifier, error.NextStep);
}

/// <summary>Resultado de un elemento de un lote: sus datos o su error.</summary>
public sealed record BatchItem(string Id, object? Result, IneError? Error);

public static class IneResults
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // El texto va a un modelo, no a HTML: escapar cada tilde solo gastaría tokens.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static CallToolResult Success(object data, IneSource source, IEnumerable<string>? warnings = null, string? nextStep = null) =>
        Result(new { data, source, warnings = warnings ?? [], nextStep }, isError: false);

    /// <summary>Un lote solo es un error MCP si ha fallado entero.</summary>
    public static CallToolResult Batch(IReadOnlyList<BatchItem> items, IneSource source, IEnumerable<string> warnings, string nextStep)
    {
        var failed = items.All(item => item.Error is not null);
        return Result(new { data = new { results = items }, source, warnings, nextStep = failed ? null : nextStep }, failed);
    }

    public static CallToolResult Failure(IneException error) => Result(new { error = IneError.From(error) }, isError: true);

    private static CallToolResult Result(object payload, bool isError) => new()
    {
        IsError = isError,
        Content = [new TextContentBlock { Text = JsonSerializer.Serialize(payload, Json) }],
    };
}
