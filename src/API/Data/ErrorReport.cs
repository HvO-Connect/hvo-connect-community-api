namespace API.Data;
// ErrorReportSource: 0 = app, 1 = login. ErrorReportEntryKind: 0 = 5xx, 1 = timeout, 2 = encryption, 3 = login.
public enum ErrorReportSource
{
    App = 0,
    Login = 1,
}

public enum ErrorReportEntryKind
{
    ServerError = 0,
    Timeout = 1,
    E2ee = 2,
    Auth = 3,
}

public class ErrorReport : ITrackable
{
    public const int MaxEntries = 100;

    public Guid Id { get; set; }
    public ErrorReportSource Source { get; set; }

    public Guid? UserId { get; set; }

    public string? PhoneNumber { get; set; }

    public string? Comment { get; set; }

    public string? AppVersion { get; set; }
    public string? BuildNumber { get; set; }
    public string? Platform { get; set; }
    public string? OsVersion { get; set; }
    public string? DeviceModel { get; set; }
    public string? Locale { get; set; }

    public string? BackendUrl { get; set; }

    public List<ErrorReportEntry> Entries { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public class ErrorReportEntry
{
    public Guid Id { get; set; }
    public Guid ErrorReportId { get; set; }
    public ErrorReport? ErrorReport { get; set; }

    // Time of the error on the device
    public DateTimeOffset OccurredAt { get; set; }

    public ErrorReportEntryKind Kind { get; set; }

    // The error happened before the login, also possible in reports of the app.
    public bool BeforeLogin { get; set; }

    public string? Method { get; set; }

    // Without query string and fragment
    public string Path { get; set; } = "";

    public int? StatusCode { get; set; }

    // Mainly for encryption and login errors
    public string? ErrorCode { get; set; }

    // Shortened message or type of the exception
    public string? Message { get; set; }

    // Id from the response, to find the error in the server log
    public string? TraceId { get; set; }
}
