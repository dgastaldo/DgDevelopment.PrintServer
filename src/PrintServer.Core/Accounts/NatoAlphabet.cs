namespace PrintServer.Core.Accounts;

public static class NatoAlphabet
{
    private static readonly Dictionary<char, string> Words = new()
    {
        ['A'] = "alfa",
        ['B'] = "bravo",
        ['C'] = "charlie",
        ['D'] = "delta",
        ['E'] = "echo",
        ['F'] = "foxtrot",
        ['G'] = "golf",
        ['H'] = "hotel",
        ['J'] = "juliett",
        ['K'] = "kilo",
        ['L'] = "lima",
        ['M'] = "mike",
        ['N'] = "november",
        ['P'] = "papa",
        ['Q'] = "quebec",
        ['R'] = "romeo",
        ['S'] = "sierra",
        ['T'] = "tango",
        ['U'] = "uniform",
        ['V'] = "victor",
        ['W'] = "whiskey",
        ['X'] = "xray",
        ['Y'] = "yankee",
        ['Z'] = "zulu",
        ['2'] = "two",
        ['3'] = "three",
        ['4'] = "four",
        ['5'] = "five",
        ['6'] = "six",
        ['7'] = "seven",
        ['8'] = "eight",
        ['9'] = "nine",
    };

    private static readonly Dictionary<string, char> Reverse = BuildReverse();

    public static string Spell(string characters)
    {
        ArgumentNullException.ThrowIfNull(characters);

        return string.Join(' ', characters.Select(character => Words.TryGetValue(char.ToUpperInvariant(character), out var word) ? word : throw new ArgumentException($"'{character}' has no word.", nameof(characters))));
    }

    public static bool TryRead(string word, out char character)
    {
        ArgumentNullException.ThrowIfNull(word);

        return Reverse.TryGetValue(word.Trim().ToLowerInvariant(), out character);
    }

    private static Dictionary<string, char> BuildReverse()
    {
        var reverse = Words.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);
        reverse["alpha"] = 'A';
        reverse["juliet"] = 'J';
        reverse["x-ray"] = 'X';
        reverse["whisky"] = 'W';
        return reverse;
    }
}
