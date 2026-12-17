using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Auth;
using FinanceApp.Domain.Entities;
using FinanceApp.Api.Middleware;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FinanceApp.Infrastructure.Security;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Security.Cryptography;
using System.Text;

namespace FinanceApp.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
[EnableRateLimiting(RateLimits.Auth)]
public sealed class AuthController(
    FinanceDbContext dbContext,
    IPasswordHasher passwordHasher,
    ITokenService tokenService,
    IAuditService auditService,
    ICurrentUserContext currentUser,
    IValidator<LoginRequest> validator,
    MfaSecretProtector mfaSecrets,
    IConfiguration configuration) : ControllerBase
{
    // The same answer for a wrong password, an unknown e-mail and a blocked account, so it reveals none of them.
    private const string LoginRefused = "Credenciais inválidas ou acesso bloqueado por alguns minutos.";

    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        // Open unless the server sets Auth:AllowRegistration=false.
        if (!configuration.GetValue("Auth:AllowRegistration", true))
            return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails { Title = "O cadastro de contas está desativado neste servidor.", Status = 403 });

        await validator.ValidateAndThrowAsync(request, cancellationToken);

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var exists = await dbContext.Users.AnyAsync(x => x.Email == normalizedEmail, cancellationToken);
        if (exists)
            return Conflict(new ProblemDetails { Title = "E-mail já cadastrado.", Status = 409 });

        var user = new User(request.Email, passwordHasher.Hash(request.Password));
        var profile = new UserProfile(user.Id, request.Email.Split('@')[0]);
        var preference = new UserPreference(user.Id);
        dbContext.Users.Add(user);
        dbContext.UserProfiles.Add(profile);
        dbContext.UserPreferences.Add(preference);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            dbContext.ChangeTracker.Clear();
            if (await dbContext.Users.AsNoTracking().AnyAsync(x => x.Email == normalizedEmail, cancellationToken))
            {
                return Conflict(new ProblemDetails { Title = "E-mail já cadastrado.", Status = 409 });
            }

            throw;
        }

        // Seed default checking account
        var account = new Account(user.Id, "Conta principal", "checking", "BRL", 0m, true, true);
        dbContext.Accounts.Add(account);

        // Seed default wallet
        var wallet = new Wallet(user.Id, "Principal", "investment", "BRL");
        dbContext.Wallets.Add(wallet);
        await dbContext.SaveChangesAsync(cancellationToken);

        // Seed default income and expense categories
        var catSalario = new IncomeCategory(user.Id, "Salário", "#22C55E", "briefcase", true);
        var catDividendos = new IncomeCategory(user.Id, "Dividendos", "#3B82F6", "trending-up", true);
        dbContext.IncomeCategories.AddRange(catSalario, catDividendos);

        var catAlimentacao = new ExpenseCategory(user.Id, "Alimentação", "#EF4444", "shopping-cart", true);
        var catTransporte = new ExpenseCategory(user.Id, "Transporte", "#F59E0B", "car", true);
        dbContext.ExpenseCategories.AddRange(catAlimentacao, catTransporte);
        await dbContext.SaveChangesAsync(cancellationToken);

        await auditService.WriteAsync(user.Id, "auth.register", "user", user.Id, "success", "info", new { request.Email }, cancellationToken);

        return Ok(await StartSessionAsync(user, profile, request.DeviceName, cancellationToken));
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        await validator.ValidateAndThrowAsync(request, cancellationToken);

        var email = request.Email.Trim().ToLowerInvariant();
        var user = await dbContext.Users.FirstOrDefaultAsync(x => x.Email == email, cancellationToken);

        // Check lockout before validating password
        if (user is not null && user.IsLockedOut)
        {
            await auditService.WriteAsync(user.Id, "auth.login.locked", "user", user.Id, "denied", "warning", new { email }, cancellationToken);
            return Unauthorized(new ProblemDetails { Title = LoginRefused, Status = 401 });
        }

        if (user is null || !passwordHasher.Verify(user.PasswordHash, request.Password))
        {
            if (user is not null)
            {
                user.RegisterLoginFailure();
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            await auditService.WriteAsync(user?.Id, "auth.login.failed", "user", user?.Id, "failed", "warning", new { email }, cancellationToken);
            return Unauthorized(new ProblemDetails { Title = LoginRefused, Status = 401 });
        }

        user.RegisterLoginSuccess();
        var profile = await dbContext.UserProfiles.FirstAsync(x => x.UserId == user.Id, cancellationToken);

        if (user.MfaEnabled)
        {
            // Each password login opens one challenge, and only that one is accepted by login/mfa.
            var challengeId = user.StartMfaChallenge();
            await dbContext.SaveChangesAsync(cancellationToken);
            await auditService.WriteAsync(user.Id, "auth.login.mfa_pending", "user", user.Id, "success", "info", new { email }, cancellationToken);

            var challengeToken = tokenService.IssueChallengeToken(user.Id, user.Email, challengeId);

            return Ok(new LoginResponse
            {
                AccessToken = challengeToken,
                ChallengeToken = challengeToken,
                RefreshToken = string.Empty,
                ExpiresIn = 300,
                RequiresMfa = true,
                User = new CurrentUserDto
                {
                    Id = user.Id,
                    Email = user.Email,
                    FullName = profile.FullName,
                    Theme = "dark"
                }
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await auditService.WriteAsync(user.Id, "auth.login.success", "user", user.Id, "success", "info", new { email }, cancellationToken);

        return Ok(await StartSessionAsync(user, profile, request.DeviceName, cancellationToken));
    }

    [HttpPost("login/mfa")]
    public async Task<IActionResult> LoginMfa([FromBody] MfaVerifyRequest request, CancellationToken cancellationToken)
    {
        var principal = tokenService.ValidateChallengeToken(request.ChallengeToken);
        if (principal is null)
            return Unauthorized(new ProblemDetails { Title = "Token de desafio inválido ou expirado.", Status = 401 });

        var userIdStr = principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value 
                        ?? principal.FindFirst("sub")?.Value;
        if (!Guid.TryParse(userIdStr, out var userId))
            return Unauthorized();

        var user = await dbContext.Users.FirstOrDefaultAsync(x => x.Id == userId, cancellationToken);
        if (user is null || user.MfaSecret is null)
            return Unauthorized();

        // Only the challenge of the last password login, and only until it has had MaxMfaAttempts wrong codes.
        var challengeId = principal.FindFirst("jti")?.Value;
        if (!Guid.TryParse(challengeId, out var challenge) || !user.IsOpenMfaChallenge(challenge) || user.IsLockedOut)
            return Unauthorized(new ProblemDetails { Title = "Token de desafio inválido ou expirado. Entre com a senha de novo.", Status = 401 });

        var secret = mfaSecrets.Unprotect(user.MfaSecret);
        bool isMfaValid = secret is not null && TotpHelper.VerifyCode(secret, request.Code, DateTimeOffset.UtcNow);
        bool isBackupCodeUsed = false;

        if (!isMfaValid && !string.IsNullOrEmpty(user.MfaBackupCodesHash)
            && BackupCodes.Redeem(passwordHasher, user.MfaBackupCodesHash, request.Code) is { } remaining)
        {
            user.UpdateBackupCodes(remaining.Length > 0 ? remaining : null);
            isMfaValid = true;
            isBackupCodeUsed = true;
        }

        if (!isMfaValid)
        {
            user.RegisterMfaFailure();
            await dbContext.SaveChangesAsync(cancellationToken);
            await auditService.WriteAsync(user.Id, "auth.login.mfa.failed", "user", user.Id, "failed", "warning", new { }, cancellationToken);
            return Unauthorized(new ProblemDetails { Title = "Código MFA inválido.", Status = 401 });
        }

        user.CompleteMfaChallenge();
        // A secret stored in plain text by an older version, or under an older key, is encrypted again at its next use.
        if (secret is not null && mfaSecrets.NeedsUpgrade(user.MfaSecret))
            user.ReplaceMfaSecret(mfaSecrets.Protect(secret));

        if (isBackupCodeUsed)
        {
            await auditService.WriteAsync(user.Id, "auth.login.mfa.backup_used", "user", user.Id, "success", "info", new { }, cancellationToken);
        }

        user.RegisterLoginSuccess();
        var profile = await dbContext.UserProfiles.FirstAsync(x => x.UserId == user.Id, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await auditService.WriteAsync(user.Id, "auth.login.success", "user", user.Id, "success", "info", new { email = user.Email }, cancellationToken);

        return Ok(await StartSessionAsync(user, profile, "Desktop Client", cancellationToken));
    }

    [HttpGet("mfa/setup")]
    [Authorize]
    public async Task<IActionResult> SetupMfa(CancellationToken cancellationToken)
    {
        var user = await dbContext.Users.FirstAsync(x => x.Id == currentUser.UserId, cancellationToken);
        var secret = TotpHelper.GenerateSecretKey();
        var otpauth = TotpHelper.GetQrCodeUri("FinanceApp", user.Email, secret);

        // mfa/enable will accept only this secret, not one sent by the client.
        user.SetPendingMfaSecret(mfaSecrets.Protect(secret));
        await dbContext.SaveChangesAsync(cancellationToken);

        return Ok(new MfaSetupResponse { SecretKey = secret, OtpAuthUri = otpauth });
    }

    [HttpPost("mfa/enable")]
    [Authorize]
    public async Task<IActionResult> EnableMfa([FromBody] MfaEnableRequest request, CancellationToken cancellationToken)
    {
        var user = await dbContext.Users.FirstAsync(x => x.Id == currentUser.UserId, cancellationToken);

        if (user.MfaEnabled)
        {
            return Conflict(new ProblemDetails { Title = "MFA já está ativo. Desative antes de configurar de novo.", Status = 409 });
        }

        // The secret is the one mfa/setup generated for this user; request.SecretKey is ignored.
        var secret = user.MfaPendingSecret is { } pending ? mfaSecrets.Unprotect(pending) : null;
        if (secret is null)
        {
            return BadRequest(new ProblemDetails { Title = "Comece a configuração do MFA de novo.", Status = 400 });
        }

        if (!TotpHelper.VerifyCode(secret, request.Code, DateTimeOffset.UtcNow))
        {
            return BadRequest(new ProblemDetails { Title = "Código de verificação inválido.", Status = 400 });
        }

        var (backupCodes, backupCodesHash) = BackupCodes.Generate(passwordHasher);
        user.EnableMfa(mfaSecrets.Protect(secret), backupCodesHash);
        await dbContext.SaveChangesAsync(cancellationToken);
        await auditService.WriteAsync(user.Id, "auth.mfa.enabled", "user", user.Id, "success", "info", new { }, cancellationToken);

        return Ok(new MfaEnableResponse { BackupCodes = backupCodes });
    }

    [HttpPost("mfa/disable")]
    [Authorize]
    public async Task<IActionResult> DisableMfa([FromBody] MfaEnableRequest request, CancellationToken cancellationToken)
    {
        var user = await dbContext.Users.FirstAsync(x => x.Id == currentUser.UserId, cancellationToken);
        if (user.MfaSecret is null)
        {
            return BadRequest(new ProblemDetails { Title = "MFA não está ativo.", Status = 400 });
        }

        var secret = mfaSecrets.Unprotect(user.MfaSecret);
        if (secret is null || !TotpHelper.VerifyCode(secret, request.Code, DateTimeOffset.UtcNow))
        {
            return BadRequest(new ProblemDetails { Title = "Código de verificação inválido.", Status = 400 });
        }

        user.DisableMfa();
        await dbContext.SaveChangesAsync(cancellationToken);
        await auditService.WriteAsync(user.Id, "auth.mfa.disabled", "user", user.Id, "success", "info", new { }, cancellationToken);

        return Ok();
    }

    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        var hash = HashToken(request.RefreshToken);
        var session = await dbContext.Sessions.FirstOrDefaultAsync(x => x.RefreshTokenHash == hash, cancellationToken);

        // A refresh token that was already exchanged is being used a second time: one of the two holders stole it.
        // The whole family (every token that came from that login) stops working, so both must sign in again.
        if (session is { ReplacedBySessionId: not null })
        {
            await RevokeFamilyAsync(session.UserId, session.RefreshTokenFamilyId, cancellationToken);
            await auditService.WriteAsync(session.UserId, "auth.refresh.reused", "session", session.Id, "denied", "warning", new { }, cancellationToken);
            return Unauthorized(new ProblemDetails { Title = "Refresh token inválido ou expirado.", Status = 401 });
        }

        if (session is null || !session.IsValid)
            return Unauthorized(new ProblemDetails { Title = "Refresh token inválido ou expirado.", Status = 401 });

        var user = await dbContext.Users.FirstOrDefaultAsync(x => x.Id == session.UserId, cancellationToken);
        if (user is null)
            return Unauthorized(new ProblemDetails { Title = "Usuário não encontrado.", Status = 401 });

        var profile = await dbContext.UserProfiles.FirstAsync(x => x.UserId == user.Id, cancellationToken);

        // Rotate: revoke current session and create a new one
        var newTokens = tokenService.IssueTokens(user.Id, user.Email, profile.FullName, "dark", user.MfaEnabled, session.RefreshTokenFamilyId);
        var newHash = HashToken(newTokens.RefreshToken);
        var newSession = new Session(user.Id, newHash, DateTimeOffset.UtcNow.AddDays(7), session.DeviceName, familyId: session.RefreshTokenFamilyId);
        session.MarkReplaced(newSession.Id);
        dbContext.Sessions.Add(newSession);
        await dbContext.SaveChangesAsync(cancellationToken);

        return Ok(newTokens);
    }

    /// <summary>Ends the session of this device. A token from before sessions were told apart ends all of them.</summary>
    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var userId = Guid.Parse(User.FindFirst("sub")?.Value ?? Guid.Empty.ToString());
        if (Guid.TryParse(User.FindFirst(JwtTokenService.SessionFamilyClaim)?.Value, out var family))
            await RevokeFamilyAsync(userId, family, cancellationToken);
        else
            await RevokeAllAsync(userId, cancellationToken);
        return NoContent();
    }

    /// <summary>Ends the sessions of every device.</summary>
    [HttpPost("logout/all")]
    [Authorize]
    public async Task<IActionResult> LogoutAll(CancellationToken cancellationToken)
    {
        await RevokeAllAsync(Guid.Parse(User.FindFirst("sub")?.Value ?? Guid.Empty.ToString()), cancellationToken);
        return NoContent();
    }

    [HttpGet("sessions")]
    [Authorize]
    public async Task<IActionResult> Sessions(CancellationToken cancellationToken)
    {
        var userId = Guid.Parse(User.FindFirst("sub")?.Value ?? Guid.Empty.ToString());
        var sessions = await dbContext.Sessions
            .Where(x => x.UserId == userId && x.RevokedAt == null && x.ExpiresAt > DateTimeOffset.UtcNow)
            .OrderByDescending(x => x.LastActivityAt)
            .Select(x => new { x.Id, x.DeviceName, x.LastActivityAt, x.CreatedAt })
            .ToListAsync(cancellationToken);
        return Ok(sessions);
    }

    /// <summary>Issues the tokens of a new login, which starts a session family of its own.</summary>
    private async Task<LoginResponse> StartSessionAsync(User user, UserProfile profile, string? deviceName, CancellationToken cancellationToken)
    {
        var family = Guid.NewGuid();
        var tokens = tokenService.IssueTokens(user.Id, user.Email, profile.FullName, "dark", user.MfaEnabled, family);
        dbContext.Sessions.Add(new Session(user.Id, HashToken(tokens.RefreshToken), DateTimeOffset.UtcNow.AddDays(7), deviceName, familyId: family));
        await dbContext.SaveChangesAsync(cancellationToken);
        return tokens;
    }

    private async Task RevokeFamilyAsync(Guid userId, Guid family, CancellationToken cancellationToken)
    {
        var sessions = await dbContext.Sessions
            .Where(x => x.UserId == userId && x.RefreshTokenFamilyId == family && x.RevokedAt == null)
            .ToListAsync(cancellationToken);
        foreach (var s in sessions) s.Revoke();
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task RevokeAllAsync(Guid userId, CancellationToken cancellationToken)
    {
        var sessions = await dbContext.Sessions.Where(x => x.UserId == userId && x.RevokedAt == null).ToListAsync(cancellationToken);
        foreach (var s in sessions) s.Revoke();
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static string HashToken(string token)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToBase64String(bytes);
    }
}

public sealed class RefreshTokenRequest
{
    public required string RefreshToken { get; init; }
}
