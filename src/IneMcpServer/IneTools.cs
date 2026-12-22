using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IneMcpServer;

/// <summary>Las cinco herramientas MCP. Cada una devuelve los identificadores que pide la siguiente.</summary>
[McpServerToolType]
public sealed class IneTools(IneCatalog catalog, IneApiClient api, IOptions<IneOptions> options, ILogger<IneTools> logger)
{
    private readonly string _apiUrl = options.Value.BaseUrl.ToString().TrimEnd('/');

    [McpServerTool(Name = "ine_select_operation", Title = "Buscar operaciones estadísticas del INE",
        ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("""
        Step 1. Start here for any question about official statistics of Spain (population, prices, employment,
        housing, tourism...), whether national, regional, provincial or municipal. Searches the INE catalogue of
        statistical operations and returns their id, code, name and description. Read the descriptions and choose;
        results are ordered by how many terms they match, not by relevance to the question.
        """)]
    public Task<CallToolResult> SelectOperation(
        [Description("Search terms in Spanish: acronyms (IPC, EPA), official names, synonyms and single keywords. Send several, for example ['paro', 'desempleo', 'EPA']. Omit to list the whole catalogue.")]
        string[]? queries = null,
        [Description("Maximum number of operations to return, 1 to 500.")] int limit = 25,
        CancellationToken cancellationToken = default) => RunAsync(async () =>
    {
        var terms = IneValidation.Queries(queries);
        IneValidation.Limit(limit, 500);
        var operations = await catalog.GetOperationsAsync(cancellationToken);
        // Un ID o un código exacto manda sobre la búsqueda por texto.
        var exact = operations.Where(operation => terms.Any(term =>
            term == operation.Id || string.Equals(term, operation.Code, StringComparison.OrdinalIgnoreCase))).ToList();
        var matches = exact.Union(IneSearch.Find(operations, terms, operation => $"{operation.Code} {operation.Name}", operation => operation.Description)).ToList();

        return IneResults.Success(
            new { total = operations.Count, matches = matches.Count, operations = matches.Take(limit) },
            Source(), SearchWarnings(matches.Count, limit),
            "Call ine_select_multiple_tables with the ids of all candidate operations.");
    }, cancellationToken);

    [McpServerTool(Name = "ine_select_multiple_tables", Title = "Listar tablas de operaciones del INE",
        ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("""
        Step 2. Lists the tables published for one or more INE operations. Send all candidate operations in a single
        call. Choose tables by reading their names: they state the breakdowns (sex, age, province...) and the unit.
        Tables with the same name differ in periodicity or in being superseded: prefer those without endDate and with
        a recent lastUpdated. Some operations have no tables.
        """)]
    public Task<CallToolResult> SelectTables(
        [Description("Ids or codes of operations from step 1, for example ['25', 'EPA']. At most 10.")] string[] operationIds,
        [Description("Optional terms in Spanish to filter table names, for example ['tasa de paro', 'provincia'].")] string[]? queries = null,
        [Description("Maximum number of tables to return per operation, 1 to 500.")] int limit = 100,
        CancellationToken cancellationToken = default) => RunAsync(async () =>
    {
        var ids = IneValidation.Batch(operationIds, nameof(operationIds));
        var terms = IneValidation.Queries(queries);
        IneValidation.Limit(limit, 500);

        var results = await BatchAsync(ids, async id =>
        {
            var operation = await catalog.ResolveAsync(id, cancellationToken);
            var tables = await catalog.GetTablesAsync(operation, cancellationToken);
            if (tables.Count == 0)
                throw new IneException(IneErrorCodes.NoData, "El INE no publica tablas para esta operación.", identifier: operation.Id,
                    nextStep: "Try another operation from ine_select_operation.");
            var matches = IneSearch.Find(tables, terms, table => table.Name);
            return new
            {
                operation = new { operation.Id, operation.Code, operation.Name },
                total = tables.Count,
                matches = matches.Count,
                tables = matches.Take(limit),
                warnings = SearchWarnings(matches.Count, limit),
            };
        }, cancellationToken);
        return IneResults.Batch(results, Source(), [], "Call ine_select_multiple_table_groups with the chosen table ids.");
    }, cancellationToken);

    [McpServerTool(Name = "ine_select_multiple_table_groups", Title = "Consultar los grupos de tablas del INE",
        ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("""
        Step 3. Returns the groups (dimensions such as sex, age or province) that structure one or more INE tables.
        You may start here if the user gives a table id or an INEbase URL (the id is its t= parameter).
        """)]
    public Task<CallToolResult> SelectTableGroups(
        [Description("Table ids, for example ['76125']. At most 10. Never guess them.")] string[] tableIds,
        CancellationToken cancellationToken = default) => RunAsync(async () =>
    {
        var ids = IneValidation.Batch(tableIds, nameof(tableIds));
        var results = await BatchAsync(ids, async id =>
        {
            var groups = await GetGroupsAsync(IneValidation.TableId(id), cancellationToken);
            return new { tableUrl = IneSource.UrlOf(id), groups = groups.Select(group => new { id = group.Text("Id"), name = group.Text("Nombre") }) };
        }, cancellationToken);
        return IneResults.Batch(results, Source(), [], "Call ine_select_multiple_values with the table id and all the group ids you need.");
    }, cancellationToken);

    [McpServerTool(Name = "ine_select_multiple_values", Title = "Consultar los valores de grupos del INE",
        ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("""
        Step 4. Returns the values of one or more groups of an INE table. Each value carries a ready-made 'filter'
        (variable:value) to copy into step 5. Do not build filters yourself: the variable is not the group id.
        """)]
    public Task<CallToolResult> SelectValues(
        [Description("Table id, for example '76125'.")] string tableId,
        [Description("Group ids of that table from step 3. At most 10.")] string[] groupIds,
        [Description("Optional terms in Spanish to filter value names, for example ['Murcia', 'Total']. They apply to every group.")] string[]? queries = null,
        [Description("Maximum number of values to return per group, 1 to 500.")] int limit = 100,
        CancellationToken cancellationToken = default) => RunAsync(async () =>
    {
        var table = IneValidation.TableId(tableId);
        var ids = IneValidation.Batch(groupIds, nameof(groupIds));
        var terms = IneValidation.Queries(queries);
        IneValidation.Limit(limit, 500);

        var results = await BatchAsync(ids, async id =>
        {
            var values = await GetValuesAsync(table, IneValidation.GroupId(id), cancellationToken);
            var matches = IneSearch.Find(values, terms, value => value.Name);
            return new { total = values.Count, matches = matches.Count, values = matches.Take(limit), warnings = SearchWarnings(matches.Count, limit) };
        }, cancellationToken);
        return IneResults.Batch(results, TableSource(table), [], "Call ine_select_multiple_table_data with the 'filter' of the chosen values.");
    }, cancellationToken);

    [McpServerTool(Name = "ine_select_multiple_table_data", Title = "Obtener datos de una tabla del INE",
        ReadOnly = true, Destructive = false, Idempotent = false, OpenWorld = true)]
    [Description("""
        Step 5. Gets observations from an INE table. Filter every dimension the user did not ask to break down
        (usually with its 'Total' value). Several filters of the same variable are alternatives; filters of different
        variables are combined. Without lastPeriods or dates it returns the latest period only. lastPeriods counts back
        from today, so superseded tables return no data unless you use dateFrom.
        Before answering, check that series names, unit and period match the question. Cite source.tableUrl.
        """)]
    public Task<CallToolResult> SelectTableData(
        [Description("Table id, for example '76125'.")] string tableId,
        [Description("Filters copied from the 'filter' field of step 4, for example ['3:84', '70:8999'].")] string[]? tv = null,
        [Description("Number of latest periods, 1 to 500. A period is a month, quarter or year depending on the table.")] int? lastPeriods = null,
        [Description("Start date, YYYY-MM-DD. Not compatible with lastPeriods.")] string? dateFrom = null,
        [Description("End date, YYYY-MM-DD. Needs dateFrom; without it, up to the latest data.")] string? dateTo = null,
        CancellationToken cancellationToken = default) => RunAsync(async () =>
    {
        var table = IneValidation.TableId(tableId);
        var filters = IneValidation.Filters(tv);
        var period = IneValidation.Period(lastPeriods, dateFrom, dateTo);
        // tip=A: fechas y unidades legibles en lugar de códigos internos.
        var query = string.Join('&', [.. filters.Select(filter => $"tv={filter}"), period.Query, "tip=A"]);

        JsonElement data;
        try
        {
            data = await api.GetDataAsync(table, query, cancellationToken);
        }
        catch (IneException error) when (error.MayBeUnknownIdentifier)
        {
            await ExplainRejectionAsync(table, filters, cancellationToken);
            throw;
        }

        var all = data.ValueKind == JsonValueKind.Array ? data.EnumerateArray().ToList() : [];
        var series = all.Where(item => Observations(item) > 0).ToList();
        var observations = series.Sum(Observations);
        if (observations == 0)
            throw new IneException(IneErrorCodes.NoData, $"La tabla no tiene datos para estos filtros y periodo ({period.Description}).",
                identifier: table, nextStep: period.Query.StartsWith("nult", StringComparison.Ordinal)
                    ? "The table may be superseded: look for a current one with a recent lastUpdated in ine_select_multiple_tables, or use dateFrom to read its history."
                    : "Widen the dates, relax the filters or try another table.");

        var size = series.Sum(item => item.GetRawText().Length);
        if (size > options.Value.MaxDataCharacters)
            throw new IneException(IneErrorCodes.TooLarge,
                $"La respuesta tiene {series.Count} series y {observations} observaciones ({size} caracteres) y supera el límite de {options.Value.MaxDataCharacters}. " +
                $"Primeras series: {string.Join(" | ", series.Take(5).Select(item => item.Text("Nombre")))}",
                identifier: table, nextStep: "Add tv filters for the dimensions the user did not ask to break down, or request fewer periods.");

        var source = TableSource(table) with { Filters = filters, Period = period.Description };
        return IneResults.Success(new { seriesCount = series.Count, observations, series }, source,
            all.Count > series.Count ? [$"Se han omitido {all.Count - series.Count} series sin datos en el periodo pedido."] : null,
            nextStep: "Answer with these figures only, state the period and cite source.tableUrl. If the period is not recent, say so.");
    }, cancellationToken);

    private static int Observations(JsonElement series) =>
        series.ValueKind == JsonValueKind.Object && series.TryGetProperty("Data", out var points) && points.ValueKind == JsonValueKind.Array
            ? points.GetArrayLength() : 0;

    private async Task<IReadOnlyList<JsonElement>> GetGroupsAsync(string tableId, CancellationToken cancellationToken)
    {
        IReadOnlyList<JsonElement> groups;
        try
        {
            groups = await api.GetGroupsAsync(tableId, cancellationToken);
        }
        catch (IneException error) when (error.Status is 400 or 404)
        {
            groups = [];
        }
        return groups.Count > 0 ? groups : throw new IneException(IneErrorCodes.TableNotFound, "La tabla solicitada no existe en el INE.",
            status: 404, identifier: tableId, nextStep: "Use a table id returned by ine_select_multiple_tables.");
    }

    private sealed record IneValue(string Id, string Name, string? Code, string Filter);

    private async Task<IReadOnlyList<IneValue>> GetValuesAsync(string tableId, string groupId, CancellationToken cancellationToken)
    {
        IReadOnlyList<JsonElement> values;
        try
        {
            values = await api.GetValuesAsync(tableId, groupId, cancellationToken);
        }
        catch (IneException error) when (error.MayBeUnknownIdentifier)
        {
            var groups = await GetGroupsAsync(tableId, cancellationToken);
            if (groups.All(group => group.Text("Id") != groupId))
                throw new IneException(IneErrorCodes.GroupNotFound,
                    $"El grupo no pertenece a la tabla {tableId}. Sus grupos son: {string.Join(", ", groups.Select(group => $"{group.Text("Id")} ({group.Text("Nombre")})"))}.",
                    identifier: groupId, nextStep: "Use one of the listed group ids.");
            throw;
        }

        if (values.Count == 0)
            throw new IneException(IneErrorCodes.NoData, "El INE no devuelve valores para este grupo.", identifier: groupId,
                nextStep: "Check the group with ine_select_multiple_table_groups.");
        return [.. values.Select(value =>
            value.Text("Id") is { } id && value.Text("FK_Variable") is { } variable
                ? new IneValue(id, value.Text("Nombre") ?? "", value.Text("Codigo"), $"{variable}:{id}")
                : throw new IneException(IneErrorCodes.InvalidResponse, "El INE ha devuelto valores sin los campos necesarios para filtrar.",
                    identifier: groupId, nextStep: "Do not guess filters: tell the user that INE did not return them."))];
    }

    /// <summary>
    /// Lanza un error preciso si la tabla o un filtro no existen. Si todo existe no hace nada:
    /// entonces el fallo es del INE.
    /// </summary>
    private async Task ExplainRejectionAsync(string tableId, IReadOnlyList<string> filters, CancellationToken cancellationToken)
    {
        HashSet<string> valid;
        try
        {
            var groups = await GetGroupsAsync(tableId, cancellationToken);
            var values = await Task.WhenAll(groups.Select(group => GetValuesAsync(tableId, group.Text("Id") ?? "", cancellationToken)));
            valid = values.SelectMany(group => group).Select(value => value.Filter).ToHashSet();
        }
        catch (IneException error) when (error.Code != IneErrorCodes.TableNotFound)
        {
            return; // Sin metadatos no hay diagnóstico: vale el error original.
        }

        // «3:» pide todos los valores de la variable 3.
        var unknown = filters.Where(filter => filter.EndsWith(':') ? !valid.Any(item => item.StartsWith(filter, StringComparison.Ordinal)) : !valid.Contains(filter)).ToList();
        if (unknown.Count > 0)
            throw new IneException(IneErrorCodes.InvalidFilter, $"La tabla {tableId} no admite estos filtros: {string.Join(", ", unknown)}.",
                identifier: unknown[0], nextStep: "Copy the 'filter' field of the values returned by ine_select_multiple_values for this table.");
    }

    private async Task<IReadOnlyList<BatchItem>> BatchAsync(
        IReadOnlyList<string> ids, Func<string, Task<object>> action, CancellationToken cancellationToken) =>
        await Task.WhenAll(ids.Select(async id =>
        {
            try
            {
                return new BatchItem(IneValidation.Shorten(id), await action(id), null);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                return new BatchItem(IneValidation.Shorten(id), null, IneError.From(Expected(error)));
            }
        }));

    private async Task<CallToolResult> RunAsync(Func<Task<CallToolResult>> action, CancellationToken cancellationToken)
    {
        try
        {
            return await action();
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            return IneResults.Failure(Expected(error));
        }
    }

    /// <summary>Los fallos imprevistos se registran, pero sus detalles no salen al cliente.</summary>
    private IneException Expected(Exception error)
    {
        if (error is IneException expected)
            return expected;
        logger.LogError(error, "Error imprevisto en una herramienta");
        return new IneException("INTERNAL_ERROR", "Error interno del servidor MCP.");
    }

    private static string[] SearchWarnings(int matches, int limit) =>
        matches == 0 ? ["Sin coincidencias. Prueba con sinónimos en español o sin «queries» para ver la lista completa."]
        : matches > limit ? [$"Se muestran {limit} de {matches} resultados. Concreta «queries» o aumenta «limit»."]
        : [];

    private IneSource Source() => new(_apiUrl);

    private IneSource TableSource(string tableId)
    {
        var (table, operation) = catalog.Lookup(tableId);
        return Source() with
        {
            OperationId = operation?.Id,
            OperationName = operation?.Name,
            TableId = tableId,
            TableName = table?.Name,
            TableLastUpdated = table?.LastUpdated,
            TableUrl = IneSource.UrlOf(tableId),
        };
    }
}
