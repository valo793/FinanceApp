using System.IdentityModel.Tokens.Jwt;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace FinanceApp.UnitTests;

// SEC-01: the token handed out after the password step must not work as an access token.
public sealed class MfaChallengeTokenTests
{
    private const string Issuer = "FinanceApp.Tests";
    private const string Audience = "FinanceApp.Tests";
    private const string Key = "unit-test-signing-key-0123456789-abcdef";

    private readonly JwtTokenService _service = new(Configuration());

    [Fact]
    public void A_challenge_token_is_refused_where_an_access_token_is_expected()
    {
        var challenge = _service.IssueChallengeToken(Guid.NewGuid(), "user@example.test");

        var validate = () => new JwtSecurityTokenHandler().ValidateToken(
            challenge, JwtTokenService.AccessTokenValidation(Issuer, Audience, Key), out _);

        validate.Should().Throw<SecurityTokenException>();
    }

    [Fact]
    public void An_access_token_is_still_accepted_where_an_access_token_is_expected()
    {
        var access = _service.IssueTokens(Guid.NewGuid(), "user@example.test", "User", "dark").AccessToken;

        var principal = new JwtSecurityTokenHandler().ValidateToken(
            access, JwtTokenService.AccessTokenValidation(Issuer, Audience, Key), out _);

        principal.Identity!.IsAuthenticated.Should().BeTrue();
    }

    [Fact]
    public void Only_a_challenge_token_completes_the_second_factor()
    {
        var userId = Guid.NewGuid();
        var challenge = _service.IssueChallengeToken(userId, "user@example.test");
        var access = _service.IssueTokens(userId, "user@example.test", "User", "dark").AccessToken;

        _service.ValidateChallengeToken(challenge).Should().NotBeNull();
        _service.ValidateChallengeToken(access).Should().BeNull();
    }

    [Fact]
    public void A_token_carrying_the_pending_claim_is_recognised()
    {
        var challenge = new JwtSecurityTokenHandler().ReadJwtToken(
            _service.IssueChallengeToken(Guid.NewGuid(), "user@example.test"));

        challenge.Claims.Should().Contain(c => c.Type == JwtTokenService.MfaPendingClaim && c.Value == "true");
        challenge.Audiences.Should().NotContain(Audience);
    }

    private static IConfiguration Configuration() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = Issuer,
            ["Jwt:Audience"] = Audience,
            ["Jwt:SigningKey"] = Key
        }).Build();
}
