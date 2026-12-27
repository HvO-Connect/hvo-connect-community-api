using API.Data;

namespace API.Services.AddressBook;

public sealed record AddressBookImportResult(IReadOnlyList<AddressBookEntry> Entries, IReadOnlyList<AddressBookImportError> Errors)
{
    public bool IsValid => Errors.Count == 0;
}
