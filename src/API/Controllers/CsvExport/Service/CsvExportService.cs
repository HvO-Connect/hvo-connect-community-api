using API.Controllers.CsvExport.Evaluator;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Requests;
using API.Controllers.CsvExport.Models.Results;
using API.Controllers.CsvExport.Resolver;
using API.Controllers.CsvExport.Writer;
using API.Data;
using API.Services.Branding;
using HVO.Domain;

namespace API.Controllers.CsvExport.Service;

public sealed class CsvExportService
{
    private readonly ProtocolResolver _protocolResolver;
    private readonly BasicStatisticEvaluator _basicStatisticEvaluator;
    private readonly BasicStatisticWriter _basicStatisticWriter;
    private readonly FieldAnalysisStatisticEvaluator _fieldAnalysisStatisticEvaluator;
    private readonly FieldAnalysisStatisticWriter _fieldAnalysisStatisticWriter;
    private readonly FieldSumStatisticEvaluator _fieldSumStatisticEvaluator;
    private readonly FieldSumStatisticWriter _fieldSumStatisticWriter;
    private readonly DurationStatisticEvaluator _durationStatisticEvaluator;
    private readonly DurationStatisticWriter _durationStatisticWriter;
    private readonly HelperHoursStatisticEvaluator _helperHoursStatisticEvaluator;
    private readonly HelperHoursStatisticWriter _helperHoursStatisticWriter;
    private readonly VehicleTripResolver _vehicleTripResolver;
    private readonly VehicleTripStatisticEvaluator _vehicleTripStatisticEvaluator;
    private readonly VehicleTripStatisticWriter _vehicleTripStatisticWriter;
    private readonly VehicleTripStatisticPdfWriter _vehicleTripStatisticPdfWriter;
    private readonly CsvArchiveWriter _csvArchiveWriter;
    private readonly AllGroupsCsvWriter _allGroupsCsvWriter;
    private readonly ApplicationDbContext _dbContext;

    public CsvExportService(
        ProtocolResolver protocolResolver,
        BasicStatisticEvaluator basicStatisticEvaluator,
        BasicStatisticWriter basicStatisticWriter,
        FieldAnalysisStatisticEvaluator fieldAnalysisStatisticEvaluator,
        FieldAnalysisStatisticWriter fieldAnalysisStatisticWriter,
        FieldSumStatisticEvaluator fieldSumStatisticEvaluator,
        FieldSumStatisticWriter fieldSumStatisticWriter,
        DurationStatisticEvaluator durationStatisticEvaluator,
        DurationStatisticWriter durationStatisticWriter,
        HelperHoursStatisticEvaluator helperHoursStatisticEvaluator,
        HelperHoursStatisticWriter helperHoursStatisticWriter,
        VehicleTripResolver vehicleTripResolver,
        VehicleTripStatisticEvaluator vehicleTripStatisticEvaluator,
        VehicleTripStatisticWriter vehicleTripStatisticWriter,
        VehicleTripStatisticPdfWriter vehicleTripStatisticPdfWriter,
        CsvArchiveWriter csvArchiveWriter,
        AllGroupsCsvWriter allGroupsCsvWriter,
        ApplicationDbContext dbContext)
    {
        _protocolResolver = protocolResolver;
        _basicStatisticEvaluator = basicStatisticEvaluator;
        _basicStatisticWriter = basicStatisticWriter;
        _fieldAnalysisStatisticEvaluator = fieldAnalysisStatisticEvaluator;
        _fieldAnalysisStatisticWriter = fieldAnalysisStatisticWriter;
        _fieldSumStatisticEvaluator = fieldSumStatisticEvaluator;
        _fieldSumStatisticWriter = fieldSumStatisticWriter;
        _durationStatisticEvaluator = durationStatisticEvaluator;
        _durationStatisticWriter = durationStatisticWriter;
        _helperHoursStatisticEvaluator = helperHoursStatisticEvaluator;
        _helperHoursStatisticWriter = helperHoursStatisticWriter;
        _vehicleTripResolver = vehicleTripResolver;
        _vehicleTripStatisticEvaluator = vehicleTripStatisticEvaluator;
        _vehicleTripStatisticWriter = vehicleTripStatisticWriter;
        _vehicleTripStatisticPdfWriter = vehicleTripStatisticPdfWriter;
        _csvArchiveWriter = csvArchiveWriter;
        _allGroupsCsvWriter = allGroupsCsvWriter;
        _dbContext = dbContext;
    }

