using Microsoft.EntityFrameworkCore;
using ReviewBot.Infrastructure.Persistence;
using ReviewBot.Application.Persistence;

var builder = WebApplication.CreateBuilder(args);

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