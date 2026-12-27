using API.Controllers.RequestTypes;
using API.Data;
using API.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace API.Controllers;

public record ErrorReportCreatedResponse(Guid Id);

// Receives error reports that the user has approved in the app.
[ApiController]
[Route("v1/error-report")]
[Authorize]
public class ErrorReportController : ControllerBase
{
    public const string LoginRateLimitPolicy = "error-report-login";

    private const int MaxPathLength = 512;
    private const int MaxMessageLength = 1000;

    private readonly ApplicationDbContext _dbContext;
    private readonly ILogger<ErrorReportController> _logger;

    public ErrorReportController(ApplicationDbContext dbContext, ILogger<ErrorReportController> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    [HttpPost("app")]
    [EncryptedRequest(Required = true)]
    public async Task<ActionResult<ErrorReportCreatedResponse>> Create([FromBody] CreateErrorReportRequest request)
    {
        var userId = HttpContext.GetLoggedInUserId(_dbContext);

        var report = CreateReport(ErrorReportSource.App, request, request.Entries, forceBeforeLogin: false);
        report.UserId = userId == Guid.Empty ? null : userId;
        report.PhoneNumber = Normalize(request.PhoneNumber);
        report.Comment = Normalize(request.Comment);

        return await Save(report);
    }

    // For errors before the login. There is no encryption yet, so it only accepts reduced data and has its own rate
    // limit per IP.
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(LoginRateLimitPolicy)]
    [RequestSizeLimit(256 * 1024)]
    public async Task<ActionResult<ErrorReportCreatedResponse>> CreateLogin(
        [FromBody] CreateLoginErrorReportRequest request)
    {
        var report = CreateReport(ErrorReportSource.Login, request, request.Entries, forceBeforeLogin: true);
        return await Save(report);
    }

    private async Task<ActionResult<ErrorReportCreatedResponse>> Save(ErrorReport report)
    {
        await _dbContext.ErrorReports.AddAsync(report, HttpContext.RequestAborted);
        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);

        _logger.LogInformation("Error report {ReportId} received ({Source}, {EntryCount} entries)",
            report.Id, report.Source, report.Entries.Count);

        return Ok(new ErrorReportCreatedResponse(report.Id));
    }

    private static ErrorReport CreateReport(ErrorReportSource source, ErrorReportClientInfo info,
        IEnumerable<ErrorReportEntryRequest> entries, bool forceBeforeLogin)
    {
        return new ErrorReport
        {
            Source = source,
            AppVersion = Normalize(info.AppVersion),
            BuildNumber = Normalize(info.BuildNumber),
            Platform = Normalize(info.Platform),
            OsVersion = Normalize(info.OsVersion),
            DeviceModel = Normalize(info.DeviceModel),
            Locale = Normalize(info.Locale),
            BackendUrl = Normalize(StripQuery(info.BackendUrl)),
            Entries = entries.Select(e => new ErrorReportEntry
            {
                OccurredAt = e.OccurredAt!.Value,
                Kind = e.Kind!.Value,
                BeforeLogin = forceBeforeLogin || e.BeforeLogin,
                Method = Normalize(e.Method)?.ToUpperInvariant(),
                Path = Truncate(StripQuery(e.Path).Trim(), MaxPathLength),
                StatusCode = e.StatusCode,
                ErrorCode = Normalize(e.ErrorCode),
                Message = Normalize(Truncate(e.Message, MaxMessageLength)),
                TraceId = Normalize(e.TraceId),
            }).ToList(),
        };
    }

    // A query string can contain search terms, ids or login codes. The app already removes it, this is the second
    // check.
    private static string StripQuery(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var cut = value.IndexOfAny(['?', '#']);
        return cut < 0 ? value : value[..cut];
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Truncate(string? value, int maxLength) =>
        value is null ? "" : value.Length <= maxLength ? value : value[..maxLength];
}
