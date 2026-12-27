using API.Controllers;
using HVO.Domain;
using HVO.Fields;

namespace API.Validator;

public static class ProtocolValidator
{
    public static Task<bool> ValidateProtocol(ProtocolModel protocol, List<Schema> shemalist, string[] userGroups, ILogger<ProtocolController> _logger)
    {
        try
        {
            var fieldClasses = GetAllFields.GetDynamicAllFieldClasses();

            foreach (var t in protocol.Schema)
            {
                var sIndex = shemalist.FindIndex(x => x.Name.Equals(t.Name, StringComparison.Ordinal));
                if (sIndex == -1)
                {
                    _logger.LogDebug("Schema name not found: {SchemaName}", t.Name);
                    return Task.FromResult(false);
                }

                for (var j = 0; j < protocol.Schema[sIndex].Elements.Count; j++)
                {
                    var element = t.Elements[j];

                    var revIndex = shemalist[sIndex].Elements.FindIndex(x => x.ID.Equals(element.ID, StringComparison.Ordinal));
                    if (revIndex == -1)
                    {
                        _logger.LogDebug("Element ID not found: {ElementId}", element.ID);
                        return Task.FromResult(false);
                    }

                    var revElement = shemalist[sIndex].Elements[revIndex];
                    var fieldClass = fieldClasses.Find(fc => string.Equals(fc.Name, revElement.Type, StringComparison.OrdinalIgnoreCase));
                    if (fieldClass == null)
                    {
                        _logger.LogDebug("Element type not supported: {Type}", revElement.Type);
                        return Task.FromResult(false);
                    }

                    try
                    {
                        if (Activator.CreateInstance(fieldClass.Type, revElement, element, protocol.markAsDraft ??= false) is not Fields field)
                        {
                            _logger.LogError("Could not create field instance for element {ElementId}", revElement.ID);
                            return Task.FromResult(false);
                        }

                        if (field.ValidateFilledElements()) continue;
                        _logger.LogDebug("Element {ElementId} of type {Type} is not valid", element.ID, revElement.Type);
                        return Task.FromResult(false);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Exception during validation for element {ElementId}", revElement.ID);
                        return Task.FromResult(false);
                    }
                }
            }

            return Task.FromResult(true);
        }
        catch (Exception exception)
        {
            return Task.FromException<bool>(exception);
        }
    }
}
