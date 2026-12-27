using API.Controllers.CsvExport.Models.Internal;
using HVO.Domain;

namespace API.Controllers.CsvExport.Resolver;

public sealed class FieldResolver
{
    private readonly TemplateVersionResolver _templateVersionResolver;

    public FieldResolver(
        TemplateVersionResolver templateVersionResolver)
    {
        _templateVersionResolver = templateVersionResolver;
    }

    public async Task<ResolvedFieldDefinition> ResolveAsync(
        ProtocolGroupBucket bucket,
        string fieldId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bucket);

        if (string.IsNullOrWhiteSpace(fieldId))
        {
            throw new ArgumentException(
                "Die Feld-ID darf nicht leer sein.",
                nameof(fieldId));
        }

        var templateVersions = bucket.Protocols
            .Select(protocol => protocol.TemplateVersion)
            .Distinct()
            .OrderByDescending(version => version)
            .ToList();

        if (templateVersions.Count == 0)
        {
            throw new InvalidOperationException(
                "Für die Feldanalyse wurden keine Protokolle gefunden.");
        }

        var versionsWithField = new HashSet<int>();
        var newestField = await ResolveNewestFieldAsync(
            bucket.TemplateId,
            fieldId,
            templateVersions,
            versionsWithField,
            cancellationToken).ConfigureAwait(false);

        if (newestField is null)
        {
            throw new KeyNotFoundException(
                $"Das Feld '{fieldId}' wurde in keiner der " +
                "relevanten Vorlagenversionen gefunden.");
        }

        if (string.IsNullOrWhiteSpace(newestField.Type))
        {
            throw new InvalidOperationException(
                $"Für das Feld '{fieldId}' ist kein Feldtyp hinterlegt.");
        }

        return new ResolvedFieldDefinition
        {
            FieldId = fieldId,
            DisplayName = string.IsNullOrWhiteSpace(newestField.Name)
                ? fieldId
                : newestField.Name,
            FieldType = newestField.Type,
            TemplateVersionsWithField = versionsWithField
        };
    }

    private async Task<Element> ResolveNewestFieldAsync(
        string templateId,
        string fieldId,
        IReadOnlyList<int> templateVersions,
        ISet<int> versionsWithField,
        CancellationToken cancellationToken)
    {
        Element? newestField = null;

        foreach (var templateVersion in templateVersions)
        {
            var templateOwner = await _templateVersionResolver.ResolveAsync(
                templateId,
                templateVersion,
                cancellationToken).ConfigureAwait(false);

            if (templateOwner?.templateModel is null)
            {
                throw new InvalidOperationException(
                    $"Die Vorlage '{templateId}' in Version {templateVersion} konnte nicht geladen werden.");
            }

            var field = FindField(
                templateOwner.templateModel,
                fieldId);

            if (field is null)
            {
                continue;
            }

            versionsWithField.Add(templateVersion);
            newestField ??= field;
        }

        if (newestField is null)
        {
            throw new KeyNotFoundException(
                $"Das Feld '{fieldId}' wurde in keiner der relevanten Vorlagenversionen gefunden.");
        }

        return newestField;
    }

    private static Element? FindField(
        TemplateModel template,
        string fieldId)
    {
        return template.Schema?
            .SelectMany(schema =>
                schema.Elements ?? Enumerable.Empty<Element>())
            .FirstOrDefault(element =>
                string.Equals(
                    element.ID,
                    fieldId,
                    StringComparison.Ordinal));
    }
}