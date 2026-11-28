using Quartz;
using Quartz.Impl;
using Microsoft.Extensions.Options;

namespace ObservePlatform.Api.Modules.Alerting;

[DisallowConcurrentExecution]
public sealed class AlertEvaluationJob(AlertEvaluationService evaluator) : IJob
{
    public async ValueTask Execute(
        IJobExecutionContext context,
        CancellationToken cancellationToken)
    {
        await evaluator.EvaluateDueRulesAsync(cancellationToken);
    }
}

public sealed class AlertSchedulerHostedService(
    IServiceProvider services,
    IConfiguration configuration,
    ILoggerFactory loggerFactory,
    ILogger<AlertSchedulerHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var connectionString = configuration.GetConnectionString("Platform");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Platform is required for the persistent alert scheduler.");
        }
        var jobFactory = new MicrosoftDependencyInjectionJobFactory(
            services,
            Options.Create(new JobFactoryOptions()),
            loggerFactory);
        var scheduler = await QuartzSchedulerBuilder
            .Create(configurator => configurator
                .ConfigureScheduler(options =>
                    options.InstanceName = "observe-platform-alerts")
                .UseDefaultThreadPool(maxConcurrency: 1)
                .UseJobFactory(jobFactory)
                .UsePersistentStore(store => store
                    .UsePostgres(connectionString)
                    .ConfigureStore(options =>
                    {
                        options.TablePrefix = "QRTZ_";
                        options.StoreJobDataAsStrings = true;
                    })
                    .UseClustering()
                    .ProvisionSchema()))
            .BuildScheduler(stoppingToken);
        var job = JobBuilder.Create<AlertEvaluationJob>()
            .WithIdentity("alert-evaluation", "observe-platform")
            .Build();
        var trigger = TriggerBuilder.Create()
            .WithIdentity("alert-evaluation-every-15s", "observe-platform")
            .StartNow()
            .WithSimpleSchedule(schedule => schedule
                .WithInterval(TimeSpan.FromSeconds(15))
                .RepeatForever()
                .WithMisfireInstruction(SimpleTriggerMisfireInstruction.IgnoreMisfires))
            .Build();
        if (await scheduler.GetTrigger(trigger.Key, stoppingToken) is null)
        {
            await scheduler.ScheduleJob(job, trigger);
        }
        await scheduler.Start(stoppingToken);
        logger.LogInformation("Quartz alert scheduler started with persistent clustered storage.");

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            await scheduler.Shutdown(waitForJobsToComplete: false, CancellationToken.None);
        }
    }
}
