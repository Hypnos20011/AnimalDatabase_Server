using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AnimalDatabase.Api.Security;

internal static class SectionAccessCookie
{
    internal const int LifetimeDays = 30;
    internal const string GameSection = "game";
    internal const string ExtinctSection = "extinct";
    internal const string GameName = "animaldatabase.game-access";
    internal const string ExtinctName = "animaldatabase.extinct-access";
    internal const string GamePath = "/game";
    internal const string ExtinctPath = "/extinct";
    private const long LifetimeSeconds = LifetimeDays * 24L * 60 * 60;

    private const string Purpose = "AnimalDatabase.SectionAccessCookie.v1";

    internal static string CreateToken(string adminKey, string section, long expiresAtUnixSeconds)
    {
        var message = Encoding.UTF8.GetBytes(SectionMessage(section, expiresAtUnixSeconds));
        var signature = HMACSHA256.HashData(DeriveKey(adminKey), message);
        return expiresAtUnixSeconds.ToString(CultureInfo.InvariantCulture) + "." + Encode(signature);
    }

    internal static bool IsValid(string? adminKey, string section, string? token, long nowUnixSeconds)
    {
        if (string.IsNullOrWhiteSpace(adminKey) || string.IsNullOrEmpty(token) || token.Length > 128)
        {
            return false;
        }

        var separator = token.IndexOf('.');
        if (separator <= 0 || separator != token.LastIndexOf('.') || separator == token.Length - 1 ||
            !long.TryParse(token.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out var expiry) ||
            expiry <= nowUnixSeconds || expiry - nowUnixSeconds > LifetimeSeconds)
        {
            return false;
        }

        var providedSignature = Decode(token[(separator + 1)..]);
        if (providedSignature is null)
        {
            return false;
        }

        var message = Encoding.UTF8.GetBytes(SectionMessage(section, expiry));
        var expectedSignature = HMACSHA256.HashData(DeriveKey(adminKey), message);
        return CryptographicOperations.FixedTimeEquals(expectedSignature, providedSignature);
    }

    private static byte[] DeriveKey(string adminKey)
    {
        return HMACSHA256.HashData(Encoding.UTF8.GetBytes(adminKey), Encoding.UTF8.GetBytes(Purpose));
    }

    private static string SectionMessage(string section, long expiry)
    {
        return section + "\n" + expiry.ToString(CultureInfo.InvariantCulture);
    }

    private static string Encode(byte[] value)
    {
        return Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static byte[]? Decode(string value)
    {
        if (value.Length != 43 || value.Any(character =>
                !(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
        {
            return null;
        }

        try
        {
            return Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + "=");
        }
        catch (FormatException)
        {
            return null;
        }
    }
}