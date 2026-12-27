namespace API.Services.Encryption.Impl;

internal static class SignalKeyMaterialValidator
{
    internal static bool IsPlaceholder(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            || value.TrimStart().StartsWith("placeholder", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsLikelyPublicKeyBase64(string value)
    {
        return TryDecodeBase64(value, out var bytes)
               && bytes.Length is 33 or 64 or 65 or 88 or 91;
    }

    internal static bool IsLikelyPrivateKeyBase64(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        return TryDecodeBase64(value, out var bytes)
               && bytes.Length is 32 or 48 or 80 or 121;
    }

    internal static bool IsLikelySignatureBase64(string value)
    {
        return TryDecodeBase64(value, out var bytes)
               && bytes.Length is >= 64 and <= 80;
    }

    internal static bool TryDecodeBase64(string value, out byte[] bytes)
    {
        try
        {
            bytes = Convert.FromBase64String(value);
            return true;
        }
        catch
        {
            bytes = [];
            return false;
        }
    }
}

