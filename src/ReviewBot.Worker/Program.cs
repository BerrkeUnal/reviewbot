using ReviewBot.Infrastructure.Configuration;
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
using ReviewBot.Contracts;


var builder = Host.CreateApplicationBuilder(args);

// Rapordaki ortam değişkeni adları (MYSQL_CONNECTION_STRING vb.).
builder.Configuration.AddReviewBotEnvironmentAliases();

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
    builder.Configuration["GitHub:PrivateKeyPath"] ?? string.Empty,
    builder.Configuration["GitHub:PrivateKey"]));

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
builder.Services.AddSingleton<IAnalysisChunkStore, EfAnalysisChunkStore>();
builder.Services.AddSingleton<
    IReviewPreparationCoordinator,
    EfReviewPreparationCoordinator>();

builder.Services.AddSingleton<
    IGitHubCheckRunPublisher,
    GitHubCheckRunPublisher>();

builder.Services.AddSingleton<
    IReviewCheckRunStore,
    EfReviewCheckRunStore>();

builder.Services.AddSingleton<
    IGitHubPullRequestCommentPublisher,
    GitHubPullRequestCommentPublisher>();

builder.Services.AddSingleton<
    IReviewRunContextStore,
    EfReviewRunContextStore>();

builder.Services.AddSingleton<ReviewResultValidator>();

builder.Services.AddSingleton<IReviewPromptProvider>(
    new FileReviewPromptProvider(
        Path.Combine(AppContext.BaseDirectory, "prompts")));
builder.Services.AddSingleton<
    IReviewPublicationStore,
    EfReviewPublicationStore>();

// Analiz sağlayıcısı: mock (Gate 1), ollama (yerel) veya openai.
// Varsayılan, mevcut davranış olan ollama'dır.
var analysisProvider =
    (builder.Configuration["Analysis:Provider"] ?? "ollama")
        .Trim()
        .ToLowerInvariant();

// Eksik zorunlu ayar varsa worker hiç başlamaz (değerler loglanmaz).
var missingSettings = WorkerConfigurationValidator.FindMissing(
    builder.Configuration, analysisProvider);

if (missingSettings.Count > 0)
{
    throw new InvalidOperationException(
        "Eksik worker yapılandırması: " + string.Join(", ", missingSettings));
}

switch (analysisProvider)
{
    case "mock":
        builder.Services.AddSingleton<IReviewAnalyzer, MockReviewAnalyzer>();
        break;

    case "ollama":
        builder.Services.AddSingleton(new OllamaOptions(
            builder.Configuration["Ollama:Model"] ?? string.Empty));

        builder.Services.AddHttpClient("Ollama", client =>
        {
            client.BaseAddress = new Uri(
                builder.Configuration["Ollama:BaseUrl"]
                ?? "http://127.0.0.1:11434/");

            client.Timeout = TimeSpan.FromMinutes(10);
        });

        builder.Services.AddSingleton<IReviewAnalysisModel, OllamaAnalysisModel>();
        builder.Services.AddSingleton<IReviewAnalyzer, LlmReviewAnalyzer>();
        break;

    case "openai":
        // Anahtar user-secrets (OpenAI:ApiKey) veya OPENAI_API_KEY
        // ortam değişkeninden (EnvironmentVariableAliases) okunur;
        // appsettings'e yazılmaz.
        builder.Services.AddSingleton(new OpenAiOptions(
            builder.Configuration["OpenAI:Model"] ?? string.Empty,
            builder.Configuration["OpenAI:ApiKey"] ?? string.Empty));

        builder.Services.AddHttpClient("OpenAI", client =>
        {
            client.BaseAddress = new Uri(
                builder.Configuration["OpenAI:BaseUrl"]
                ?? "https://api.openai.com/");

            client.Timeout = TimeSpan.FromMinutes(3);
        });

        builder.Services.AddSingleton<IReviewAnalysisModel, OpenAiAnalysisModel>();
        builder.Services.AddSingleton<IReviewAnalyzer, LlmReviewAnalyzer>();
        break;

    default:
        throw new InvalidOperationException(
            $"Analysis:Provider geçersiz: '{analysisProvider}'. " +
            "mock, ollama veya openai olmalı.");
}

builder.Services.AddSingleton(new LlmAnalyzerOptions(
    builder.Configuration.GetValue("Analysis:MaxChunkChars", 24_000)));

builder.Services.AddSingleton(new ReviewProcessingOptions
{
    LeaseDuration = TimeSpan.FromMinutes(
        builder.Configuration.GetValue("Worker:LeaseMinutes", 5)),
    MaxAttempts = builder.Configuration.GetValue("Worker:MaxAttempts", 3),
    BaseRetryDelay = TimeSpan.FromSeconds(
        builder.Configuration.GetValue("Worker:BaseRetryDelaySeconds", 30)),
    ReviewDetailsUrlTemplate = NullIfEmpty(
        builder.Configuration["Worker:ReviewDetailsUrlTemplate"]),
    AnalysisSettings = new AnalysisSettings(
        TaxonomyCategories.Load(
            Path.Combine(AppContext.BaseDirectory, "taxonomy.v1.json")),
        builder.Configuration.GetValue("Analysis:MinConfidence", 0.5),
        builder.Configuration.GetValue("Analysis:MaxFindings", 50),
        builder.Configuration.GetValue("Analysis:StrictMode", false))
});

builder.Services.AddSingleton(new WorkerLoopOptions(
    TimeSpan.FromSeconds(
        builder.Configuration.GetValue("Worker:IdlePollSeconds", 5)),
    TimeSpan.FromSeconds(15)));

builder.Services.AddSingleton<ReviewMetrics>();
builder.Services.AddSingleton<ReviewRunProcessor>();

var host = builder.Build();
host.Run();

static string? NullIfEmpty(string? value) =>
    string.IsNullOrWhiteSpace(value) ? null : value.Trim();