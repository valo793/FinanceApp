using FinanceApp.Contracts.FinanceSync;

namespace FinanceApp.Application.Abstractions;

/// <summary>Finance Sync batch import (FS-02): dry_run, import, replay and status of one canonical batch.</summary>
public interface IImportBatchService
{
    Task<ImportResultDto> SubmitAsync(Guid userId, ImportBatchDocument batch, string mode, CancellationToken cancellationToken);

    Task<ImportResultDto> StatusAsync(Guid userId, string idempotencyKey, CancellationToken cancellationToken);
}
