using Microsoft.AspNetCore.Mvc;
using ReviewBot.Application.Dashboard;

namespace ReviewBot.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
public sealed class DashboardController(
    IReviewQueryService queries,
    TimeProvider timeProvider) : ControllerBase
{
    private static readonly TimeSpan DefaultRange = TimeSpan.FromDays(30);
    private static readonly TimeSpan MaxRange = TimeSpan.FromDays(366);

    [HttpGet("summary")]
    public async Task<IActionResult> Summary(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        CancellationToken cancellationToken)
    {
        if (!TryResolveRange(from, to, out var range, out var error))
            return error!;

        return Ok(await queries.GetSummaryAsync(range.From, range.To, cancellationToken));
    }

    [HttpGet("trends")]
    public async Task<IActionResult> Trends(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        CancellationToken cancellationToken)
    {
        if (!TryResolveRange(from, to, out var range, out var error))
            return error!;

        return Ok(await queries.GetTrendsAsync(range.From, range.To, cancellationToken));
    }

    [HttpGet("categories")]
    public async Task<IActionResult> Categories(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        CancellationToken cancellationToken)
    {
        if (!TryResolveRange(from, to, out var range, out var error))
            return error!;

        return Ok(await queries.GetCategoriesAsync(range.From, range.To, cancellationToken));
    }

    [HttpGet("risky-files")]
    public async Task<IActionResult> RiskyFiles(
        [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        var value = limit ?? 20;

        if (value is < 1 or > 100)
            return ApiProblems.InvalidFilter(HttpContext, "limit 1 ile 100 arasında olmalıdır.");

        return Ok(await queries.GetRiskyFilesAsync(value, cancellationToken));
    }

    // [from, to) aralığı; verilmezse son 30 gün.
    private bool TryResolveRange(
        DateTimeOffset? from,
        DateTimeOffset? to,
        out (DateTimeOffset From, DateTimeOffset To) range,
        out IActionResult? error)
    {
        var end = (to ?? timeProvider.GetUtcNow()).ToUniversalTime();
        var start = (from ?? end - DefaultRange).ToUniversalTime();

        range = (start, end);
        error = null;

        if (start >= end)
        {
            error = ApiProblems.InvalidFilter(HttpContext, "from, to değerinden önce olmalıdır.");
            return false;
        }

        if (end - start > MaxRange)
        {
            error = ApiProblems.InvalidFilter(HttpContext, "Tarih aralığı en fazla 366 gün olabilir.");
            return false;
        }

        return true;
    }
}
