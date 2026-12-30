using System.Security.Cryptography;
using System.Text;

namespace Locker.Core;

public static class Secrets
{
    const int Rounds = 600_000;
    const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no I, O, 0, 1

    public static string Hash(string secret)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return $"{Rounds}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(Derive(secret, salt, Rounds))}";
    }

    public static bool Verify(string? secret, string? stored)
    {
        if (string.IsNullOrEmpty(secret) || stored?.Split('.') is not [var r, var salt, var hash]) return false;
        try { return CryptographicOperations.FixedTimeEquals(Derive(secret, Convert.FromBase64String(salt), int.Parse(r)), Convert.FromBase64String(hash)); }
        catch (FormatException) { return false; }
    }

    public static string NewRecoveryCode() =>
        string.Join('-', Enumerable.Range(0, 5).Select(_ => RandomNumberGenerator.GetString(Alphabet, 4)));

    public static string CleanRecovery(string? code) =>
        new((code ?? "").ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());

    static byte[] Derive(string secret, byte[] salt, int rounds) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(secret), salt, rounds, HashAlgorithmName.SHA256, 32);
}

public static class Phrase
{
    static readonly string[] All = ["أختار أن أتوقف الآن", "I choose to stop now"];

    public static bool Matches(string? typed) => All.Any(p => Plain(p) == Plain(typed));

    /// <summary>Forgives hamza, diacritics, case, extra spaces and final punctuation.</summary>
    static string Plain(string? text)
    {
        var letters = (text ?? "").ToLowerInvariant().Replace('أ', 'ا').Replace('إ', 'ا').Replace('آ', 'ا')
            .Where(c => char.IsLetterOrDigit(c) || char.IsWhiteSpace(c));
        return string.Join(' ', new string(letters.ToArray()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
