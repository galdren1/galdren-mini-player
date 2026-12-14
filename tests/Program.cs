static void Equal<T>(T actual, T expected, string scenario)
{
    if (!EqualityComparer<T>.Default.Equals(actual, expected))
        throw new InvalidOperationException($"{scenario}: expected {expected}, got {actual}");
    Console.WriteLine($"PASS {scenario}");
}

static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);
var now = new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);
var track = new MediaTimeline(S(50), S(150), S(55), S(140));
Equal(track.Position(S(68), now.AddSeconds(-4), now, true), 22d, "playing time advances");
Equal(track.Position(S(68), now.AddSeconds(-4), now, false), 18d, "paused time stays still");
Equal(track.Position(S(68), now.AddSeconds(4), now, true), 18d, "future timestamp does not rewind playback");
Equal(track.Position(S(149), now.AddSeconds(-4), now, true), 100d, "playhead is bounded by duration");
Equal(track.Seek(0), S(55).Ticks, "lower seek limit with nonzero start");
Equal(track.Seek(110), S(140).Ticks, "upper seek limit");
Equal(default(MediaTimeline).CanSeek, false, "missing timeline cannot seek");
Equal(Releases.ParseTag("v1.2.3"), new Version(1, 2, 3, 0), "stable release tag");
Equal(Releases.ParseTag("v1.2.3-preview"), null, "reject pre-release tag");
Equal(Releases.ParseTag("v01.2.3"), null, "reject noncanonical version");
