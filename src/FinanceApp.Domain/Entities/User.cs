using FinanceApp.Domain.Common;

namespace FinanceApp.Domain.Entities;

public sealed class User : BaseEntity
{
    public string Email { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    /// <summary>The algorithm of <see cref="PasswordHash"/>: ASP.NET Core Identity's PBKDF2, format v3.</summary>
    public const string CurrentPasswordHashVersion = "pbkdf2-v3";

    public string PasswordHashVersion { get; private set; } = CurrentPasswordHashVersion;
    public string Status { get; private set; } = "active";
    public bool EmailVerified { get; private set; }
    public bool MfaEnabled { get; private set; }
    public string? MfaSecret { get; private set; }
    public string? MfaBackupCodesHash { get; private set; }

    /// <summary>The secret shown by mfa/setup, kept (encrypted) until mfa/enable confirms it.</summary>
    public string? MfaPendingSecret { get; private set; }

    /// <summary>The MFA challenge the last password login opened; null once it is used up.</summary>
    public Guid? MfaChallengeId { get; private set; }
    public int MfaChallengeFailures { get; private set; }

    public const int MaxMfaAttempts = 5;
    public int FailedLoginCount { get; private set; }
    public DateTimeOffset? LockoutUntil { get; private set; }
    public DateTimeOffset? LastLoginAt { get; private set; }

    public bool IsLockedOut => LockoutUntil.HasValue && LockoutUntil.Value > DateTimeOffset.UtcNow;

    private User() { }

    public User(string email, string passwordHash)
    {
        Email = email.Trim().ToLowerInvariant();
        PasswordHash = passwordHash;
    }

    public void RegisterLoginSuccess()
    {
        FailedLoginCount = 0;
        LockoutUntil = null;
        LastLoginAt = DateTimeOffset.UtcNow;
        Touch();
    }

    /// <summary>
    /// From the fifth failure in a row the account waits 1, 2, 4, 8 and then 15 minutes per further failure.
    /// Short waits keep a guesser slow without locking the owner out for long by someone who knows the e-mail.
    /// </summary>
    public void RegisterLoginFailure(int maxAttempts = 5, int lockoutMinutes = 15)
    {
        FailedLoginCount++;
        if (FailedLoginCount >= maxAttempts)
        {
            var minutes = Math.Min(lockoutMinutes, 1 << Math.Min(FailedLoginCount - maxAttempts, 4));
            LockoutUntil = DateTimeOffset.UtcNow.AddMinutes(minutes);
        }

        Touch();
    }

    /// <summary>Opens a new MFA challenge; any older one stops being accepted.</summary>
    public Guid StartMfaChallenge()
    {
        MfaChallengeId = Guid.NewGuid();
        MfaChallengeFailures = 0;
        Touch();
        return MfaChallengeId.Value;
    }

    public bool IsOpenMfaChallenge(Guid challengeId) => MfaChallengeId == challengeId;

    /// <summary>Counts a wrong code; after <see cref="MaxMfaAttempts"/> the challenge is closed and the login counts a failure.</summary>
    public void RegisterMfaFailure()
    {
        MfaChallengeFailures++;
        if (MfaChallengeFailures >= MaxMfaAttempts)
        {
            MfaChallengeId = null;
            MfaChallengeFailures = 0;
            RegisterLoginFailure();
        }
        Touch();
    }

    public void CompleteMfaChallenge()
    {
        MfaChallengeId = null;
        MfaChallengeFailures = 0;
        Touch();
    }

    public void SetPendingMfaSecret(string protectedSecret)
    {
        MfaPendingSecret = protectedSecret;
        Touch();
    }

    public void EnableMfa(string secret, string backupCodesHash)
    {
        MfaSecret = secret;
        MfaBackupCodesHash = backupCodesHash;
        MfaPendingSecret = null;
        MfaEnabled = true;
        Touch();
    }

    /// <summary>Stores the same secret in a new form (a plain secret from before encryption, now encrypted).</summary>
    public void ReplaceMfaSecret(string secret)
    {
        MfaSecret = secret;
        Touch();
    }

    public void DisableMfa()
    {
        MfaSecret = null;
        MfaBackupCodesHash = null;
        MfaPendingSecret = null;
        MfaChallengeId = null;
        MfaChallengeFailures = 0;
        MfaEnabled = false;
        Touch();
    }

    public void UpdateBackupCodes(string backupCodesHash)
    {
        MfaBackupCodesHash = backupCodesHash;
        Touch();
    }
}
