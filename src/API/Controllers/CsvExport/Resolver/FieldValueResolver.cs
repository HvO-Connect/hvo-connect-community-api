using API.Controllers.CsvExport.Models.Internal;
using HVO.Domain;

namespace API.Controllers.CsvExport.Resolver;

public sealed class FieldValueResolver
{
    public IReadOnlyList<ResolvedFieldValue> Resolve(
        ProtocolGroupBucket bucket,
        ResolvedFieldDefinition fieldDefinition)
    {
        ArgumentNullException.ThrowIfNull(bucket);
        ArgumentNullException.ThrowIfNull(fieldDefinition);

        if (string.IsNullOrWhiteSpace(fieldDefinition.FieldId))
        {
            throw new ArgumentException(
                "Die Feld-ID darf nicht leer sein.",
                nameof(fieldDefinition));
        }

        return bucket.Protocols
            .Select(protocol =>
                ResolveProtocol(
                    protocol,
                    fieldDefinition))
            .ToList();
    }

    private static ResolvedFieldValue ResolveProtocol(
        ResolvedProtocol protocol,
        ResolvedFieldDefinition fieldDefinition)
    {
        var fieldExistsInVersion =
            fieldDefinition.TemplateVersionsWithField.Contains(
                protocol.TemplateVersion);

        if (!fieldExistsInVersion)
        {
            return new ResolvedFieldValue
            {
                ProtocolId = protocol.ProtocolId,
                TemplateVersion = protocol.TemplateVersion,
                ProtocolDate = ToDateTimeOffset(protocol.Date),
                FieldExists = false,
                Values = Array.Empty<string?>()
            };
        }

        var filledElement = protocol.Protocol
            .ProtocolModel
            .Schema?
            .SelectMany(schema =>
                schema.Elements ??
                Enumerable.Empty<FilledElements>())
            .FirstOrDefault(element =>
                string.Equals(
                    element.ID,
                    fieldDefinition.FieldId,
                    StringComparison.Ordinal));

        return new ResolvedFieldValue
        {
            ProtocolId = protocol.ProtocolId,
            TemplateVersion = protocol.TemplateVersion,
            ProtocolDate = ToDateTimeOffset(protocol.Date),

            // The field is part of the template. If no value is stored, it is just empty.
            FieldExists = true,

            Values = filledElement?.Value?.ToArray()
                     ?? Array.Empty<string?>(),
        };
    }

    private static DateTimeOffset ToDateTimeOffset(
        DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc =>
                new DateTimeOffset(value),

            DateTimeKind.Local =>
                new DateTimeOffset(value),

            DateTimeKind.Unspecified =>
                new DateTimeOffset(
                    DateTime.SpecifyKind(
                        value,
                        DateTimeKind.Utc)),

            _ => new DateTimeOffset(value)
        };
    }
}