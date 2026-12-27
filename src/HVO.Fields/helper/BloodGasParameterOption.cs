namespace HVO.Fields;

// A parameter that the template offers. The unit is only the default, others can still be selected.
public class BloodGasParameterOption
{
    public const string ParameterType = "Parameter";

    public string? Type { get; set; }
    public string? Name { get; set; }
    public string? Unit { get; set; }
}
