using QuarterHour.Core.Configuration;

namespace QuarterHour.Core.Tests.Configuration;

/// <summary>The working day the Day page's bar spans: it has to end after it starts.</summary>
public sealed class WorkHoursTests
{
    [Test]
    public void ANewWorkspaceWorksEightToFive()
    {
        TargetSettings targets = new();

        ItShouldStartAtEight();
        ItShouldEndAtFive();

        void ItShouldStartAtEight() => targets.WorkDayStart.ShouldBe(new TimeOnly(8, 0));

        void ItShouldEndAtFive() => targets.WorkDayEnd.ShouldBe(new TimeOnly(17, 0));
    }

    [Test]
    public void AWorkingDayThatEndsAfterItStartsIsSet()
    {
        TargetSettings targets = new();

        bool set = targets.TrySetWorkHours(new TimeOnly(7, 30), new TimeOnly(16, 0));

        ItShouldSayItWasSet();
        ItShouldKeepTheNewHours();

        void ItShouldSayItWasSet() => set.ShouldBeTrue();

        void ItShouldKeepTheNewHours() => (targets.WorkDayStart, targets.WorkDayEnd).ShouldBe((new TimeOnly(7, 30), new TimeOnly(16, 0)));
    }

    [Test]
    [Arguments(17, 8)]
    [Arguments(9, 9)]
    public void AWorkingDayThatEndsBeforeItStartsIsRefused(int start, int end)
    {
        TargetSettings targets = new();

        bool set = targets.TrySetWorkHours(new TimeOnly(start, 0), new TimeOnly(end, 0));

        ItShouldSayItWasNotSet();
        ItShouldKeepTheHoursItHad();

        void ItShouldSayItWasNotSet() => set.ShouldBeFalse();

        void ItShouldKeepTheHoursItHad() => (targets.WorkDayStart, targets.WorkDayEnd).ShouldBe((new TimeOnly(8, 0), new TimeOnly(17, 0)));
    }

    [Test]
    public void AConfigurationFileWithoutWorkHoursGetsTheDefault()
    {
        WorkspaceConfig config = System.Text.Json.JsonSerializer.Deserialize<WorkspaceConfig>("""{ "Targets": { "StandardDayHours": 8 } }""")!.Normalize();

        ItShouldWorkEightToFive();

        void ItShouldWorkEightToFive() => (config.Targets.WorkDayStart, config.Targets.WorkDayEnd).ShouldBe((new TimeOnly(8, 0), new TimeOnly(17, 0)));
    }
}
