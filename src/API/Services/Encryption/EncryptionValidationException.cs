namespace API.Services.Encryption;

// A message breaks the rules of the encryption, for example Base64, an unknown type or no session.
public sealed class EncryptionValidationException : Exception
{
    public EncryptionValidationException(string message) : base(message) { }

    public EncryptionValidationException(string message, Exception inner) : base(message, inner) { }
}
