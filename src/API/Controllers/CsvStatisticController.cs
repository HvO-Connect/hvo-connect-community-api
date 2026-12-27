using API.Controllers.CsvExport.Models.Requests;
using API.Controllers.CsvExport.Service;
using API.Controllers.CsvExport.Models.Results;
using API.Data;
using API.Filters;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/statistic/csv")]
[Authorize]
[EncryptedRequest(Required = true)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CsvStatisticController : ControllerBase
{
    private readonly ILogger<CsvStatisticController> _logger;
    private readonly ApplicationDbContext _dbContext;
    private readonly CsvExportService _csvExportService;

    public CsvStatisticController(
        ILogger<CsvStatisticController> logger,
        ApplicationDbContext dbContext,
        CsvExportService csvExportService)
    {
        _logger = logger;
        _dbContext = dbContext;
        _csvExportService = csvExportService;
    }

    [HttpPost("basic")]
    public async Task<IActionResult> ExportBasicStatistic(
        [FromBody] BasicStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        return await ExecuteExportAsync(
            request,
            (user, token) =>
                _csvExportService.ExportBasicStatisticAsync(
                    user,
                    request,
                    token),
            cancellationToken);
    }

    [HttpPost("field-analysis")]
    public async Task<IActionResult> ExportFieldAnalysisStatistic(
        [FromBody] FieldAnalysisStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        return await ExecuteExportAsync(
            request,
            (user, token) =>
                _csvExportService.ExportFieldAnalysisStatisticAsync(
                    user,
                    request,
                    token),
            cancellationToken);
}

    [HttpPost("field-sum")]
    public async Task<IActionResult> ExportFieldSumStatistic(
        [FromBody] FieldSumStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        return await ExecuteExportAsync(
            request,
            (user, token) =>
                _csvExportService.ExportFieldSumStatisticAsync(
                    user,
                    request,
                    token),
            cancellationToken);
    }

    [HttpPost("duration")]
    public async Task<IActionResult> ExportDurationStatistic(
        [FromBody] DurationStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        return await ExecuteExportAsync(
            request,
            (user, token) =>
                _csvExportService.ExportDurationStatisticAsync(
                    user,
                    request,
                    token),
            cancellationToken);
    }

    [HttpPost("helper-hours")]
    public async Task<IActionResult> ExportHelperHoursStatistic(
        [FromBody] HelperHoursStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        return await ExecuteExportAsync(
            request,
            (user, token) =>
                _csvExportService.ExportHelperHoursStatisticAsync(
                    user,
                    request,
                    token),
            cancellationToken);
    }

    [HttpPost("vehicle-trip")]
    public async Task<IActionResult> ExportVehicleTripStatistic(
        [FromBody] VehicleTripStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        return await ExecuteExportAsync(
            request,
            (user, token) =>
                _csvExportService.ExportVehicleTripStatisticAsync(
                    user,
                    request,
                    token),
            cancellationToken);
    }

    [HttpPost("field-value")]
    public async Task<IActionResult> ExportFieldValueStatistic(
        [FromBody] FieldValueStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        return await ExecuteExportAsync(
            request,
            (user, token) =>
                _csvExportService.ExportFieldValueStatisticAsync(
                    user,
                    request,
                    token),
            cancellationToken);
    }

    [HttpPost("time-period-comparison")]
    public async Task<IActionResult> ExportTimePeriodComparisonStatistic(
        [FromBody] TimePeriodComparisonStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        return await ExecuteExportAsync(
            request,
            (user, token) =>
                _csvExportService.ExportTimePeriodComparisonStatisticAsync(
                    user,
                    request,
                    token),
            cancellationToken);
    }

    private async Task<IActionResult> ExecuteExportAsync<TRequest>(
        TRequest request,
        Func<UserEntity, CancellationToken, Task<CsvExportResult>> export,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest("Request body is required.");
        }

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);

        if (!loggedInUserResult.IsSuccessful)
        {
            return loggedInUserResult.Error switch
            {
                ApiContextExtensions.ErrorCodes.NotFound =>
                    NotFound("User not found"),

                ApiContextExtensions.ErrorCodes.Unauthorized =>
                    Unauthorized("User not authorized"),

                ApiContextExtensions.ErrorCodes.ClaimMissing or
                ApiContextExtensions.ErrorCodes.InvalidClaim =>
                    Problem(
                        "Incorrect IdP configuration.",
                        statusCode: StatusCodes.Status500InternalServerError),

                _ =>
                    Problem(
                        "Unknown authentication error.",
                        statusCode: StatusCodes.Status500InternalServerError)
            };
        }

        try
        {
            var result = await export(
                loggedInUserResult.Value,
                cancellationToken);

            return File(
                result.Content,
                result.ContentType,
                result.FileName);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            return new EmptyResult();
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ArgumentException exception)
        {
            return BadRequest(UserMessage(exception));
        }
        catch (InvalidOperationException exception)
        {
            return UnprocessableEntity(new
            {
                error = exception.Message
            });
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "CSV statistic export failed for {RequestType}",
                typeof(TRequest).Name);

            return Problem(
                "CSV export could not be created.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    // Removes the technical suffix " (Parameter 'x')", because the app shows this message.
    internal static string UserMessage(ArgumentException exception)
    {
        return exception.ParamName is null
            ? exception.Message
            : exception.Message.Replace($" (Parameter '{exception.ParamName}')", string.Empty, StringComparison.Ordinal);
    }
}