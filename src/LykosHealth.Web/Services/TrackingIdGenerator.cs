using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace LykosHealth.Web.Services;

/// <summary>
/// Generates public tracking IDs like "LH-7K3M9QX2": 8 Crockford base32 characters
/// (40 bits of CSPRNG entropy), so IDs are not guessable or sequential.
/// </summary>
public static partial class TrackingIdGenerator
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"; // no I, L, O, U
    public const string Prefix = "LH-";
    public const int Length = 8;

    public static string New()
    {
        Span<char> chars = stackalloc char[Length];
        for (var i = 0; i < Length; i++)
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return Prefix + new string(chars);
    }

    /// <summary>Normalizes user input (case, spaces, ambiguous characters). Returns null if not a valid ID.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var s = input.Trim().ToUpperInvariant().Replace(" ", "");
        if (!s.StartsWith(Prefix)) s = Prefix + s;
        var body = s[Prefix.Length..].Replace('O', '0').Replace('I', '1').Replace('L', '1');
        s = Prefix + body;
        return ValidFormat().IsMatch(s) ? s : null;
    }

    [GeneratedRegex("^LH-[0-9A-HJKMNP-TV-Z]{8}$")]
    private static partial Regex ValidFormat();
}
