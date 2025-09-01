using HVO.Domain;
using HVO.Fields;
using Quartz.Util;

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
            Schema = new List<FilledSchema>(),
            date = protocolModel.date,
            State = protocolModel.State,
        };
        // Sortiere die Schema-Elemente von ProtocolModel basierend auf der Reihenfolge in templateModel
        foreach (var schema in templateModel.Schema)
        {
            // Sortire die shecma Elemente von ProtocolModel basierend auf der Reihenfolge in templateModel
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
                // Sortiere die Elemente von Schema von ProtocolModel basierend auf der Reihenfolge in Schema von TemplateModel
                var templateElementIds = schema.Elements.ConvertAll(e => e.ID);
                protocolSchema.Elements = protocolSchema.Elements.OrderBy(e => templateElementIds.IndexOf(e.ID)).ToList();
            }
            sortedProtocolModel.Schema.Add(protocolSchema);
        }
        sortedProtocolModel.NameFieldOfProtocol ??= [];
        if (!templateModel.NameFieldOfProtocol.FirstOrDefault().IsNullOrWhiteSpace())
        {
            // Erhalte alle ids die in NameFieldOfProtocol in TemplateModel vorkommen und suche die entsprechenden Elemente Values in ProtocolModel und füge sie in NameFieldOfProtocol in ProtocolModel ein
            foreach (var id in templateModel.NameFieldOfProtocol)
            {
                var element = protocolModel.Schema.SelectMany(s => s.Elements)
                    .FirstOrDefault(e => string.Equals(e.ID, id, StringComparison.OrdinalIgnoreCase));
                if (element?.Value is null)
                {
                    throw new ArgumentNullException(
                        "protocolModel.Schema does not contain an element with the ID " + id);
                }

                sortedProtocolModel.NameFieldOfProtocol?.Add(element.Value.FirstOrDefault() ?? string.Empty);
            }
        }
        sortedProtocolModel.templateName = templateModel.Name;
        return sortedProtocolModel;
    }
    public static bool ValidateAndSortProtocolModel(ProtocolModel protocolModel, TemplateModel templateModel)
    {
        try
        {
            var sortProtocolModel = SortProtocolModel(protocolModel, templateModel);

            // Validiere, ob die Schema-Elemente von ProtocolModel den Anforderungen von TemplateOwner entsprechen
            // Überprüfe, ob die Anzahl der Schema-Elemente in ProtocolModel und TemplateModel übereinstimmt
            if (sortProtocolModel.Schema.Count != templateModel.Schema.Count)
            {
                return false;
            }
            //Erhalte alle Feldklassen
            var fieldClasses = GetAllFields.GetDynamicAllFieldClasses();
            //finde für jedes Element in ProtocolModel das entsprechende Element in TemplateModel
            foreach (var schema in sortProtocolModel.Schema)
            {
                var templateSchema = templateModel.Schema.Find(s => string.Equals(s.Name, schema.Name, StringComparison.OrdinalIgnoreCase));
                if (templateSchema == null)
                {
                    return false;
                }
                // Überprüfe, ob die Anzahl der Elemente in Schema von ProtocolModel und TemplateModel übereinstimmt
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
                    // Erhalt das Feld für das Element
                    var fieldClass = fieldClasses.First(fieldClass => string.Equals(fieldClass.Name, templateElement.Type, StringComparison.OrdinalIgnoreCase));
                    // Erstelle eine Instanz des Feldes
                    var instance = (Fields)Activator.CreateInstance(fieldClass.Type, templateElement, element, sortProtocolModel.markAsDraft)!;
                    // Überschreibe die protocolModel mit sortProtocolModel um die Änderungen zu speichern
                    return instance.ValidateFilledElements();
                }
            }

            return false; // Alle Validierungen bestanden
        }
        catch (Exception e)
        {
            return false;
        }
    }
}
