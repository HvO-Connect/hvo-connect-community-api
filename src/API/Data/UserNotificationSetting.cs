namespace API.Data;

public class UserNotificationSetting : ITrackable
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string? Email { get; set; }
    public string? Language { get; set; }

    public string? DiveraKey { get; set; }

    public bool SentEmailIfProtocolWasDeclined { get; set; } = false;
    public bool SentEmailIfProtocolWasAccepted { get; set; } = false;
    public bool SentEmailIfProtocolIsTooLongInStateDraft { get; set; } = false;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public UserEntity? User { get; set; }
}
