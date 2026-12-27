using System.Text;
using System.Text.Json;
using API.Commands;
using API.Data;
using API.Models;
using API.Services.Export;
using HVO.Domain;
using ICSharpCode.SharpZipLib.Zip;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Minio;
using Minio.DataModel.Args;
using OpenSearch.Client;

namespace API.Commands.Handlers;

// Imports an export archive (from MinIO or from the request).
// 1. Opens the ZIP with its password (AES-256).
// 2. Reads "Metadaten/": saves users, groups and roles in the database and protocols and templates in OpenSearch.
// 3. Reads "Protokolle/" and "Vorlagen/": saves the PDFs and templates in MinIO.
// The file names only contain the first 8 characters of the id, step 2 collects the full ids for step 3.
// gruppen_entitaeten.json and gruppenrollen.json are not imported because of their foreign keys.
public sealed class ImportSystemDataCommandHandler
    : IRequestHandler<ImportSystemDataCommand, ImportResultDto>
{
    private readonly ApplicationDbContext _dbContext;
    private readonly IExportStorageService _storageService;
    private readonly IMinioClient _minioClient;
    private readonly IOpenSearchClient _osClient;
    private readonly ILogger<ImportSystemDataCommandHandler> _logger;
    private readonly IConfiguration _configuration;

    private static readonly JsonSerializerOptions JsonOpts =
        new(JsonSerializerDefaults.Web);

    public ImportSystemDataCommandHandler(
        ApplicationDbContext dbContext,
        IExportStorageService storageService,
        IMinioClient minioClient,
        IOpenSearchClient osClient,
        ILogger<ImportSystemDataCommandHandler> logger,
        IConfiguration configuration)
    {
        _dbContext = dbContext;
        _storageService = storageService;
        _minioClient = minioClient;
        _osClient = osClient;
        _logger = logger;
        _configuration = configuration;
    }

    public async Task<ImportResultDto> Handle(ImportSystemDataCommand request, CancellationToken ct)
    {
        _logger.LogInformation("Starting system import (source={Source})",
            request.ExportObjectName ?? "<inline file>");

        byte[] archiveBytes;
        if (request.FileBytes != null)
        {
            archiveBytes = request.FileBytes;
        }
        else if (!string.IsNullOrEmpty(request.ExportObjectName))
        {
            var tags = await _storageService.GetObjectTagsAsync(request.ExportObjectName, ct)
                .ConfigureAwait(false);
            var status = tags.GetValueOrDefault(MinioExportStorageService.TagStatus, string.Empty);
            if (!string.Equals(status, MinioExportStorageService.StatusCompleted, StringComparison.Ordinal))
            {
                return Fail($"Export '{request.ExportObjectName}' is not in 'completed' state (current: '{status}').");
            }

            var stream = await _storageService.GetObjectStreamAsync(request.ExportObjectName, ct)
                .ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms, ct).ConfigureAwait(false);
                archiveBytes = ms.ToArray();
            }
        }
        else
        {
            return Fail("Neither 'exportObjectName' nor 'fileBase64' was provided.");
        }

        using var archiveMs = new MemoryStream(archiveBytes);
        ZipFile zipFile;
        try
        {
            zipFile = new ZipFile(archiveMs) { IsStreamOwner = false };
            zipFile.Password = request.Password;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open ZIP archive");
            return Fail("Failed to open ZIP archive. The file may be corrupted.");
        }

        using (zipFile)
        {
            return await ProcessArchiveAsync(zipFile, request.Password, ct).ConfigureAwait(false);
        }
    }

    private async Task<ImportResultDto> ProcessArchiveAsync(
        ZipFile zip, string password, CancellationToken ct)
    {
        var counts = new MutableCounts();

        // Maps the first 8 characters of an id to the full id.
        var protocolId8Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var templateId8Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        await using var tx = await _dbContext.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (ZipEntry entry in zip)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.IsDirectory) continue;

                var name = entry.Name.Replace('\\', '/');

                if (!name.StartsWith("Metadaten/", StringComparison.OrdinalIgnoreCase))
                    continue;

                var fileName = System.IO.Path.GetFileName(name).ToLowerInvariant();

                await using var entryStream = OpenEntry(zip, entry);
                await using var buffered = new MemoryStream();
                await entryStream.CopyToAsync(buffered, ct).ConfigureAwait(false);
                buffered.Position = 0;

                switch (fileName)
                {
                    case "benutzer.json":
                        await ImportUsersAsync(buffered, counts, ct).ConfigureAwait(false);
                        break;
                    case "gruppen.json":
                        await ImportGroupsAsync(buffered, counts, ct).ConfigureAwait(false);
                        break;
                    case "anwendungsrollen.json":
                        await ImportApplicationRolesAsync(buffered, counts, ct).ConfigureAwait(false);
                        break;
                    case "protokolle.ndjson":
                        // The typed client writes the same field names as before ("state" instead of "State").
                        await ImportOpenSearchNdjsonAsync<ProtocolOwner>(
                            buffered, "protocols", protocolId8Map,
                            counts, c => c.ProtocolsReindexed++, ct).ConfigureAwait(false);
                        break;
                    case "vorlagen.ndjson":
                        await ImportOpenSearchNdjsonAsync<TemplateOwner>(
                            buffered, "templates", templateId8Map,
                            counts, c => c.TemplatesReindexed++, ct).ConfigureAwait(false);
                        break;
                    default:
                        _logger.LogDebug("Skipped Metadaten entry '{Name}' (not imported)", name);
                        break;
                }
            }

            await _dbContext.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SQL import phase failed — rolling back");
            await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return Fail($"SQL/OpenSearch import failed: {ex.Message}", counts);
        }

        foreach (ZipEntry entry in zip)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.IsDirectory) continue;

            var name = entry.Name.Replace('\\', '/');

            if (name.StartsWith("Protokolle/", StringComparison.OrdinalIgnoreCase))
            {
                await RestoreMinioObjectAsync(zip, entry, name, "Protokolle",
                    protocolId8Map,
                    fullId => $"signed-protocols/{fullId}.pdf",
                    counts, ct).ConfigureAwait(false);
            }
            else if (name.StartsWith("Vorlagen/", StringComparison.OrdinalIgnoreCase))
            {
                await RestoreMinioObjectAsync(zip, entry, name, "Vorlagen",
                    templateId8Map,
                    fullId => fullId, // Templates are stored without a prefix or an extension.
                    counts, ct).ConfigureAwait(false);
            }
        }

        _logger.LogInformation(
            "Import completed — users={U} groups={G} roles={R} protocols={P} templates={T} minio={M}",
            counts.UsersUpserted, counts.GroupsUpserted, counts.RolesUpserted,
            counts.ProtocolsReindexed, counts.TemplatesReindexed, counts.MinioObjectsWritten);

        return new ImportResultDto(true, null, counts.ToDto());
    }

    private async Task ImportUsersAsync(Stream stream, MutableCounts counts, CancellationToken ct)
    {
        var items = await JsonSerializer.DeserializeAsync<List<UserEntity>>(stream, JsonOpts, ct)
            .ConfigureAwait(false) ?? [];
        foreach (var item in items)
        {
            var existing = await _dbContext.UserEntities
                .FirstOrDefaultAsync(u => u.Id == item.Id, ct).ConfigureAwait(false);
            if (existing is null)
                _dbContext.UserEntities.Add(item);
            else
            {
                existing.Name = item.Name;
                existing.Email = item.Email;
                existing.FirstName = item.FirstName;
                existing.LastName = item.LastName;
                existing.HiorgGroupNames = item.HiorgGroupNames;
                existing.HiOrgPermissions = item.HiOrgPermissions;
            }
            counts.UsersUpserted++;
        }
    }

    private async Task ImportGroupsAsync(Stream stream, MutableCounts counts, CancellationToken ct)
    {
        var items = await JsonSerializer.DeserializeAsync<List<Group>>(stream, JsonOpts, ct)
            .ConfigureAwait(false) ?? [];
        foreach (var item in items)
        {
            var existing = await _dbContext.Groups.FindAsync([item.Id], ct).ConfigureAwait(false);
            if (existing is null)
                _dbContext.Groups.Add(item);
            else
            {
                existing.Name = item.Name;
                existing.IsArchived = item.IsArchived;
            }
            counts.GroupsUpserted++;
        }
    }

    private async Task ImportApplicationRolesAsync(Stream stream, MutableCounts counts, CancellationToken ct)
    {
        var items = await JsonSerializer.DeserializeAsync<List<ApplicationRole>>(stream, JsonOpts, ct)
            .ConfigureAwait(false) ?? [];
        foreach (var item in items)
        {
            var existing = await _dbContext.ApplicationRoles
                .Include(r => r.Permissions)
                .FirstOrDefaultAsync(r => r.Id == item.Id, ct).ConfigureAwait(false);
            if (existing is null)
                _dbContext.ApplicationRoles.Add(item);
            else
                existing.Name = item.Name;
            counts.RolesUpserted++;
        }
    }

    // Reads the documents of an export and saves them in OpenSearch again.
    // System.Text.Json reads them because the export used it, and the OpenSearch client writes them with the original
    // field names.
    private async Task ImportOpenSearchNdjsonAsync<T>(
        Stream stream,
        string index,
        Dictionary<string, string> id8Map,
        MutableCounts counts,
        Action<MutableCounts> incrementCount,
        CancellationToken ct) where T : class
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        while (line != null)
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    var id = root.TryGetProperty("_id", out var idEl) ? idEl.GetString() : null;
                    if (!string.IsNullOrEmpty(id))
                    {
                        if (id.Length >= 8)
                            id8Map[id[..8]] = id;

                        if (root.TryGetProperty("_source", out var src))
                        {
                            // Same serializer as in the export
                            var source = JsonSerializer.Deserialize<T>(src.GetRawText(), JsonOpts);
                            if (source is null)
                            {
                                _logger.LogWarning("Failed to deserialize _source for {Id} in '{Index}'", id, index);
                            }
                            else
                            {
                                // Writes the original field names ("state" instead of "State").
                                var resp = await _osClient
                                    .IndexAsync(source, i => i.Index(index).Id(id), ct)
                                    .ConfigureAwait(false);

                                if (resp.IsValid)
                                    incrementCount(counts);
                                else
                                    _logger.LogWarning("Failed to index {Id} into '{Index}': {Error}",
                                        id, index, resp.ServerError?.Error?.Type);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to parse/index NDJSON line in '{Index}'", index);
                }
            }
            line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task RestoreMinioObjectAsync(
        ZipFile zip,
        ZipEntry entry,
        string entryName,
        string category,
        Dictionary<string, string> id8Map,
        Func<string, string> objectKeyFromFullId,
        MutableCounts counts,
        CancellationToken ct)
    {
        // The short id is always behind the last underscore of the file name.
        var fileNameNoExt = System.IO.Path.GetFileNameWithoutExtension(entry.Name.Replace('\\', '/'));
        var lastUnderscore = fileNameNoExt.LastIndexOf('_');
        if (lastUnderscore < 0)
        {
            _logger.LogWarning("Cannot extract id8 from entry '{Name}' — skipped", entryName);
            return;
        }
        var id8 = fileNameNoExt[(lastUnderscore + 1)..];
        if (!id8Map.TryGetValue(id8, out var fullId))
        {
            _logger.LogWarning(
                "No fullId mapping found for id8='{Id8}' in {Category} — skipped", id8, category);
            return;
        }

        var objectKey = objectKeyFromFullId(fullId);
        var bucket = _configuration["TemplatesBucketName"] ?? "templates";

        try
        {
            using var ms = new MemoryStream();
            await using var entryStream = OpenEntry(zip, entry);
            await entryStream.CopyToAsync(ms, ct).ConfigureAwait(false);
            ms.Position = 0;

            var args = new PutObjectArgs()
                .WithBucket(bucket)
                .WithObject(objectKey)
                .WithStreamData(ms)
                .WithObjectSize(ms.Length)
                .WithContentType("application/pdf");

            await _minioClient.PutObjectAsync(args, ct).ConfigureAwait(false);
            counts.MinioObjectsWritten++;
            _logger.LogDebug("Restored MinIO object {Key} ({Bytes} bytes)", objectKey, ms.Length);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to restore MinIO object '{Key}' from entry '{Entry}'",
                objectKey, entryName);
        }
    }

    // SharpZipLib decrypts the entry with the password of the archive.
    private static Stream OpenEntry(ZipFile zip, ZipEntry entry)
        => zip.GetInputStream(entry);

    private static ImportResultDto Fail(string message, MutableCounts? counts = null)
        => new(false, message, counts?.ToDto() ?? new ImportCountsDto(0, 0, 0, 0, 0, 0));

    private sealed class MutableCounts
    {
        public int UsersUpserted;
        public int GroupsUpserted;
        public int RolesUpserted;
        public int ProtocolsReindexed;
        public int TemplatesReindexed;
        public int MinioObjectsWritten;

        public ImportCountsDto ToDto() => new(
            UsersUpserted, GroupsUpserted, RolesUpserted,
            ProtocolsReindexed, TemplatesReindexed, MinioObjectsWritten);
    }
}
