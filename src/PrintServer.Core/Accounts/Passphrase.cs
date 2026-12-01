using System.Security.Cryptography;

namespace PrintServer.Core.Accounts;

public static class Passphrase
{
    public const int Length = 24;

    public const int GroupSize = 4;

    public const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string Generate() => RandomNumberGenerator.GetString(Alphabet, Length);

    public static string Format(string passphrase)
    {
        ArgumentNullException.ThrowIfNull(passphrase);

        return string.Join('-', Enumerable.Range(0, (passphrase.Length + GroupSize - 1) / GroupSize)
            .Select(group => passphrase.Substring(group * GroupSize, Math.Min(GroupSize, passphrase.Length - (group * GroupSize)))));
    }

    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var words = input.Split([' ', '\t', ',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == Length && words.All(word => word.Length > 1))
        {
            var spelled = new char[Length];
            for (var index = 0; index < Length; index++)
            {
                if (!NatoAlphabet.TryRead(words[index], out spelled[index]))
                {
                    return null;
                }
            }

            return new string(spelled);
        }

        var characters = new string([.. input.Where(character => character is not (' ' or '-' or '\t' or '\r' or '\n'))]).ToUpperInvariant();
        return characters.Length == Length && characters.All(character => Alphabet.Contains(character, StringComparison.Ordinal))
            ? characters
            : null;
    }
}
