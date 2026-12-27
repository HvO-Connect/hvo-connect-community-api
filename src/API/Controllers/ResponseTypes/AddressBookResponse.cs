namespace API.Controllers.ResponseTypes;

public sealed record AddressBookResponse(string Version, IReadOnlyList<AddressBookEntryResponse> Entries);
