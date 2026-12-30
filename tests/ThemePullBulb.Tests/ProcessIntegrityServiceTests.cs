using ThemePullBulb.Services;

namespace ThemePullBulb.Tests;

public class ProcessIntegrityServiceTests
{
    [Theory]
    [InlineData(ProcessIntegrityService.UntrustedIntegrityRid, true)]
    [InlineData(ProcessIntegrityService.LowIntegrityRid, true)]
    [InlineData(0x1FFFu, true)]
    [InlineData(ProcessIntegrityService.MediumIntegrityRid, false)]
    [InlineData(ProcessIntegrityService.HighIntegrityRid, false)]
    public void IsBelowMediumIntegrity_ClassifiesIntegrityRidsAccurately(uint rid, bool expectedBelowMedium)
    {
        Assert.Equal(expectedBelowMedium, ProcessIntegrityService.IsBelowMediumIntegrity(rid));
    }

    [Fact]
    public void TryGetCurrentProcessIntegrityRid_ReturnsValidKnownIntegrityLevelAndConsistentFlag()
    {
        uint? rid = ProcessIntegrityService.TryGetCurrentProcessIntegrityRid();

        Assert.NotNull(rid);
        Assert.True(rid.Value <= 0x5000u, $"Unexpected integrity RID 0x{rid.Value:X}");
        Assert.Equal(
            ProcessIntegrityService.IsBelowMediumIntegrity(rid.Value),
            ProcessIntegrityService.IsCurrentProcessLowIntegrity());
    }

    [Fact]
    public void BuildLowIntegrityGuidance_IncludesExecutablePathAndActionableExplanation()
    {
        string guidance = ProcessIntegrityService.BuildLowIntegrityGuidance(@"E:\Demo\ThemePullBulb.exe");

        Assert.Contains(@"E:\Demo\ThemePullBulb.exe", guidance);
        Assert.Contains("低完整性", guidance);
        Assert.Contains("托盘图标", guidance);
    }
}
