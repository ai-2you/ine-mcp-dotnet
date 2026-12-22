using System.ComponentModel.DataAnnotations;

namespace IneMcpServer;

/// <summary>
/// Configuración del servidor. Se lee de la sección <c>Ine</c>; por ejemplo, la variable de
/// entorno <c>Ine__MaxConcurrency=3</c>.
/// </summary>
public sealed class IneOptions
{
    public const string SectionName = "Ine";

    /// <summary>
    /// Raíz de la API. La fija quien opera el servidor, nunca un parámetro de herramienta.
    /// </summary>
    [Required]
    public Uri BaseUrl { get; set; } = new("https://servicios.ine.es/wstempus/js/ES/");

    /// <summary>Tiempo máximo de cada intento.</summary>
    [Range(1, 300)]
    public int AttemptTimeoutSeconds { get; set; } = 40;

    /// <summary>Tiempo máximo de la petición, con todos sus reintentos.</summary>
    [Range(1, 600)]
    public int TotalTimeoutSeconds { get; set; } = 90;

    [Range(0, 5)]
    public int MaxRetries { get; set; } = 2;

    /// <summary>Peticiones simultáneas al INE en todo el proceso.</summary>
    [Range(1, 50)]
    public int MaxConcurrency { get; set; } = 5;

    /// <summary>Caché de los catálogos de operaciones y tablas.</summary>
    [Range(0, 10080)]
    public int CatalogCacheMinutes { get; set; } = 360;

    /// <summary>Caché de los grupos y valores de cada tabla.</summary>
    [Range(0, 10080)]
    public int MetadataCacheMinutes { get; set; } = 15;

    [Range(1, 4096)]
    public int CacheSizeMegabytes { get; set; } = 128;

    /// <summary>Tamaño máximo del JSON de datos que se devuelve al modelo.</summary>
    [Range(1_000, 5_000_000)]
    public int MaxDataCharacters { get; set; } = 100_000;

    /// <summary>Peticiones por minuto y dirección IP en el transporte HTTP.</summary>
    [Range(1, 100_000)]
    public int RequestsPerMinute { get; set; } = 120;

    /// <summary>
    /// Orígenes web admitidos además de los locales, por ejemplo <c>https://chat.ejemplo.es</c>.
    /// </summary>
    public string[] AllowedOrigins { get; set; } = [];
}
