using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace IneMcpServer.Tests;

/// <summary>Prueba contra la API real del INE. Solo se ejecuta con INE_LIVE_TESTS=1.</summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("INE_LIVE_TESTS") != "1")
            Skip = "Define INE_LIVE_TESTS=1 para consultar la API real del INE.";
    }
}

[Trait("Category", "Live")]
public sealed class LiveTests : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private readonly IneTools _tools;

    public LiveTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIneMcpServer(new ConfigurationBuilder().Build());
        _services = services.BuildServiceProvider();
        _tools = _services.GetRequiredService<IneTools>();
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    private static JsonElement Body(CallToolResult result) => Json.Parse(((TextContentBlock)result.Content[0]).Text);

    private static JsonElement FirstResult(CallToolResult result)
    {
        Assert.False(result.IsError, ((TextContentBlock)result.Content[0]).Text);
        return Body(result).GetProperty("data").GetProperty("results")[0].GetProperty("result");
    }

    [LiveFact]
    public async Task The_five_steps_work_with_the_national_cpi()
    {
        var operations = Body(await _tools.SelectOperation(["IPC"])).GetProperty("data").GetProperty("operations");
        Assert.Equal("25", operations[0].GetProperty("id").GetString());

        var tables = FirstResult(await _tools.SelectTables(["IPC"], ["índice general nacional series desde 1961"]));
        Assert.True(tables.GetProperty("matches").GetInt32() > 0);
        var tableId = tables.GetProperty("tables")[0].GetProperty("id").GetString()!;

        var groups = FirstResult(await _tools.SelectTableGroups([tableId])).GetProperty("groups").EnumerateArray()
            .Select(group => group.GetProperty("id").GetString()!).ToArray();
        Assert.NotEmpty(groups);

        // Un valor de cada grupo, para pedir una sola combinación.
        var values = Body(await _tools.SelectValues(tableId, groups)).GetProperty("data").GetProperty("results");
        var filters = values.EnumerateArray()
            .Select(group => group.GetProperty("result").GetProperty("values")[0].GetProperty("filter").GetString()!).ToArray();

        var data = await _tools.SelectTableData(tableId, filters, lastPeriods: 4);
        Assert.False(data.IsError, ((TextContentBlock)data.Content[0]).Text);
        var body = Body(data);
        Assert.True(body.GetProperty("data").GetProperty("observations").GetInt32() is > 0 and <= 4);
        // La tabla vigente tiene datos de este año o, en enero, del anterior.
        Assert.True(body.GetProperty("data").GetProperty("series")[0].GetProperty("Data")[0].GetProperty("Anyo").GetInt32() >= DateTime.UtcNow.Year - 1);
        Assert.StartsWith("https://www.ine.es/", body.GetProperty("source").GetProperty("tableUrl").GetString());
    }

    [LiveFact]
    public async Task The_unemployment_rate_of_a_province_can_be_read()
    {
        const string table = "65349"; // Tasas de actividad, paro y empleo por provincia y sexo.
        var groups = FirstResult(await _tools.SelectTableGroups([table])).GetProperty("groups").EnumerateArray()
            .Select(group => group.GetProperty("id").GetString()!).ToArray();
        var values = Body(await _tools.SelectValues(table, groups, ["Tasa de paro", "Ambos sexos", "Murcia"]))
            .GetProperty("data").GetProperty("results").EnumerateArray();
        var filters = values.Select(group => group.GetProperty("result").GetProperty("values")[0].GetProperty("filter").GetString()!).ToArray();

        var data = Body(await _tools.SelectTableData(table, filters, lastPeriods: 4)).GetProperty("data");
        Assert.Equal(1, data.GetProperty("seriesCount").GetInt32());
        Assert.Contains("Murcia", data.GetProperty("series")[0].GetProperty("Nombre").GetString());
        Assert.Equal(4, data.GetProperty("observations").GetInt32());
    }

    [LiveFact]
    public async Task Unknown_tables_and_filters_are_explained()
    {
        var groups = await _tools.SelectTableGroups(["99999999"]);
        Assert.True(groups.IsError);
        Assert.Contains(IneErrorCodes.TableNotFound, ((TextContentBlock)groups.Content[0]).Text);

        var data = await _tools.SelectTableData("50902", ["1:1"]);
        Assert.True(data.IsError);
        Assert.Contains(IneErrorCodes.InvalidFilter, ((TextContentBlock)data.Content[0]).Text);
    }
}
