namespace API.Data;

public class Vehicle : ITrackable
{
    public Guid Id { get; set; }

    public Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;

    public string Fahrzeugkennung { get; set; } = null!;
    public string Kennzeichen { get; set; } = null!;

    public Guid? ResponsibleUserId { get; set; }
    public UserEntity? ResponsibleUser { get; set; }

    public int? InitialOdometerKm { get; set; }
    public int? CurrentOdometerKm { get; set; }

    // Entered by hand
    public DateTimeOffset? NextMonthEndCheckDueDate { get; set; }

    // Copy of the last VehicleMonthEndCheckEntry for a fast display.
    public DateTimeOffset? LastMonthEndCheckAt { get; set; }
    public Guid? LastMonthEndCheckByUserId { get; set; }
    public UserEntity? LastMonthEndCheckByUser { get; set; }

    public bool IsAvailable { get; set; } = true;
    public string? UnavailableReason { get; set; }
    public DateTimeOffset? UnavailableSince { get; set; }

    public bool IsSharedWithSubgroups { get; set; }

    public bool IsArchived { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public ICollection<VehicleTripEntry> TripEntries { get; set; } = new List<VehicleTripEntry>();
    public ICollection<VehicleMonthEndCheckEntry> MonthEndCheckEntries { get; set; } = new List<VehicleMonthEndCheckEntry>();
}
