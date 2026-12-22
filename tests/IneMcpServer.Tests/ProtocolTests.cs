using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IneMcpServer.Tests;

/// <summary>El ejecutable real, con el cliente MCP oficial, por los dos transportes.</summary>
public sealed class ProtocolTests : IAsyncLifetime
{
    private static readonly string ServerDll = typeof(IneTools).Assembly.Location;
    private static readonly string[] ToolNames =
    [
        "ine_select_multiple_table_data", "ine_select_multiple_table_groups", "ine_select_multiple_tables",
        "ine_select_multiple_values", "ine_select_operation",
    ];

    private FakeIne _ine = null!;
    private Process? _server;

    public async Task InitializeAsync() => _ine = await FakeIne.StartAsync();

    public async Task DisposeAsync()
    {
        if (_server is not null)
        {
            _server.Kill();
            await _server.WaitForExitAsync();
            _server.Dispose();
        }
        await _ine.DisposeAsync();
    }

    [Fact]
    public async Task Works_over_stdio()
    {
        await using var client = await McpClient.CreateAsync(new StdioClientTransport(new()
        {
            Command = "dotnet",
            Arguments = [ServerDll],
            EnvironmentVariables = new Dictionary<string, string?> { ["Ine__BaseUrl"] = _ine.BaseUrl },
        }));
        await AssertWorksAsync(client);
    }

    [Fact]
    public async Task Works_over_http_without_sessions()
    {
        var url = await StartHttpAsync();
        await using var client = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new Uri($"{url}/mcp") }));
        await AssertWorksAsync(client);
        Assert.Null(client.SessionId);
    }

    private static async Task AssertWorksAsync(McpClient client)
    {
        Assert.Equal("ine-mcp-dotnet", client.ServerInfo?.Name);
        Assert.Contains("ine_select_operation", client.ServerInstructions);

        var tools = await client.ListToolsAsync();
        Assert.Equal(ToolNames, tools.Select(tool => tool.Name).Order());
        Assert.All(tools, tool =>
        {
            var annotations = tool.ProtocolTool.Annotations!;
            Assert.True(annotations.ReadOnlyHint);
            Assert.True(annotations.OpenWorldHint);
            Assert.False(annotations.DestructiveHint);
            Assert.Equal(tool.Name != "ine_select_multiple_table_data", annotations.IdempotentHint);
        });

        // Un error de herramienta no debe terminar el proceso ni la conexión.
        var error = await client.CallToolAsync("ine_select_multiple_table_groups", new Dictionary<string, object?> { ["tableIds"] = new[] { "12345" } });
        Assert.True(error.IsError);
        Assert.Contains("INE_TABLE_NOT_FOUND", error.Content.OfType<TextContentBlock>().Single().Text);

        var data = await client.CallToolAsync("ine_select_multiple_table_data", new Dictionary<string, object?> { ["tableId"] = "4247" });
        Assert.NotEqual(true, data.IsError);
        Assert.Contains("Región de", data.Content.OfType<TextContentBlock>().Single().Text);
    }

    [Fact]
    public async Task Health_is_separate_and_foreign_origins_are_rejected()
    {
        var url = await StartHttpAsync();
        using var http = new HttpClient();
        Assert.Equal("ok", (await http.GetFromJsonAsync<Dictionary<string, string>>($"{url}/health"))!["status"]);

        async Task<HttpStatusCode> PostAsync(string origin)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{url}/mcp")
            {
                Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" }),
                Headers = { { "Origin", origin }, { "Accept", "application/json, text/event-stream" } },
            };
            return (await http.SendAsync(request)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.Forbidden, await PostAsync("https://evil.example"));
        Assert.Equal(HttpStatusCode.OK, await PostAsync("http://localhost:1234"));
        Assert.Equal(HttpStatusCode.OK, await PostAsync("https://chat.example.es"));
    }

    [Fact]
    public async Task Requests_that_are_not_json_are_client_errors()
    {
        var url = await StartHttpAsync();
        using var http = new HttpClient();
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await http.PostAsync($"{url}/mcp", null)).StatusCode);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/event-stream");
        var broken = new StringContent("{broken", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync($"{url}/mcp", broken)).StatusCode);
    }

    [Fact]
    public async Task Clients_over_the_rate_limit_get_429()
    {
        var url = await StartHttpAsync(("Ine__RequestsPerMinute", "1"));
        using var http = new HttpClient();
        await http.PostAsync($"{url}/mcp", null);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await http.PostAsync($"{url}/mcp", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"{url}/health")).StatusCode);
    }

    private async Task<string> StartHttpAsync(params (string Key, string Value)[] environment)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var start = new ProcessStartInfo("dotnet", [ServerDll, "--http"]) { RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}";
        start.Environment["Ine__BaseUrl"] = _ine.BaseUrl;
        start.Environment["Ine__AllowedOrigins__0"] = "https://chat.example.es";
        foreach (var (key, value) in environment)
            start.Environment[key] = value;
        _server = Process.Start(start)!;
        _server.OutputDataReceived += (_, _) => { };
        _server.ErrorDataReceived += (_, _) => { };
        _server.BeginOutputReadLine();
        _server.BeginErrorReadLine();

        using var http = new HttpClient();
        for (var attempt = 0; attempt < 100; attempt++)
        {
            try
            {
                await http.GetAsync($"http://127.0.0.1:{port}/health");
                return $"http://127.0.0.1:{port}";
            }
            catch (HttpRequestException)
            {
                await Task.Delay(100);
            }
        }
        throw new TimeoutException("El servidor no ha arrancado.");
    }
}
