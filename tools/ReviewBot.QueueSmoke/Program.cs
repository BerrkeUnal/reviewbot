using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReviewBot.Application.Persistence;
using ReviewBot.Domain.GitHub;
using ReviewBot.Domain.Reviews;
using ReviewBot.Infrastructure.Persistence;
using ReviewBot.Contracts;
using ReviewBot.Application.Reviews;
using ReviewBot.Application.GitHub;

var connectionString =
    Environment.GetEnvironmentVariable("REVIEWBOT_DB_SMOKE");

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "REVIEWBOT_DB_SMOKE bağlantı dizesi bulunamadı.");
}

var services = new ServiceCollection();

services.AddDbContextFactory<ReviewBotDbContext>(
    options => options.UseMySQL(connectionString));

services.AddSingleton<IReviewRunQueue, EfReviewRunQueue>();
services.AddSingleton<IReviewResultStore, EfReviewResultStore>();
services.AddSingleton<IReviewFileStore, EfReviewFileStore>();
services.AddSingleton(TimeProvider.System);
services.AddSingleton<IGitHubPullRequestReader, SmokePullRequestReader>();
services.AddSingleton<IReviewPreparationCoordinator, EfReviewPreparationCoordinator>();
services.AddSingleton<IReviewCheckRunStore, EfReviewCheckRunStore>();
services.AddSingleton<
    IReviewPublicationStore,
    EfReviewPublicationStore>();

await using var provider = services.BuildServiceProvider();

var factory =
    provider.GetRequiredService<IDbContextFactory<ReviewBotDbContext>>();

var queue = provider.GetRequiredService<IReviewRunQueue>();

var runId = Guid.NewGuid();
var resultRunId = Guid.NewGuid();
var fileRunId = Guid.NewGuid();
var preparationRunId = Guid.NewGuid();
var preparationPullRequestId = Guid.NewGuid();
var preparationHeadSha = Guid.NewGuid().ToString("N").PadLeft(40, '0');
var inserted = false;

