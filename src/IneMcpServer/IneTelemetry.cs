using System.Diagnostics.Metrics;

namespace IneMcpServer;

/// <summary>Métricas propias. Las etiquetas llevan el endpoint, nunca identificadores ni consultas.</summary>
public sealed class IneTelemetry
{
    public const string MeterName = "IneMcpServer";

    private readonly Counter<long> _cache;
    private readonly Counter<long> _errors;
    private readonly Histogram<double> _duration;

    public IneTelemetry(IMeterFactory factory)
    {
        var meter = factory.Create(MeterName);
        _cache = meter.CreateCounter<long>("ine.cache.requests", description: "Consultas a la caché, por resultado");
        _errors = meter.CreateCounter<long>("ine.api.errors", description: "Errores de la API del INE, por código");
        _duration = meter.CreateHistogram<double>("ine.api.duration", "s", "Duración de las peticiones al INE, con reintentos");
    }

    public void CacheRequest(string endpoint, bool hit) =>
        _cache.Add(1, new("endpoint", endpoint), new("result", hit ? "hit" : "miss"));

    public void Error(string endpoint, string code) =>
        _errors.Add(1, new("endpoint", endpoint), new("code", code));

    public void Duration(string endpoint, TimeSpan elapsed) =>
        _duration.Record(elapsed.TotalSeconds, new KeyValuePair<string, object?>("endpoint", endpoint));
}
