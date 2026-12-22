using System.Globalization;
using System.Text.RegularExpressions;

namespace IneMcpServer;

/// <summary>Valida las entradas antes de que lleguen a una URL del INE.</summary>
public static partial class IneValidation
{
    public const int MaxBatch = 10;
    public const int MaxQueries = 15;
    public const int MaxQueryLength = 100;
    public const int MaxFilters = 50;
    public const int MaxPeriods = 500;

    public static string TableId(string? value)
    {
        var id = value?.Trim() ?? "";
        return IdPattern().IsMatch(id)
            ? id
            : throw IneException.Invalid($"El ID de tabla «{Shorten(id)}» no es válido: debe ser numérico, por ejemplo 76125.", Shorten(id),
                "Get a table id from ine_select_multiple_tables, or from the t= parameter of an INEbase URL.");
    }

    public static string GroupId(string? value)
    {
        var id = value?.Trim() ?? "";
        return IdPattern().IsMatch(id)
            ? id
            : throw IneException.Invalid($"El ID de grupo «{Shorten(id)}» no es válido: debe ser numérico.", Shorten(id),
                "Get group ids from ine_select_multiple_table_groups.");
    }

    /// <summary>Quita repetidos y vacíos, y comprueba el tamaño del lote.</summary>
    public static IReadOnlyList<string> Batch(IEnumerable<string>? values, string name)
    {
        var items = (values ?? []).Select(value => value?.Trim() ?? "").Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (items.Count == 0)
            throw IneException.Invalid($"Falta «{name}»: indica al menos un identificador.");
        if (items.Count > MaxBatch)
            throw IneException.Invalid($"«{name}» admite {MaxBatch} identificadores como máximo y ha recibido {items.Count}.");
        return items;
    }

    public static IReadOnlyList<string> Queries(IEnumerable<string>? values)
    {
        var items = (values ?? []).Select(value => value?.Trim() ?? "").Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (items.Count > MaxQueries)
            throw IneException.Invalid($"«queries» admite {MaxQueries} términos como máximo.");
        if (items.Any(item => item.Length > MaxQueryLength))
            throw IneException.Invalid($"Cada término de «queries» admite {MaxQueryLength} caracteres como máximo.");
        return items;
    }

    public static int Limit(int value, int max) =>
        value >= 1 && value <= max ? value : throw IneException.Invalid($"«limit» debe estar entre 1 y {max}.");

    /// <summary>
    /// Admite un filtro por elemento o varios unidos, como <c>70:8999&amp;3:84</c>.
    /// </summary>
    public static IReadOnlyList<string> Filters(IEnumerable<string>? values)
    {
        var items = (values ?? [])
            .SelectMany(value => (value ?? "").Split(['&', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(value => value.StartsWith("tv=", StringComparison.Ordinal) ? value[3..] : value)
            .Distinct(StringComparer.Ordinal).ToList();
        if (items.Count > MaxFilters)
            throw IneException.Invalid($"«tv» admite {MaxFilters} filtros como máximo.");
        if (items.FirstOrDefault(item => !FilterPattern().IsMatch(item)) is { } bad)
            throw new IneException(IneErrorCodes.InvalidFilter,
                $"El filtro «{Shorten(bad)}» no tiene el formato variable:valor, por ejemplo 3:84.", identifier: Shorten(bad),
                nextStep: "Copy the 'filter' field of a value returned by ine_select_multiple_values.");
        return items;
    }

    /// <summary>Traduce el periodo a parámetros del INE y a un texto que se devuelve como fuente.</summary>
    public static Period Period(int? lastPeriods, string? dateFrom, string? dateTo)
    {
        var hasDates = !string.IsNullOrWhiteSpace(dateFrom) || !string.IsNullOrWhiteSpace(dateTo);
        if (lastPeriods is not null && hasDates)
            throw IneException.Invalid("Indica «lastPeriods» o un rango de fechas, pero no ambos.");

        if (!hasDates)
        {
            var count = lastPeriods ?? 1;
            if (count is < 1 or > MaxPeriods)
                throw IneException.Invalid($"«lastPeriods» debe estar entre 1 y {MaxPeriods}.");
            var text = count == 1 ? "último periodo" : $"últimos {count} periodos";
            return new($"nult={count}", lastPeriods is null ? $"{text} (valor por defecto)" : text);
        }

        if (string.IsNullOrWhiteSpace(dateFrom))
            throw IneException.Invalid("«dateTo» necesita también «dateFrom».");
        var from = Date(dateFrom, nameof(dateFrom));
        DateOnly? to = string.IsNullOrWhiteSpace(dateTo) ? null : Date(dateTo, nameof(dateTo));
        if (to < from)
            throw IneException.Invalid("«dateFrom» es posterior a «dateTo».");
        return new(
            $"date={from:yyyyMMdd}:{to:yyyyMMdd}",
            to is null ? $"desde {from:yyyy-MM-dd}" : $"de {from:yyyy-MM-dd} a {to:yyyy-MM-dd}");
    }

    private static DateOnly Date(string value, string name) =>
        DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw IneException.Invalid($"«{name}» debe ser una fecha AAAA-MM-DD.", Shorten(value));

    /// <summary>Recorta lo que se devuelve al cliente de un valor que no se ha validado.</summary>
    public static string Shorten(string value) => value.Length <= 60 ? value : value[..60] + "…";

    [GeneratedRegex(@"\A[0-9]{1,12}\z")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"\A[0-9]{1,12}:[0-9]{0,12}\z")]
    private static partial Regex FilterPattern();
}

public sealed record Period(string Query, string Description);
