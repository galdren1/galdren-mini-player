using System;

internal readonly record struct MediaTimeline(TimeSpan Start, TimeSpan End, TimeSpan SeekStart, TimeSpan SeekEnd)
{
    internal double Seconds => Math.Max(0, (End - Start).TotalSeconds);
    internal bool CanSeek => Seconds > 0 && SeekEnd > SeekStart;

    internal double Position(TimeSpan position, DateTimeOffset updated, DateTimeOffset now, bool playing)
    {
        double delta = playing && updated != default ? Math.Max(0, (now - updated).TotalSeconds) : 0;
        return Math.Clamp((position - Start).TotalSeconds + delta, 0, Seconds);
    }

    internal long Seek(double seconds) =>
        Math.Clamp(Start.Ticks + TimeSpan.FromSeconds(Math.Clamp(seconds, 0, Seconds)).Ticks, SeekStart.Ticks, SeekEnd.Ticks);
}
