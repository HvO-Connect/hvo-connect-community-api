namespace HVO.Domain;

public class RegexNameString
{
    public RegexNameString(string name, string regex, string unit)
    {
        Name = name;
        Regex = regex;
        Unit = unit;
    }
    public string Name { get; set; }
    public string Regex { get; set; }
    public string Unit { get; set; }
}
