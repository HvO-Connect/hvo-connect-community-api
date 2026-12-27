using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using API.Data;

namespace API.Controllers.RequestTypes;

public class ErrorReportClientInfo
{
    [MaxLength(64)] public string? AppVersion { get; init; }
    [MaxLength(32)] public string? BuildNumber { get; init; }
    [MaxLength(32)] public string? Platform { get; init; }
    [MaxLength(128)] public string? OsVersion { get; init; }
    [MaxLength(128)] public string? DeviceModel { get; init; }
    [MaxLength(32)] public string? Locale { get; init; }
    [MaxLength(512)] public string? BackendUrl { get; init; }
}

// Error report of a logged-in user.
public class CreateErrorReportRequest : ErrorReportClientInfo
{
    [MaxLength(32)]
    [RegularExpression(@"^[0-9+()/\-\s]*$", ErrorMessage = "Invalid phone number")]
    public string? PhoneNumber { get; init; }

    [MaxLength(2000)] public string? Comment { get; init; }

    [Required, MinLength(1), MaxLength(ErrorReport.MaxEntries)]
    public List<ErrorReportEntryRequest> Entries { get; init; } = [];
}

// Error report from before the login. It is not encrypted, so it has no phone number, comment or user id.
public class CreateLoginErrorReportRequest : ErrorReportClientInfo
{
    [Required, MinLength(1), MaxLength(ErrorReport.MaxEntries)]
    public List<ErrorReportEntryRequest> Entries { get; init; } = [];
}

public class ErrorReportEntryRequest
{
    [Required] public DateTimeOffset? OccurredAt { get; init; }

    [Required, JsonConverter(typeof(JsonStringEnumConverter))]
    public ErrorReportEntryKind? Kind { get; init; }

    public bool BeforeLogin { get; init; }

    [MaxLength(16)] public string? Method { get; init; }

    // The server also removes the query string and the fragment.
    [Required, MaxLength(2048)] public string Path { get; init; } = "";

    [Range(100, 599)] public int? StatusCode { get; init; }

    [MaxLength(64)] public string? ErrorCode { get; init; }

    // The server shortens it to 1000 characters.
    [MaxLength(4000)] public string? Message { get; init; }

    [MaxLength(128)] public string? TraceId { get; init; }
}
