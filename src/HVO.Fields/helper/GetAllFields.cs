using System.Reflection;
using HVO.Domain;

namespace HVO.Fields;

public static class GetAllFields
{
    private static List<FieldClasses>? _classes;

    public static List<FieldClasses> GetDynamicAllFieldClasses()
    {
        if (_classes != null)
        {
            return _classes;
        }
        var assembly = Assembly.GetExecutingAssembly();
        var derivedTypes = assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(Fields)) && !type.IsAbstract)
            .ToList();
        var fieldClasses = (from type in derivedTypes let instance = (Fields)Activator.CreateInstance(type, new Element(), null, false)! select new FieldClasses { Type = type, Name = instance.Type }).ToList();
        _classes = fieldClasses;
        return fieldClasses;
    }
    public static List<string> GetDynamicAllFieldNames()
    {
        return GetDynamicAllFieldClasses().Select(fieldClass => fieldClass.Name).ToList();
    }
    public static List<Type> GetDynamicAllFieldTypes()
    {
        return GetDynamicAllFieldClasses().Select(fieldClass => fieldClass.Type).ToList();
    }
}
