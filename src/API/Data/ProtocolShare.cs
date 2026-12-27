using System.ComponentModel.DataAnnotations;

namespace API.Data;

// A shared PDF of an approved protocol, limited by time and downloads.
// The code is never stored. The file is encrypted with a key from the code, and the server only keeps a hash to check
// it.
public class ProtocolShare
{
    public Guid Id { get; set; }

    // Short public id that the user can type
    [MaxLength(16)]
    public string ShortId { get; set; } = null!;

    public string ProtocolId { get; set; } = null!;

    public Guid CreatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }

    public int MaxDownloads { get; set; }

    // Prevents that parallel downloads exceed the limit.
    [ConcurrencyCheck]
    public int DownloadCount { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public byte[] Salt { get; set; } = null!;
    public int Pbkdf2Iterations { get; set; }

    // Hash of a value from the code, not of the code itself
    public byte[] VerifierHash { get; set; } = null!;

    public string ObjectKey { get; set; } = null!;

    public bool IsActive(DateTimeOffset now)
        => RevokedAt is null && ExpiresAt > now && DownloadCount < MaxDownloads;
}

public enum ShareAccessOutcome
{
    Created = 1,
    Revoked = 2,
    DownloadSucceeded = 3,
    CodeRejected = 4,
    Expired = 5,
    RevokedShare = 6,
    LimitReached = 7,
    RateLimited = 8,
    StorageError = 9,
}

// Log of share events. It contains no code and no content, and the IP only as a hash. It is deleted after
// AuditRetentionDays.
public class ShareAccessLog
{
    public long Id { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string ShortId { get; set; } = null!;
    public Guid? ShareId { get; set; }
    public Guid? ActorUserId { get; set; }
    public ShareAccessOutcome Outcome { get; set; }

    [MaxLength(64)]
    public string? IpHash { get; set; }

    [MaxLength(200)]
    public string? UserAgent { get; set; }
}
