using API.Services.AddressBook;

namespace API.Controllers.ResponseTypes;

public sealed record AddressBookImportErrorResponse(IReadOnlyList<AddressBookImportError> Errors);
