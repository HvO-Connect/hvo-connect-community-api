namespace API.Controllers.ResponseTypes;

public sealed record AddressBookImportResponse(string Version, int Count, bool Changed);