    public async Task<CsvExportResult> ExportBasicStatisticAsync(
        UserEntity user,
        BasicStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(request);

        var (normalizedStart, normalizedEnd) = ProtocolResolver.NormalizeToFullDays(
            request.StartTime,
            request.EndTime);

        var buckets = await _protocolResolver.ResolveAsync(
            user,
            request.TemplateId,
            normalizedStart,
            normalizedEnd,
            request.OnlyOwnGroup,
            cancellationToken);

        if (buckets.Count == 0)
        {
            throw new InvalidOperationException(
                "No protocols were found for the selected period.");
        }

        var parts = buckets
            .Select(bucket =>
            {
                var statisticResult =
                    _basicStatisticEvaluator.Evaluate(
                        bucket,
                        normalizedStart,
                        normalizedEnd);

                return new AllGroupsCsvPart(
                    bucket.GroupName,
                    _basicStatisticWriter.Write(statisticResult));
            })
            .ToList();

        var archiveContent =
            _csvArchiveWriter.WriteArchive(
                CollectFiles(parts, request.OnlyOwnGroup));

        var templateName = buckets[0].TemplateName;

        return new CsvExportResult(
            Content: archiveContent,
            FileName:
                $"Basisstatistik_{SanitizeFileName(templateName)}_{LocalDateTimeParser.LocalNow():yyyyMMdd_HHmmss}.zip",
            ContentType: "application/zip");
    }

