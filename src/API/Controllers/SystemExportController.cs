using API.Authorization;
using API.Commands;
using API.Controllers.RequestTypes;
using API.Data;
using API.Filters;
using API.Models;
using API.Queries;
using API.Services.Export;
using Asp.Versioning;
using HVO.Domain.Data;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;

// Export and import of the own groups or, with the right system:export, of all data.
[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/system/exports"), Authorize]
[EncryptedRequest(Required = true)]
public class SystemExportController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly ApplicationDbContext _dbContext;
    private readonly IExportStorageService _storageService;
    private readonly ILogger<SystemExportController> _logger;

    public SystemExportController(
        IMediator mediator,
        ApplicationDbContext dbContext,
        IExportStorageService storageService,
        ILogger<SystemExportController> logger)
    {
        _mediator = mediator;
        _dbContext = dbContext;
        _storageService = storageService;
        _logger = logger;
    }

    // Starts an export. Needs the right system:export.
    [HttpPost]
    [PermissionRequirement(PermissionIdentifiers.SystemExport)]
    public async Task<Results<Ok<ExportMetaDto>, ForbidHttpResult, ProblemHttpResult>> StartExport(
        [FromBody] StartSystemExportRequest body)
    {
        var userResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!userResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = userResult.Value;

        var scope = body.Scope?.ToLowerInvariant() ?? "groups";
        if (scope != "groups" && scope != "all")
        {
            return TypedResults.Problem(
                "scope must be 'groups' or 'all'.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var cmd = new StartSystemExportCommand(
            RequestingUser: user,
            Scope: scope,
            DateFrom: body.DateFrom,
            DateTo: body.DateTo,
            IncludeProtocols: body.IncludeProtocols ?? true,
            IncludeTemplates: body.IncludeTemplates ?? true
        );

        try
        {
            var result = await _mediator.Send(cmd, HttpContext.RequestAborted);
            _logger.LogInformation("User {UserId} created export {ObjectName}", user.Id, result.ObjectName);
            return TypedResults.Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Export failed for user {UserId} at step unknown — {ExceptionType}: {Message}",
                user.Id, ex.GetType().Name, ex.Message);
            return TypedResults.Problem(
                $"Export failed ({ex.GetType().Name}). Check server logs for details.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    // With system:export all exports, otherwise only the own ones.
    [HttpGet]
    public async Task<Results<Ok<List<ExportMetaDto>>, ForbidHttpResult>> ListExports()
    {
        var userResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!userResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = userResult.Value;

        var hasAdminPermission = user.HasPermission<ApplicationPermission>(
            PermissionIdentifiers.SystemExport, Guid.Empty);

        var ownerFilter = hasAdminPermission ? null : user.Id.ToString();

        var exports = await _mediator.Send(
            new ListSystemExportsQuery(ownerFilter), HttpContext.RequestAborted);

        return TypedResults.Ok(exports);
    }

    // Downloads the encrypted file. Only for the owner or with system:export.
    [HttpGet("{id}/download"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> DownloadExport(string id)
    {
        var userResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!userResult.IsSuccessful)
            return Forbid();

        var user = userResult.Value;

        if (!await CanAccessExportAsync(id, user))
            return Forbid();

        try
        {
            var stream = await _storageService.GetObjectStreamAsync(id, HttpContext.RequestAborted);
            // The file stays encrypted, the user needs the password.
            return File(stream, "application/octet-stream", id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to download export {Id}", id);
            return NotFound($"Export '{id}' not found.");
        }
    }

    // Only for the owner or with system:export.
    [HttpDelete("{id}")]
    public async Task<Results<Ok, ForbidHttpResult, NotFound<string>>> DeleteExport(string id)
    {
        var userResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!userResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = userResult.Value;

        if (!await CanAccessExportAsync(id, user))
            return TypedResults.Forbid();

        var success = await _mediator.Send(new DeleteSystemExportCommand(id), HttpContext.RequestAborted);

        if (!success)
            return TypedResults.NotFound($"Export '{id}' could not be deleted or was not found.");

        return TypedResults.Ok();
    }

    // Imports an export. Needs the right system:export and the password of the ZIP.
    [HttpPost("/v{version:apiVersion}/system/import")]
    [PermissionRequirement(PermissionIdentifiers.SystemExport)]
    public async Task<Results<Ok<ImportResultDto>, ForbidHttpResult, ProblemHttpResult>> Import(
        [FromBody] ImportSystemDataRequest body)
    {
        var userResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!userResult.IsSuccessful)
            return TypedResults.Forbid();

        if (string.IsNullOrWhiteSpace(body.Password))
        {
            return TypedResults.Problem(
                "password is required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        byte[]? fileBytes = null;
        if (!string.IsNullOrEmpty(body.FileBase64))
        {
            try
            {
                fileBytes = Convert.FromBase64String(body.FileBase64);
            }
            catch
            {
                return TypedResults.Problem(
                    "fileBase64 is not a valid base64 string.",
                    statusCode: StatusCodes.Status400BadRequest);
            }
        }

        if (string.IsNullOrEmpty(body.ExportObjectName) && fileBytes is null)
        {
            return TypedResults.Problem(
                "Provide either 'exportObjectName' or 'fileBase64'.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var cmd = new ImportSystemDataCommand(
            Password: body.Password.Trim(),
            ExportObjectName: body.ExportObjectName,
            FileBytes: fileBytes
        );

        try
        {
            var result = await _mediator.Send(cmd, HttpContext.RequestAborted);
            return TypedResults.Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Import failed");
            return TypedResults.Problem(
                "Import failed. Check server logs for details.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    // True for the owner or with system:export.
    private async Task<bool> CanAccessExportAsync(string objectName, UserEntity user)
    {
        var hasAdminPermission = user.HasPermission<ApplicationPermission>(
            PermissionIdentifiers.SystemExport, Guid.Empty);

        if (hasAdminPermission) return true;

        var tags = await _storageService.GetObjectTagsAsync(objectName, HttpContext.RequestAborted);
        var ownerId = tags.GetValueOrDefault(MinioExportStorageService.TagOwnerId);
        return string.Equals(ownerId, user.Id.ToString(), StringComparison.Ordinal);
    }
}
