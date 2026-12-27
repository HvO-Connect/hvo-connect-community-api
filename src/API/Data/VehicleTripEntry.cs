namespace API.Data;

public class VehicleTripEntry : ITrackable
{
    public Guid Id { get; set; }

    public Guid VehicleId { get; set; }
    public Vehicle Vehicle { get; set; } = null!;

    public Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;

    public string ProtocolId { get; set; } = null!;
    public string TemplateId { get; set; } = null!;
    public string ElementId { get; set; } = null!;

    public Guid? DriverUserId { get; set; }
    public UserEntity? DriverUser { get; set; }
    public string DriverName { get; set; } = null!;

    public Guid? CoDriverUserId { get; set; }
    public UserEntity? CoDriverUser { get; set; }
    public string? CoDriverName { get; set; }

    public DateTime UsageStart { get; set; }
    public DateTime UsageEnd { get; set; }
    public string Purpose { get; set; } = null!;

    public int StartKm { get; set; }
    public int EndKm { get; set; }
    public int DrivenKm { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
