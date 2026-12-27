namespace API.IntegrationTests;

// Login server and test user for the integration tests. Values come from environment variables or from src/.env, see
// src/.env.example.
public static class TestAuthSettings
{
    private static readonly Dictionary<string, string> s_file = ReadEnvFile(AppContext.BaseDirectory);

    // Address of the realm, with a slash at the end.
    public static string Authority =>
        (Get("TEST_AUTH_AUTHORITY") ?? "http://localhost:8180/realms/my-realm").TrimEnd('/') + "/";

    public static string AdminUrl => Authority.Replace("/realms/", "/admin/realms/");
    public static string TokenUrl => Authority + "protocol/openid-connect/token";
    public static string ClientId => Get("TEST_AUTH_CLIENT_ID") ?? "web-client";

    // Tests without a login also work without the secret.
    public static string ClientSecretOrPlaceholder => Get("TEST_AUTH_CLIENT_SECRET") ?? "not-set";

    public static string ClientSecret => GetRequired("TEST_AUTH_CLIENT_SECRET");
    public static string Username => GetRequired("TEST_AUTH_USERNAME");
    public static string Password => GetRequired("TEST_AUTH_PASSWORD");

    private static string? Get(string name)
    {
        var value = Environment.GetEnvironmentVariable(name) ?? s_file.GetValueOrDefault(name);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static string GetRequired(string name) =>
        Get(name) ?? throw new InvalidOperationException(
            $"Set {name} in src/.env to run the tests with a logged-in user, see src/.env.example.");

    // Searches the folder and its parent folders for a .env file.
    internal static Dictionary<string, string> ReadEnvFile(string folder)
    {
        var values = new Dictionary<string, string>();
        var directory = new DirectoryInfo(folder);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, ".env")))
            directory = directory.Parent;
        if (directory is null) return values;

        foreach (var line in File.ReadAllLines(Path.Combine(directory.FullName, ".env")))
        {
            var separator = line.IndexOf('=');
            if (separator <= 0 || line.TrimStart().StartsWith('#')) continue;

            var value = line[(separator + 1)..].Trim();
            if (value.Length >= 2 && value[0] == value[^1] && value[0] is '\'' or '"')
                value = value[1..^1];
            values[line[..separator].Trim()] = value;
        }
        return values;
    }
}
