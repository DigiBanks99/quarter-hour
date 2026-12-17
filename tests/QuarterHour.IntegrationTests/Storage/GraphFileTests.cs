using QuarterHour.Infrastructure.Storage;

namespace QuarterHour.IntegrationTests.Storage;

public sealed class GraphFileTests : IDisposable
{
    private readonly TemporaryDirectory _data = new();

    [Test]
    public void TheAdminSharedTheRegistration()
    {
        string path = _data.File("graph.json", """
            {
              // From the tenant admin
              "tenantId": " contoso.onmicrosoft.com ",
              "ClientId": "11111111-2222-3333-4444-555555555555",
              "ClientSecret": "not wanted",
            }
            """);

        IReadOnlyDictionary<string, string?> values = GraphFile.Read(path, out string? problem);

        ItShouldConfigureTheTenantAndClient();
        ItShouldIgnoreAnythingElse();
        ItShouldHaveNoProblem();

        void ItShouldConfigureTheTenantAndClient() => values.ShouldSatisfyAllConditions(
            () => values["QuarterHour:Graph:TenantId"].ShouldBe("contoso.onmicrosoft.com"),
            () => values["QuarterHour:Graph:ClientId"].ShouldBe("11111111-2222-3333-4444-555555555555"));

        void ItShouldIgnoreAnythingElse() => values.Count.ShouldBe(2);

        void ItShouldHaveNoProblem() => problem.ShouldBeNull();
    }

    [Test]
    public void NoRegistrationWasShared()
    {
        IReadOnlyDictionary<string, string?> values = GraphFile.Read(Path.Combine(_data.Path, "graph.json"), out string? problem);

        ItShouldConfigureNothing();
        ItShouldHaveNoProblem();

        void ItShouldConfigureNothing() => values.ShouldBeEmpty();

        void ItShouldHaveNoProblem() => problem.ShouldBeNull();
    }

    [Test]
    [Arguments("""{ "ClientId": "abc" """)]
    [Arguments("""["abc"]""")]
    public void TheFileIsMistyped(string content)
    {
        string path = _data.File("graph.json", content);

        IReadOnlyDictionary<string, string?> values = GraphFile.Read(path, out string? problem);

        ItShouldConfigureNothing();
        ItShouldSayWhichFileWasIgnored();

        void ItShouldConfigureNothing() => values.ShouldBeEmpty();

        void ItShouldSayWhichFileWasIgnored() => problem.ShouldNotBeNull().ShouldContain(path);
    }

    public void Dispose() => _data.Dispose();
}
