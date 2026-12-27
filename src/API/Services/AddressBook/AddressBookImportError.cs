namespace API.Services.AddressBook;

public sealed record AddressBookImportError(int? Line, string? Column, string Code, int? Limit = null)
{
    public const string EmptyFile = "emptyFile";
    public const string FileTooLarge = "fileTooLarge";
    public const string MissingColumn = "missingColumn";
    public const string UnknownColumn = "unknownColumn";
    public const string DuplicateColumn = "duplicateColumn";
    public const string UnterminatedQuote = "unterminatedQuote";
    public const string TooManyColumns = "tooManyColumns";
    public const string Required = "required";
    public const string TooLong = "tooLong";
    public const string Formula = "formula";
    public const string TooManyRows = "tooManyRows";
}
