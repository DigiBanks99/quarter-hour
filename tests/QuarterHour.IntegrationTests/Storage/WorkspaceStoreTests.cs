using System.Text.Json;
using QuarterHour.Core.Configuration;
using QuarterHour.Infrastructure.Storage;

namespace QuarterHour.IntegrationTests.Storage;

public sealed class WorkspaceStoreTests : IDisposable
{
    private readonly TemporaryDirectory _data = new();
    private readonly WorkspaceStore _store;

    public WorkspaceStoreTests()
    {
        _store = new WorkspaceStore(new DataDirectory(_data.Path));
    }

    [Test]
    public void TheAppStartsForTheFirstTime()
    {
        WorkspaceConfig config = _store.LoadConfig();

        ItShouldStartWithTheStarterRules();
        ItShouldSaveThemForNextTime();

        void ItShouldStartWithTheStarterRules() => config.Rules.ShouldContain(rule => rule.Name == "Coffee runs");

        void ItShouldSaveThemForNextTime() => File.Exists(Path.Combine(_data.Path, "config.json")).ShouldBeTrue();
    }

    [Test]
    public void TheConfigurationIsChangedAndReloaded()
    {
        WorkspaceConfig config = _store.LoadConfig();
        config.Locations.Schedule.Add(new LocationScheduleRule { Location = "Entelect", Days = [DayOfWeek.Friday], AnchorDate = new DateOnly(2026, 11, 6) });
        config.Rounding.RoundUpFromMinutes = 8;
        _store.SaveConfig(config);

        WorkspaceConfig reloaded = _store.LoadConfig();
        string json = File.ReadAllText(Path.Combine(_data.Path, "config.json"));

        ItShouldKeepTheChanges();
        ItShouldWriteReadableJson();

        void ItShouldKeepTheChanges() => reloaded.ShouldSatisfyAllConditions(
            () => reloaded.Locations.Schedule.Single().AnchorDate.ShouldBe(new DateOnly(2026, 11, 6)),
            () => reloaded.Locations.Schedule.Single().Days.ShouldBe([DayOfWeek.Friday]),
            () => reloaded.Rounding.RoundUpFromMinutes.ShouldBe(8));

        void ItShouldWriteReadableJson() => json.ShouldSatisfyAllConditions(
            () => json.ShouldContain("\"Friday\""),
            () => json.ShouldContain("\"2026-11-06\""));
    }

    [Test]
    public void AJournalWrittenBeforeEntriesCouldBeTargetsIsLoaded()
    {
        File.WriteAllText(Path.Combine(_data.Path, "journal.json"), """{"candidates":{"commit:a1":{"blockId":"agent:x"},"pr:7":{"notRelevant":true}}}""");

        Journal journal = _store.LoadJournal();

        ItShouldLoadTheBlockTarget();
        ItShouldLoadNotRelevant();
        ItShouldHaveNoOtherTargets();

        void ItShouldLoadTheBlockTarget() => journal.Candidates["commit:a1"].BlockId.ShouldBe("agent:x");

        void ItShouldLoadNotRelevant() => journal.Candidates["pr:7"].NotRelevant.ShouldBeTrue();

        void ItShouldHaveNoOtherTargets() => journal.Candidates.Values.ShouldAllBe(choice => choice.EntryId == null && choice.ManualEntryId == null);
    }

    [Test]
    public void ACandidateAttachedToAnEntryAndAManualEntryIsSavedAndReloaded()
    {
        Journal journal = _store.LoadJournal();
        journal.Candidates["commit:a1"] = new CandidateOverride { EntryId = "e1" };
        journal.Candidates["commit:a2"] = new CandidateOverride { ManualEntryId = "m1" };
        _store.SaveJournal(journal);

        Journal reloaded = _store.LoadJournal();

        ItShouldKeepTheEntryTarget();
        ItShouldKeepTheManualEntryTarget();
        ItShouldNotCallEitherEmpty();

        void ItShouldKeepTheEntryTarget() => reloaded.Candidates["commit:a1"].ShouldSatisfyAllConditions(
            choice => choice.EntryId.ShouldBe("e1"),
            choice => choice.ManualEntryId.ShouldBeNull(),
            choice => choice.BlockId.ShouldBeNull());

        void ItShouldKeepTheManualEntryTarget() => reloaded.Candidates["commit:a2"].ShouldSatisfyAllConditions(
            choice => choice.ManualEntryId.ShouldBe("m1"),
            choice => choice.EntryId.ShouldBeNull());

        void ItShouldNotCallEitherEmpty() => reloaded.Candidates.Values.ShouldAllBe(choice => !choice.IsEmpty);
    }

