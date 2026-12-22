using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.FinanceSync;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FinanceApp.Api.Controllers;

/// <summary>
/// Finance Sync batch import (FS-02). Off unless FinanceSync:Import:Enabled is true, so a deploy exposes nothing new
/// until the import is switched on. The batch is always imported for the signed-in user.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/sync/import-batches")]
public sealed class SyncController(IImportBatchService imports, ICurrentUserContext currentUser, IAuditService auditService, IConfiguration configuration) : ControllerBase
{
    private bool Enabled => configuration.GetValue("FinanceSync:Import:Enabled", false);

    /// <summary>mode: dry_run (plan only), import (default), replay (stored result only, 404 when unknown).</summary>
    [HttpPost]
    [RequestSizeLimit(8 * 1024 * 1024)]
    public async Task<IActionResult> Submit([FromBody] ImportBatchDocument batch, [FromQuery] string mode = "import", CancellationToken cancellationToken = default)
    {
        if (!Enabled)
            return NotFound();
        var result = await imports.SubmitAsync(currentUser.UserId, batch, mode, cancellationToken);
        if (mode == "import" && !result.Replayed)
            await auditService.WriteAsync(currentUser.UserId, "sync.import", "import_batch", result.BatchId ?? Guid.Empty, result.Status, "info",
                new { result.Status, result.Inserted, result.Skipped, result.Linked, Reasons = result.Reasons.Count }, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{idempotencyKey}")]
    public async Task<IActionResult> Status(string idempotencyKey, CancellationToken cancellationToken) =>
        Enabled ? Ok(await imports.StatusAsync(currentUser.UserId, idempotencyKey, cancellationToken)) : NotFound();
}
