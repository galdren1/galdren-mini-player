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

var bar = new System.Drawing.Rectangle(0, 1032, 1920, 48);
var tray = new System.Drawing.Rectangle(1670, 1032, 250, 48);
var taskbar = new TaskbarLayout(0, bar, tray, 1.25);
var indicator = new System.Drawing.Rectangle(1530, 1040, 125, 28);
System.Drawing.Rectangle[] few = [new(0, 1032, 560, 48)];
System.Drawing.Rectangle[] many = [.. few, new(560, 1032, 235, 48)];
var atRest = taskbar.Player(few, indicator.Left);
var crowded = taskbar.Player(many, indicator.Left);
Equal(bar.Contains(atRest) && !atRest.IntersectsWith(indicator) && !atRest.IntersectsWith(tray), true, "player fits inside the taskbar and before the battery");
Equal(crowded.Width < atRest.Width && !crowded.IntersectsWith(many[1]), true, "opening more apps shrinks the player");
Equal(taskbar.Player(few, indicator.Left).Width > crowded.Width, true, "closing apps gives space back to the player");
Equal(taskbar.Player([new(0, 1032, 1400, 48)], indicator.Left).IsEmpty, true, "hide the player when no suitable slot remains");
Equal(taskbar.Player([], int.MaxValue).IsEmpty, true, "hide until reliable shell geometry is available");
Equal((taskbar with { Bar = bar with { Height = 4 } }).Player(few, int.MaxValue).IsEmpty, true, "hide the player with an auto-hidden taskbar");
System.Drawing.Rectangle[] centered = [new(700, 1032, 640, 48), new(0, 1032, 80, 48)];
var alternate = taskbar.Player(centered, indicator.Left);
Equal(!alternate.IsEmpty && alternate.Right < centered[0].Left, true, "use space beside centered taskbar buttons");

Exception? stripInitializationError = null;
var uiThread = new Thread(() =>
{
    try
    {
        var strip = new TaskbarMediaStrip(new DesktopSettings(), null, () => { },
            _ => Task.CompletedTask, (_, _) => Task.CompletedTask);
        strip.Close();
    }
    catch (Exception ex) { stripInitializationError = ex; }
});
uiThread.SetApartmentState(ApartmentState.STA);
uiThread.Start();
uiThread.Join();
if (stripInitializationError is not null)
    throw new InvalidOperationException("Could not initialize the taskbar strip", stripInitializationError);
Console.WriteLine("PASS initialize and close the WPF taskbar strip");
