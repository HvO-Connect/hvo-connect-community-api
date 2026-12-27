using Quartz;

namespace API.Controllers;

internal sealed class SimpleJobContext : IJobExecutionContext
{
    private readonly Dictionary<object, object> _dataMap = new();

    public CancellationToken CancellationToken => default;
    public IScheduler Scheduler => throw new NotImplementedException();
    public ITrigger Trigger => throw new NotImplementedException();
    public ICalendar Calendar => throw new NotImplementedException();
    public IJobDetail JobDetail => throw new NotImplementedException();
    public IJob JobInstance => throw new NotImplementedException();
    public DateTimeOffset FireTimeUtc => DateTimeOffset.UtcNow;
    public DateTimeOffset? ScheduledFireTimeUtc => null;
    public DateTimeOffset? PreviousFireTimeUtc => null;
    public DateTimeOffset? NextFireTimeUtc => null;
    public int RefireCount => 0;
    public int RetryAttempt => 0;
    public string FireInstanceId => Guid.NewGuid().ToString();
    public bool Recovering => false;
    public TriggerKey? RecoveringTriggerKey => null;
    public JobDataMap MergedJobDataMap { get; } = new();
    public JobExecutionException? JobException { get; set; }
    public object? Result { get; set; }
    public TimeSpan JobRunTime => TimeSpan.Zero;

    public object? Get(object key) => _dataMap.TryGetValue(key, out var value) ? value : null;
    public void Put(object key, object value) => _dataMap[key] = value;
}
