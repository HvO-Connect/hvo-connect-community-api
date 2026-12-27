namespace HVO.Domain;

public class TemplateOwner
{
    public string Id { get; set; }
    public TemplateModel templateModel { get; set; }
    public string userID { get; set; }
    public ICollection<string> groupID { get; set; }
    public int version { get; set; }
    public bool isDeleted { get; set; }
    public bool isPredefined { get; set; }
    public bool editInExpertMode { get; set; }
    public PredefinedTemplateReference? predefined { get; set; }
}
