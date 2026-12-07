using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using ReviewBot.Application.Persistence;
using ReviewBot.Infrastructure.Persistence;
using ReviewBot.Worker;
using ReviewBot.Application.GitHub;
using ReviewBot.Infrastructure.GitHub;
using ReviewBot.Application.Reviews;
using ReviewBot.Application.Analysis;
using ReviewBot.Infrastructure.Analysis;


var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddDbContextFactory<ReviewBotDbContext>(
    (serviceProvider, options) =>
    {
        var connectionString = serviceProvider
            .GetRequiredService<IConfiguration>()
            .GetConnectionString("ReviewBot");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:ReviewBot bulunamadı. Worker user-secrets ayarını kontrol edin.");
        }

        options.UseMySQL(connectionString);
    });

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<GitHubAppJwtFactory>();

builder.Services.AddSingleton(new GitHubAppOptions(
    builder.Configuration["GitHub:ClientId"] ?? string.Empty,
    builder.Configuration["GitHub:PrivateKeyPath"] ?? string.Empty));

builder.Services.AddHttpClient("GitHubAppToken", client =>
{
    client.BaseAddress = new Uri("https://api.github.com/");
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ReviewBot/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd(
        "application/vnd.github+json");
    client.DefaultRequestHeaders.Add(
        "X-GitHub-Api-Version",
        "2026-03-10");
});

builder.Services.AddHttpClient("GitHubApi", client =>
{
    client.BaseAddress = new Uri("https://api.github.com/");
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ReviewBot/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd(
        "application/vnd.github+json");
    client.DefaultRequestHeaders.Add(
        "X-GitHub-Api-Version", "2026-03-10");
});

builder.Services.AddSingleton<
    IGitHubPullRequestReader,
    GitHubPullRequestReader>();

builder.Services.AddSingleton<
    IGitHubInstallationTokenProvider,
    GitHubInstallationTokenProvider>();

builder.Services.AddSingleton<IReviewRunQueue, EfReviewRunQueue>();
builder.Services.AddSingleton<IReviewResultStore, EfReviewResultStore>();
builder.Services.AddHostedService<Worker>();
builder.Services.AddSingleton<IReviewFileStore, EfReviewFileStore>();
builder.Services.AddSingleton<
    IReviewPreparationCoordinator,
    EfReviewPreparationCoordinator>();

builder.Services.AddSingleton<
    IGitHubCheckRunPublisher,
    GitHubCheckRunPublisher>();

builder.Services.AddSingleton<
    IReviewCheckRunStore,
    EfReviewCheckRunStore>();

builder.Services.AddSingleton(new OllamaOptions(
    builder.Configuration["Ollama:Model"] ?? string.Empty));

builder.Services.AddHttpClient("Ollama", client =>
{
    client.BaseAddress = new Uri(
        builder.Configuration["Ollama:BaseUrl"]
        ?? "http://127.0.0.1:11434/");

    client.Timeout = TimeSpan.FromMinutes(10);
});

builder.Services.AddSingleton<
    IReviewAnalysisModel,
    OllamaAnalysisModel>();

builder.Services.AddSingleton<ReviewResultValidator>();

builder.Services.AddSingleton<IReviewPromptProvider>(
    new FileReviewPromptProvider(
        Path.Combine(AppContext.BaseDirectory, "prompts")));

var host = builder.Build();
host.Run();