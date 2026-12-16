using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using FinanceApp.Api.Controllers;
using FinanceApp.Application.Abstractions;
using FinanceApp.Application.Validation;
using FinanceApp.Contracts.Auth;
using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Security;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace FinanceApp.UnitTests;

/// <summary>FI00 findings SEC-02, SEC-04, SEC-05, SEC-06, SEC-07 and SEC-15.</summary>
public sealed class AuthHardeningTests : IAsyncDisposable
{
    private const string Email = "dona@example.test";
    private const string Password = "uma-senha-bem-longa";
    private static readonly IPasswordHasher Hasher = new Pbkdf2PasswordHasher();

    private readonly FinanceDbContext _db = new(new DbContextOptionsBuilder<FinanceDbContext>()
        .UseInMemoryDatabase($"auth-hardening-{Guid.NewGuid()}").Options);

    // ---- MFA challenge ---------------------------------------------------------------------------

    [Fact]
    public async Task After_five_wrong_codes_the_challenge_no_longer_accepts_even_the_right_one()
    {
        const string secret = "JBSWY3DPEHPK3PXP";
        await SeedUserAsync(mfaSecret: secret);
        var challenge = await ChallengeAsync();

        for (var i = 0; i < 5; i++)
            (await Controller().LoginMfa(new MfaVerifyRequest { ChallengeToken = challenge, Code = "000000" }, default))
                .Should().BeOfType<UnauthorizedObjectResult>();

        var right = await Controller().LoginMfa(new MfaVerifyRequest { ChallengeToken = challenge, Code = Code(secret) }, default);
        right.Should().BeOfType<UnauthorizedObjectResult>();

        var again = await ChallengeAsync();
        (await Controller().LoginMfa(new MfaVerifyRequest { ChallengeToken = again, Code = Code(secret) }, default))
            .Should().BeOfType<OkObjectResult>("a new password login opens a new challenge");
    }

    [Fact]
    public async Task An_older_challenge_stops_working_when_a_new_login_starts()
    {
        const string secret = "JBSWY3DPEHPK3PXP";
        await SeedUserAsync(mfaSecret: secret);
        var first = await ChallengeAsync();
        await ChallengeAsync();

        (await Controller().LoginMfa(new MfaVerifyRequest { ChallengeToken = first, Code = Code(secret) }, default))
            .Should().BeOfType<UnauthorizedObjectResult>();
    }

    // ---- MFA secret and backup codes -------------------------------------------------------------

    [Fact]
    public async Task Enabling_mfa_uses_the_secret_from_setup_and_stores_it_encrypted()
    {
        var user = await SeedUserAsync();
        var setup = (MfaSetupResponse)((OkObjectResult)await Controller(user.Id).SetupMfa(default)).Value!;

        const string attacker = "KRSXG5CTMVRXEZLU";
        (await Controller(user.Id).EnableMfa(new MfaEnableRequest { SecretKey = attacker, Code = Code(attacker) }, default))
            .Should().BeOfType<BadRequestObjectResult>("only the secret the server generated counts");

        var enabled = await Controller(user.Id).EnableMfa(new MfaEnableRequest { SecretKey = "", Code = Code(setup.SecretKey) }, default);
        enabled.Should().BeOfType<OkObjectResult>();

        var stored = await _db.Users.AsNoTracking().SingleAsync();
        stored.MfaEnabled.Should().BeTrue();
        stored.MfaSecret.Should().StartWith("v1:").And.NotContain(setup.SecretKey);
        stored.MfaPendingSecret.Should().BeNull();
    }

