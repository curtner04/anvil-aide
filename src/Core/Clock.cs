using System;

namespace AnvilAide.Core
{
    /// <summary>Time source. Tasks and the scheduler take an IClock so tests can control time.</summary>
    public interface IClock
    {
        DateTime UtcNow { get; }
    }

    public sealed class SystemClock : IClock
    {
        public static readonly SystemClock Instance = new SystemClock();
        public DateTime UtcNow { get { return DateTime.UtcNow; } }
    }

    /// <summary>A clock tests can set and advance.</summary>
    public sealed class ManualClock : IClock
    {
        public ManualClock(DateTime utcNow) { Now = utcNow; }
        public DateTime Now;
        public DateTime UtcNow { get { return Now; } }
        public void Advance(TimeSpan by) { Now = Now + by; }
    }
}
