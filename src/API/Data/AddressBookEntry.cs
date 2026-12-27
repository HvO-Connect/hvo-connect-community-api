namespace API.Data;

public class AddressBookEntry
{
    public Guid Id { get; set; }
    public int Position { get; set; }

    public string Name { get; set; } = string.Empty;
    // Free text. Null means "other" and is translated by the app.
    public string? Category { get; set; }

    public string Street { get; set; } = string.Empty;
    public string? HouseNumber { get; set; }
    public string ZipCode { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string? Country { get; set; }
}
