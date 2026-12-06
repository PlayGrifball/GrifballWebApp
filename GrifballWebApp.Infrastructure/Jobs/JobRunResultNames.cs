using Quartz;

namespace GrifballWebApp.Infrastructure.Jobs;

/// <summary>
/// A run's result as the API and pages show it: the result's name, but American English (Quartz's own names are British).
/// Compare a run DTO's Result with these, never with nameof(JobRunResult.…).
/// </summary>
internal static class JobRunResultNames
{
    public const string Succeeded = nameof(JobRunResult.Succeeded);
    public const string Canceled = "Canceled";

    public static string DisplayName(this JobRunResult result) =>
        result is JobRunResult.Cancelled ? Canceled : result.ToString();
}
