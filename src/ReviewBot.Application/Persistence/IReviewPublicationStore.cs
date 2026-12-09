using ReviewBot.Contracts;

namespace ReviewBot.Application.Persistence;

public interface IReviewPublicationStore
{
    Task<bool> TryStageAsync(
        ReviewResult result,
        Guid leaseToken,
        DateTime nowUtc,
        CancellationToken cancellationToken);

    // null: geçerli lease var fakat henüz kaydedilmiş sonuç yok.
    // Geçersiz lease: exception.
    Task<ReviewResult?> LoadStagedAsync(
        Guid reviewRunId,
        Guid leaseToken,
        DateTime nowUtc,
        CancellationToken cancellationToken);
}