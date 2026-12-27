using HVO.Domain;
using HVO.Fields;

namespace API.Validator;

public class TemplateValidator
{
    public bool ValidateTemplateModel(TemplateModel templateModel)
    {
        // Every id may only exist once.
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (templateModel.Schema.SelectMany(schema => schema.Elements).Any(element => !ids.Add(element.ID)))
        {
            return false;
        }

        if (!templateModel.NameFieldOfProtocol.FirstOrDefault().IsNullOrWhiteSpace())
        {
            // NameFieldOfProtocol may only contain ids of existing fields.
            var idsInNameFieldOfProtocol = templateModel.NameFieldOfProtocol.TrueForAll(id =>
                templateModel.Schema.SelectMany(schema => schema.Elements).Any(element =>
                    string.Equals(element.ID, id, StringComparison.OrdinalIgnoreCase)));
            if (!idsInNameFieldOfProtocol)
            {
                return false;
            }
        }

        // Only supported types are allowed.

        var fieldClasses = GetAllFields.GetDynamicAllFieldClasses();
        var typesSupported = templateModel.Schema.SelectMany(schema => schema.Elements).All(element => fieldClasses.Exists(fieldClass => string.Equals(fieldClass.Name, element.Type, StringComparison.OrdinalIgnoreCase)));
        if (!typesSupported)
        {
            Console.WriteLine("Type not supported");
        }
        return typesSupported &&
               (from field in templateModel.Schema.SelectMany(schema => schema.Elements) let fieldClass = fieldClasses.First(fieldClass => string.Equals(fieldClass.Name, field.Type, StringComparison.OrdinalIgnoreCase)) select (Fields)Activator.CreateInstance(fieldClass.Type, field, null, false)!).All(instance => instance.ValidateTemplate());
    }
}

