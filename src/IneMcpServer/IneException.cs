namespace IneMcpServer;

/// <summary>Códigos de error que forman parte del contrato público (docs/herramientas.md).</summary>
public static class IneErrorCodes
{
    public const string InvalidArgument = "INVALID_ARGUMENT";
    public const string OperationNotFound = "INE_OPERATION_NOT_FOUND";
    public const string TableNotFound = "INE_TABLE_NOT_FOUND";
    public const string GroupNotFound = "INE_GROUP_NOT_FOUND";
    public const string InvalidFilter = "INE_INVALID_FILTER";
    public const string NoData = "INE_NO_DATA";
    public const string TooLarge = "INE_RESPONSE_TOO_LARGE";
    public const string RateLimited = "INE_RATE_LIMITED";
    public const string Timeout = "INE_TIMEOUT";
    public const string Unavailable = "INE_UNAVAILABLE";
    public const string UpstreamError = "INE_UPSTREAM_ERROR";
    public const string InvalidResponse = "INE_INVALID_RESPONSE";
}

/// <summary>
/// Error previsto, con todo lo que el modelo necesita para corregir la llamada o explicarla.
/// </summary>
/// <param name="retryable">
/// <see langword="true"/> si ha fallado el INE y repetir la llamada puede funcionar;
/// <see langword="false"/> si hay que cambiar la petición.
/// </param>
public sealed class IneException(
    string code,
    string message,
    bool retryable = false,
    int? status = null,
    string? identifier = null,
    string? nextStep = null) : Exception(message)
{
    public string Code { get; } = code;
    public bool Retryable { get; } = retryable;
    public int? Status { get; } = status;
    public string? Identifier { get; } = identifier;
    public string? NextStep { get; } = nextStep;

    /// <summary>
    /// El INE responde 500 tanto a fallos propios como a identificadores que no reconoce,
    /// así que estos estados hay que contrastarlos con los metadatos de la tabla.
    /// </summary>
    public bool MayBeUnknownIdentifier => Status is 400 or 404 or 500;

    public static IneException Invalid(string message, string? identifier = null, string? nextStep = null) =>
        new(IneErrorCodes.InvalidArgument, message, identifier: identifier, nextStep: nextStep);
}
