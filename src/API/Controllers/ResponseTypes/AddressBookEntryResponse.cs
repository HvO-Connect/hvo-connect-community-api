namespace API.Controllers.ResponseTypes;

public sealed record AddressBookEntryResponse(
    string Name,
    string? Category,
    string Street,
    string? HouseNumber,
    string ZipCode,
    string City,
    string? Country);
