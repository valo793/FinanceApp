using FinanceApp.Contracts.Recurring;

namespace FinanceApp.Application.Abstractions;

public interface IRecurringService
{
    Task<IReadOnlyCollection<RecurringDto>> ListAsync(Guid userId, CancellationToken cancellationToken);
    /// <summary>The dates the running recurrences will create entries on, from their next run, within the period.</summary>
    Task<IReadOnlyList<RecurringOccurrenceDto>> OccurrencesAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken cancellationToken);
    Task<RecurringDto> GetAsync(Guid userId, Guid id, CancellationToken cancellationToken);
    Task<RecurringDto> CreateAsync(Guid userId, CreateRecurringRequest request, CancellationToken cancellationToken);
    Task<RecurringDto> UpdateAsync(Guid userId, Guid id, UpdateRecurringRequest request, CancellationToken cancellationToken);
    Task PauseAsync(Guid userId, Guid id, CancellationToken cancellationToken);
    Task ResumeAsync(Guid userId, Guid id, CancellationToken cancellationToken);
}