    public async Task<CsvExportResult>
    ExportFieldAnalysisStatisticAsync(
        UserEntity user,
        FieldAnalysisStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.FieldId))
        {
            throw new ArgumentException(
                "Die Feld-ID darf nicht leer sein.",
                nameof(request));
        }

        var (normalizedStart, normalizedEnd) = ProtocolResolver.NormalizeToFullDays(
            request.StartTime,
            request.EndTime);

        var buckets = await _protocolResolver.ResolveAsync(
            user,
            request.TemplateId,
            normalizedStart,
            normalizedEnd,
            request.OnlyOwnGroup,
            cancellationToken);

        if (buckets.Count == 0)
        {
            throw new InvalidOperationException(
                "Für den ausgewählten Zeitraum wurden keine " +
                "Protokolle gefunden.");
        }

        var parts = new List<AllGroupsCsvPart>();

        foreach (var bucket in buckets)
        {
            parts.Add(
                await EvaluateBucketAsync(
                    bucket,
                    request,
                    normalizedStart,
                    normalizedEnd,
                    cancellationToken));
        }

        var archiveContent =
            _csvArchiveWriter.WriteArchive(
                CollectFiles(parts, request.OnlyOwnGroup));

        var templateName = buckets[0].TemplateName;

        return new CsvExportResult(
            Content: archiveContent,
            FileName:
                $"Feldanalyse_" +
                $"{SanitizeFileName(templateName)}_" +
                $"{LocalDateTimeParser.LocalNow():yyyyMMdd_HHmmss}.zip",
            ContentType: "application/zip");
    }

    // Evaluates one group. If the field does not exist in the templates of this group, the group gets a placeholder
    // file. All other errors stop the export.
    private async Task<AllGroupsCsvPart> EvaluateBucketAsync(
        ProtocolGroupBucket bucket,
        FieldAnalysisStatisticCsvRequest request,
        DateTimeOffset normalizedStart,
        DateTimeOffset normalizedEnd,
        CancellationToken cancellationToken)
    {
        var metadata = CreateMetadata(
            bucket,
            normalizedStart,
            normalizedEnd);

        try
        {
            var statisticResult =
                await _fieldAnalysisStatisticEvaluator.EvaluateAsync(
                    bucket,
                    request.FieldId,
                    metadata,
                    cancellationToken);

            return new AllGroupsCsvPart(
                bucket.GroupName,
                _fieldAnalysisStatisticWriter.Write(statisticResult));
        }
        catch (KeyNotFoundException)
        {
            return new AllGroupsCsvPart(
                bucket.GroupName,
                _fieldAnalysisStatisticWriter.WriteFieldNotFound(
                    bucket,
                    request.FieldId,
                    normalizedStart,
                    normalizedEnd),
                IsPlaceholder: true);
        }
    }

    public async Task<CsvExportResult> ExportFieldSumStatisticAsync(
        UserEntity user,
        FieldSumStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.FieldId))
        {
            throw new ArgumentException(
                "Die Feld-ID darf nicht leer sein.",
                nameof(request));
        }

        var (normalizedStart, normalizedEnd) = ProtocolResolver.NormalizeToFullDays(
            request.StartTime,
            request.EndTime);

        var buckets = await _protocolResolver.ResolveAsync(
            user,
            request.TemplateId,
            normalizedStart,
            normalizedEnd,
            request.OnlyOwnGroup,
            cancellationToken);

        if (buckets.Count == 0)
        {
            throw new InvalidOperationException(
                "Für den ausgewählten Zeitraum wurden keine " +
                "Protokolle gefunden.");
        }

        var parts = new List<AllGroupsCsvPart>();

        foreach (var bucket in buckets)
        {
            // A missing field leads to a placeholder file, see EvaluateBucketAsync.
            try
            {
                var statisticResult =
                    await _fieldSumStatisticEvaluator.EvaluateAsync(
                        bucket,
                        request.FieldId,
                        CreateMetadata(bucket, normalizedStart, normalizedEnd),
                        cancellationToken);

                parts.Add(new AllGroupsCsvPart(
                    bucket.GroupName,
                    _fieldSumStatisticWriter.Write(statisticResult)));
            }
            catch (KeyNotFoundException)
            {
                parts.Add(new AllGroupsCsvPart(
                    bucket.GroupName,
                    _fieldSumStatisticWriter.WriteFieldNotFound(
                        bucket,
                        request.FieldId,
                        normalizedStart,
                        normalizedEnd),
                    IsPlaceholder: true));
            }
        }

        var archiveContent =
            _csvArchiveWriter.WriteArchive(
                CollectFiles(parts, request.OnlyOwnGroup));

        var templateName = buckets[0].TemplateName;

        return new CsvExportResult(
            Content: archiveContent,
            FileName:
                $"Summenstatistik_" +
                $"{SanitizeFileName(templateName)}_" +
                $"{LocalDateTimeParser.LocalNow():yyyyMMdd_HHmmss}.zip",
            ContentType: "application/zip");
    }

    public async Task<CsvExportResult> ExportHelperHoursStatisticAsync(
        UserEntity user,
        HelperHoursStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.FieldId))
        {
            throw new ArgumentException(
                "Die Feld-ID darf nicht leer sein.",
                nameof(request));
        }

        var (normalizedStart, normalizedEnd) = ProtocolResolver.NormalizeToFullDays(
            request.StartTime,
            request.EndTime);

        var buckets = await _protocolResolver.ResolveAsync(
            user,
            request.TemplateId,
            normalizedStart,
            normalizedEnd,
            request.OnlyOwnGroup,
            cancellationToken);

        if (buckets.Count == 0)
        {
            throw new InvalidOperationException(
                "Für den ausgewählten Zeitraum wurden keine " +
                "Protokolle gefunden.");
        }

        var parts = new List<AllGroupsCsvPart>();
        var results = new List<HelperHoursStatisticResult>();

        foreach (var bucket in buckets)
        {
            // A missing field leads to a placeholder file, see EvaluateBucketAsync.
            try
            {
                var statisticResult =
                    await _helperHoursStatisticEvaluator.EvaluateAsync(
                        bucket,
                        request.FieldId,
                        CreateMetadata(bucket, normalizedStart, normalizedEnd),
                        cancellationToken);

                results.Add(statisticResult);
                parts.Add(new AllGroupsCsvPart(
                    bucket.GroupName,
                    _helperHoursStatisticWriter.Write(statisticResult)));
            }
            catch (KeyNotFoundException)
            {
                parts.Add(new AllGroupsCsvPart(
                    bucket.GroupName,
                    _helperHoursStatisticWriter.WriteFieldNotFound(
                        bucket,
                        request.FieldId,
                        normalizedStart,
                        normalizedEnd),
                    IsPlaceholder: true));
            }
        }

        // The sums over all groups are at the top of the combined file.
        var archiveContent =
            _csvArchiveWriter.WriteArchive(
                CollectFiles(
                    parts,
                    request.OnlyOwnGroup,
                    HelperHoursStatisticWriter.WriteAllGroupsSummary(results)));

        var templateName = buckets[0].TemplateName;

        return new CsvExportResult(
            Content: archiveContent,
            FileName:
                $"Helferstunden_" +
                $"{SanitizeFileName(templateName)}_" +
                $"{LocalDateTimeParser.LocalNow():yyyyMMdd_HHmmss}.zip",
            ContentType: "application/zip");
    }

    public async Task<CsvExportResult> ExportDurationStatisticAsync(
        UserEntity user,
        DurationStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(request);

        ValidateDurationPoint(request.Begin, "Beginn");
        ValidateDurationPoint(request.End, "Ende");

        var (normalizedStart, normalizedEnd) = ProtocolResolver.NormalizeToFullDays(
            request.StartTime,
            request.EndTime);

        var buckets = await _protocolResolver.ResolveAsync(
            user,
            request.TemplateId,
            normalizedStart,
            normalizedEnd,
            request.OnlyOwnGroup,
            cancellationToken);

        if (buckets.Count == 0)
        {
            throw new InvalidOperationException(
                "Für den ausgewählten Zeitraum wurden keine " +
                "Protokolle gefunden.");
        }

        var parts = new List<AllGroupsCsvPart>();

        foreach (var bucket in buckets)
        {
            // A missing field leads to a placeholder file, see EvaluateBucketAsync.
            try
            {
                var statisticResult =
                    await _durationStatisticEvaluator.EvaluateAsync(
                        bucket,
                        request,
                        CreateMetadata(bucket, normalizedStart, normalizedEnd),
                        cancellationToken);

                parts.Add(new AllGroupsCsvPart(
                    bucket.GroupName,
                    _durationStatisticWriter.Write(statisticResult)));
            }
            catch (KeyNotFoundException exception)
            {
                parts.Add(new AllGroupsCsvPart(
                    bucket.GroupName,
                    _durationStatisticWriter.WriteFieldNotFound(
                        bucket,
                        exception.Message,
                        normalizedStart,
                        normalizedEnd),
                    IsPlaceholder: true));
            }
        }

        var archiveContent =
            _csvArchiveWriter.WriteArchive(
                CollectFiles(parts, request.OnlyOwnGroup));

        var templateName = buckets[0].TemplateName;

        return new CsvExportResult(
            Content: archiveContent,
            FileName:
                $"Zeitspannenstatistik_" +
                $"{SanitizeFileName(templateName)}_" +
                $"{LocalDateTimeParser.LocalNow():yyyyMMdd_HHmmss}.zip",
            ContentType: "application/zip");
    }

    private static void ValidateDurationPoint(
        DurationPointRequest? point,
        string pointName)
    {
        if (point is null)
        {
            throw new ArgumentException(
                $"{pointName}: Uhrzeit- und Datumsfeld müssen angegeben werden.");
        }

        if (string.IsNullOrWhiteSpace(point.TimeFieldId))
        {
            throw new ArgumentException(
                $"{pointName}: Das Feld für die Uhrzeit darf nicht leer sein.");
        }

        // The date must be selected. The date of the protocol is never used.
        if (string.IsNullOrWhiteSpace(point.DateFieldId))
        {
            throw new ArgumentException(
                $"{pointName}: Das Feld für das Datum darf nicht leer sein.");
        }
    }

    public async Task<CsvExportResult> ExportVehicleTripStatisticAsync(
        UserEntity user,
        VehicleTripStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(request);

        // Search and CSV header use the same range.
        var (normalizedStart, normalizedEnd) = ProtocolResolver.NormalizeToFullDays(request.StartTime, request.EndTime);

        var buckets = await _vehicleTripResolver.ResolveAsync(
            user,
            request.GroupId,
            normalizedStart,
            normalizedEnd,
            request.OnlyOwnGroup,
            cancellationToken);

        if (buckets.Count == 0)
        {
            throw new InvalidOperationException(
                "Für die ausgewählte Gruppe wurden keine (nicht archivierten) Fahrzeuge gefunden.");
        }

        // One CSV and one PDF per vehicle.
        var files = new List<GeneratedCsvFile>(buckets.Count * 2);
        var logo = await _dbContext.GetPdfLogoAsync(cancellationToken);

        foreach (var bucket in buckets)
        {
            var statisticResult = _vehicleTripStatisticEvaluator.Evaluate(
                bucket,
                normalizedStart,
                normalizedEnd);

            files.Add(_vehicleTripStatisticWriter.Write(statisticResult));
            files.Add(_vehicleTripStatisticPdfWriter.Write(statisticResult, logo));
        }

        var archiveContent = _csvArchiveWriter.WriteArchive(files);

        // Name of the requested group, because the export can also contain subgroups.
        var groupName = buckets.FirstOrDefault(b => b.GroupId == request.GroupId)?.GroupName ?? buckets[0].GroupName;

        return new CsvExportResult(
            Content: archiveContent,
            FileName: $"Fahrtenbuch_{SanitizeFileName(groupName)}_{LocalDateTimeParser.LocalNow():yyyyMMdd_HHmmss}.zip",
            ContentType: "application/zip");
    }

    public Task<CsvExportResult> ExportFieldValueStatisticAsync(
        UserEntity user,
        FieldValueStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }

    public Task<CsvExportResult> ExportTimePeriodComparisonStatisticAsync(
        UserEntity user,
        TimePeriodComparisonStatisticCsvRequest request,
        CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }

    // Returns one folder for each group and, if there is more than one group, a combined file at the top level.
    private List<GeneratedCsvFile> CollectFiles(
        IReadOnlyList<AllGroupsCsvPart> parts,
        bool onlyOwnGroup,
        IReadOnlyList<string?[]>? allGroupsSummary = null)
    {
        var files = parts
            .Select(part => part.File with
            {
                FileName = $"{CsvDocument.SanitizeFileName(part.GroupName)}/{part.File.FileName}"
            })
            .ToList();

        if (!onlyOwnGroup)
        {
            files.Insert(0, _allGroupsCsvWriter.Write(parts, allGroupsSummary));
        }

        return files;
    }

    private static StatisticResultMetadata CreateMetadata(
        ProtocolGroupBucket bucket,
        DateTimeOffset startTime,
        DateTimeOffset endTime)
    {
        ArgumentNullException.ThrowIfNull(bucket);

        var protocols = bucket.Protocols;

        return new StatisticResultMetadata
        {
            TemplateId = bucket.TemplateId,
            TemplateName = bucket.TemplateName,

            GroupId = bucket.GroupId,
            GroupName = bucket.GroupName,

            StartTime = startTime,
            EndTime = endTime,

            TotalProtocols = protocols.Count,

            NotApprovedCount = protocols.Count(protocol =>
                protocol.Protocol.ProtocolModel.State ==
                ProtocolState.NotApproved),

            InApprovalCount = protocols.Count(protocol =>
                protocol.Protocol.ProtocolModel.State ==
                ProtocolState.InApproval),

            ApprovedCount = protocols.Count(protocol =>
                protocol.Protocol.ProtocolModel.State ==
                ProtocolState.Approved),

            FirstProtocolDate = protocols.Count > 0
                ? protocols.Min(protocol =>
                    (DateTimeOffset)protocol.Date)
                : null,

            LastProtocolDate = protocols.Count > 0
                ? protocols.Max(protocol =>
                    (DateTimeOffset)protocol.Date)
                : null
        };
    }

    private static string SanitizeFileName(string value)
    {
        foreach (var invalidCharacter in Path.GetInvalidFileNameChars())
        {
            value = value.Replace(
                invalidCharacter,
                '_');
        }

        return string.IsNullOrWhiteSpace(value)
            ? "Unbenannte_Protokollvorlage"
            : value.Trim();
    }
}