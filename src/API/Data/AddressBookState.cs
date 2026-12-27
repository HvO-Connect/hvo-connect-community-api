namespace API.Data;

public class AddressBookState : ITrackable
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public string Version { get; set; } = string.Empty;
    public Guid? UpdatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
