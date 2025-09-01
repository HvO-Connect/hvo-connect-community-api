using HVO.Domain;
using HVO.Fields;
using Quartz.Util;

namespace API.Validator;

public class TemplateValidator
{
    public bool ValidateTemplateModel(TemplateModel templateModel)
    {
        // Überprüfe, ob jede ID im ProtocolModel eindeutig ist
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (templateModel.Schema.SelectMany(schema => schema.Elements).Any(element => !ids.Add(element.ID)))
        {
            return false; // Doppelte ID gefunden
        }

        if (!templateModel.NameFieldOfProtocol.FirstOrDefault().IsNullOrWhiteSpace())
        {
            // Überprüfe, ob die IDs in NameFieldOfProtocol in den Elementen vorkommen
            var idsInNameFieldOfProtocol = templateModel.NameFieldOfProtocol.TrueForAll(id =>
                templateModel.Schema.SelectMany(schema => schema.Elements).Any(element =>
                    string.Equals(element.ID, id, StringComparison.OrdinalIgnoreCase)));
            if (!idsInNameFieldOfProtocol)
            {
                return false; // ID in NameFieldOfProtocol nicht gefunden
            }
        }

        // Überprüfe, ob der Type aus einer Liste von unterstützten Typen stammt

        var fieldClasses = GetAllFields.GetDynamicAllFieldClasses();
        var typesSupported = templateModel.Schema.SelectMany(schema => schema.Elements).All(element => fieldClasses.Exists(fieldClass => string.Equals(fieldClass.Name, element.Type, StringComparison.OrdinalIgnoreCase)));
        if (!typesSupported)
        {
            // Konsolen Ausgabe: Typ wird nicht unterstützt
            Console.WriteLine("Type not supported");
        }
        return typesSupported &&
               // Typ wird nicht unterstützt
               // ! ValidateTemplate() jedes Feldes
               (from field in templateModel.Schema.SelectMany(schema => schema.Elements) let fieldClass = fieldClasses.First(fieldClass => string.Equals(fieldClass.Name, field.Type, StringComparison.OrdinalIgnoreCase)) select (Fields)Activator.CreateInstance(fieldClass.Type, field, null, false)!).All(instance => instance.ValidateTemplate());
    }
}

