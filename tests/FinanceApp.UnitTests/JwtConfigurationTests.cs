using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace FinanceApp.UnitTests;

public sealed class JwtConfigurationTests
{
    [Fact]
    public void Token_issuance_must_fail_when_signing_key_is_missing()
    {
        var service = new JwtTokenService(CreateConfiguration(null));

        var action = () => service.IssueTokens(Guid.NewGuid(), "user@example.test", "User", "dark");

        action.Should().Throw<InvalidOperationException>()
            .WithMessage("*Jwt:SigningKey*");
    }

    [Fact]
    public void Token_issuance_must_fail_when_signing_key_is_too_short()
    {
        var service = new JwtTokenService(CreateConfiguration("short-key"));

        var action = () => service.IssueTokens(Guid.NewGuid(), "user@example.test", "User", "dark");

        action.Should().Throw<InvalidOperationException>()
            .WithMessage("*at least 32*");
    }

    private static IConfiguration CreateConfiguration(string? signingKey)
    {
        var values = new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = "FinanceApp.Tests",
            ["Jwt:Audience"] = "FinanceApp.Tests",
            ["Jwt:SigningKey"] = signingKey
        };
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}
