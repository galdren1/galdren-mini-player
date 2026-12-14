using System;
using System.Linq;
using System.Threading;
using System.Windows;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\GaldrenStudio.MiniPlayer.1", out bool first);
        using var reopen = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\GaldrenStudio.MiniPlayer.Open.1");
        bool background = args.Contains("--background");
        if (!first)
        {
            if (!background) reopen.Set();
            return;
        }
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var player = new MusicPanel();
        application.MainWindow = player;
        var signal = ThreadPool.RegisterWaitForSingleObject(reopen,
            (_, _) => player.Dispatcher.InvokeAsync(player.Open), null, Timeout.Infinite, executeOnlyOnce: false);
        try
        {
            if (!background) player.Open();
            application.Run();
        }
        finally { signal.Unregister(null); }
    }
}
