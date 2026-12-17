using FinanceApp.Api.Controllers;
using FinanceApp.Application.Abstractions;
using FinanceApp.Application.Validation;
using FinanceApp.Contracts.Auth;
using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceApp.UnitTests;

public sealed class AuthControllerTests
{
    [Fact]
    public async Task Register_existing_email_is_rejected_case_insensitively()
    {
        await using var dbContext = CreateDbContext();
        dbContext.Users.Add(new User("existing@example.test", "stored-hash"));
        await dbContext.SaveChangesAsync();

        var controller = new AuthController(
            dbContext,
            new StubPasswordHasher(),
            new StubTokenService(),
            new StubAuditService(),
            new StubCurrentUserContext(),
            new LoginRequestValidator(),
            new FinanceApp.Infrastructure.Security.MfaSecretProtector(Settings),
            Settings);

        var result = await controller.Register(new LoginRequest
        {
            Email = "EXISTING@EXAMPLE.TEST",
            Password = "StrongPassword123!",
            DeviceName = "tests"
        }, CancellationToken.None);

        var conflict = result.Should().BeOfType<ConflictObjectResult>().Subject;
        conflict.StatusCode.Should().Be(409);
        conflict.Value.Should().BeOfType<ProblemDetails>()
            .Which.Title.Should().Be("E-mail já cadastrado.");
        (await dbContext.Users.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Register_creates_no_fictitious_financial_data()
    {
        await using var dbContext = CreateDbContext();
        var controller = new AuthController(
            dbContext,
            new StubPasswordHasher(),
            new StubTokenService(),
            new StubAuditService(),
            new StubCurrentUserContext(),
            new LoginRequestValidator(),
            new FinanceApp.Infrastructure.Security.MfaSecretProtector(Settings),
            Settings);

        await controller.Register(new LoginRequest { Email = "new@example.test", Password = "StrongPassword123!", DeviceName = "tests" }, CancellationToken.None);

        (await dbContext.Investments.AnyAsync()).Should().BeFalse();
        (await dbContext.Transactions.AnyAsync()).Should().BeFalse();
        (await dbContext.BalanceSnapshots.AnyAsync()).Should().BeFalse();
        (await dbContext.Accounts.SingleAsync()).CurrentBalanceCached.Should().Be(0m);
    }

    [Fact]
    public async Task Enabling_mfa_again_cannot_replace_the_active_second_factor()
    {
        await using var dbContext = CreateDbContext();
        var user = new User("mfa@example.test", "stored-hash");
        user.EnableMfa("JBSWY3DPEHPK3PXP", "existing-backup-hashes");
        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync();

        var controller = new AuthController(
            dbContext,
            new StubPasswordHasher(),
            new StubTokenService(),
            new StubAuditService(),
            new StubCurrentUserContext(user.Id),
            new LoginRequestValidator(),
            new FinanceApp.Infrastructure.Security.MfaSecretProtector(Settings),
            Settings);

        var attackerSecret = "KRSXG5CTMVRXEZLU";
        var code = FinanceApp.Infrastructure.Security.TotpHelper.GenerateCode(attackerSecret, DateTimeOffset.UtcNow);
        var result = await controller.EnableMfa(new MfaEnableRequest { SecretKey = attackerSecret, Code = code }, CancellationToken.None);

        result.Should().BeOfType<ConflictObjectResult>().Which.StatusCode.Should().Be(409);
        var stored = await dbContext.Users.SingleAsync();
        stored.MfaSecret.Should().Be("JBSWY3DPEHPK3PXP");
        stored.MfaBackupCodesHash.Should().Be("existing-backup-hashes");
    }

    private static readonly Microsoft.Extensions.Configuration.IConfiguration Settings =
        Microsoft.Extensions.Configuration.MemoryConfigurationBuilderExtensions.AddInMemoryCollection(
            new Microsoft.Extensions.Configuration.ConfigurationBuilder(),
            new Dictionary<string, string?> { ["Jwt:SigningKey"] = "unit-test-signing-key-0123456789-abcdef" }).Build();

    private static FinanceDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase($"auth-controller-{Guid.NewGuid()}")
            .Options;
        return new FinanceDbContext(options);
    }

    private sealed class StubPasswordHasher : IPasswordHasher
    {
        public string Hash(string password) => "hash";
        public bool Verify(string hash, string password) => true;
    }

    private sealed class StubTokenService : ITokenService
    {
        public LoginResponse IssueTokens(Guid userId, string email, string fullName, string theme, bool mfaEnabled = false, Guid? sessionFamily = null) =>
            new()
            {
                AccessToken = "access",
                RefreshToken = "refresh",
                ExpiresIn = 300,
                User = new CurrentUserDto
                {
                    Id = userId,
                    Email = email,
                    FullName = fullName,
                    Theme = theme,
                    MfaEnabled = mfaEnabled
                }
            };

        public string IssueChallengeToken(Guid userId, string email, Guid? challengeId = null) => "challenge";
        public System.Security.Claims.ClaimsPrincipal? ValidateChallengeToken(string token) => null;
    }

    private sealed class StubAuditService : IAuditService
    {
        public Task WriteAsync(
            Guid? userId,
            string actionCode,
            string resourceType,
            Guid? resourceId,
            string result,
            string severity,
            object context,
            CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class StubCurrentUserContext(Guid userId = default) : ICurrentUserContext
    {
        public Guid UserId => userId;
        public string? Email => null;
        public bool IsAuthenticated => false;
    }
}
