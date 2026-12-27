namespace API.Services.AddressBook;

public sealed record AddressBookColumn(string Header, bool Required, int MaxLength)
{
    public static readonly AddressBookColumn Name = new("Name", Required: true, MaxLength: 200);
    public static readonly AddressBookColumn Category = new("Category", Required: false, MaxLength: 100);
    public static readonly AddressBookColumn Street = new("Street", Required: true, MaxLength: 200);
    public static readonly AddressBookColumn HouseNumber = new("HouseNumber", Required: false, MaxLength: 20);
    public static readonly AddressBookColumn ZipCode = new("ZipCode", Required: true, MaxLength: 20);
    public static readonly AddressBookColumn City = new("City", Required: true, MaxLength: 100);
    public static readonly AddressBookColumn Country = new("Country", Required: false, MaxLength: 100);

    public static readonly IReadOnlyList<AddressBookColumn> All = [Name, Category, Street, HouseNumber, ZipCode, City, Country];
}
