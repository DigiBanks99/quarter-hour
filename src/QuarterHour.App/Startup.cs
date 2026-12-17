using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration.Memory;
using QuarterHour.Infrastructure.Processes;
using QuarterHour.Infrastructure.Storage;

namespace QuarterHour.App;

/// <summary>What the published executable does on its own: read the shared Graph registration, open the browser.</summary>
public static class Startup
{
    /// <summary>
    /// Where appsettings.json and wwwroot are: next to the executable, outside development. ASP.NET Core looks in the
    /// current directory, which for a published build is wherever it was started from (a Mac starts it in the home
    /// folder), so it would miss its settings and static files. Development keeps the project folder.
    /// </summary>
    public static string? ContentRoot()
    {
        string? environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        return string.Equals(environment, Environments.Development, StringComparison.OrdinalIgnoreCase) ? null : AppContext.BaseDirectory;
    }

    /// <summary>
    /// Adds <c>graph.json</c> from the data directory as the lowest-priority configuration, so environment variables
    /// (such as those the AppHost injects) and appsettings still win, and Settings → Calendar wins over all of them.
    /// </summary>
    public static void AddGraphFile(this ConfigurationManager configuration)
    {
        string path = new DataDirectory(configuration["QuarterHour:DataDirectory"]).GraphFile;
        IReadOnlyDictionary<string, string?> values = GraphFile.Read(path, out string? problem);
        if (problem is not null)
        {
            Console.Error.WriteLine(problem);
        }

        if (values.Count > 0)
        {
            ((IConfigurationBuilder)configuration).Sources.Insert(0, new MemoryConfigurationSource { InitialData = values });
        }
    }

    /// <summary>
    /// Listens on <c>QuarterHour:DefaultUrl</c> unless an address was given (<c>--urls</c>, ASPNETCORE_URLS, the launch
    /// profile, Aspire). Not a plain "Urls" in appsettings.json: that would outrank ASPNETCORE_URLS and break Aspire.
    /// </summary>
    public static void UseDefaultUrlUnlessSet(this WebApplicationBuilder builder)
    {
        bool addressGiven = new[] { "urls", "http_ports", "https_ports" }.Any(key => !string.IsNullOrWhiteSpace(builder.Configuration[key]))
            || builder.Configuration.GetSection("Kestrel:Endpoints").Exists();
        if (!addressGiven && builder.Configuration["QuarterHour:DefaultUrl"] is { Length: > 0 } defaultUrl)
        {
            builder.WebHost.UseUrls(defaultUrl);
        }
    }

    /// <summary>
    /// Runs the app and, outside development (where the launch profile or Aspire opens it), opens it in the browser once
    /// it listens. If its address is taken, QuarterHour is most likely already running: open that one instead.
    /// </summary>
    public static void RunAndOpen(this WebApplication app)
    {
        bool openBrowser = !app.Environment.IsDevelopment() && app.Configuration.GetValue("QuarterHour:OpenBrowser", false);
        ILogger logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("QuarterHour");

        app.Lifetime.ApplicationStarted.Register(() =>
        {
            ICollection<string> addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
            if (Browser.AddressToOpen(addresses) is not { } address)
            {
                return;
            }

            logger.LogInformation("QuarterHour is running at {Address}. Close this window to stop it.", address);
            if (openBrowser && !Browser.Open(address))
            {
                logger.LogWarning("Couldn't open a browser. Open {Address} yourself.", address);
            }
        });

        string? configured = Browser.AddressToOpen((app.Configuration["urls"] ?? "").Split(';'));
        if (configured is not null && IsAnswering(configured))
        {
            OpenRunning(configured);
            return;
        }

        try
        {
            app.Run();
        }
        catch (IOException exception) when (exception.InnerException is AddressInUseException && configured is not null)
        {
            OpenRunning(configured);
        }

        void OpenRunning(string address)
        {
            // The host may already be disposed here, so write to the console rather than through its logger.
            Console.WriteLine($"{address} is already in use, most likely by QuarterHour running in another window. Opening it instead. " +
                "If it isn't QuarterHour, start this one on another address with --urls http://localhost:<port>.");
            if (openBrowser)
            {
                Browser.Open(address);
            }
        }
    }

    private static bool IsAnswering(string address)
    {
        Uri uri = new(address);
        try
        {
            using System.Net.Sockets.TcpClient client = new();
            return client.ConnectAsync(uri.Host, uri.Port).Wait(TimeSpan.FromMilliseconds(500)) && client.Connected;
        }
        catch (AggregateException)
        {
            return false;
        }
    }
}
