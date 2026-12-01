using Microsoft.EntityFrameworkCore;
using ReviewBot.Infrastructure.Persistence;
using ReviewBot.Application.Persistence;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ReviewBot")
    ?? throw new InvalidOperationException(
        "ConnectionStrings:ReviewBot bulunamadı. API için user-secrets ayarını kontrol edin.");

builder.Services.AddDbContext<ReviewBotDbContext>(options =>
    options.UseMySQL(connectionString));
builder.Services.AddScoped<IWebhookDeliveryStore, EfWebhookDeliveryStore>();
builder.Services.AddScoped<
    IPullRequestIngestionStore,
    EfPullRequestIngestionStore>();

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapControllers();
app.MapHealthChecks("/health/live");

app.Run();

public partial class Program
{
}