    [Fact]
    public async Task Backup_codes_are_long_hashed_with_salt_and_work_once()
    {
        var user = await SeedUserAsync();
        var setup = (MfaSetupResponse)((OkObjectResult)await Controller(user.Id).SetupMfa(default)).Value!;
        var enabled = (OkObjectResult)await Controller(user.Id).EnableMfa(new MfaEnableRequest { SecretKey = "", Code = Code(setup.SecretKey) }, default);
        var codes = (IReadOnlyList<string>)enabled.Value!.GetType().GetProperty("BackupCodes")!.GetValue(enabled.Value)!;

        codes.Should().HaveCount(8).And.OnlyContain(c => System.Text.RegularExpressions.Regex.IsMatch(c, "^[A-Z2-9]{5}-[A-Z2-9]{5}$"));
        var stored = (await _db.Users.AsNoTracking().SingleAsync()).MfaBackupCodesHash!;
        codes.Should().OnlyContain(c => !stored.Contains(c.Replace("-", "")));

        (await Controller().LoginMfa(new MfaVerifyRequest { ChallengeToken = await ChallengeAsync(), Code = codes[3].ToLowerInvariant() }, default))
            .Should().BeOfType<OkObjectResult>();
        (await Controller().LoginMfa(new MfaVerifyRequest { ChallengeToken = await ChallengeAsync(), Code = codes[3] }, default))
            .Should().BeOfType<UnauthorizedObjectResult>("a backup code works once");
    }

