namespace HVO.Domain;

public class ProtocolOwner
{
    public string Id { get; set; }
    public ProtocolModel ProtocolModel { get; set; }
    public string userID { get; set; }
    public ICollection<string>? revUserID { get; set; }
    public ICollection<string> groupID { get; set; }
}
