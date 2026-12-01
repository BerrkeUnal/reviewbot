namespace ReviewBot.Domain.Reviews;

public enum ReviewStatus
{
    Queued,
    Running,
    Completed,
    Partial,
    Failed
}

public enum ReviewStage
{
    None,
    Preparing,
    Analyzing,
    Publishing
}

public static class ReviewStatusRules
{
    public static bool CanTransition(
        ReviewStatus current,
        ReviewStatus next,
        bool retryable = false)
    {
        return current switch
        {
            ReviewStatus.Queued =>
                next is ReviewStatus.Running or ReviewStatus.Failed,

            ReviewStatus.Running =>
                next is ReviewStatus.Completed
                    or ReviewStatus.Partial
                    or ReviewStatus.Failed,

            ReviewStatus.Failed =>
                retryable && next == ReviewStatus.Queued,

            _ => false
        };
    }
}