using Microsoft.AspNetCore.Mvc;
using ReviewBot.Application.Dashboard;
using ReviewBot.Contracts;

namespace ReviewBot.Api.Controllers;

[ApiController]
[Route("api/findings")]
public sealed class FindingsController(
    IFindingFeedbackStore feedbackStore,
    TimeProvider timeProvider) : ControllerBase
{
    [HttpPost("{findingId:guid}/feedback")]
    public async Task<IActionResult> Feedback(
        Guid findingId,
        [FromBody] FindingFeedbackRequest? request,
        CancellationToken cancellationToken)
    {
        var reason = string.IsNullOrWhiteSpace(request?.Reason)
            ? null
            : request.Reason.Trim();

        if (request is null || !FeedbackRules.IsValid(request.Label, reason))
        {
            return ApiProblems.Create(
                HttpContext,
                StatusCodes.Status400BadRequest,
                "Geçersiz feedback",
                "label true_positive, false_positive veya unsure olmalı; " +
                $"reason en fazla {FeedbackRules.MaxReasonLength} karakter olabilir.",
                "invalid_feedback");
        }

        var (outcome, response) = await feedbackStore.SaveAsync(
            findingId,
            request.Label,
            reason,
            timeProvider.GetUtcNow().UtcDateTime,
            cancellationToken);

        return outcome == FeedbackOutcome.FindingNotFound
            ? ApiProblems.Create(
                HttpContext,
                StatusCodes.Status404NotFound,
                "Bulgu bulunamadı",
                "İstenen findingId için kayıt bulunamadı.",
                "finding_not_found")
            : Ok(response);
    }
}
