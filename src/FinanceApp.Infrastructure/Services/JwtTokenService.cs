using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace FinanceApp.Infrastructure.Services;

public sealed class JwtTokenService(IConfiguration configuration) : ITokenService
{
    public const string MfaPendingClaim = "mfa_pending";
    public const string SessionFamilyClaim = "sid";

    // The challenge has its own audience, so no route that expects an access token accepts it.
    public static string ChallengeAudience(string audience) => audience + ":mfa-challenge";

    // Same parameters the API's bearer scheme uses for every protected route.
    public static TokenValidationParameters AccessTokenValidation(string issuer, string audience, string signingKey) => new()
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateIssuerSigningKey = true,
        ValidateLifetime = true,
        ValidIssuer = issuer,
        ValidAudience = audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
        NameClaimType = "sub",
        ClockSkew = TimeSpan.FromSeconds(30)
    };

    public LoginResponse IssueTokens(Guid userId, string email, string fullName, string theme, bool mfaEnabled = false, Guid? sessionFamily = null)
    {
        var key = GetRequiredSetting("Jwt:SigningKey");
        var issuer = GetRequiredSetting("Jwt:Issuer");
        var audience = GetRequiredSetting("Jwt:Audience");
        var expiresIn = int.TryParse(configuration["Jwt:AccessTokenSeconds"], out var seconds) ? seconds : 900;

        var tokenHandler = new JwtSecurityTokenHandler();
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Expires = DateTime.UtcNow.AddSeconds(expiresIn),
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, email),
                new Claim("name", fullName),
                .. (sessionFamily is { } family ? new[] { new Claim(SessionFamilyClaim, family.ToString()) } : [])
            ]),
            SigningCredentials = credentials
        };

        var token = tokenHandler.CreateToken(descriptor);

        return new LoginResponse
        {
            AccessToken = tokenHandler.WriteToken(token),
            ExpiresIn = expiresIn,
            RefreshToken = Convert.ToBase64String(Guid.NewGuid().ToByteArray()) + Convert.ToBase64String(Guid.NewGuid().ToByteArray()),
            RequiresMfa = false,
            User = new CurrentUserDto
            {
                Id = userId,
                Email = email,
                FullName = fullName,
                Theme = theme,
                MfaEnabled = mfaEnabled
            }
        };
    }

    public string IssueChallengeToken(Guid userId, string email, Guid? challengeId = null)
    {
        var key = GetRequiredSetting("Jwt:SigningKey");
        var issuer = GetRequiredSetting("Jwt:Issuer");
        var audience = ChallengeAudience(GetRequiredSetting("Jwt:Audience"));

        var tokenHandler = new JwtSecurityTokenHandler();
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, email),
                new Claim(MfaPendingClaim, "true"),
                new Claim(JwtRegisteredClaimNames.Jti, (challengeId ?? Guid.NewGuid()).ToString())
            ]),
            SigningCredentials = credentials
        };

        var token = tokenHandler.CreateToken(descriptor);
        return tokenHandler.WriteToken(token);
    }

    public ClaimsPrincipal? ValidateChallengeToken(string token)
    {
        var key = GetRequiredSetting("Jwt:SigningKey");
        var issuer = GetRequiredSetting("Jwt:Issuer");
        var audience = ChallengeAudience(GetRequiredSetting("Jwt:Audience"));

        var tokenHandler = new JwtSecurityTokenHandler();
        try
        {
            var principal = tokenHandler.ValidateToken(token, new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
                ValidateIssuer = true,
                ValidIssuer = issuer,
                ValidateAudience = true,
                ValidAudience = audience,
                ClockSkew = TimeSpan.Zero
            }, out var validatedToken);

            var mfaPending = principal.FindFirst(MfaPendingClaim)?.Value;
            if (mfaPending == "true") return principal;
        }
        catch
        {
            // Invalid token
        }
        return null;
    }

    private string GetRequiredSetting(string key)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"Required JWT configuration '{key}' is missing.");
        }

        if (key == "Jwt:SigningKey" && Encoding.UTF8.GetByteCount(value) < 32)
        {
            throw new InvalidOperationException("JWT signing key must contain at least 32 UTF-8 bytes.");
        }

        return value;
    }
}
