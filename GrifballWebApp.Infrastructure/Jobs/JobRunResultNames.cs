using Quartz;

namespace GrifballWebApp.Infrastructure.Jobs;

/// <summary>
/// A run's result as the API and pages show it: the result's name, but American English (Quartz's own names are British).
/// </summary>
internal static class JobRunResultNames
{
    public static string DisplayName(this JobRunResult result) => result switch
    {
        JobRunResult.Cancelled => "Canceled",
        _ => result.ToString(),
    };
}
