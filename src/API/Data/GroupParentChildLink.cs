namespace API.Data;

public class GroupParentChildLink
{
    public Guid ParentId { get; set; }
    public Group Parent { get; set; }
    public Guid ChildId { get; set; }
    public Group Child { get; set; }

    public List<string>? AllowedTemplateIdsToEvaluate { get; set; }
    public List<string>? AllowedTemplateIdsToView { get; set; }
}