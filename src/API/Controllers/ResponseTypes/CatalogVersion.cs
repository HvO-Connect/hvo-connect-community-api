using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace API.Controllers.ResponseTypes;

// Hash of a catalog. It changes with the content.
public static class CatalogVersion
{
    public static string Compute(object content)
    {
        var json = JsonSerializer.Serialize(content);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
    }
}
