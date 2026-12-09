using ReviewBot.Application.Reviews;

namespace ReviewBot.Worker;

public sealed record WorkerLoopOptions(TimeSpan IdleDelay, TimeSpan ErrorDelay);

// MySQL kuyruğunu tüketir. Kuyrukta iş varsa beklemeden bir sonrakini
// alır; boşsa IdleDelay kadar bekler.
public sealed class Worker(
    ReviewRunProcessor processor,
    WorkerLoopOptions options,
    ILogger<Worker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("ReviewBot worker başladı.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var outcome = await processor.ProcessNextAsync(stoppingToken);

                if (outcome == ReviewProcessingOutcome.Idle)
                    await Task.Delay(options.IdleDelay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception error)
            {
                // Ör. MySQL geçici olarak erişilemez: döngü ölmez, bekleyip
                // tekrar dener.
                logger.LogError(error, "Kuyruk turu başarısız; tekrar denenecek.");
                await Task.Delay(options.ErrorDelay, stoppingToken);
            }
        }

        logger.LogInformation("ReviewBot worker durdu.");
    }
}
