using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Netrufy.Api.Services;

/// <summary>Same algorithms as the old edge functions, so tokens already in the database still match.</summary>
public static class Tokens
{
    public static string Sha256(string input) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)));

    public static string NewToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    public static string NewOtp() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    /// <summary>'0801 234 5678' | '+234 801…' | '234801…' -> '2348012345678'.</summary>
    public static string NormalizeNgPhone(string? input)
    {
        var digits = new string((input ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("234", StringComparison.Ordinal)) return digits;
        if (digits.StartsWith('0')) return "234" + digits[1..];
        return digits;
    }

    public static bool SafeEqual(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    public static string Clip(string? value, int max)
    {
        var trimmed = (value ?? "").Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }

    public static List<string> CleanList(IEnumerable<string?>? values, int maxItems = 20, int maxLength = 80) =>
        (values ?? []).Select(v => Clip(v, maxLength)).Where(v => v.Length > 0).Distinct().Take(maxItems).ToList();
}
