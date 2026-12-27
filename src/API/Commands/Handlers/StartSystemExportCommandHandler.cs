using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using API.Models;
using API.Services;
using API.Services.Export;
using HVO.Domain;
using ICSharpCode.SharpZipLib.Zip;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Minio;
using Minio.DataModel.Args;
using Minio.Exceptions;
using OpenSearch.Client;

namespace API.Commands.Handlers;

// Creates a system export.
// 1. Finds the data that belongs to the export.
// 2. Writes an AES-256 encrypted ZIP with the folders "Protokolle/{group}/", "Vorlagen/{group}/" and "Metadaten/".
// 3. Uploads the ZIP to MinIO.
// 4. Sends the password of the ZIP to the owner by e-mail.
public sealed class StartSystemExportCommandHandler
    : IRequestHandler<StartSystemExportCommand, ExportMetaDto>
{
    private readonly ApplicationDbContext _dbContext;
    private readonly IExportFilterService _filterService;
    private readonly IExportStorageService _storageService;
    private readonly IMinioClient _minioClient;
    private readonly IOpenSearchClient _osClient;
    private readonly NotificationService _notificationService;
    private readonly ILogger<StartSystemExportCommandHandler> _logger;
    private readonly IConfiguration _configuration;

    private static readonly JsonSerializerOptions JsonOpts =
        new(JsonSerializerDefaults.Web) { WriteIndented = false, ReferenceHandler = ReferenceHandler.IgnoreCycles };

    public StartSystemExportCommandHandler(
        ApplicationDbContext dbContext,
        IExportFilterService filterService,
        IExportStorageService storageService,
        IMinioClient minioClient,
        IOpenSearchClient osClient,
        NotificationService notificationService,
        ILogger<StartSystemExportCommandHandler> logger,
        IConfiguration configuration)
    {
        _dbContext = dbContext;
        _filterService = filterService;
        _storageService = storageService;
        _minioClient = minioClient;
        _osClient = osClient;
        _notificationService = notificationService;
        _logger = logger;
        _configuration = configuration;
    }

    public async Task<ExportMetaDto> Handle(StartSystemExportCommand request, CancellationToken ct)
    {
        var user = request.RequestingUser;
        var scope = request.Scope;
        var createdAt = DateTimeOffset.UtcNow;

        _logger.LogInformation(
            "Starting system export for user {UserId}, scope={Scope}, dateFrom={DateFrom}, dateTo={DateTo}",
            user.Id, scope, request.DateFrom, request.DateTo);

        var filter = await _filterService.GetFilteredDataAsync(
            user, scope, request.DateFrom, request.DateTo,
            request.IncludeProtocols, request.IncludeTemplates, ct)
            .ConfigureAwait(false);

        _logger.LogInformation(
            "Export scope resolved: {GroupCount} groups, {ProtocolCount} protocols, {TemplateCount} templates",
            filter.GroupIds.Count, filter.ProtocolIds.Count, filter.TemplateIds.Count);

        // 40 characters (160 bit)
        var passwordBytes = new byte[20];
        RandomNumberGenerator.Fill(passwordBytes);
        var password = Convert.ToHexString(passwordBytes);

        var objectName = $"export-{user.Id}-{createdAt:yyyyMMddHHmmss}-{Guid.NewGuid():N}.zip";
        var includedResources = BuildIncludedResources(request);
        var pendingTags = BuildTags(user.Id, createdAt, scope, request, includedResources,
            MinioExportStorageService.StatusPending);

        var tempPath = Path.GetTempFileName();
        try
        {
            await WriteArchiveAsync(tempPath, password, filter, request, ct).ConfigureAwait(false);

            var fileSize = new FileInfo(tempPath).Length;
            await using var fs = File.OpenRead(tempPath);
            await _storageService.PutObjectAsync(objectName, fs, fileSize, pendingTags, ct)
                .ConfigureAwait(false);

            var completedTags = BuildTags(user.Id, createdAt, scope, request, includedResources,
                MinioExportStorageService.StatusCompleted);
            await _storageService.SetObjectTagsAsync(objectName, completedTags, ct).ConfigureAwait(false);

            _logger.LogInformation(
                "Export {ObjectName} completed successfully ({Size} bytes)", objectName, fileSize);

            try
            {
                await _notificationService.NotifyExportReadyAsync(user, objectName, password, scope, ct)
                    .ConfigureAwait(false);
            }
            catch (Exception notifyEx)
            {
                _logger.LogWarning(notifyEx,
                    "Failed to send export notification for {ObjectName} — export was successful",
                    objectName);
            }

            return new ExportMetaDto(
                ObjectName: objectName,
                OwnerId: user.Id.ToString(),
                CreatedAt: createdAt,
                Scope: scope,
                DateFrom: request.DateFrom?.ToString("o"),
                DateTo: request.DateTo?.ToString("o"),
                IncludedResources: includedResources,
                Status: MinioExportStorageService.StatusCompleted,
                ObjectSize: fileSize
            );
        }
        catch
        {
            try
            {
                await _storageService.DeleteObjectAsync(objectName, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception cleanupEx)
            {
                _logger.LogWarning(cleanupEx, "Failed to clean up partial export object {ObjectName}", objectName);
            }
            throw;
        }
        finally
        {
            try { File.Delete(tempPath); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete temp file {TempPath}", tempPath);
            }
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    private async Task WriteArchiveAsync(
        string tempPath,
        string password,
        ExportFilterResult filter,
        StartSystemExportCommand request,
        CancellationToken ct)
    {
        var groupNameMap = await BuildGroupNameMapAsync(filter.GroupIds, ct).ConfigureAwait(false);

        await using var fileStream = new FileStream(
            tempPath, FileMode.Create, FileAccess.Write, FileShare.None,
            bufferSize: 64 * 1024, useAsync: true);

        // The encrypted ZIP stream does not support WriteAsync, so all writes are synchronous.
        var zipStream = new ZipOutputStream(fileStream) { IsStreamOwner = false };
        zipStream.Password = password;
        zipStream.SetLevel(6);
        ZipStrings.UseUnicode = true;

        try
        {
            await WriteSqlDataAsync(zipStream, filter, request, ct).ConfigureAwait(false);

            Dictionary<string, (string GroupFolder, string FileName)> protocolMeta = [];
            Dictionary<string, (string GroupFolder, string FileName)> templateMeta = [];

            if (request.IncludeProtocols && filter.ProtocolIds.Count > 0)
            {
                protocolMeta = await WriteOpenSearchAndBuildMetaAsync<ProtocolOwner>(
                    zipStream,
                    entryName: "Metadaten/protokolle.ndjson",
                    index: "protocols",
                    ids: filter.ProtocolIds,
                    getGroupIds: p => p.groupID,
                    getFileName: (p, id) =>
                    {
                        var date = p.ProtocolModel?.date.ToString("yyyy-MM-dd") ?? "unbekannt";
                        var name = SanitizeSegment(p.ProtocolModel?.templateName);
                        return name.Length > 0 ? $"{date}_{name}_{id[..8]}" : $"{date}_{id[..8]}";
                    },
                    groupNameMap: groupNameMap,
                    ct: ct).ConfigureAwait(false);
            }

            if (request.IncludeTemplates && filter.TemplateIds.Count > 0)
            {
                templateMeta = await WriteOpenSearchAndBuildMetaAsync<TemplateOwner>(
                    zipStream,
                    entryName: "Metadaten/vorlagen.ndjson",
                    index: "templates",
                    ids: filter.TemplateIds,
                    getGroupIds: t => t.groupID,
                    getFileName: (t, id) =>
                    {
                        var name = SanitizeSegment(t.templateModel?.Name);
                        return name.Length > 0 ? $"{name}_{id[..8]}" : id[..8];
                    },
                    groupNameMap: groupNameMap,
                    ct: ct).ConfigureAwait(false);
            }

            // Protocols are stored as signed-protocols/{id}.pdf, templates as {id}.
            if (request.IncludeProtocols && filter.ProtocolIds.Count > 0)
                await WriteMinioObjectsAsync(zipStream, "Protokolle", filter.ProtocolIds, protocolMeta,
                    id => $"signed-protocols/{id}.pdf", ct)
                    .ConfigureAwait(false);

            if (request.IncludeTemplates && filter.TemplateIds.Count > 0)
                await WriteMinioObjectsAsync(zipStream, "Vorlagen", filter.TemplateIds, templateMeta,
                    id => id, ct)
                    .ConfigureAwait(false);
        }
        finally
        {
            zipStream.Finish();
            zipStream.Dispose();
        }
    }

    private async Task WriteSqlDataAsync(
        ZipOutputStream zip,
        ExportFilterResult filter,
        StartSystemExportCommand request,
        CancellationToken ct)
    {
        var isGlobal = string.Equals(request.Scope, "all", StringComparison.OrdinalIgnoreCase);
        var groupIdSet = filter.GroupIds.ToHashSet();

        var userQuery = _dbContext.UserEntities
            .AsNoTracking()
            .Include(u => u.GroupRoles).ThenInclude(gr => gr.Group)
            .Include(u => u.AppRoles).ThenInclude(ar => ar.Permissions)
            .Include(u => u.MemberOfGroupEntities)
            .AsQueryable();

        if (!isGlobal)
        {
            if (filter.HiorgGroupNames.Count > 0)
            {
                var hiorgLower = filter.HiorgGroupNames.Select(n => n.ToLowerInvariant()).ToList();
                userQuery = userQuery.Where(u =>
                    u.HiorgGroupNames.Any(g => hiorgLower.Contains(g.ToLower())) ||
                    u.MemberOfGroupEntities.Any(ge => groupIdSet.Contains(ge.Id)) ||
                    u.GroupRoles.Any(gr => groupIdSet.Contains(gr.Group.Id)));
            }
            else
            {
                userQuery = userQuery.Where(u =>
                    u.MemberOfGroupEntities.Any(ge => groupIdSet.Contains(ge.Id)) ||
                    u.GroupRoles.Any(gr => groupIdSet.Contains(gr.Group.Id)));
            }
        }

        var users = await userQuery.AsSplitQuery().ToListAsync(ct).ConfigureAwait(false);
        WriteJsonEntry(zip, "Metadaten/benutzer.json", users);

        var groupQuery = _dbContext.Groups.AsNoTracking().AsQueryable();
        if (!isGlobal)
            groupQuery = groupQuery.Where(g => groupIdSet.Contains(g.Id));
        var groups = await groupQuery.ToListAsync(ct).ConfigureAwait(false);
        WriteJsonEntry(zip, "Metadaten/gruppen.json", groups);

        var groupEntityQuery = _dbContext.GroupEntities
            .AsNoTracking()
            .Include(ge => ge.GroupRoles).ThenInclude(gr => gr.Group)
            .AsQueryable();
        if (!isGlobal)
            groupEntityQuery = groupEntityQuery.Where(ge =>
                ge.GroupRoles.Any(gr => groupIdSet.Contains(gr.Group.Id)));
        var groupEntities = await groupEntityQuery.AsSplitQuery().ToListAsync(ct).ConfigureAwait(false);
        WriteJsonEntry(zip, "Metadaten/gruppen_entitaeten.json", groupEntities);

        var appRoles = await _dbContext.ApplicationRoles
            .AsNoTracking()
            .Include(r => r.Permissions)
            .ToListAsync(ct).ConfigureAwait(false);
        WriteJsonEntry(zip, "Metadaten/anwendungsrollen.json", appRoles);

        var groupRoles = await _dbContext.GroupRoles
            .AsNoTracking()
            .Include(gr => gr.Permissions)
            .Include(gr => gr.Group)
            .Where(gr => isGlobal || groupIdSet.Contains(gr.Group.Id))
            .ToListAsync(ct).ConfigureAwait(false);
        WriteJsonEntry(zip, "Metadaten/gruppenrollen.json", groupRoles);

        _logger.LogInformation(
            "Export SQL complete: {Users} users, {Groups} groups, {GroupEntities} groupEntities",
            users.Count, groups.Count, groupEntities.Count);
    }

    // Writes the OpenSearch documents into the ZIP and returns the folder and file name of each id for the PDFs.
    private async Task<Dictionary<string, (string GroupFolder, string FileName)>>
        WriteOpenSearchAndBuildMetaAsync<T>(
            ZipOutputStream zip,
            string entryName,
            string index,
            IReadOnlyList<string> ids,
            Func<T, IEnumerable<string>?> getGroupIds,
            Func<T, string, string> getFileName,
            Dictionary<string, string> groupNameMap,
            CancellationToken ct) where T : class
    {
        var metaMap = new Dictionary<string, (string GroupFolder, string FileName)>(ids.Count);

        var entry = new ZipEntry(entryName) { AESKeySize = 256, DateTime = LocalDateTimeParser.LocalNow() };
        zip.PutNextEntry(entry);

        // The writer must be closed before the ZIP entry, otherwise the last characters are lost.
        using (var writer = new StreamWriter(zip, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), bufferSize: 4096, leaveOpen: true))
        {
            const int batchSize = 100;
            for (var i = 0; i < ids.Count; i += batchSize)
            {
                ct.ThrowIfCancellationRequested();
                var batch = ids.Skip(i).Take(batchSize).ToList();

                var response = await _osClient.SearchAsync<T>(s => s
                    .Index(index)
                    .Size(batchSize)
                    .Query(q => q.Ids(id => id.Values(batch))), ct)
                    .ConfigureAwait(false);

                if (!response.IsValid)
                {
                    _logger.LogWarning("OpenSearch fetch failed for index '{Index}': {Error}",
                        index, response.ServerError?.Error?.Type);
                    continue;
                }

                foreach (var hit in response.Hits)
                {
                    if (hit.Id is null) continue;

                    var line = JsonSerializer.Serialize(new { _id = hit.Id, _source = hit.Source }, JsonOpts);
                    writer.WriteLine(line);

                    if (hit.Source is not null)
                    {
                        var groupIds = getGroupIds(hit.Source)?.ToList();
                        var firstGroupId = groupIds?.FirstOrDefault();
                        var groupName = firstGroupId is not null && groupNameMap.TryGetValue(firstGroupId, out var gn)
                            ? gn : "Sonstige";
                        var groupFolder = SanitizeSegment(groupName, fallback: "Sonstige");
                        var fileName = getFileName(hit.Source, hit.Id) + ".pdf";
                        metaMap[hit.Id] = (groupFolder, fileName);
                    }
                }
            }
        }

        zip.CloseEntry();

        _logger.LogDebug("Written {Count} documents from OpenSearch index '{Index}'", ids.Count, index);
        return metaMap;
    }

    private async Task WriteMinioObjectsAsync(
        ZipOutputStream zip,
        string category,
        IReadOnlyList<string> ids,
        Dictionary<string, (string GroupFolder, string FileName)> metaMap,
        Func<string, string> objectKeyResolver,
        CancellationToken ct)
    {
        var bucket = _configuration["TemplatesBucketName"] ?? "templates";
        var written = 0;

        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                byte[]? bytes = null;
                var objectKey = objectKeyResolver(id);
                var args = new GetObjectArgs()
                    .WithBucket(bucket)
                    .WithObject(objectKey)
                    .WithCallbackStream(stream =>
                    {
                        // Synchronous, because the client does not wait for an async callback.
                        using var ms = new MemoryStream();
                        stream.CopyTo(ms);
                        bytes = ms.ToArray();
                    });

                await _minioClient.GetObjectAsync(args, ct).ConfigureAwait(false);

                if (bytes is null) continue;

                var (groupFolder, fileName) = metaMap.TryGetValue(id, out var meta)
                    ? meta
                    : ("Sonstige", $"{id[..8]}.pdf");

                var entryName = $"{category}/{groupFolder}/{fileName}";
                var zipEntry = new ZipEntry(entryName) { AESKeySize = 256, DateTime = LocalDateTimeParser.LocalNow() };
                zip.PutNextEntry(zipEntry);
                zip.Write(bytes, 0, bytes.Length);
                zip.CloseEntry();
                written++;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (ObjectNotFoundException)
            {
                _logger.LogWarning(
                    "Skipped MinIO object {Category}/{ObjectKey} — object not found in bucket {Bucket}",
                    category, objectKeyResolver(id), bucket);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Skipped MinIO object {Category}/{ObjectKey} — inaccessible",
                    category, objectKeyResolver(id));
            }
        }

        _logger.LogDebug("Written {Written}/{Total} MinIO objects for {Category}", written, ids.Count, category);
    }

    private async Task<Dictionary<string, string>> BuildGroupNameMapAsync(
        IReadOnlyList<Guid> groupIds, CancellationToken ct)
    {
        if (groupIds.Count == 0) return [];
        var groups = await _dbContext.Groups
            .AsNoTracking()
            .Where(g => groupIds.Contains(g.Id))
            .Select(g => new { g.Id, g.Name })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return groups.ToDictionary(
            g => g.Id.ToString(),
            g => g.Name ?? g.Id.ToString(),
            StringComparer.OrdinalIgnoreCase);
    }

    private static void WriteJsonEntry<T>(ZipOutputStream zip, string entryName, IEnumerable<T> data)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(data, JsonOpts);
        var entry = new ZipEntry(entryName) { AESKeySize = 256, DateTime = LocalDateTimeParser.LocalNow() };
        zip.PutNextEntry(entry);
        zip.Write(json, 0, json.Length);
        zip.CloseEntry();
    }

    private static string BuildIncludedResources(StartSystemExportCommand request)
    {
        var parts = new List<string> { "users", "groups" };
        if (request.IncludeProtocols) parts.Add("protocols");
        if (request.IncludeTemplates) parts.Add("templates");
        return string.Join(" ", parts);
    }

    private static Dictionary<string, string> BuildTags(
        Guid ownerId,
        DateTimeOffset createdAt,
        string scope,
        StartSystemExportCommand request,
        string includedResources,
        string status)
    {
        var tags = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [MinioExportStorageService.TagOwnerId] = ownerId.ToString(),
            [MinioExportStorageService.TagCreatedAt] = createdAt.ToString("o"),
            [MinioExportStorageService.TagScope] = scope,
            [MinioExportStorageService.TagIncludedResources] = includedResources,
            [MinioExportStorageService.TagStatus] = status,
        };
        if (request.DateFrom.HasValue)
            tags[MinioExportStorageService.TagDateFrom] = request.DateFrom.Value.ToString("o");
        if (request.DateTo.HasValue)
            tags[MinioExportStorageService.TagDateTo] = request.DateTo.Value.ToString("o");
        return tags;
    }

    // Removes characters that are not allowed in a ZIP path.
    private static string SanitizeSegment(string? input, string fallback = "")
    {
        if (string.IsNullOrWhiteSpace(input)) return fallback;
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(input.Length);
        foreach (var c in input)
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        var result = sb.ToString().Trim();
        return result.Length == 0 ? fallback : result;
    }
}
