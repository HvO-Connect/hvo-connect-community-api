using HVO.Domain;

namespace HVO.Fields;

public class VolumeIn(Element element, FilledElements? filledElement, bool? draft)
    : VolumeBaseField(element, filledElement, draft)
{
    public override string Type => "VolumeIn";
}