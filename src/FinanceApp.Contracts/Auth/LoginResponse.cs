namespace FinanceApp.Contracts.Auth;

public sealed class LoginResponse
{
    public required string AccessToken { get; init; }
    public required int ExpiresIn { get; init; }
    public required string RefreshToken { get; init; }
    public bool RequiresMfa { get; init; }
    // Set when RequiresMfa; only POST auth/login/mfa accepts it. AccessToken carries the same
    // value for desktop builds that predate this field.
    public string? ChallengeToken { get; init; }
    public required CurrentUserDto User { get; init; }
}

public sealed class CurrentUserDto
{
    public required Guid Id { get; init; }
    public required string FullName { get; init; }
    public required string Theme { get; init; }
    public required string Email { get; init; }
    public bool MfaEnabled { get; init; }
}
