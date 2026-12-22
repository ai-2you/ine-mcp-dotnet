namespace IneMcpServer.Tests;

public class SearchTests
{
    private static readonly string[] Names =
    [
        "Índice de Precios de Consumo (IPC)", "Encuesta de Población Activa", "Cifras de Población",
        "Hogares por tamaño", "Tasa de paro por provincias",
    ];

    [Theory]
    [InlineData("poblacion", new[] { 1, 2 })]
    [InlineData("poblaciones", new[] { 1, 2 })]
    [InlineData("INDICES", new[] { 0 })]
    [InlineData("tasa de paro", new[] { 4 })]
    [InlineData("tamaño del hogar", new[] { 3 })]
    [InlineData("tama\u006e\u0303o", new[] { 3 })] // ñ escrita con carácter combinado.
    [InlineData("ipc", new[] { 0 })]
    [InlineData("ip", new int[0])]
    [InlineData("turismo", new int[0])]
    public void Finds_names_ignoring_accents_case_and_plurals(string query, int[] expected) =>
        Assert.Equal(expected.Select(index => Names[index]), IneSearch.Find(Names, [query], name => name));

    [Fact]
    public void Items_that_match_more_terms_come_first() =>
        Assert.Equal([Names[1], Names[2]], IneSearch.Find(Names, ["población", "encuesta"], name => name));

    [Fact]
    public void Without_queries_everything_is_returned() => Assert.Equal(Names, IneSearch.Find(Names, [], name => name));
}