try
{
    await using (var setupDb = await factory.CreateDbContextAsync())
    {
        var pullRequestId = await setupDb.Set<PullRequest>()
            .Select(pr => pr.Id)
            .FirstOrDefaultAsync();

        if (pullRequestId == Guid.Empty)
        {
            throw new InvalidOperationException(
                "Veritabanında PR yok. Önce önceki webhook denemendeki PR kaydı gerekli.");
        }

        var run = new ReviewRun
        {
            Id = runId,
            PullRequestId = pullRequestId,
            HeadSha = Guid.NewGuid().ToString("N").PadLeft(40, '0'),
            Status = ReviewStatus.Queued,
            Stage = ReviewStage.None,
            CreatedAtUtc = new DateTime(
                2000, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };

        setupDb.Set<ReviewRun>().Add(run);
        setupDb.Set<ReviewRun>().Add(new ReviewRun
        {
            Id = resultRunId,
            PullRequestId = pullRequestId,
            HeadSha = Guid.NewGuid().ToString("N").PadLeft(40, '0'),
            Status = ReviewStatus.Queued,
            Stage = ReviewStage.None,
            CreatedAtUtc = new DateTime(
                2001, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        });
        setupDb.Set<ReviewRun>().Add(new ReviewRun
        {
            Id = fileRunId,
            PullRequestId = pullRequestId,
            HeadSha = Guid.NewGuid().ToString("N").PadLeft(40, '0'),
            Status = ReviewStatus.Queued,
            Stage = ReviewStage.None,
            CreatedAtUtc = new DateTime(
        2002, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        });
        var sourceRepositoryId = await setupDb.Set<PullRequest>()
    .Where(pr => pr.Id == pullRequestId)
    .Select(pr => pr.RepositoryId)
    .SingleAsync();
        setupDb.Set<PullRequest>().Add(new PullRequest
        {
            Id = preparationPullRequestId,
            RepositoryId = sourceRepositoryId,
            Number = Random.Shared.Next(1_000_000_000, 2_000_000_000),
            HeadSha = preparationHeadSha,
            BaseSha = new string('b', 40),
            Author = "reviewbot-smoke",
            State = "open",
            UpdatedAtUtc = DateTime.UtcNow
        });

        setupDb.Set<ReviewRun>().Add(new ReviewRun
        {
            Id = preparationRunId,
            PullRequestId = preparationPullRequestId,
            HeadSha = preparationHeadSha,
            Status = ReviewStatus.Queued,
            Stage = ReviewStage.None,
            CreatedAtUtc = new DateTime(
                2003, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        });
        inserted = true;
        await setupDb.SaveChangesAsync();
    }

    var t0 = DateTime.UtcNow;

    var first = await queue.TryClaimAsync(
        t0, TimeSpan.FromSeconds(10), CancellationToken.None);

    Require(first is not null && first.ReviewRunId == runId,
        "İlk claim kendi test kaydını aldı.");

    var firstToken = first!.LeaseToken;

    var wrongRenew = await queue.TryRenewLeaseAsync(
        runId, Guid.NewGuid(), t0.AddSeconds(1),
        TimeSpan.FromSeconds(10), CancellationToken.None);

    Require(!wrongRenew, "Yanlış token lease yenileyemedi.");

    var renewed = await queue.TryRenewLeaseAsync(
        runId, firstToken, t0.AddSeconds(5),
        TimeSpan.FromSeconds(10), CancellationToken.None);

    Require(renewed, "Doğru token lease yeniledi.");

    var second = await queue.TryClaimAsync(
        t0.AddSeconds(16),
        TimeSpan.FromMinutes(1),
        CancellationToken.None);

    Require(second is not null &&
            second.ReviewRunId == runId &&
            second.WasReclaimed &&
            second.LeaseToken != firstToken,
        "Süresi dolan lease yeni token ile devralındı.");

    var staleFailure = await queue.TryFailAsync(
        runId, firstToken, t0.AddSeconds(17),
        "OLD_WORKER", "Eski worker",
        null, CancellationToken.None);

    Require(!staleFailure, "Eski worker hata durumunu yazamadı.");

    var retryFailure = await queue.TryFailAsync(
        runId, second!.LeaseToken, t0.AddSeconds(18),
        "TEMPORARY_FAILURE", "Yeniden denenecek hata",
        t0.AddSeconds(20), CancellationToken.None);

    Require(retryFailure, "Geçici hata kaydedildi.");

    var third = await queue.TryClaimAsync(
        t0.AddSeconds(21),
        TimeSpan.FromMinutes(1),
        CancellationToken.None);

    Require(third is not null &&
            third.ReviewRunId == runId &&
            third.AttemptCount == 3,
        "Zamanı gelen hata yeniden kuyruğa alındı.");

    var terminalFailure = await queue.TryFailAsync(
        runId, third!.LeaseToken, t0.AddSeconds(22),
        "FINAL_FAILURE", "Son deneme başarısız",
        null, CancellationToken.None);

    Require(terminalFailure, "Kalıcı hata kaydedildi.");

    await using var verifyDb = await factory.CreateDbContextAsync();

    var saved = await verifyDb.Set<ReviewRun>()
        .AsNoTracking()
        .SingleAsync(x => x.Id == runId);

    Require(
        saved.Status == ReviewStatus.Failed &&
        !saved.Retryable &&
        saved.LeaseToken is null &&
        saved.CompletedAtUtc is not null,
        "Son durum MySQL üzerinde doğru.");

    var resultClaim = await queue.TryClaimAsync(
    t0.AddSeconds(23),
    TimeSpan.FromMinutes(1),
    CancellationToken.None);

    Require(resultClaim is not null &&
            resultClaim.ReviewRunId == resultRunId,
        "Sonuç testi kendi kaydını aldı.");

    var checkRunStore =
    provider.GetRequiredService<IReviewCheckRunStore>();

    const long smokeCheckRunId = 456789;
    const string smokeCheckRunUrl =
        "https://github.com/BerrkeUnal/reviewbot/runs/456789";

    var wrongCheckAttach = await checkRunStore.TryAttachAsync(
        resultRunId,
        Guid.NewGuid(),
        smokeCheckRunId,
        smokeCheckRunUrl,
        t0.AddSeconds(24),
        CancellationToken.None);

    Require(
        !wrongCheckAttach,
        "Yanlış token Check Run kimliğini kaydedemedi.");

    var correctCheckAttach = await checkRunStore.TryAttachAsync(
        resultRunId,
        resultClaim!.LeaseToken,
        smokeCheckRunId,
        smokeCheckRunUrl,
        t0.AddSeconds(24),
        CancellationToken.None);

    Require(
        correctCheckAttach,
        "Doğru token Check Run kimliğini kaydetti.");

    var sameCheckAttach = await checkRunStore.TryAttachAsync(
        resultRunId,
        resultClaim.LeaseToken,
        smokeCheckRunId,
        smokeCheckRunUrl,
        t0.AddSeconds(24),
        CancellationToken.None);

    Require(
        sameCheckAttach,
        "Aynı Check Run kimliğinin tekrarı kabul edildi.");

    var differentCheckAttach = await checkRunStore.TryAttachAsync(
        resultRunId,
        resultClaim.LeaseToken,
        smokeCheckRunId + 1,
        smokeCheckRunUrl,
        t0.AddSeconds(24),
        CancellationToken.None);

    Require(
        !differentCheckAttach,
        "Farklı Check Run kimliği mevcut kaydın üzerine yazamadı.");

    var findingId = Guid.NewGuid();

    var result = new ReviewResult(
        resultRunId,
        "completed",
        "Örnek incelemede bir bulgu bulundu.",
        new[]
        {
        new Finding(
            findingId,
            "security",
            "high",
            "CWE-89",
            "src/sample.cs",
            12,
            12,
            "Güvensiz SQL sorgusu",
            "Sorgu kullanıcı girdisiyle oluşturuluyor.",
            "Parametreli sorgu kullanın.",
            0.95,
            "Satır 12: sorgu birleştirme")
        },
        new ReviewUsage(
            "smoke-model",
            12,
            4,
            123,
            "Yerel test"),
        new[] { "smoke-warning" },
        "smoke-model",
        "smoke-v1",
        "taxonomy-v1",
        new DateTimeOffset(t0.AddSeconds(24), TimeSpan.Zero));

    var publicationStore =
    provider.GetRequiredService<IReviewPublicationStore>();

    var wrongStage = await publicationStore.TryStageAsync(
        result,
        Guid.NewGuid(),
        t0.AddSeconds(24),
        CancellationToken.None);

    Require(!wrongStage, "Yanlış token sonucu hazırlayamadı.");

    var staged = await publicationStore.TryStageAsync(
        result,
        resultClaim.LeaseToken,
        t0.AddSeconds(24),
        CancellationToken.None);

    Require(staged, "Doğru token sonucu geçici kaydetti.");

    var stagedAgain = await publicationStore.TryStageAsync(
        result,
        resultClaim.LeaseToken,
        t0.AddSeconds(24),
        CancellationToken.None);

    Require(stagedAgain, "Aynı sonuç tekrar kaydedilebilir kabul edildi.");

    var differentResultRejected = false;

    try
    {
        await publicationStore.TryStageAsync(
            result with { Summary = "Farklı bir sonuç" },
            resultClaim.LeaseToken,
            t0.AddSeconds(24),
            CancellationToken.None);
    }
    catch (InvalidOperationException)
    {
        differentResultRejected = true;
    }

    Require(
        differentResultRejected,
        "Farklı sonuç mevcut geçici kaydı değiştiremedi.");

    var wrongLoadRejected = false;

    try
    {
        await publicationStore.LoadStagedAsync(
            resultRunId,
            Guid.NewGuid(),
            t0.AddSeconds(24),
            CancellationToken.None);
    }
    catch (InvalidOperationException)
    {
        wrongLoadRejected = true;
    }

    Require(wrongLoadRejected, "Yanlış token sonucu okuyamadı.");

    var loaded = await publicationStore.LoadStagedAsync(
        resultRunId,
        resultClaim.LeaseToken,
        t0.AddSeconds(24),
        CancellationToken.None);

    Require(
        loaded is not null &&
        loaded.ReviewId == resultRunId &&
        loaded.Summary == result.Summary &&
        loaded.Findings.Count == 1 &&
        loaded.Findings[0].FindingId == findingId,
        "Geçici sonuç aynı kimlik ve bulguyla geri okundu.");

    await using (var pendingDb =
        await factory.CreateDbContextAsync())
    {
        var pending = await pendingDb.Set<PendingReviewResult>()
            .AsNoTracking()
            .SingleAsync(x => x.ReviewRunId == resultRunId);

        var pendingRun = await pendingDb.Set<ReviewRun>()
            .AsNoTracking()
            .SingleAsync(x => x.Id == resultRunId);

        var earlyFindings = await pendingDb.Set<ReviewFinding>()
            .AsNoTracking()
            .CountAsync(x => x.ReviewRunId == resultRunId);

        Require(
            pending.ResultSha256.Length == 64 &&
            pendingRun.Status == ReviewStatus.Running &&
            pendingRun.Stage == ReviewStage.Publishing &&
            pendingRun.LeaseToken == resultClaim.LeaseToken &&
            earlyFindings == 0,
            "MySQL geçici sonucu tuttu; inceleme henüz tamamlanmadı.");
    }

    Console.WriteLine("PUBLICATION_STAGE_SMOKE_PASS");

    var resultStore =
        provider.GetRequiredService<IReviewResultStore>();

    var wrongCompletion = await resultStore.TryCompleteAsync(
        result,
        Guid.NewGuid(),
        t0.AddSeconds(25),
        CancellationToken.None);

    Require(!wrongCompletion, "Yanlış token sonuç kaydedemedi.");

    var completed = await resultStore.TryCompleteAsync(
        result,
        resultClaim!.LeaseToken,
        t0.AddSeconds(26),
        CancellationToken.None);

    Require(completed, "Doğru token sonucu kaydetti.");

    var duplicateCompletion = await resultStore.TryCompleteAsync(
        result,
        resultClaim.LeaseToken,
        t0.AddSeconds(27),
        CancellationToken.None);

    Require(!duplicateCompletion, "İkinci kaydetme engellendi.");

    await using var resultDb = await factory.CreateDbContextAsync();

    var savedResultRun = await resultDb.Set<ReviewRun>()
        .AsNoTracking()
        .SingleAsync(x => x.Id == resultRunId);

    var savedFindings = await resultDb.Set<ReviewFinding>()
        .AsNoTracking()
        .Where(x => x.ReviewRunId == resultRunId)
        .ToListAsync();

    var pendingAfterCompletion = await resultDb
    .Set<PendingReviewResult>()
    .AsNoTracking()
    .AnyAsync(x => x.ReviewRunId == resultRunId);

    Require(
        savedResultRun.Status == ReviewStatus.Completed &&
        savedResultRun.CheckRunId == smokeCheckRunId &&
        savedResultRun.CheckRunUrl == smokeCheckRunUrl &&
        savedResultRun.LeaseToken is null &&
        savedResultRun.CompletedAtUtc is not null &&
        savedResultRun.InputTokens == 12 &&
        savedResultRun.OutputTokens == 4 &&
        savedResultRun.WarningsJson == "[\"smoke-warning\"]" &&
        savedFindings.Count == 1 &&
        savedFindings[0].Id == findingId &&
        !pendingAfterCompletion &&
        savedFindings[0].FilePath == "src/sample.cs",
        "Sonuç ve tek bulgu MySQL üzerinde doğru.");

    Console.WriteLine("REVIEW_RESULT_SMOKE_PASS");

    var fileClaim = await queue.TryClaimAsync(
    t0.AddSeconds(28),
    TimeSpan.FromMinutes(1),
    CancellationToken.None);

    Require(
        fileClaim is not null && fileClaim.ReviewRunId == fileRunId,
        "Dosya testi kendi kaydını aldı.");

    var fileStore = provider.GetRequiredService<IReviewFileStore>();

    var preparedFiles = new[]
    {
    new PreparedReviewFile(
        "src/sample.cs",
        "csharp",
        new string('a', 64),
        new[] { 12, 13 },
        2,
        1,
        false,
        null),

    new PreparedReviewFile(
        "assets/logo.png",
        "binary",
        null,
        Array.Empty<int>(),
        0,
        0,
        true,
        "PATCH_UNAVAILABLE")
};

    var wrongFileSave = await fileStore.TrySaveAsync(
        fileRunId,
        Guid.NewGuid(),
        preparedFiles,
        t0.AddSeconds(29),
        CancellationToken.None);

    Require(!wrongFileSave, "Yanlış token dosyaları kaydedemedi.");

    var correctFileSave = await fileStore.TrySaveAsync(
        fileRunId,
        fileClaim!.LeaseToken,
        preparedFiles,
        t0.AddSeconds(30),
        CancellationToken.None);

    Require(correctFileSave, "Doğru token dosyaları kaydetti.");

    var duplicateFileSave = await fileStore.TrySaveAsync(
        fileRunId,
        fileClaim.LeaseToken,
        preparedFiles,
        t0.AddSeconds(31),
        CancellationToken.None);

    Require(!duplicateFileSave, "Hazırlık aşaması bittikten sonra tekrar kayıt engellendi.");

    await using var fileDb = await factory.CreateDbContextAsync();

    var savedFileRun = await fileDb.Set<ReviewRun>()
        .AsNoTracking()
        .SingleAsync(x => x.Id == fileRunId);

    var savedFiles = await fileDb.Set<ReviewFile>()
        .AsNoTracking()
        .Where(x => x.ReviewRunId == fileRunId)
        .ToListAsync();

    Require(
        savedFileRun.Stage == ReviewStage.Analyzing &&
        savedFiles.Count == 2 &&
        savedFiles.Single(x => x.Path == "src/sample.cs").ChangedLinesJson == "[12,13]" &&
        savedFiles.Single(x => x.Path == "assets/logo.png").IsSkipped &&
        savedFiles.Single(x => x.Path == "assets/logo.png").SkipReason == "PATCH_UNAVAILABLE",
        "Dosyalar ve analiz aşaması MySQL üzerinde doğru.");

    Console.WriteLine("REVIEW_FILES_SMOKE_PASS");

    var preparationClaim = await queue.TryClaimAsync(
    t0.AddSeconds(32),
    TimeSpan.FromMinutes(1),
    CancellationToken.None);

    Require(
        preparationClaim is not null &&
        preparationClaim.ReviewRunId == preparationRunId,
        "Hazırlık testi kendi kaydını aldı.");

    var coordinator =
        provider.GetRequiredService<IReviewPreparationCoordinator>();

    var settings = new AnalysisSettings(
        new[] { "security" },
        0.7,
        10,
        false);

    var rejectedPreparation = await coordinator.PrepareAsync(
        preparationClaim! with { LeaseToken = Guid.NewGuid() },
        settings,
        CancellationToken.None);

    Require(
        rejectedPreparation is null,
        "Yanlış lease token hazırlığı kaydedemedi.");

    var prepared = await coordinator.PrepareAsync(
        preparationClaim,
        settings,
        CancellationToken.None);

    Require(
        prepared is not null &&
        prepared.Request.ReviewId == preparationRunId &&
        prepared.Request.PullRequest.HeadSha == preparationHeadSha &&
        prepared.Request.Files.Count == 1 &&
        prepared.Request.Files[0].Path == "src/Smoke.cs" &&
        prepared.Request.Files[0].ChangedLines.SequenceEqual(new[] { 1, 2 }) &&
        prepared.FileRecords.Count == 2,
        "PR dosyaları analiz isteğine hazırlandı.");

    await using var preparationDb = await factory.CreateDbContextAsync();

    var preparedRun = await preparationDb.Set<ReviewRun>()
        .AsNoTracking()
        .SingleAsync(x => x.Id == preparationRunId);

    var persistedFiles = await preparationDb.Set<ReviewFile>()
        .AsNoTracking()
        .Where(x => x.ReviewRunId == preparationRunId)
        .ToListAsync();

    Require(
        preparedRun.Stage == ReviewStage.Analyzing &&
        persistedFiles.Count == 2 &&
        persistedFiles.Single(x => x.Path == "src/Smoke.cs")
            .ChangedLinesJson == "[1,2]" &&
        persistedFiles.Single(x => x.Path == "assets/logo.png")
            .SkipReason == "PATCH_UNAVAILABLE",
        "Hazırlanan dosyalar MySQL üzerinde doğru.");

    Console.WriteLine("PREPARATION_SMOKE_PASS");
    Console.WriteLine("QUEUE_SMOKE_PASS");
}
finally
{
    if (inserted)
    {
        await using var cleanupDb = await factory.CreateDbContextAsync();

        var findings = await cleanupDb.Set<ReviewFinding>()
            .Where(x => x.ReviewRunId == resultRunId)
            .ToListAsync();

        cleanupDb.Set<ReviewFinding>().RemoveRange(findings);

        var reviewFiles = await cleanupDb.Set<ReviewFile>()
    .Where(x =>
    x.ReviewRunId == fileRunId ||
    x.ReviewRunId == preparationRunId)
    .ToListAsync();

        cleanupDb.Set<ReviewFile>().RemoveRange(reviewFiles);

        var pendingResults = await cleanupDb
    .Set<PendingReviewResult>()
    .Where(x => x.ReviewRunId == resultRunId)
    .ToListAsync();

        cleanupDb.Set<PendingReviewResult>()
            .RemoveRange(pendingResults);

        foreach (var id in new[] { runId, resultRunId, fileRunId, preparationRunId })
        {
            var saved = await cleanupDb.Set<ReviewRun>()
                .SingleOrDefaultAsync(x => x.Id == id);

            if (saved is not null)
                cleanupDb.Set<ReviewRun>().Remove(saved);
        }

        await cleanupDb.SaveChangesAsync();
        var preparationPr = await cleanupDb.Set<PullRequest>()
    .SingleOrDefaultAsync(x => x.Id == preparationPullRequestId);

        if (preparationPr is not null)
        {
            cleanupDb.Set<PullRequest>().Remove(preparationPr);
            await cleanupDb.SaveChangesAsync();
        }
    }
}

static void Require(bool condition, string description)
{
    if (!condition)
        throw new InvalidOperationException($"FAIL: {description}");

    Console.WriteLine($"PASS: {description}");
}

sealed class SmokePullRequestReader : IGitHubPullRequestReader
{
    public Task<GitHubPullRequestSnapshot> ReadAsync(
        long installationId,
        string owner,
        string repository,
        int pullNumber,
        string expectedHeadSha,
        CancellationToken cancellationToken)
    {
        var snapshot = new GitHubPullRequestSnapshot(
            expectedHeadSha,
            new[]
            {
                new GitHubChangedFile(
                    "src/Smoke.cs",
                    "modified",
                    null,
                    "@@ -0,0 +1,2 @@\n+var x = 1;\n+Console.WriteLine(x);",
                    2,
                    0),

                new GitHubChangedFile(
                    "assets/logo.png",
                    "added",
                    null,
                    null,
                    0,
                    0)
            },
            false);

        return Task.FromResult(snapshot);
    }
}