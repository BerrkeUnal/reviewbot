using ReviewBot.Infrastructure.Configuration;
using Microsoft.EntityFrameworkCore;
using ReviewBot.Infrastructure.Persistence;
using ReviewBot.Application.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using ReviewBot.Api.Controllers;
using ReviewBot.Api.Health;
using ReviewBot.Application.Dashboard;

var builder = WebApplication.CreateBuilder(args);

// Rapordaki ortam değişkeni adları (MYSQL_CONNECTION_STRING vb.).
builder.Configuration.AddReviewBotEnvironmentAliases();

builder.Services.AddDbContext<ReviewBotDbContext>(
    (serviceProvider, options) =>
    {
        var configuration =
            serviceProvider.GetRequiredService<IConfiguration>();

        var connectionString =
            configuration.GetConnectionString("ReviewBot");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:ReviewBot bulunamadı. Veritabanı erişimi için yapılandırın.");
        }

        options.UseMySQL(connectionString);
    });

builder.Services.AddScoped<IWebhookDeliveryStore, EfWebhookDeliveryStore>();
builder.Services.AddScoped<
    IPullRequestIngestionStore,
    EfPullRequestIngestionStore>();

// Webhook secret'ı olmadan API açılmaz (rapor: options validation).
builder.Services
    .AddOptions<GitHubWebhookOptions>()
    .Bind(builder.Configuration.GetSection("GitHub"))
    .Validate(
        options => !string.IsNullOrWhiteSpace(options.WebhookSecret),
        "GitHub:WebhookSecret (veya GITHUB_WEBHOOK_SECRET) zorunludur.")
    .Validate(
        options => options.MaxWebhookPayloadBytes > 0,
        "GitHub:MaxWebhookPayloadBytes pozitif olmalıdır.")
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IReviewQueryService, EfReviewQueryService>();
builder.Services.AddScoped<IFindingFeedbackStore, EfFindingFeedbackStore>();

builder.Services
    .AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        // Model binding hataları da contract'taki ProblemDetails +
        // errorCode biçiminde döner.
        options.InvalidModelStateResponseFactory = context =>
        {
            var isFeedback = HttpMethods.IsPost(context.HttpContext.Request.Method) &&
                context.HttpContext.Request.Path.StartsWithSegments("/api/findings");

            return isFeedback
                ? ApiProblems.Create(
                    context.HttpContext,
                    StatusCodes.Status400BadRequest,
                    "Geçersiz feedback",
                    "İstek gövdesi geçersiz.",
                    "invalid_feedback")
                : ApiProblems.InvalidFilter(
                    context.HttpContext,
                    "Sorgu parametreleri geçersiz.");
        };
    });

builder.Services.AddOpenApi();
builder.Services
    .AddHealthChecks()
    .AddCheck<ReadinessHealthCheck>("ready", tags: new[] { "ready" });

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapControllers();
// live: yalnızca process ayakta mı; ready: MySQL ve zorunlu yapılandırma.
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

app.Run();

public partial class Program
{
}