namespace API.Data;

public class VehicleMonthEndCheckEntry : ITrackable
{
    public Guid Id { get; set; }

    public Guid VehicleId { get; set; }
    public Vehicle Vehicle { get; set; } = null!;

    public Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;

    public string ProtocolId { get; set; } = null!;
    public string TemplateId { get; set; } = null!;
    public string ElementId { get; set; } = null!;

    public Guid CheckedByUserId { get; set; }
    public UserEntity CheckedByUser { get; set; } = null!;

    public DateTime CheckedAt { get; set; }
    public int PeriodYear { get; set; }
    public int PeriodMonth { get; set; }
    public string? Remarks { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
