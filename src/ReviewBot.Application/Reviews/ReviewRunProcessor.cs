using Microsoft.Extensions.Logging;
using ReviewBot.Application.Analysis;
using ReviewBot.Application.GitHub;
using ReviewBot.Application.Persistence;
using ReviewBot.Contracts;

namespace ReviewBot.Application.Reviews;

public sealed record ReviewProcessingOptions
{
    public TimeSpan LeaseDuration { get; init; } = TimeSpan.FromMinutes(5);
    public int MaxAttempts { get; init; } = 3;
    public TimeSpan BaseRetryDelay { get; init; } = TimeSpan.FromSeconds(30);
    public required AnalysisSettings AnalysisSettings { get; init; }

    // Örn: "https://reviewbot.example.com/review.html?id={reviewId}".
    // Boşsa Check Run ayrıntı bağlantısı PR sayfasına gider.
    public string? ReviewDetailsUrlTemplate { get; init; }
}

public enum ReviewProcessingOutcome
{
    Idle,
    Completed,
    RetryScheduled,
    Failed,
    LeaseLost
}

// Kuyruktan bir incelemeyi alıp uçtan uca işler:
// claim -> Check Run in_progress -> hazırlık -> analiz -> sonucu geçici
// kaydet -> Check Run + PR özeti -> MySQL'de tamamla.
// Her adım tekrar çalıştırılabilir; worker yarıda kalırsa bir sonraki
// deneme kaydedilmiş sonuçtan yayınlamaya devam eder.
public sealed class ReviewRunProcessor(
    IReviewRunQueue queue,
    IReviewRunContextStore contextStore,
    IGitHubCheckRunPublisher checkRuns,
    IReviewCheckRunStore checkRunStore,
    IReviewPreparationCoordinator preparation,
    IReviewAnalyzer analyzer,
    IReviewPublicationStore publicationStore,
    IGitHubPullRequestCommentPublisher comments,
    IReviewResultStore resultStore,
    TimeProvider timeProvider,
    ReviewProcessingOptions options,
    ILogger<ReviewRunProcessor> logger,
    ReviewMetrics? metrics = null)
{
    public async Task<ReviewProcessingOutcome> ProcessNextAsync(
        CancellationToken stoppingToken)
    {
        var leased = await queue.TryClaimAsync(
            UtcNow(), options.LeaseDuration, stoppingToken);

        if (leased is null)
            return ReviewProcessingOutcome.Idle;

        var startedAt = timeProvider.GetTimestamp();

        using var scope = logger.BeginScope(new Dictionary<string, object>
        {
            ["reviewId"] = leased.ReviewRunId,
            ["headSha"] = leased.HeadSha,
            ["attempt"] = leased.AttemptCount
        });

        logger.LogInformation(
            "İnceleme alındı (deneme {Attempt}, devralındı: {Reclaimed}).",
            leased.AttemptCount, leased.WasReclaimed);

        using var leaseCts =
            CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);

        var lease = new LeaseState();
        var progress = new Progress();
        var heartbeat = KeepLeaseAliveAsync(leased, lease, leaseCts);

        try
        {
            var outcome = await ProcessLeasedAsync(
                leased, progress, leaseCts.Token);

            logger.LogInformation("İnceleme sonucu: {Outcome}.", outcome);
            return Finished(outcome, startedAt);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Kapanış: lease süresi dolunca başka bir worker devralır.
            throw;
        }
        catch (Exception) when (lease.Lost)
        {
            logger.LogWarning("Lease kaybedildi; inceleme bırakıldı.");
            return Finished(ReviewProcessingOutcome.LeaseLost, startedAt);
        }
        catch (Exception error)
        {
            return Finished(
                await HandleFailureAsync(leased, progress, error), startedAt);
        }
        finally
        {
            await leaseCts.CancelAsync();

            try
            {
                await heartbeat;
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private ReviewProcessingOutcome Finished(
        ReviewProcessingOutcome outcome,
        long startedAt)
    {
        metrics?.ReviewFinished(outcome, timeProvider.GetElapsedTime(startedAt));
        return outcome;
    }

    private async Task<ReviewProcessingOutcome> ProcessLeasedAsync(
        LeasedReviewRun leased,
        Progress progress,
        CancellationToken cancellationToken)
    {
        var context = await contextStore.GetAsync(
            leased.ReviewRunId, cancellationToken)
            ?? throw new InvalidOperationException(
                "İnceleme bağlamı (repository/PR) bulunamadı.");

        progress.Context = context;

        // Rapor: loglar repository ve PR bilgisini de taşır.
        using var contextScope = logger.BeginScope(new Dictionary<string, object>
        {
            ["repository"] = $"{context.Repository.Owner}/{context.Repository.Name}",
            ["pullNumber"] = context.PullRequest.Number
        });

        // PR'a yeni commit geldiyse eski head'i incelemeyiz; yeni commit
        // için webhook zaten ayrı bir inceleme kuyruğa aldı.
        if (!string.Equals(
                context.CurrentPullRequestHeadSha,
                leased.HeadSha,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new GitHubPullRequestReadException("PR_HEAD_CHANGED");
        }

        var owner = context.Repository.Owner;
        var repository = context.Repository.Name;

        var check = await checkRuns.StartAsync(
            context.InstallationId,
            owner,
            repository,
            leased.HeadSha,
            leased.ReviewRunId,
            cancellationToken);

        if (!await checkRunStore.TryAttachAsync(
                leased.ReviewRunId,
                leased.LeaseToken,
                check.Id,
                check.Url,
                UtcNow(),
                cancellationToken))
        {
            return ReviewProcessingOutcome.LeaseLost;
        }

        progress.CheckRunId = check.Id;

        var result = await publicationStore.LoadStagedAsync(
            leased.ReviewRunId,
            leased.LeaseToken,
            UtcNow(),
            cancellationToken);

        IReadOnlyList<ChangedFile>? analyzedFiles = null;

        if (result is null)
        {
            var prepared = await preparation.PrepareAsync(
                leased, options.AnalysisSettings, cancellationToken);

            if (prepared is null)
                return ReviewProcessingOutcome.LeaseLost;

            analyzedFiles = prepared.Request.Files;

            result = await analyzer.AnalyzeAsync(
                prepared.Request, prepared.Warnings, cancellationToken);

            metrics?.Analyzed(result);

            if (!await publicationStore.TryStageAsync(
                    result,
                    leased.LeaseToken,
                    UtcNow(),
                    cancellationToken))
            {
                return ReviewProcessingOutcome.LeaseLost;
            }
        }
        else
        {
            logger.LogInformation(
                "Kaydedilmiş sonuç bulundu; yayınlamaya devam ediliyor.");
        }

        var conclusion = ReviewConclusionRules.Determine(result);
        var detailsUrl = DetailsUrl(context);

        await checkRuns.CompleteAsync(
            context.InstallationId,
            owner,
            repository,
            check.Id,
            result,
            conclusion,
            cancellationToken,
            detailsUrl);

        await PublishSummaryCommentAsync(
            leased, context, result, analyzedFiles, conclusion,
            detailsUrl, cancellationToken);

        return await resultStore.TryCompleteAsync(
                result, leased.LeaseToken, UtcNow(), cancellationToken)
            ? ReviewProcessingOutcome.Completed
            : ReviewProcessingOutcome.LeaseLost;
    }

    private async Task PublishSummaryCommentAsync(
        LeasedReviewRun leased,
        ReviewRunContext context,
        ReviewResult result,
        IReadOnlyList<ChangedFile>? analyzedFiles,
        GitHubCheckConclusion conclusion,
        string detailsUrl,
        CancellationToken cancellationToken)
    {
        var body = PullRequestSummaryBuilder.Build(
            result,
            context.PullRequest.Number,
            leased.HeadSha,
            analyzedFiles,
            conclusion,
            detailsUrl);

        try
        {
            await comments.UpsertAsync(
                context.InstallationId,
                context.Repository.Owner,
                context.Repository.Name,
                context.PullRequest.Number,
                PullRequestSummaryBuilder.Marker(context.PullRequest.Number),
                body,
                cancellationToken);
        }
        catch (Exception error) when (
            !cancellationToken.IsCancellationRequested &&
            (!ReviewFailureClassifier.Classify(error).Retryable ||
             leased.AttemptCount >= options.MaxAttempts))
        {
            // Check Run asıl sonuçtur. Özet yorumu yazılamazsa (ör. izin
            // yok) inceleme yine tamamlanır; geçici hatada iş tekrar denenir.
            logger.LogWarning(
                error,
                "PR özet yorumu yazılamadı ({ErrorCode}); inceleme yine tamamlanıyor.",
                ReviewFailureClassifier.Classify(error).ErrorCode);
        }
    }

    private async Task<ReviewProcessingOutcome> HandleFailureAsync(
        LeasedReviewRun leased,
        Progress progress,
        Exception error)
    {
        var failure = ReviewFailureClassifier.Classify(error);
        var now = UtcNow();

        metrics?.ReviewFailed(failure);

        DateTime? nextAttemptAtUtc =
            failure.Retryable && leased.AttemptCount < options.MaxAttempts
                ? now + RetryDelay(leased.AttemptCount)
                : null;

        logger.LogWarning(
            error,
            "İnceleme başarısız: {ErrorCode} (tekrar: {NextAttempt}).",
            failure.ErrorCode,
            nextAttemptAtUtc?.ToString("O") ?? "yok");

        bool recorded;

        try
        {
            recorded = await queue.TryFailAsync(
                leased.ReviewRunId,
                leased.LeaseToken,
                now,
                failure.ErrorCode,
                SafeMessage(error),
                nextAttemptAtUtc,
                CancellationToken.None);
        }
        catch (Exception storeError)
        {
            // Durum yazılamazsa lease süresi dolunca iş yeniden alınır.
            logger.LogError(storeError, "Hata durumu kaydedilemedi.");
            return ReviewProcessingOutcome.LeaseLost;
        }

        if (!recorded)
            return ReviewProcessingOutcome.LeaseLost;

        if (nextAttemptAtUtc is not null)
            return ReviewProcessingOutcome.RetryScheduled;

        if (progress.CheckRunId is { } checkRunId &&
            progress.Context is { } context)
        {
            try
            {
                await checkRuns.FailAsync(
                    context.InstallationId,
                    context.Repository.Owner,
                    context.Repository.Name,
                    checkRunId,
                    leased.ReviewRunId,
                    failure.ErrorCode,
                    CancellationToken.None);
            }
            catch (Exception publishError)
            {
                logger.LogWarning(
                    publishError, "Check Run failure olarak kapatılamadı.");
            }
        }

        return ReviewProcessingOutcome.Failed;
    }

    private async Task KeepLeaseAliveAsync(
        LeasedReviewRun leased,
        LeaseState lease,
        CancellationTokenSource leaseCts)
    {
        var token = leaseCts.Token;
        var interval = options.LeaseDuration / 3;

        while (!token.IsCancellationRequested)
        {
            await Task.Delay(interval, timeProvider, token);

            bool renewed;

            try
            {
                renewed = await queue.TryRenewLeaseAsync(
                    leased.ReviewRunId,
                    leased.LeaseToken,
                    UtcNow(),
                    options.LeaseDuration,
                    token);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception error)
            {
                // Geçici DB hatası: lease henüz geçerli olabilir, bir sonraki
                // turda tekrar denenir.
                logger.LogWarning(error, "Lease yenilenemedi; tekrar denenecek.");
                continue;
            }

            if (!renewed)
            {
                lease.Lost = true;
                await leaseCts.CancelAsync();
                return;
            }
        }
    }

    internal TimeSpan RetryDelay(int attempt)
    {
        // Exponential backoff + jitter: base * 2^(n-1) * [1, 1.5).
        var exponent = Math.Clamp(attempt - 1, 0, 10);
        var delay = options.BaseRetryDelay * Math.Pow(2, exponent);
        return delay * (1 + Random.Shared.NextDouble() * 0.5);
    }

    private string DetailsUrl(ReviewRunContext context)
    {
        if (!string.IsNullOrWhiteSpace(options.ReviewDetailsUrlTemplate))
        {
            return options.ReviewDetailsUrlTemplate.Replace(
                "{reviewId}",
                context.ReviewRunId.ToString("D"),
                StringComparison.Ordinal);
        }

        return "https://github.com/" +
               $"{Uri.EscapeDataString(context.Repository.Owner)}/" +
               $"{Uri.EscapeDataString(context.Repository.Name)}/" +
               $"pull/{context.PullRequest.Number}";
    }

    private static string SafeMessage(Exception error)
    {
        var message = $"{error.GetType().Name}: {error.Message}";
        return message.Length <= 1_000 ? message : message[..1_000];
    }

    private DateTime UtcNow() => timeProvider.GetUtcNow().UtcDateTime;

    private sealed class LeaseState
    {
        public volatile bool Lost;
    }

    private sealed class Progress
    {
        public ReviewRunContext? Context { get; set; }
        public long? CheckRunId { get; set; }
    }
}
