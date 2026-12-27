namespace API.Filters;

// Marks endpoints whose response contains keys. EncryptedRequestFilter never logs their plain text.
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class SensitiveResponseAttribute : Attribute;
