using FinanceApp.Contracts.Auth;

namespace FinanceApp.Application.Abstractions;

public interface ITokenService
{
    /// <param name="sessionFamily">Put in the token as "sid", so logout ends only this device's session.</param>
    LoginResponse IssueTokens(Guid userId, string email, string fullName, string theme, bool mfaEnabled = false, Guid? sessionFamily = null);

    /// <param name="challengeId">Put in the token as "jti"; login/mfa accepts it only while the user's challenge is open.</param>
    string IssueChallengeToken(Guid userId, string email, Guid? challengeId = null);
    System.Security.Claims.ClaimsPrincipal? ValidateChallengeToken(string token);
}
