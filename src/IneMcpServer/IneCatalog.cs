using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;

namespace IneMcpServer;

public sealed record IneOperation(string Id, string? Code, string Name, string? Description);

/// <summary>
/// Tabla publicada. Muchas comparten nombre y solo se distinguen por la periodicidad, y las
/// sustituidas siguen en el listado: de ahí las fechas.
/// </summary>
public sealed record IneTable(string Id, string Name, string? Code, string? Periodicity, string? StartYear, string? EndDate, string? LastUpdated);

/// <summary>
/// Operaciones y tablas publicadas. Recuerda el nombre de las tablas ya listadas para citarlas
/// como fuente; si otra réplica las listó, la cita se queda con el ID y la URL.
/// </summary>
public sealed class IneCatalog(IneApiClient api)
{
    private const int MaxDescriptionLength = 500;
    private readonly ConcurrentDictionary<string, (IneTable Table, IneOperation Operation)> _listed = new();

    public async Task<IReadOnlyList<IneOperation>> GetOperationsAsync(CancellationToken cancellationToken)
    {
        var items = await api.GetOperationsAsync(cancellationToken);
        if (items.Count == 0)
            throw new IneException(IneErrorCodes.InvalidResponse, "El INE ha devuelto un catálogo de operaciones vacío.", retryable: true,
                nextStep: "This is an INE failure, not missing data. Repeat this call once.");

        return [.. items.Select(item => new IneOperation(
            item.Text("Id") ?? "", item.Text("Codigo"), item.Text("Nombre") ?? "", Description(item)))];
    }

    /// <summary>Encuentra una operación por ID o código, y así solo llegan a la URL IDs del catálogo.</summary>
    public async Task<IneOperation> ResolveAsync(string idOrCode, CancellationToken cancellationToken)
    {
        var operations = await GetOperationsAsync(cancellationToken);
        return operations.FirstOrDefault(operation => operation.Id == idOrCode)
            ?? operations.FirstOrDefault(operation => string.Equals(operation.Code, idOrCode, StringComparison.OrdinalIgnoreCase))
            ?? throw new IneException(IneErrorCodes.OperationNotFound, "La operación solicitada no existe en el catálogo del INE.",
                identifier: IneValidation.Shorten(idOrCode), nextStep: "Use an id or code returned by ine_select_operation.");
    }

    public async Task<IReadOnlyList<IneTable>> GetTablesAsync(IneOperation operation, CancellationToken cancellationToken)
    {
        var items = await api.GetTablesAsync(operation.Id, cancellationToken);
        var tables = items.Select(item => new IneTable(
            item.Text("Id") ?? "", item.Text("Nombre") ?? "", item.Text("Codigo"), Periodicity(item.Text("FK_Periodicidad")),
            item.Text("Anyo_Periodo_ini"), EndDate(item.Text("FechaRef_fin")), LastUpdated(item.Text("Ultima_Modificacion")))).ToList();
        foreach (var table in tables)
            _listed[table.Id] = (table, operation);
        return tables;
    }

    public (IneTable? Table, IneOperation? Operation) Lookup(string tableId) =>
        _listed.TryGetValue(tableId, out var entry) ? entry : (null, null);

    /// <summary>Nombres de la función PERIODICIDADES del INE para los códigos que usan las tablas.</summary>
    private static string? Periodicity(string? id) => id switch
    {
        "1" => "Mensual",
        "2" => "Bimestral",
        "3" => "Trimestral",
        "4" => "Cuatrimestral",
        "6" => "Semestral",
        "7" => "Semanal",
        "12" => "Anual",
        "13" or "14" => "Bienal",
        "30" => "Diario",
        "105" => "Cuatrienal",
        _ => null,
    };

    /// <summary>Llega en milisegundos Unix o, si la tabla sigue viva, como el texto «null».</summary>
    private static string? EndDate(string? milliseconds) =>
        long.TryParse(milliseconds, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) &&
        value is > -5_000_000_000_000 and < 5_000_000_000_000
            // Es medianoche en España, que en UTC cae en la víspera.
            ? DateTimeOffset.FromUnixTimeMilliseconds(value).AddHours(2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;

    /// <summary>Llega como «Tue Dec 15 09:00:00 CET 2026».</summary>
    private static string? LastUpdated(string? text) =>
        text?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [_, var month, var day, _, _, var year] &&
        DateOnly.TryParseExact($"{day} {month} {year}", "d MMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;

    private static string? Description(JsonElement item)
    {
        var text = WebUtility.HtmlDecode(item.Text("Descripcion"))?.Trim();
        return text is { Length: > MaxDescriptionLength } ? text[..MaxDescriptionLength] + "…" : text;
    }
}

internal static class JsonElementExtensions
{
    /// <summary>Campo como texto, sea cadena o número; <see langword="null"/> si falta o está vacío.</summary>
    public static string? Text(this JsonElement item, string property)
    {
        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty(property, out var value))
            return null;
        var text = value.ValueKind is JsonValueKind.String or JsonValueKind.Number ? value.ToString().Trim() : "";
        return text.Length == 0 ? null : text;
    }
}
