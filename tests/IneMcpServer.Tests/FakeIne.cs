using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IneMcpServer.Tests;

/// <summary>
/// API del INE simulada, sobre HTTP real. Imita lo que complica la integración: responde 500 a
/// los filtros desconocidos y 200 con {"status"} a las consultas voluminosas.
/// </summary>
public sealed class FakeIne : IAsyncDisposable
{
    private readonly WebApplication _app;

    /// <summary>Rutas recibidas, con su query string.</summary>
    public ConcurrentQueue<string> Requests { get; } = new();

    /// <summary>Respuestas que sustituyen a las normales, en orden, para rutas que contienen la clave.</summary>
    public ConcurrentDictionary<string, ConcurrentQueue<(int Status, string Body)>> Overrides { get; } = new();

    public int MaxSimultaneous { get; private set; }
    public TimeSpan Delay { get; set; }
    private int _active;
    private readonly Lock _lock = new();

    public string BaseUrl { get; }

    private FakeIne(WebApplication app, string baseUrl) => (_app, BaseUrl) = (app, baseUrl);

    public static async Task<FakeIne> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        FakeIne? fake = null;
        app.Run(context => fake!.HandleAsync(context));
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return fake = new FakeIne(app, $"{address}/wstempus/js/ES");
    }

    public void Respond(string pathPart, int status, string body = "", int times = 1)
    {
        var queue = Overrides.GetOrAdd(pathPart, _ => new());
        for (var i = 0; i < times; i++)
            queue.Enqueue((status, body));
    }

    public int Count(string pathPart) => Requests.Count(request => request.Contains(pathPart));

    private async Task HandleAsync(HttpContext context)
    {
        lock (_lock)
            MaxSimultaneous = Math.Max(MaxSimultaneous, ++_active);
        try
        {
            if (Delay > TimeSpan.Zero)
                await Task.Delay(Delay, context.RequestAborted);
            var path = context.Request.Path.Value!["/wstempus/js/ES/".Length..];
            Requests.Enqueue(path + context.Request.QueryString);

            var (status, body) = Answer(path, context.Request.Query);
            foreach (var (part, queue) in Overrides)
                if (path.Contains(part) && queue.TryDequeue(out var replacement))
                    (status, body) = replacement;

            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json;charset=UTF-8";
            await context.Response.WriteAsync(body);
        }
        finally
        {
            lock (_lock)
                _active--;
        }
    }

    private static (int, string) Answer(string path, IQueryCollection query) => path switch
    {
        "OPERACIONES_DISPONIBLES" => (200, """
            [{"Id":25,"Cod_IOE":"30138","Nombre":"Índice de Precios de Consumo (IPC)","Codigo":"IPC","Descripcion":"Evoluci&oacute;n de los precios"},
             {"Id":293,"Cod_IOE":"30308","Nombre":"Encuesta de Población Activa (EPA)","Codigo":"EPA","Descripcion":"Empleo y paro por provincia"},
             {"Id":999,"Cod_IOE":"","Nombre":"Operación sin tablas","Codigo":"VACIA"}]
            """),
        "TABLAS_OPERACION/293" => (200, """
            [{"Id":4247,"Nombre":"Tasas de paro por sexo y comunidad autónoma","Codigo":"","FK_Periodicidad":3,"Anyo_Periodo_ini":"2002","FechaRef_fin":"null","Ultima_Modificacion":"Tue Oct 27 09:00:00 CET 2026"},{"Id":4248,"Nombre":"Activos por edad","Codigo":"","FK_Periodicidad":12,"FechaRef_fin":1704063600000,"Ultima_Modificacion":"sin fecha"}]
            """),
        "TABLAS_OPERACION/25" => (200, """[{"Id":50902,"Nombre":"Índices nacionales: general y de grupos ECOICOP"}]"""),
        "TABLAS_OPERACION/999" => (200, "[]"),
        "GRUPOS_TABLA/4247" => (200, """[{"Id":70,"Nombre":"Sexo"},{"Id":71,"Nombre":"Comunidades autónomas"}]"""),
        "VALORES_GRUPOSTABLA/4247/70" => (200, """[{"Id":451,"FK_Variable":18,"Nombre":"Ambos sexos","Codigo":""},{"Id":452,"FK_Variable":18,"Nombre":"Hombres","Codigo":"1"}]"""),
        "VALORES_GRUPOSTABLA/4247/71" => (200, """[{"Id":9009,"FK_Variable":115,"Nombre":"Murcia, Región de","Codigo":"14"}]"""),
        "DATOS_TABLA/4247" when query["tv"].All(filter => filter is "18:451" or "18:452" or "18:" or "115:9009") => (200, """
            [{"COD":"EPA1","Nombre":"Tasa de paro. Hombres. Murcia, Región de. ","T3_Unidad":"Porcentaje","Data":[{"Fecha":"2026-07-01T00:00:00.000+02:00","T3_Periodo":"T3","Anyo":2026,"Valor":11.25}]}]
            """),
        "DATOS_TABLA/4247" => (500, ""),
        _ when path.StartsWith("VALORES_GRUPOSTABLA/4247/") => (500, ""),
        _ => (404, ""),
    };

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}

internal static class Json
{
    public static JsonElement Parse(string text) => JsonSerializer.Deserialize<JsonElement>(text);
}
