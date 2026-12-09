using Microsoft.AspNetCore.Mvc;
using ReviewBot.Application.Dashboard;

namespace ReviewBot.Api.Controllers;

[ApiController]
[Route("api/reviews")]
public sealed class ReviewsController(IReviewQueryService queries) : ControllerBase
{
    private static readonly HashSet<string> Languages =
        new(StringComparer.Ordinal) { "csharp", "java", "python", "javascript", "typescript" };

    private static readonly HashSet<string> Severities =
        new(StringComparer.Ordinal) { "critical", "high", "medium", "low", "info" };

    private static readonly HashSet<string> Statuses =
        new(StringComparer.Ordinal) { "queued", "running", "completed", "partial", "failed" };

    private static readonly HashSet<string> SortFields =
        new(StringComparer.Ordinal) { "createdAt", "completedAt", "findingCount" };

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? repository,
        [FromQuery] string? language,
        [FromQuery] string? severity,
        [FromQuery] string? status,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] string? sortBy,
        [FromQuery] string? sortDirection,
        CancellationToken cancellationToken)
    {
        var query = new ReviewListQuery(
            Page: page ?? 1,
            PageSize: pageSize ?? 20,
            Language: Clean(language),
            Severity: Clean(severity),
            Status: Clean(status),
            FromUtc: from?.ToUniversalTime(),
            ToUtc: to?.ToUniversalTime(),
            SortBy: Clean(sortBy) ?? "createdAt",
            SortDirection: Clean(sortDirection) ?? "desc");

        if (query.Page < 1)
            return ApiProblems.InvalidFilter(HttpContext, "page en az 1 olmalıdır.");

        if (query.PageSize is < 1 or > 100)
            return ApiProblems.InvalidFilter(HttpContext, "pageSize 1 ile 100 arasında olmalıdır.");

        if (Clean(repository) is { } repositoryText)
        {
            var parts = repositoryText.Split('/');

            if (parts.Length != 2 ||
                string.IsNullOrWhiteSpace(parts[0]) ||
                string.IsNullOrWhiteSpace(parts[1]))
            {
                return ApiProblems.InvalidFilter(HttpContext, "repository owner/name biçiminde olmalıdır.");
            }

            query = query with { RepositoryOwner = parts[0], RepositoryName = parts[1] };
        }

        if (query.Language is not null && !Languages.Contains(query.Language))
            return ApiProblems.InvalidFilter(HttpContext, "language desteklenmiyor.");

        if (query.Severity is not null && !Severities.Contains(query.Severity))
            return ApiProblems.InvalidFilter(HttpContext, "severity geçersiz.");

        if (query.Status is not null && !Statuses.Contains(query.Status))
            return ApiProblems.InvalidFilter(HttpContext, "status geçersiz.");

        if (!SortFields.Contains(query.SortBy))
            return ApiProblems.InvalidFilter(HttpContext, "sortBy createdAt, completedAt veya findingCount olmalıdır.");

        if (query.SortDirection is not ("asc" or "desc"))
            return ApiProblems.InvalidFilter(HttpContext, "sortDirection asc veya desc olmalıdır.");

        if (query.FromUtc is { } start && query.ToUtc is { } end && start >= end)
            return ApiProblems.InvalidFilter(HttpContext, "from, to değerinden önce olmalıdır.");

        return Ok(await queries.GetReviewsAsync(query, cancellationToken));
    }

    [HttpGet("{reviewId:guid}")]
    public async Task<IActionResult> Detail(
        Guid reviewId,
        CancellationToken cancellationToken)
    {
        var review = await queries.GetReviewAsync(reviewId, cancellationToken);

        return review is null
            ? ApiProblems.Create(
                HttpContext,
                StatusCodes.Status404NotFound,
                "Review bulunamadı",
                "İstenen reviewId için kayıt bulunamadı.",
                "review_not_found")
            : Ok(review);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
