namespace LoadRunner;

/// <summary>Time since the start of the run: one zero for the sender's plan and the visitors' measurements.</summary>
internal sealed class RunClock(TimeProvider time)
{
    private readonly long _start = time.GetTimestamp();

    public TimeProvider Time => time;

    public TimeSpan Elapsed => time.GetElapsedTime(_start);
}