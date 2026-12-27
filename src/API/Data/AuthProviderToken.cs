namespace API.Data;

public class AuthProviderToken
{
    public Guid Id { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public string? RefreshToken { get; set; }
    public string? AccessToken { get; set; }
    public DateTimeOffset? AccessTokenExpiresAt { get; set; }
}
