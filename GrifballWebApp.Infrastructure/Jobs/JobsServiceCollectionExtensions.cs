using Microsoft.Extensions.DependencyInjection.Extensions;
using Quartz;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GrifballWebApp.Infrastructure.Jobs;

/// <summary>
/// Quartz.NET, for the scheduled and one-off background jobs: its job store is in the app's database (the AddQuartz
/// migration made the tables, on each provider), so the jobs, their schedules and their history are shared by every
/// pod. Only the worker roles start the scheduler (<see cref="Hosting.AppRole.WorkerHostedServices"/>); an API pod
/// builds it in standby, which reads and changes the store (the Jobs page, "run now") without firing anything.
/// </summary>
public static class JobsServiceCollectionExtensions
{
    /// <summary>The execution history kept, in the database: a week, at most this many runs per job (failures not counted).</summary>
    public static readonly TimeSpan HistoryRetention = TimeSpan.FromDays(7);
    public const int HistoryPerJob = 200;
    public const int HistoryPerScheduler = 5000;

    /// <summary>
    /// The execution group of the jobs that pull players' games from Halo Infinite (DataPullService): one runs at a time
    /// across the pods, or two would ask for and save the same games at once.
    /// </summary>
    public const string HaloMatchPulls = "halo-match-pulls";

    /// <summary>The execution group of the Database Backup page's backup and export: one at a time, as each copy holds a table's rows in memory.</summary>
    public const string DatabaseBackups = "database-backups";

    /// <summary>The execution group of the matches' Blender files: one at a time, as each is hundreds of megabytes on the way to the render service.</summary>
    public const string MatchBlends = "match-blends";

    public static IServiceCollection AddJobs(this IServiceCollection services, IConfiguration configuration, Action<RecurringJobs> recurring)
    {
        var jobs = new RecurringJobs();
        recurring(jobs);
        services.AddSingleton(jobs);
        services.TryAddSingleton(TimeProvider.System);
        services.AddTransient<JobsService>();
        services.AddTransient<OnDemandJobs>();
        services.AddSingleton<RepeatedFailures>();

        var provider = configuration.GetDatabaseProvider();
        var connectionString = configuration.GetConnectionString("GrifballWebApp") ?? throw new Exception("GrifballContext failed to configure");

        services.AddQuartz(q =>
        {
            // A run started from an API pod is a trigger in the database, which the worker only sees when it next looks
            // (30 s when idle by default): look every 5 s, so "run now" on the Jobs page runs within a few seconds.
            q.ConfigureScheduler(scheduler => scheduler.IdleWaitTime = TimeSpan.FromSeconds(5));
            // A run someone started runs as them, set before the job is built, so its saves are audited as theirs (JobUser)
            q.ConfigureJobScope((scope, bundle, _) => JobUser.Apply(scope, bundle));
            // The names the job types were stored under before they moved to this project, for a rolling update's older pods
            q.UseTypeLoader(loader =>
            {
                RenamedJobTypes.Declare(loader);
                foreach (var (name, type) in jobs.RenamedTypes)
                    loader.Map(name, type);
            });
            // Across every pod sharing the store, not each: with several workers, still one at a time
            q.UseExecutionLimits(limits => limits
                .ForGroup(HaloMatchPulls, 1, ExecutionLimitScope.Cluster)
                .ForGroup(DatabaseBackups, 1, ExecutionLimitScope.Cluster)
                .ForGroup(MatchBlends, 1, ExecutionLimitScope.Cluster));
            q.UsePersistentStore(store =>
            {
                if (provider == DatabaseProvider.Postgres)
                    store.UsePostgres(connectionString);
                else if (provider == DatabaseProvider.Sqlite)
                    store.UseSqlite(connectionString);
                else
                    store.UseSqlServer(connectionString);
                store.UseSystemTextJsonSerializer();
                store.UseExecutionHistory();
                // Several pods share the store: clustered, each trigger fires on one of them, and a rolling deploy's two
                // workers never run a job twice. A worker that dies has its runs cleared once the others see it gone (its
                // execution-group slots freed), not run again: a recurring job runs at its next firing, an on-demand one is
                // started again. SQLite locks in process and can't be clustered (Quartz refuses it), but it is one pod
                // anyway (docs/sqlite.md).
                if (provider != DatabaseProvider.Sqlite)
                    store.UseClustering();
                // Triggers acquired under the store's lock: the execution groups' cluster-wide counts are then exact, so
                // two workers acquiring at once can't both take a group's last slot (a backup and the scratch server's
                // stop, two Halo pulls). A few workers acquiring one at a time costs nothing that matters.
                store.ConfigureStore(options => options.AcquireTriggersWithinLock = true);
            });

            foreach (var (type, job) in jobs.All)
            {
                q.AddJob(type, j => j
                    .WithIdentity(job.Key)
                    .WithDescription(job.Description)
                    // Durable: the job stays while its trigger is removed (turned off), so the Jobs page still lists it
                    .StoreDurably()
                    // A slow run delays the next instead of overlapping it, on every pod
                    .DisallowConcurrentExecution());
            }

            // The key Quartz's one-off scheduling stores them under, made here so the Jobs page lists them (with their
            // description) before the first run; one run at a time, the next request's waits
            foreach (var job in jobs.OnDemand)
            {
                q.AddJob(job.Type, j => j
                    .WithIdentity(job.Key)
                    .WithDescription(job.Description)
                    .StoreDurably()
                    .DisallowConcurrentExecution());
            }
        });

        services.AddQuartzExecutionHistory(options =>
        {
            options.Retention = HistoryRetention;
            options.MaxEntriesPerJob = HistoryPerJob;
            options.MaxEntriesPerScheduler = HistoryPerScheduler;
        });

        // In this order: the seeder's StartAsync makes the missing triggers before Quartz's starts the scheduler.
        services.AddHostedService<RecurringJobSeeder>();
        services.AddQuartzHostedService(options =>
        {
            // A deploy lets a running job finish (within the host's shutdown timeout) instead of abandoning it
            options.WaitForJobsToComplete = true;
            // Firing starts once the host has started, not while the other hosted services are still starting
            options.AwaitApplicationStarted = true;
        });
        return services;
    }
}
