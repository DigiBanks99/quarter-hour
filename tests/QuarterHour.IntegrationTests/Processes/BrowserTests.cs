using QuarterHour.Infrastructure.Processes;

namespace QuarterHour.IntegrationTests.Processes;

public sealed class BrowserTests
{
    [Test]
    [Arguments("http://localhost:7711", "http://localhost:7711")]
    [Arguments("http://0.0.0.0:7711", "http://localhost:7711")]
    [Arguments("http://[::]:7711", "http://localhost:7711")]
    [Arguments("http://+:7711", "http://localhost:7711")]
    [Arguments("https://localhost:7712;http://127.0.0.1:7711", "http://127.0.0.1:7711")]
    [Arguments("https://localhost:7712", "https://localhost:7712")]
    public void TheAppListens(string addresses, string expected)
    {
        string? address = Browser.AddressToOpen(addresses.Split(';'));

        ItShouldOpenAnAddressABrowserCanReach();

        void ItShouldOpenAnAddressABrowserCanReach() => address.ShouldBe(expected);
    }

    [Test]
    [Arguments("")]
    [Arguments("unix:/tmp/quarterhour.sock")]
    public void TheAppHasNoWebAddress(string addresses)
    {
        string? address = Browser.AddressToOpen(addresses.Split(';'));

        ItShouldOpenNothing();

        void ItShouldOpenNothing() => address.ShouldBeNull();
    }
}
