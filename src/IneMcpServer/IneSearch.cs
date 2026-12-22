using System.Text;

namespace IneMcpServer;

/// <summary>
/// Búsqueda literal que no distingue tildes, mayúsculas ni plurales. No interpreta sinónimos:
/// de eso se encarga el modelo, que envía varios términos y elige leyendo los nombres.
/// </summary>
public static class IneSearch
{
    private static readonly HashSet<string> StopWords =
        ["de", "del", "la", "las", "el", "los", "en", "y", "o", "a", "por", "para", "con", "the", "of", "in", "and", "by"];

    /// <summary>
    /// Devuelve los elementos que cumplen algún término, primero los que cumplen más. Un término
    /// se cumple cuando aparecen todas sus palabras; en el nombre puntúa más que en la descripción.
    /// </summary>
    public static IReadOnlyList<T> Find<T>(
        IReadOnlyList<T> items, IReadOnlyList<string> queries, Func<T, string> name, Func<T, string?>? description = null)
    {
        if (queries.Count == 0)
            return items;

        var terms = queries.Select(query => Words(query).Where(word => !StopWords.Contains(word)).ToList())
            .Where(term => term.Count > 0).ToList();
        return items
            .Select(item =>
            {
                var nameWords = Words(name(item)).ToHashSet();
                var allWords = description is null ? nameWords : [.. nameWords, .. Words(description(item) ?? "")];
                return (item, score: terms.Sum(term => Matches(term, nameWords) ? 2 : Matches(term, allWords) ? 1 : 0));
            })
            .Where(result => result.score > 0)
            .OrderByDescending(result => result.score)
            .Select(result => result.item)
            .ToList();
    }

    private static bool Matches(List<string> term, HashSet<string> words) =>
        term.All(wanted => words.Contains(wanted) ||
                           (Stem(wanted) is { Length: > 3 } stem && words.Any(word => word.StartsWith(stem, StringComparison.Ordinal))));

    private static string Stem(string word) =>
        word.Length > 5 && word.EndsWith("es", StringComparison.Ordinal) ? word[..^2]
        : word.Length > 4 && word.EndsWith('s') ? word[..^1]
        : word;

    /// <summary>Palabras en minúsculas y sin tildes. No depende de ICU, ausente en modo invariante.</summary>
    internal static IEnumerable<string> Words(string text)
    {
        var word = new StringBuilder();
        foreach (var character in text)
        {
            if (character is >= '\u0300' and <= '\u036f')
                continue; // Tilde escrita como carácter combinado.
            var plain = Plain(char.ToLowerInvariant(character));
            if (char.IsLetterOrDigit(plain))
            {
                word.Append(plain);
            }
            else if (word.Length > 0)
            {
                yield return word.ToString();
                word.Clear();
            }
        }
        if (word.Length > 0)
            yield return word.ToString();
    }

    private static char Plain(char character) => character switch
    {
        'á' or 'à' or 'ä' or 'â' => 'a',
        'é' or 'è' or 'ë' or 'ê' => 'e',
        'í' or 'ì' or 'ï' or 'î' => 'i',
        'ó' or 'ò' or 'ö' or 'ô' => 'o',
        'ú' or 'ù' or 'ü' or 'û' => 'u',
        'ñ' => 'n',
        'ç' => 'c',
        _ => character,
    };
}
