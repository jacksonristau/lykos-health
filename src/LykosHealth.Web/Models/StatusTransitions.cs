namespace LykosHealth.Web.Models;

/// <summary>Allowed workflow: New → In review → Resolved, with Resolved → In review to reopen.</summary>
public static class StatusTransitions
{
    private static readonly Dictionary<ReportStatus, ReportStatus[]> Allowed = new()
    {
        [ReportStatus.New] = [ReportStatus.InReview],
        [ReportStatus.InReview] = [ReportStatus.Resolved],
        [ReportStatus.Resolved] = [ReportStatus.InReview],
    };

    public static IReadOnlyList<ReportStatus> NextFrom(ReportStatus current) => Allowed[current];

    public static bool CanTransition(ReportStatus from, ReportStatus to) => Allowed[from].Contains(to);

    public static string ActionLabel(ReportStatus from, ReportStatus to) => (from, to) switch
    {
        (ReportStatus.New, ReportStatus.InReview) => "Start review",
        (ReportStatus.InReview, ReportStatus.Resolved) => "Mark resolved",
        (ReportStatus.Resolved, ReportStatus.InReview) => "Reopen",
        _ => $"Move to {to.DisplayName()}",
    };
}
