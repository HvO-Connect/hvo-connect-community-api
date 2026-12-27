using System.Text.Json;
using API.Controllers.CsvExport.Evaluator;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Normalizer;
using API.Controllers.CsvExport.Resolver;
using CsvFieldResolver = API.Controllers.CsvExport.Resolver.FieldResolver;
using HVO.Domain;
using MediatR;
using NSubstitute;
using OpenSearch.Client;

namespace API.Tests.CsvExportTests;

// Creates protocols, values and OpenSearch mocks for the tests.
internal static class CsvExportFixtures
{
    public static ResolvedProtocol CreateProtocol(
        string protocolId,
        string templateId,
        int templateVersion,
        DateTime date,
        string groupId,
        ProtocolState state = ProtocolState.NotApproved,
        IReadOnlyList<FilledElements>? elements = null)
    {
        var protocolOwner = new ProtocolOwner
        {
            Id = protocolId,
            userID = Guid.NewGuid().ToString(),
            groupID = new List<string> { groupId },
            ProtocolModel = new ProtocolModel
            {
                Id = templateId,
                version = templateVersion,
                date = date,
                State = state,
                Schema =
                [
                    new FilledSchema
                    {
                        Name = "Schema",
                        Elements = elements?.ToList() ?? []
                    }
                ]
            }
        };

        return new ResolvedProtocol
        {
            ProtocolId = protocolId,
            TemplateId = templateId,
            TemplateVersion = templateVersion,
            Date = date,
            UserId = protocolOwner.userID,
            GroupId = groupId,
            Protocol = protocolOwner
        };
    }

    public static FilledElements CreateElement(string fieldId, params string?[] values) =>
        new() { ID = fieldId, Value = values.ToList() };

    public static ProtocolGroupBucket CreateBucket(
        string templateId,
        string templateName,
        Guid groupId,
        string groupName,
        IReadOnlyList<ResolvedProtocol> protocols) =>
        new()
        {
            TemplateId = templateId,
            TemplateName = templateName,
            GroupId = groupId,
            GroupName = groupName,
            Protocols = protocols
        };

    public static ResolvedFieldValue CreateFieldValue(
        string protocolId,
        int templateVersion,
        DateTimeOffset protocolDate,
        bool fieldExists,
        params string?[] values) =>
        new()
        {
            ProtocolId = protocolId,
            TemplateVersion = templateVersion,
            ProtocolDate = protocolDate,
            FieldExists = fieldExists,
            Values = values.ToList()
        };

    public static ResolvedFieldDefinition CreateFieldDefinition(
        string fieldId,
        string displayName,
        string fieldType,
        params int[] versionsWithField) =>
        new()
        {
            FieldId = fieldId,
            DisplayName = displayName,
            FieldType = fieldType,
            TemplateVersionsWithField = versionsWithField.ToHashSet()
        };

    public static string ValueClassJson(string type, string value, string? name = null) =>
        JsonSerializer.Serialize(new { Name = name ?? type, Type = type, Value = value });

    public static string MeasurementTimeSeriesJson(string type, string value, DateTime timestamp) =>
        JsonSerializer.Serialize(new { Timestamp = timestamp, Type = type, Value = value });

    public static string InjuryMapJson(string text, double x = 0.5, double y = 0.5, string view = "front") =>
        JsonSerializer.Serialize(new { id = Guid.NewGuid().ToString(), x, y, view, text, image = (string?)null });

    public static string VolumeEntryJson(string entryType, decimal volume, string volumeUnit) =>
        JsonSerializer.Serialize(new { EntryType = entryType, Volume = volume, VolumeUnit = volumeUnit });

    public static string MultipleAidEntryJson(string? patientName, string? time, string? aidDescription) =>
        JsonSerializer.Serialize(new { PatientName = patientName, Time = time, AidDescription = aidDescription });

    // With the real normalizers. The resolvers are not used by the tests.
    public static FieldAnalysisStatisticEvaluator CreateEvaluator()
    {
        var templateVersionResolver = new TemplateVersionResolver(
            Substitute.For<IOpenSearchClient>(),
            Substitute.For<IMediator>());

        return new FieldAnalysisStatisticEvaluator(
            new CsvFieldResolver(templateVersionResolver),
            new FieldValueResolver(),
            new SimpleFieldValueNormalizer(),
            new MeasurementFieldValueNormalizer(),
            new PersonFieldValueNormalizer(),
            new InjuryMapFieldValueNormalizer(),
            new VolumeInFieldValueNormalizer(),
            new VolumeOutFieldValueNormalizer(),
            new MultipleAidServicesFieldValueNormalizer());
    }

    // The template name is loaded before the rights are checked.
    public static void SetupTemplateNameLookup(
        IOpenSearchClient osClient,
        string templateId,
        string templateName)
    {
        var templateOwner = new TemplateOwner
        {
            Id = templateId,
            userID = "seed-user",
            groupID = new List<string>(),
            templateModel = new TemplateModel { Name = templateName, Schema = new List<Schema>() },
            version = 1
        };

        var hit = Substitute.For<IHit<TemplateOwner>>();
        hit.Id.Returns(templateId);
        hit.Source.Returns(templateOwner);

        var response = Substitute.For<ISearchResponse<TemplateOwner>>();
        response.IsValid.Returns(true);
        response.Hits.Returns(new List<IHit<TemplateOwner>> { hit });

        osClient.SearchAsync<TemplateOwner>(
                Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(response));
    }

    // Only returns protocols of allowed groups, like OpenSearch would.
    public static void SetupProtocolSearch(
        IOpenSearchClient osClient,
        IEnumerable<string> authorizedGroupIds,
        params ProtocolOwner[] candidateProtocols)
    {
        var authorized = authorizedGroupIds.ToHashSet(StringComparer.OrdinalIgnoreCase);

        osClient.SearchAsync<ProtocolOwner>(
                Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(),
                Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                var matching = candidateProtocols
                    .Where(protocol => protocol.groupID.Any(authorized.Contains))
                    .ToList();

                var hits = matching
                    .Select(protocol =>
                    {
                        var hit = Substitute.For<IHit<ProtocolOwner>>();
                        hit.Id.Returns(protocol.Id);
                        hit.Source.Returns(protocol);
                        return hit;
                    })
                    .ToList();

                var response = Substitute.For<ISearchResponse<ProtocolOwner>>();
                response.IsValid.Returns(true);
                response.Hits.Returns(hits);
                response.Documents.Returns(matching);

                return Task.FromResult(response);
            });
    }
}
