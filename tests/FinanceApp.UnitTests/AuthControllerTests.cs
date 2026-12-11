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
            new LoginRequestValidator());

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
            new LoginRequestValidator());

        await controller.Register(new LoginRequest { Email = "new@example.test", Password = "StrongPassword123!", DeviceName = "tests" }, CancellationToken.None);

        (await dbContext.Investments.AnyAsync()).Should().BeFalse();
        (await dbContext.Transactions.AnyAsync()).Should().BeFalse();
        (await dbContext.BalanceSnapshots.AnyAsync()).Should().BeFalse();
        (await dbContext.Accounts.SingleAsync()).CurrentBalanceCached.Should().Be(0m);
    }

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
        public LoginResponse IssueTokens(Guid userId, string email, string fullName, string theme, bool mfaEnabled = false) =>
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

        public string IssueChallengeToken(Guid userId, string email) => "challenge";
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

    private sealed class StubCurrentUserContext : ICurrentUserContext
    {
        public Guid UserId => Guid.Empty;
        public string? Email => null;
        public bool IsAuthenticated => false;
    }
}
