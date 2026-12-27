namespace API;

// Allows personal data in the log. Off by default, on with LOG_SENSITIVE_DATA=true.
public static class SensitiveLogging
{
    public static bool Enabled { get; private set; }

    public static void Configure(string? value)
    {
        Enabled = bool.TryParse(value, out var enabled) && enabled;
    }
}