    [Test]
    public void WhatASessionCountsAsIsSavedReloadedAndClearedByRemovingIt()
    {
        Journal journal = _store.LoadJournal();
        journal.CountedAs["s1"] = "client-360";
        journal.CountedAs["s2"] = "home";
        _store.SaveJournal(journal);
        Journal reloaded = _store.LoadJournal();
        reloaded.CountedAs.Remove("s2");
        _store.SaveJournal(reloaded);

        Journal cleared = _store.LoadJournal();

        ItShouldKeepTheChoice();
        ItShouldForgetAClearedChoice();

        void ItShouldKeepTheChoice() => cleared.CountedAs["s1"].ShouldBe("client-360");

        void ItShouldForgetAClearedChoice() => cleared.CountedAs.ContainsKey("s2").ShouldBeFalse();
    }

    [Test]
    public void AJournalWrittenBeforeSessionsCouldCountAsAnotherProjectIsLoadedWithNoChoices()
    {
        File.WriteAllText(Path.Combine(_data.Path, "journal.json"), """{"candidates":{"commit:a1":{"blockId":"agent:x"}}}""");

        Journal journal = _store.LoadJournal();

        ItShouldHaveNoChoices();

        void ItShouldHaveNoChoices() => journal.CountedAs.ShouldBeEmpty();
    }

    [Test]
    public void AnEntrysCategoryLocationAndDismissedWarningsAreSavedAndReloaded()
    {
        Journal journal = _store.LoadJournal();
        journal.Entries["e1"] = new EntryOverride { CategoryId = "client-development", Location = "Client", Dismissed = ["MixedCategories", "CalendarEvent"] };
        _store.SaveJournal(journal);

        Journal reloaded = _store.LoadJournal();

        ItShouldKeepEverythingAboutTheEntry();
        ItShouldNotCallItEmpty();

        void ItShouldKeepEverythingAboutTheEntry() => reloaded.Entries["e1"].ShouldSatisfyAllConditions(
            entry => entry.CategoryId.ShouldBe("client-development"),
            entry => entry.Location.ShouldBe("Client"),
            entry => entry.Dismissed.ShouldBe(["MixedCategories", "CalendarEvent"]));

        void ItShouldNotCallItEmpty() => reloaded.Entries["e1"].IsEmpty.ShouldBeFalse();
    }

    [Test]
    public void AJournalWrittenBeforeEntriesKeptACategoryIsLoaded()
    {
        File.WriteAllText(Path.Combine(_data.Path, "journal.json"), """{"entries":{"e1":{"unticked":["portal: Fix filters"]},"e2":{"dismissed":null}}}""");

        Journal journal = _store.LoadJournal();

        ItShouldLoadTheTicksWithoutACategoryOrLocation();
        ItShouldLoadAnEntryWithoutDismissals();

        void ItShouldLoadTheTicksWithoutACategoryOrLocation() => journal.Entries["e1"].ShouldSatisfyAllConditions(
            entry => entry.Unticked.ShouldBe(["portal: Fix filters"]),
            entry => entry.CategoryId.ShouldBeNull(),
            entry => entry.Location.ShouldBeNull(),
            entry => entry.Dismissed.ShouldBeEmpty());

        void ItShouldLoadAnEntryWithoutDismissals() => journal.Entries["e2"].Dismissed.ShouldBeEmpty();
    }

    [Test]
    public void TheJournalIsSaved()
    {
        Journal journal = _store.LoadJournal();
        journal.ManualEntries.Add(new ManualEntry { Date = new DateOnly(2026, 11, 9), Start = new TimeOnly(9, 30), Minutes = 90, Description = "Workshop" });
        journal.Overrides["cal:1"] = new ActivityOverride { Excluded = true };
        _store.SaveJournal(journal);

        Journal reloaded = _store.LoadJournal();

        ItShouldComeBackTheSame();

        void ItShouldComeBackTheSame() => reloaded.ShouldSatisfyAllConditions(
            () => reloaded.ManualEntries.Single().Start.ShouldBe(new TimeOnly(9, 30)),
            () => reloaded.Overrides["cal:1"].Excluded.ShouldBe(true));
    }

    [Test]
    public void SomethingElseIsImportedAsConfiguration()
    {
        Exception? exception = null;
        try
        {
            WorkspaceStore.ImportConfig("[1, 2, 3]");
        }
        catch (Exception caught)
        {
            exception = caught;
        }

        ItShouldBeRefused();

        void ItShouldBeRefused() => exception.ShouldBeAssignableTo<JsonException>();
    }

    [Test]
    public void AConfigurationWithAPeriodStartDayIsLoaded()
    {
        string file = Path.Combine(_data.Path, "config.json");
        File.WriteAllText(file, """{ "schemaVersion": 2, "general": { "timeZoneId": "UTC", "periodStartDay": 26 } }""");

        WorkspaceConfig config = _store.LoadConfig();
        _store.SaveConfig(config);
        string saved = File.ReadAllText(file);

        ItShouldKeepTheRestOfTheSettings();
        ItShouldDropTheStartDayWhenSaving();

        void ItShouldKeepTheRestOfTheSettings() => config.General.TimeZoneId.ShouldBe("UTC");

        void ItShouldDropTheStartDayWhenSaving() => saved.ShouldNotContain("periodStartDay");
    }

    public void Dispose() => _data.Dispose();
}
