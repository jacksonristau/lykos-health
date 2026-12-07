using LykosHealth.Web.Models;

namespace LykosHealth.Tests;

public class StatusTransitionTests
{
    [Theory]
    [InlineData(ReportStatus.New, ReportStatus.InReview)]
    [InlineData(ReportStatus.InReview, ReportStatus.Resolved)]
    [InlineData(ReportStatus.Resolved, ReportStatus.InReview)]
    public void Allowed(ReportStatus from, ReportStatus to) => Assert.True(StatusTransitions.CanTransition(from, to));

    [Theory]
    [InlineData(ReportStatus.New, ReportStatus.Resolved)]   // must be reviewed first
    [InlineData(ReportStatus.New, ReportStatus.New)]
    [InlineData(ReportStatus.InReview, ReportStatus.New)]
    [InlineData(ReportStatus.Resolved, ReportStatus.New)]
    [InlineData(ReportStatus.Resolved, ReportStatus.Resolved)]
    public void NotAllowed(ReportStatus from, ReportStatus to) => Assert.False(StatusTransitions.CanTransition(from, to));

    [Fact]
    public void EveryStatusHasANextStep()
    {
        foreach (var s in Enum.GetValues<ReportStatus>())
            Assert.NotEmpty(StatusTransitions.NextFrom(s));
    }

    [Fact]
    public void SanitizedKey_IsDerivedFromUploadKey()
    {
        var r = new Report { TrackingId = "LH-00000000", Description = "x", LocationText = "x", PhotoKey = "uploads/abc.jpg" };
        Assert.Equal("sanitized/abc.jpg", r.SanitizedPhotoKey);
        r.PhotoKey = null;
        Assert.Null(r.SanitizedPhotoKey);
    }
}
