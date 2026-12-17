using Microsoft.Extensions.Configuration.Memory;
using QuarterHour.Infrastructure.Storage;

namespace QuarterHour.App;

/// <summary>What the published executable does on its own: read the shared Graph registration.</summary>
public static class Startup
{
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
}
