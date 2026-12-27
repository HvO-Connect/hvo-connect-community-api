using HVO.Domain;
using HVO.Fields;

namespace API.Validator;

public static class ValidateAndSortProtocol
{
    public static ProtocolModel SortProtocolModel(ProtocolModel protocolModel, TemplateModel templateModel)
    {
        var sortedProtocolModel = new ProtocolModel
        {
            Id = protocolModel.Id,
            version = protocolModel.version,
            markAsDraft = protocolModel.markAsDraft,
            ClientProtocolId = protocolModel.ClientProtocolId,
            Schema = new List<FilledSchema>(),
            date = protocolModel.date,
            State = protocolModel.State,
        };
        // Same order as in the template
        foreach (var schema in templateModel.Schema)
        {
            var protocolSchema = protocolModel.Schema.Find(s => string.Equals(s.Name, schema.Name, StringComparison.OrdinalIgnoreCase));
            if (protocolSchema == null)
            {
                throw new ArgumentNullException("protocolModel.Schema does not contain a schema with the name " + schema.Name);
            }

            foreach (var element in schema.Elements)
            {
                var protocolElement = protocolSchema.Elements.Find(e => string.Equals(e.ID, element.ID, StringComparison.OrdinalIgnoreCase));
                if (protocolElement == null)
                {
                    throw new ArgumentNullException("protocolSchema.Elements does not contain an element with the ID " + element.ID);
                }
                // The values of a Perfusor are sorted, so that the result is always the same.
                if (string.Equals(element.Type, "Perfusor", StringComparison.OrdinalIgnoreCase) && protocolElement.Value != null && protocolElement.Value.Count > 1)
                {
                    try
                    {
                        var parsed = protocolElement.Value
                            .Select(s =>
                            {
                                PerfusorEntry? pe = null;
                                try { pe = System.Text.Json.JsonSerializer.Deserialize<PerfusorEntry>(s); } catch { }
                                return new { Raw = s, Entry = pe };
                            })
                            .ToList();

                        parsed = parsed
                            .OrderBy(p => p.Entry?.Bolus == true) // Bolus last
                            .ThenBy(p => p.Entry?.Bolus == true ? (p.Entry?.Start ?? DateTime.MaxValue) : (p.Entry?.Start ?? DateTime.MaxValue))
                            .ToList();

                        protocolElement.Value = parsed.Select(p => p.Raw).ToList();
                    }
                    catch { }
                }
                var templateElementIds = schema.Elements.ConvertAll(e => e.ID);
                protocolSchema.Elements = protocolSchema.Elements.OrderBy(e => templateElementIds.IndexOf(e.ID)).ToList();
            }
            sortedProtocolModel.Schema.Add(protocolSchema);
        }
        sortedProtocolModel.NameFieldOfProtocol ??= new List<string>();
        if (templateModel.NameFieldOfProtocol != null && !string.IsNullOrWhiteSpace(templateModel.NameFieldOfProtocol.FirstOrDefault() ?? string.Empty))
        {
            // Fills NameFieldOfProtocol with the values of the fields that the template names there.
            foreach (var id in templateModel.NameFieldOfProtocol)
            {
                var element = protocolModel.Schema.SelectMany(s => s.Elements)
                    .FirstOrDefault(e => string.Equals(e.ID, id, StringComparison.OrdinalIgnoreCase));
                if (element?.Value is null || element.Value.Count == 0)
                {
                    sortedProtocolModel.NameFieldOfProtocol.Add(string.Empty);
                }
                else
                {
                    var templateElement = templateModel.Schema.SelectMany(s => s.Elements)
                        .FirstOrDefault(e => string.Equals(e.ID, id, StringComparison.OrdinalIgnoreCase));
                    sortedProtocolModel.NameFieldOfProtocol.Add(FormatNameFieldValue(templateElement?.Type, element.Value.FirstOrDefault()));
                }
            }
        }
        sortedProtocolModel.templateName = templateModel.Name;
        return sortedProtocolModel;
    }

    private static string FormatNameFieldValue(string? elementType, string? rawValue)
    {
        if (rawValue.IsNullOrWhiteSpace())
        {
            return string.Empty;
        }

        return elementType switch
        {
            "Time" => LocalDateTimeParser.DisplayTime(rawValue),
            "Date" => LocalDateTimeParser.DisplayDate(rawValue),
            "DateTime" or "Timestamp" => LocalDateTimeParser.DisplayDateTime(rawValue),
            _ => rawValue!,
        };
    }
    public static bool ValidateAndSortProtocolModel(ProtocolModel protocolModel, TemplateModel templateModel)
    {
        try
        {
            var sortProtocolModel = SortProtocolModel(protocolModel, templateModel);

            // Drafts are not checked.
            if (sortProtocolModel.markAsDraft == true)
            {
                return true;
            }
            if (sortProtocolModel.Schema.Count != templateModel.Schema.Count)
            {
                return false;
            }
            var fieldClasses = GetAllFields.GetDynamicAllFieldClasses();
            foreach (var schema in sortProtocolModel.Schema)
            {
                var templateSchema = templateModel.Schema.Find(s => string.Equals(s.Name, schema.Name, StringComparison.OrdinalIgnoreCase));
                if (templateSchema == null)
                {
                    return false;
                }
                if (schema.Elements.Count != templateSchema.Elements.Count)
                {
                    return false;
                }
                foreach (var element in schema.Elements)
                {
                    var templateElement = templateSchema.Elements.Find(e => string.Equals(e.ID, element.ID, StringComparison.OrdinalIgnoreCase));
                    if (templateElement == null)
                    {
                        return false;
                    }
                    var fieldClass = fieldClasses.First(fieldClass => string.Equals(fieldClass.Name, templateElement.Type, StringComparison.OrdinalIgnoreCase));
                    var instance = (Fields)Activator.CreateInstance(fieldClass.Type, templateElement, element, sortProtocolModel.markAsDraft)!;

                    try
                    {
                        if (!instance.CheckMandeatory())
                        {
                            if (element.Value == null || element.Value.Count == 0 || element.Value.All(string.IsNullOrWhiteSpace))
                            {
                                continue;
                            }
                        }
                    }
                    catch { }

                    if (!instance.ValidateFilledElements())
                        return false;
                }
            }

            return true;
        }
        catch (Exception e)
        {
            return false;
        }
    }
}
