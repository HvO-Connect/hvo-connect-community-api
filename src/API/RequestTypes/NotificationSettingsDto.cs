namespace API.RequestTypes;

public class NotificationSettingsDto
{
    public string? Email { get; set; }
    public bool SentEmailIfProtocolWasDeclined { get; set; }
    public bool SentEmailIfProtocolWasAccepted { get; set; }
    public bool SentEmailIfProtocolIsTooLongInStateDraft { get; set; }
    public string? Language { get; set; }
    public string? DiveraKey { get; set; }
}