    [Fact]
    public async Task What_older_versions_stored_still_works_and_the_secret_gets_encrypted()
    {
        const string secret = "JBSWY3DPEHPK3PXP";
        var legacyCode = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes("12345678")));
        await SeedUserAsync(mfaSecret: secret, backupCodes: legacyCode + "," + legacyCode.Replace('A', 'B'));

        (await Controller().LoginMfa(new MfaVerifyRequest { ChallengeToken = await ChallengeAsync(), Code = "12345678" }, default))
            .Should().BeOfType<OkObjectResult>();
        var stored = await _db.Users.AsNoTracking().SingleAsync();
        stored.MfaSecret.Should().StartWith("v1:");

        (await Controller().LoginMfa(new MfaVerifyRequest { ChallengeToken = await ChallengeAsync(), Code = Code(secret) }, default))
            .Should().BeOfType<OkObjectResult>("the encrypted secret is the same secret");
    }

    [Fact]
    public void A_dedicated_key_added_later_still_reads_what_the_signing_key_encrypted()
    {
        var before = new MfaSecretProtector(Configuration());
        var stored = before.Protect("JBSWY3DPEHPK3PXP");
        var after = new MfaSecretProtector(Configuration(new() { ["Security:MfaEncryptionKey"] = "a-dedicated-mfa-key-0123456789-abcdefgh" }));

        after.Unprotect(stored).Should().Be("JBSWY3DPEHPK3PXP");
        before.Unprotect(after.Protect("JBSWY3DPEHPK3PXP")).Should().BeNull("the new key encrypts from then on");
        after.NeedsUpgrade(stored).Should().BeTrue();
        after.NeedsUpgrade(after.Protect("JBSWY3DPEHPK3PXP")).Should().BeFalse();
        after.NeedsUpgrade("JBSWY3DPEHPK3PXP").Should().BeTrue("a plain secret from before encryption");
    }

    // ---- refresh tokens and logout ---------------------------------------------------------------

    [Fact]
    public async Task A_refresh_token_used_twice_ends_every_session_of_that_login()
    {
        await SeedUserAsync();
        var first = await LoginAsync();
        var second = Tokens(await Controller().Refresh(new RefreshTokenRequest { RefreshToken = first.RefreshToken }, default));

        (await Controller().Refresh(new RefreshTokenRequest { RefreshToken = first.RefreshToken }, default))
            .Should().BeOfType<UnauthorizedObjectResult>();
        (await Controller().Refresh(new RefreshTokenRequest { RefreshToken = second.RefreshToken }, default))
            .Should().BeOfType<UnauthorizedObjectResult>("the thief's token dies with the owner's");
    }

    [Fact]
    public async Task Signing_out_ends_only_the_session_of_this_device()
    {
        await SeedUserAsync();
        var laptop = await LoginAsync();
        var desktop = await LoginAsync();

        var controller = Controller();
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Principal(laptop.AccessToken) } };
        await controller.Logout(default);

        (await Controller().Refresh(new RefreshTokenRequest { RefreshToken = laptop.RefreshToken }, default))
            .Should().BeOfType<UnauthorizedObjectResult>();
        (await Controller().Refresh(new RefreshTokenRequest { RefreshToken = desktop.RefreshToken }, default))
            .Should().BeOfType<OkObjectResult>();
    }

    // ---- login answers and registration ----------------------------------------------------------

    [Fact]
    public async Task Unknown_email_wrong_password_and_blocked_account_get_the_same_answer()
    {
        await SeedUserAsync();
        string Title(IActionResult result) => ((ProblemDetails)((UnauthorizedObjectResult)result).Value!).Title!;

        var unknown = Title(await Controller().Login(new LoginRequest { Email = "ninguem@example.test", Password = Password }, default));
        var wrong = Title(await Controller().Login(new LoginRequest { Email = Email, Password = "senha-errada-123" }, default));
        for (var i = 0; i < 5; i++)
            await Controller().Login(new LoginRequest { Email = Email, Password = "senha-errada-123" }, default);
        var blocked = Title(await Controller().Login(new LoginRequest { Email = Email, Password = Password }, default));

        new[] { unknown, wrong, blocked }.Distinct().Should().ContainSingle();
    }

    [Fact]
    public void The_lockout_grows_from_one_minute_and_stops_at_fifteen()
    {
        var user = new User(Email, "hash");
        var waits = new List<double>();
        for (var i = 0; i < 10; i++)
        {
            user.RegisterLoginFailure();
            if (user.LockoutUntil is { } until) waits.Add(Math.Round((until - DateTimeOffset.UtcNow).TotalMinutes));
        }

        waits.Should().Equal(1, 2, 4, 8, 15, 15);
    }

    [Fact]
    public async Task Registration_is_open_unless_the_server_turns_it_off()
    {
        var request = new LoginRequest { Email = "nova@example.test", Password = Password };

        (await Controller(settings: new() { ["Auth:AllowRegistration"] = "false" }).Register(request, default))
            .Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(403);
        (await Controller().Register(request, default)).Should().BeOfType<OkObjectResult>();
        (await _db.Users.SingleAsync()).PasswordHashVersion.Should().Be("pbkdf2-v3");
    }

    // ---- helpers ---------------------------------------------------------------------------------

    private static IConfiguration Configuration(Dictionary<string, string?>? extra = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = "FinanceApp.Tests",
            ["Jwt:Audience"] = "FinanceApp.Tests",
            ["Jwt:SigningKey"] = "unit-test-signing-key-0123456789-abcdef"
        }.Concat(extra ?? [])).Build();

    private AuthController Controller(Guid userId = default, Dictionary<string, string?>? settings = null)
    {
        var configuration = Configuration(settings);
        return new AuthController(_db, Hasher, new JwtTokenService(configuration), new NoAudit(), new CurrentUser(userId),
            new LoginRequestValidator(), new MfaSecretProtector(configuration), configuration);
    }

    private async Task<User> SeedUserAsync(string? mfaSecret = null, string? backupCodes = null)
    {
        var user = new User(Email, Hasher.Hash(Password));
        if (mfaSecret is not null) user.EnableMfa(mfaSecret, backupCodes ?? "");
        _db.AddRange(user, new UserProfile(user.Id, "Dona"));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return user;
    }

    private async Task<string> ChallengeAsync()
    {
        var login = Tokens(await Controller().Login(new LoginRequest { Email = Email, Password = Password }, default));
        login.RequiresMfa.Should().BeTrue();
        return login.ChallengeToken!;
    }

    private async Task<LoginResponse> LoginAsync() =>
        Tokens(await Controller().Login(new LoginRequest { Email = Email, Password = Password, DeviceName = "teste" }, default));

    private static LoginResponse Tokens(IActionResult result) => (LoginResponse)((OkObjectResult)result).Value!;

    private static string Code(string secret) => TotpHelper.GenerateCode(secret, DateTimeOffset.UtcNow);

    private static ClaimsPrincipal Principal(string accessToken) =>
        new(new ClaimsIdentity(new JwtSecurityTokenHandler().ReadJwtToken(accessToken).Claims, "Bearer"));

    private sealed class NoAudit : IAuditService
    {
        public Task WriteAsync(Guid? userId, string actionCode, string resourceType, Guid? resourceId, string result, string severity, object context, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class CurrentUser(Guid userId) : ICurrentUserContext
    {
        public Guid UserId => userId;
        public string? Email => null;
        public bool IsAuthenticated => userId != Guid.Empty;
    }

    public async ValueTask DisposeAsync() => await _db.DisposeAsync();
}
