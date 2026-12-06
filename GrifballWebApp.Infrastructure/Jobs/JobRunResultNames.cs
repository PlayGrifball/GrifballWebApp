using Quartz;

namespace GrifballWebApp.Infrastructure.Jobs;

/// <summary>
/// A run's result as the API and pages show it: the result's name, but American English (Quartz's own names are British).
/// Compare a run DTO's Result with these, never with nameof(JobRunResult.…).
/// </summary>
internal static class JobRunResultNames
{
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
    public const string Canceled = "Canceled";
    public const string Skipped = "Skipped";

    public static string DisplayName(this JobRunResult result) => result switch
    {
        JobRunResult.Succeeded => Succeeded,
        JobRunResult.Failed => Failed,
        JobRunResult.Cancelled => Canceled,
        JobRunResult.Skipped => Skipped,
        _ => result.ToString(),
    };
}
