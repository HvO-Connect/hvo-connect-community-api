using System.Text.RegularExpressions;

namespace API.Services.Sharing;

public sealed partial class ProtocolSharingOptions
{
    public const string SectionName = "ProtocolSharing";

    // Off by default
    public bool Enabled { get; set; }

    // Three characters that belong to this server at the share service, for example "K4T" in "K4T-7K2Q9X".
    public string InstanceId { get; set; } = string.Empty;

    // Address of the share service, used for the link in the app
    public string ShortLinkBaseUrl { get; set; } = string.Empty;

    // Addresses of the viewer that may load shares (CORS)
    public string[] ViewerOrigins { get; set; } = [];

    public int ValidityMinutes { get; set; } = 120;
    public int MaxDownloads { get; set; } = 2;
    public int MaxActiveSharesPerProtocol { get; set; } = 5;

    // Length of the code, 8 to 12 characters
    public int CodeLength { get; set; } = 10;

    public int ShortIdLength { get; set; } = 6;

    // The browser does the same calculation, so it must not be too slow for phones.
    public int Pbkdf2Iterations { get; set; } = 600_000;

    // Wrong codes until the share is locked for some time
    public int MaxFailedAttempts { get; set; } = 5;

    public int LockoutSeconds { get; set; } = 60;

    public int AuditRetentionDays { get; set; } = 90;

    public int CleanupIntervalSeconds { get; set; } = 120;

    // Requests per IP address
    public int PublicRequestsPerMinute { get; set; } = 30;

    // Folder in the bucket of the templates
    public string ObjectPrefix { get; set; } = "shares/";

    // Used to hash IP addresses in the log and for fake salts. If empty, it is random, which only works with one
    // server.
    public string? HmacSecret { get; set; }

    public int EffectiveCodeLength => Math.Clamp(CodeLength, 8, 12);

    public bool HasValidInstanceId => InstanceIdRegex().IsMatch(InstanceId);

    public bool IsUsable => Enabled && HasValidInstanceId && Uri.TryCreate(ShortLinkBaseUrl, UriKind.Absolute, out _);

    [GeneratedRegex("^[2-9A-HJ-NP-Z]{3}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex InstanceIdRegex();
}
