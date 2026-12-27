namespace HVO.Fields;

// A ventilation mode of the template and its parameters
public class VentilationModeOption
{
    public const string ModeType = "Mode";

    public string? Type { get; set; }
    public string? Name { get; set; }
    public List<string>? Parameters { get; set; }
}
