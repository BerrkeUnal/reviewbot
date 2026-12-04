using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ReviewBot.Application.GitHub;
using ReviewBot.Infrastructure.GitHub;

if (args.Length != 1 ||
    !long.TryParse(args[0], out var installationId) ||
    installationId <= 0)
{
    throw new ArgumentException(
        "Kullanım: dotnet run --project tools/ReviewBot.GitHubSmoke -- INSTALLATION_ID");
}

var clientId =
    Environment.GetEnvironmentVariable("REVIEWBOT_GITHUB_CLIENT_ID");

var keyPath =
    Environment.GetEnvironmentVariable("REVIEWBOT_GITHUB_KEY_PATH");

if (string.IsNullOrWhiteSpace(clientId) ||
    string.IsNullOrWhiteSpace(keyPath) ||
    !File.Exists(keyPath))
{
    throw new InvalidOperationException(
        "GitHub Client ID veya özel anahtar dosya yolu eksik.");
}

var services = new ServiceCollection();

services.AddSingleton(TimeProvider.System);
services.AddSingleton<GitHubAppJwtFactory>();
services.AddSingleton(new GitHubAppOptions(clientId, keyPath));

services.AddHttpClient("GitHubAppToken", client =>
{
    client.BaseAddress = new Uri("https://api.github.com/");
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ReviewBot/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd(
        "application/vnd.github+json");
    client.DefaultRequestHeaders.Add(
        "X-GitHub-Api-Version", "2026-03-10");
});

services.AddSingleton<
    IGitHubInstallationTokenProvider,
    GitHubInstallationTokenProvider>();

await using var provider = services.BuildServiceProvider();

var tokenProvider =
    provider.GetRequiredService<IGitHubInstallationTokenProvider>();

var token = await tokenProvider.GetTokenAsync(
    installationId,
    CancellationToken.None);

using var client = provider
    .GetRequiredService<IHttpClientFactory>()
    .CreateClient("GitHubAppToken");

using var request = new HttpRequestMessage(
    HttpMethod.Get,
    "repos/BerrkeUnal/reviewbot/pulls?state=all&per_page=1");

request.Headers.Authorization =
    new AuthenticationHeaderValue("Bearer", token);

using var response = await client.SendAsync(request);

if (!response.IsSuccessStatusCode)
{
    throw new HttpRequestException(
        $"GitHub PR listesi okunamadı: HTTP {(int)response.StatusCode}.",
        null,
        response.StatusCode);
}

await using var stream = await response.Content.ReadAsStreamAsync();
using var document = await JsonDocument.ParseAsync(stream);

if (document.RootElement.ValueKind != JsonValueKind.Array)
    throw new InvalidOperationException("GitHub beklenmeyen yanıt verdi.");

Console.WriteLine(
    $"GITHUB_APP_SMOKE_PASS; görülen PR sayısı: " +
    document.RootElement.GetArrayLength());