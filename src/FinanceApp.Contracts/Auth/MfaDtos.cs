namespace FinanceApp.Contracts.Auth;

public sealed class MfaSetupResponse
{
    public required string SecretKey { get; init; }
    public required string OtpAuthUri { get; init; }
}

public sealed class MfaEnableRequest
{
    // Ignored since FI06: the server enables only the secret its own mfa/setup generated.
    // Still sent, because older servers require it.
    public required string SecretKey { get; init; }
    public required string Code { get; init; }
}

/// <summary>Answer of mfa/enable: one-time recovery codes, shown once.</summary>
public sealed class MfaEnableResponse
{
    public IReadOnlyList<string> BackupCodes { get; init; } = [];
}

public sealed class MfaVerifyRequest
{
    public required string ChallengeToken { get; init; }
    public required string Code { get; init; }
}
