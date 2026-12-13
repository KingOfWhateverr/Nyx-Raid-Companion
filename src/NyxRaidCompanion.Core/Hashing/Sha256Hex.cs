using System;
using System.Security.Cryptography;
using System.Text;

namespace NyxRaidCompanion.Core.Hashing;

public static class Sha256Hex
{
    public static string Compute(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Compute(Encoding.UTF8.GetBytes(input));
    }

    public static string Compute(ReadOnlySpan<byte> bytes)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(bytes, hash);
        return Convert.ToHexStringLower(hash);
    }

    public static string ComputePrefix(ReadOnlySpan<byte> bytes, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);

        var hex = Compute(bytes);
        return hex.Length <= length ? hex : hex[..length];
    }
}
