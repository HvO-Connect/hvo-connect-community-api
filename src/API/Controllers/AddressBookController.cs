using API.Authorization;
using API.Controllers.ResponseTypes;
using API.Data;
using API.Services.AddressBook;
using Asp.Versioning;
using HVO.Domain.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/address-book")]
public class AddressBookController : ControllerBase
{
    private const string ExportFileName = "address-book.csv";

    private static readonly Lazy<string> EmptyVersion = new(() => ComputeVersion([]));

    private readonly ILogger<AddressBookController> _logger;
    private readonly ApplicationDbContext _dbContext;

    public AddressBookController(ILogger<AddressBookController> logger, ApplicationDbContext dbContext)
    {
        _logger = logger;
        _dbContext = dbContext;
    }

    [HttpGet, Route("version"), Authorize]
    public async Task<ActionResult<AddressBookVersionResponse>> GetVersion() =>
        Ok(new AddressBookVersionResponse(await CurrentVersionAsync()));

    [HttpGet, Route(""), Authorize]
    public async Task<ActionResult<AddressBookResponse>> GetAddressBook()
    {
        var entries = await _dbContext.AddressBookEntries.AsNoTracking()
            .OrderBy(e => e.Position)
            .Select(e => new AddressBookEntryResponse(e.Name, e.Category, e.Street, e.HouseNumber, e.ZipCode, e.City, e.Country))
            .ToListAsync(HttpContext.RequestAborted);

        return Ok(new AddressBookResponse(CatalogVersion.Compute(entries), entries));
    }

    [HttpGet, Route("export"), Authorize, PermissionRequirement(PermissionIdentifiers.ManageAddressBook)]
    public async Task<FileContentResult> Export()
    {
        var entries = await _dbContext.AddressBookEntries.AsNoTracking()
            .OrderBy(e => e.Position)
            .ToListAsync(HttpContext.RequestAborted);
        return File(AddressBookCsv.Write(entries), "text/csv; charset=utf-8", ExportFileName);
    }

    [HttpPost, Route("import"), Authorize, PermissionRequirement(PermissionIdentifiers.ManageAddressBook)]
    [RequestSizeLimit(AddressBookCsv.MaxFileBytes + 64 * 1024)] // Plus the overhead of the upload format
    [RequestFormLimits(MultipartBodyLengthLimit = AddressBookCsv.MaxFileBytes + 64 * 1024)]
    public async Task<ActionResult<AddressBookImportResponse>> Import(IFormFile? file)
    {
        if (file is null || file.Length == 0)
            return BadRequest(Rejected(new AddressBookImportError(null, null, AddressBookImportError.EmptyFile)));
        if (file.Length > AddressBookCsv.MaxFileBytes)
            return BadRequest(Rejected(new AddressBookImportError(null, null, AddressBookImportError.FileTooLarge, AddressBookCsv.MaxFileBytes)));

        byte[] content;
        await using (var stream = file.OpenReadStream())
        using (var buffer = new MemoryStream((int)file.Length))
        {
            await stream.CopyToAsync(buffer, HttpContext.RequestAborted);
            content = buffer.ToArray();
        }

        var result = AddressBookCsv.Parse(content);
        if (!result.IsValid)
            return BadRequest(new AddressBookImportErrorResponse(result.Errors));

        var version = ComputeVersion(result.Entries);
        var state = await _dbContext.AddressBookStates.FindAsync([AddressBookState.SingletonId], HttpContext.RequestAborted);

        // Same content again: change nothing, so that no device loads the book again.
        if (string.Equals(state?.Version ?? EmptyVersion.Value, version, StringComparison.Ordinal))
            return Ok(new AddressBookImportResponse(version, result.Entries.Count, Changed: false));

        var userResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        var userId = userResult.IsSuccessful ? userResult.Value.Id : (Guid?)null;

        // Replaces the whole book in one transaction.
        _dbContext.AddressBookEntries.RemoveRange(await _dbContext.AddressBookEntries.ToListAsync(HttpContext.RequestAborted));
        _dbContext.AddressBookEntries.AddRange(result.Entries);

        if (state is null)
            _dbContext.AddressBookStates.Add(new AddressBookState { Version = version, UpdatedByUserId = userId });
        else
        {
            state.Version = version;
            state.UpdatedByUserId = userId;
        }

        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        _logger.LogInformation("Address book replaced by {UserId}: {Count} entries, version {Version}", userId, result.Entries.Count, version);

        return Ok(new AddressBookImportResponse(version, result.Entries.Count, Changed: true));
    }

    private async Task<string> CurrentVersionAsync()
    {
        var version = await _dbContext.AddressBookStates.AsNoTracking()
            .Where(s => s.Id == AddressBookState.SingletonId)
            .Select(s => s.Version)
            .FirstOrDefaultAsync(HttpContext.RequestAborted);
        return version ?? EmptyVersion.Value;
    }

    private static string ComputeVersion(IEnumerable<AddressBookEntry> entries) =>
        CatalogVersion.Compute(entries.Select(ToResponse).ToList());

    private static AddressBookEntryResponse ToResponse(AddressBookEntry e) =>
        new(e.Name, e.Category, e.Street, e.HouseNumber, e.ZipCode, e.City, e.Country);

    private static AddressBookImportErrorResponse Rejected(AddressBookImportError error) => new([error]);
}
