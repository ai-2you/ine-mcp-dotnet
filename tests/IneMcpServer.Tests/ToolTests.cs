using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

namespace IneMcpServer.Tests;

/// <summary>Las cinco herramientas contra la API simulada, con la canalización HTTP real.</summary>
public sealed class ToolTests : IAsyncLifetime
{
    private FakeIne _ine = null!;
    private ServiceProvider? _services;

    public async Task InitializeAsync() => _ine = await FakeIne.StartAsync();

    public async Task DisposeAsync()
    {
        if (_services is not null)
            await _services.DisposeAsync();
        await _ine.DisposeAsync();
    }

    private IneTools Tools(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            settings.Append(("BaseUrl", _ine.BaseUrl)).Select(item => KeyValuePair.Create($"Ine:{item.Item1}", (string?)item.Item2))).Build();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.ClearProviders());
        services.AddIneMcpServer(configuration);
        _services = services.BuildServiceProvider();
        return _services.GetRequiredService<IneTools>();
    }

    private static JsonElement Body(CallToolResult result, bool isError = false)
    {
        Assert.Equal(isError, result.IsError);
        return Json.Parse(Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    private static void AssertError(JsonElement error, string code, bool retryable = false)
    {
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Equal(retryable, error.GetProperty("retryable").GetBoolean());
    }

    [Fact]
    public async Task The_five_steps_lead_from_a_question_to_sourced_data()
    {
        var tools = Tools();

        var operations = Body(await tools.SelectOperation(["paro"])).GetProperty("data").GetProperty("operations");
        var operationId = Assert.Single(operations.EnumerateArray()).GetProperty("id").GetString()!;
        var tables = Body(await tools.SelectTables([operationId], ["tasa de paro"])).GetProperty("data").GetProperty("results")[0].GetProperty("result");
        var tableId = Assert.Single(tables.GetProperty("tables").EnumerateArray()).GetProperty("id").GetString()!;
        var groups = Body(await tools.SelectTableGroups([tableId])).GetProperty("data").GetProperty("results")[0].GetProperty("result").GetProperty("groups");
        var groupIds = groups.EnumerateArray().Select(group => group.GetProperty("id").GetString()!).ToArray();
        var values = Body(await tools.SelectValues(tableId, groupIds, ["hombres", "Murcia"])).GetProperty("data").GetProperty("results");
        var filters = values.EnumerateArray().Select(group => group.GetProperty("result").GetProperty("values")[0].GetProperty("filter").GetString()!).ToArray();
        Assert.Equal(["18:452", "115:9009"], filters);

        var response = Body(await tools.SelectTableData(tableId, filters, lastPeriods: 4));
        Assert.Equal(11.25, response.GetProperty("data").GetProperty("series")[0].GetProperty("Data")[0].GetProperty("Valor").GetDouble());
        var source = response.GetProperty("source");
        Assert.Equal("https://www.ine.es/jaxiT3/Tabla.htm?t=4247", source.GetProperty("tableUrl").GetString());
        Assert.Equal("Tasas de paro por sexo y comunidad autónoma", source.GetProperty("tableName").GetString());
        Assert.Equal("últimos 4 periodos", source.GetProperty("period").GetString());
        Assert.Equal(filters, source.GetProperty("filters").EnumerateArray().Select(filter => filter.GetString()));
        Assert.Contains("DATOS_TABLA/4247?tv=18:452&tv=115:9009&nult=4&tip=A", _ine.Requests);
    }

    [Fact]
    public async Task Operations_match_by_exact_code_before_text_and_descriptions_are_decoded()
    {
        var operations = Body(await Tools().SelectOperation(["precios", "epa"])).GetProperty("data").GetProperty("operations");
        Assert.Equal(["EPA", "IPC"], operations.EnumerateArray().Select(operation => operation.GetProperty("code").GetString()));
        Assert.Equal("Evolución de los precios", operations[1].GetProperty("description").GetString());
    }

    [Fact]
    public async Task A_failed_item_does_not_hide_the_valid_ones()
    {
        var results = Body(await Tools().SelectTables(["EPA", "NOPE", "../GRUPOS_TABLA/1", "999"])).GetProperty("data").GetProperty("results");
        Assert.Equal(2, results[0].GetProperty("result").GetProperty("total").GetInt32());
        AssertError(results[1].GetProperty("error"), IneErrorCodes.OperationNotFound);
        AssertError(results[2].GetProperty("error"), IneErrorCodes.OperationNotFound);
        AssertError(results[3].GetProperty("error"), IneErrorCodes.NoData);
    }

    [Fact]
    public async Task A_batch_that_fails_entirely_is_an_error()
    {
        var results = Body(await Tools().SelectTableGroups(["12345", "abc"]), isError: true).GetProperty("data").GetProperty("results");
        AssertError(results[0].GetProperty("error"), IneErrorCodes.TableNotFound);
        Assert.Equal("12345", results[0].GetProperty("error").GetProperty("identifier").GetString());
        AssertError(results[1].GetProperty("error"), IneErrorCodes.InvalidArgument);
    }

    [Fact]
    public async Task An_unknown_group_lists_the_valid_ones()
    {
        var error = Body(await Tools().SelectValues("4247", ["5"]), isError: true).GetProperty("data").GetProperty("results")[0].GetProperty("error");
        AssertError(error, IneErrorCodes.GroupNotFound);
        Assert.Contains("70 (Sexo)", error.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("70:452")] // ID de grupo en lugar de variable: el error más fácil de cometer.
    [InlineData("18:1")]
    [InlineData("99:")]
    public async Task A_filter_rejected_with_http_500_is_explained(string filter)
    {
        var error = Body(await Tools().SelectTableData("4247", ["115:9009", filter]), isError: true).GetProperty("error");
        AssertError(error, IneErrorCodes.InvalidFilter);
        Assert.Equal(filter, error.GetProperty("identifier").GetString());
    }

    [Fact]
    public async Task A_500_with_valid_filters_is_an_ine_failure_and_is_not_retried()
    {
        _ine.Respond("DATOS_TABLA", 500);
        AssertError(Body(await Tools().SelectTableData("4247", ["18:452"]), isError: true).GetProperty("error"), IneErrorCodes.UpstreamError, retryable: true);
        Assert.Equal(1, _ine.Count("DATOS_TABLA"));
    }

    [Fact]
    public async Task Data_of_an_unknown_table_is_reported_as_such() =>
        AssertError(Body(await Tools().SelectTableData("12345"), isError: true).GetProperty("error"), IneErrorCodes.TableNotFound);

    [Theory]
    [InlineData("bad", null, null, null, IneErrorCodes.InvalidFilter)]
    [InlineData("3:4&nult=1", null, null, null, IneErrorCodes.InvalidFilter)]
    [InlineData("3:4", 0, null, null, IneErrorCodes.InvalidArgument)]
    [InlineData("3:4", 4, "2024-01-01", null, IneErrorCodes.InvalidArgument)]
    [InlineData("3:4", null, "01/01/2024", null, IneErrorCodes.InvalidArgument)]
    [InlineData("3:4", null, "2025-01-01", "2024-01-01", IneErrorCodes.InvalidArgument)]
    [InlineData("3:4", null, null, "2024-01-01", IneErrorCodes.InvalidArgument)]
    public async Task Invalid_data_arguments_never_reach_ine(string tv, int? lastPeriods, string? from, string? to, string code)
    {
        AssertError(Body(await Tools().SelectTableData("4247", [tv], lastPeriods, from, to), isError: true).GetProperty("error"), code);
        Assert.Empty(_ine.Requests);
    }

    [Theory]
    [InlineData(null, null, null, "nult=1", "último periodo (valor por defecto)")]
    [InlineData(null, "2024-01-01", "2024-12-31", "date=20240101:20241231", "de 2024-01-01 a 2024-12-31")]
    [InlineData(null, "2024-01-01", null, "date=20240101:", "desde 2024-01-01")]
    public async Task The_source_states_the_period_sent_to_ine(int? lastPeriods, string? from, string? to, string query, string text)
    {
        var source = Body(await Tools().SelectTableData("4247", ["18:452&115:9009"], lastPeriods, from, to)).GetProperty("source");
        Assert.Equal(text, source.GetProperty("period").GetString());
        Assert.Contains($"DATOS_TABLA/4247?tv=18:452&tv=115:9009&{query}&tip=A", _ine.Requests);
    }

    [Fact]
    public async Task Tables_tell_their_periodicity_and_whether_they_are_current()
    {
        var tables = Body(await Tools().SelectTables(["EPA"])).GetProperty("data").GetProperty("results")[0]
            .GetProperty("result").GetProperty("tables");
        Assert.Equal("Trimestral", tables[0].GetProperty("periodicity").GetString());
        Assert.Equal("2002", tables[0].GetProperty("startYear").GetString());
        Assert.Equal("2026-10-27", tables[0].GetProperty("lastUpdated").GetString());
        Assert.False(tables[0].TryGetProperty("endDate", out _));
        Assert.Equal("2024-01-01", tables[1].GetProperty("endDate").GetString());
        Assert.False(tables[1].TryGetProperty("lastUpdated", out _));
    }

    [Fact]
    public async Task Series_without_data_are_left_out_with_a_warning()
    {
        _ine.Respond("DATOS_TABLA", 200, """[{"COD":"A","Data":[]},{"COD":"B","Data":[{"Valor":1}]}]""");
        var response = Body(await Tools().SelectTableData("4247"));
        Assert.Equal("B", Assert.Single(response.GetProperty("data").GetProperty("series").EnumerateArray()).GetProperty("COD").GetString());
        Assert.Contains("1 series", Assert.Single(response.GetProperty("warnings").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task Empty_series_are_no_data()
    {
        _ine.Respond("DATOS_TABLA", 200, """[{"COD":"EPA1","Data":[]}]""");
        AssertError(Body(await Tools().SelectTableData("4247"), isError: true).GetProperty("error"), IneErrorCodes.NoData);
    }

    [Fact]
    public async Task Oversized_data_is_refused_whether_ine_or_the_server_sets_the_limit()
    {
        var tools = Tools(("MaxDataCharacters", "1000"));
        _ine.Respond("DATOS_TABLA", 200, """{"status":"No puede mostrarse por restricciones de volumen"}""");
        AssertError(Body(await tools.SelectTableData("4247"), isError: true).GetProperty("error"), IneErrorCodes.TooLarge);

        _ine.Respond("DATOS_TABLA", 200, $$"""[{"Nombre":"Serie {{new string('x', 1000)}}","Data":[{"Valor":1}]}]""");
        AssertError(Body(await tools.SelectTableData("4247"), isError: true).GetProperty("error"), IneErrorCodes.TooLarge);
    }

    [Theory]
    [InlineData(503)]
    [InlineData(429)]
    public async Task Transient_failures_are_retried(int status)
    {
        _ine.Respond("GRUPOS_TABLA", status);
        Body(await Tools().SelectTableGroups(["4247"]));
        Assert.Equal(2, _ine.Count("GRUPOS_TABLA"));
    }

    [Theory]
    [InlineData(429, IneErrorCodes.RateLimited)]
    [InlineData(503, IneErrorCodes.Unavailable)]
    public async Task Persistent_failures_are_retryable_errors(int status, string code)
    {
        _ine.Respond("OPERACIONES_DISPONIBLES", status);
        AssertError(Body(await Tools(("MaxRetries", "0")).SelectOperation(), isError: true).GetProperty("error"), code, retryable: true);
    }

    [Fact]
    public async Task A_slow_ine_is_a_retryable_timeout()
    {
        _ine.Delay = TimeSpan.FromSeconds(5);
        AssertError(Body(await Tools(("MaxRetries", "0"), ("AttemptTimeoutSeconds", "1")).SelectOperation(), isError: true).GetProperty("error"),
            IneErrorCodes.Timeout, retryable: true);
    }

    [Fact]
    public async Task A_response_that_is_not_json_is_a_retryable_error()
    {
        _ine.Respond("OPERACIONES_DISPONIBLES", 200, "<html>");
        AssertError(Body(await Tools().SelectOperation(), isError: true).GetProperty("error"), IneErrorCodes.InvalidResponse, retryable: true);
    }

    [Fact]
    public async Task Metadata_is_cached_and_data_is_not()
    {
        var tools = Tools();
        for (var i = 0; i < 2; i++)
        {
            await tools.SelectTableGroups(["4247"]);
            await tools.SelectTableData("4247");
        }
        Assert.Equal(1, _ine.Count("GRUPOS_TABLA"));
        Assert.Equal(2, _ine.Count("DATOS_TABLA"));
    }

    [Fact]
    public async Task Batches_respect_the_concurrency_limit()
    {
        _ine.Delay = TimeSpan.FromMilliseconds(50);
        await Tools(("MaxConcurrency", "2")).SelectTableGroups([.. Enumerable.Range(1, 8).Select(id => $"{id}")]);
        Assert.Equal(8, _ine.Count("GRUPOS_TABLA"));
        Assert.Equal(2, _ine.MaxSimultaneous);
    }

    [Fact]
    public async Task Catalogues_longer_than_a_page_are_read_whole()
    {
        string Page(int start, int count) =>
            JsonSerializer.Serialize(Enumerable.Range(start, count).Select(id => new { Id = id, Nombre = $"Tabla {id}" }));
        _ine.Respond("TABLAS_OPERACION", 200, Page(1, 500));
        _ine.Respond("TABLAS_OPERACION", 200, Page(501, 20));
        var result = Body(await Tools().SelectTables(["25"])).GetProperty("data").GetProperty("results")[0].GetProperty("result");
        Assert.Equal(520, result.GetProperty("total").GetInt32());
        Assert.Equal(100, result.GetProperty("tables").GetArrayLength());
        Assert.Contains("100 de 520", result.GetProperty("warnings")[0].GetString());
    }
}
