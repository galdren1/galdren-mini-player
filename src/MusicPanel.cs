using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Playback = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

internal sealed partial class MusicPanel : Window
{
    private const string Product = "Mini Player";
    private const string Repo = "galdren-mini-player";
    private readonly DesktopSettings settings = DesktopSettings.Load(Product);
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(850) };
    private readonly Dictionary<int, Func<Session, Task<bool>>> commands = new()
    {
        [1] = session => CommandPlayback(session),
        [2] = session => session.TrySkipPreviousAsync().AsTask(),
        [3] = session => session.TrySkipNextAsync().AsTask()
    };
    private readonly TextBlock track = new() { FontSize = 22, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock artist = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock time = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock feedback = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly Image cover = new() { Stretch = Stretch.UniformToFill };
    private readonly Slider progress = new() { Minimum = 0, Maximum = 1, SmallChange = 5, LargeChange = 15 };
    private readonly Border pointerSurface = new() { Background = Brushes.Transparent };
    private Button previous = null!, toggle = null!, next = null!;
    private System.Windows.Shapes.Path playSymbol = null!;
    private Manager? manager;
    private Session? active;
    private MediaTimeline timeline;
    private bool closing, requesting, playing, commandRunning, compactLayout;
    private int revision;
    private int refreshQueued;
    private (string Title, string Artist, string Album, string Subtitle, int Number)? artworkKey;
    private (double Fraction, int Revision)? pendingStripSeek;
    private CancellationTokenSource? metadata;
    private TaskbarMediaStrip? strip;
    private (Session Session, int Revision, MediaTimeline Timeline)? seek;

    internal MusicPanel()
    {
        Title = Product;
        Width = Math.Clamp(double.IsFinite(settings.Width) ? settings.Width : 490, 395, 900);
        MinWidth = 395;
        MaxWidth = 900;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        Topmost = settings.AlwaysOnTop;
        UseLayoutRounding = true;
        RestorePosition();
        InitializeDesktop();
        Build();
        pointerSurface.MouseLeftButtonDown += (_, args) =>
        {
            if (!progress.IsEnabled || active is null || ProgressTrack() is not { } rail || !pointerSurface.CaptureMouse()) return;
            args.Handled = true;
            progress.Focus();
            BeginSeek();
            ReadPointer(rail, args);
        };
        pointerSurface.MouseMove += (_, args) =>
        {
            if (pointerSurface.IsMouseCaptured && seek is not null && ProgressTrack() is { } rail)
                ReadPointer(rail, args);
        };
        pointerSurface.MouseLeftButtonUp += async (_, args) =>
        {
            if (!pointerSurface.IsMouseCaptured) return;
            args.Handled = true;
            if (ProgressTrack() is { } rail) ReadPointer(rail, args);
            var command = EndSeek();
            pointerSurface.ReleaseMouseCapture();
            await command;
        };
        pointerSurface.LostMouseCapture += (_, _) => seek = null;
        progress.PreviewKeyDown += (_, args) =>
        {
            if (args.Key is Key.Left or Key.Right or Key.Home or Key.End) BeginSeek();
        };
        progress.PreviewKeyUp += async (_, args) =>
        {
            if (args.Key is Key.Left or Key.Right or Key.Home or Key.End) await EndSeek();
        };
        progress.LostKeyboardFocus += (_, _) => seek = null;
        progress.ValueChanged += (_, _) => RenderTime();
        timer.Tick += (_, _) => Tick();
        timer.Start();
        IsVisibleChanged += (_, _) => { SetTimerRate(); if (IsVisible) Tick(); };
        StateChanged += (_, _) => SetTimerRate();
        Dispatcher.BeginInvoke(() => Tick());
    }

    private string T(string en, string ru) => settings.Text(en, ru);

    internal void Open()
    {
        if (closing) return;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private async void Tick()
    {
        if (closing) return;
        if (manager is null)
        {
            if (requesting) return;
            requesting = true;
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                var service = await Manager.RequestAsync().AsTask(deadline.Token);
                if (closing) return;
                manager = service;
                manager.CurrentSessionChanged += (_, _) => QueueRefresh(select: true);
                manager.SessionsChanged += (_, _) => QueueRefresh(select: true);
                Select();
            }
            catch (Exception ex) when (IsSessionError(ex))
            {
                if (!closing) Status(T("Windows media controls are unavailable. Retrying…",
                    "Системное управление медиа недоступно. Повторяем подключение…"));
            }
            finally { requesting = false; SetTimerRate(); }
        }
        RefreshPlayback();
    }

    private void SetTimerRate()
    {
        if (manager is not null && active is null)
        {
            timer.Stop();
            return;
        }
        bool displaying = (IsVisible && WindowState != WindowState.Minimized) || strip?.IsVisible == true;
        var interval = TimeSpan.FromMilliseconds(manager is null ? 5_000 : playing && displaying ? 500 : 5_000);
        if (timer.Interval != interval) timer.Interval = interval;
        if (!timer.IsEnabled && !closing) timer.Start();
    }

    private void QueueRefresh(bool select = false)
    {
        if (Interlocked.Or(ref refreshQueued, select ? 2 : 1) != 0) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            int queued = Interlocked.Exchange(ref refreshQueued, 0);
            if (closing) return;
            if ((queued & 2) != 0) Select();
            RefreshPlayback();
        });
    }

    private void Select()
    {
        try
        {
            var available = manager?.GetSessions();
            SetSession(manager?.GetCurrentSession() ?? available?.FirstOrDefault());
        }
        catch (Exception ex) when (IsSessionError(ex))
        {
            SetSession(null);
            Status(T("The media session changed. Waiting for Windows…", "Медиасессия изменилась. Ожидаем Windows…"));
        }
    }

    private void SetSession(Session? session)
    {
        if (ReferenceEquals(active, session)) return;
        if (active is not null)
        {
            active.MediaPropertiesChanged -= OnMedia;
            active.PlaybackInfoChanged -= OnPlayback;
            active.TimelinePropertiesChanged -= OnTimeline;
        }
        metadata?.Cancel();
        active = session;
        seek = null;
        pendingStripSeek = null;
        ++revision;
        ResetTrack();
        if (session is null) return;
        session.MediaPropertiesChanged += OnMedia;
        session.PlaybackInfoChanged += OnPlayback;
        session.TimelinePropertiesChanged += OnTimeline;
        ReadMedia(session);
    }

    private void ResetTrack()
    {
        track.Text = active is null ? T("Nothing playing", "Сейчас ничего не играет") : T("Track title unavailable", "Название трека недоступно");
        artist.Text = active is null ? T("Start music in a Windows media app.", "Включите музыку в приложении Windows.") : "";
        artworkKey = null;
        cover.Source = null;
        Status("");
    }

    private void OnMedia(Session sender, MediaPropertiesChangedEventArgs args) => Dispatcher.BeginInvoke(() =>
    {
        if (!closing && ReferenceEquals(sender, active))
        {
            ReadMedia(sender);
        }
    });

    private void OnPlayback(Session sender, PlaybackInfoChangedEventArgs args) => QueueRefresh();
    private void OnTimeline(Session sender, TimelinePropertiesChangedEventArgs args) => QueueRefresh();

    private async void ReadMedia(Session session)
    {
        metadata?.Cancel();
        var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        metadata = request;
        request.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var media = await session.TryGetMediaPropertiesAsync().AsTask(request.Token);
            if (closing || !ReferenceEquals(metadata, request)) return;
            var key = (media?.Title ?? "", media?.Artist ?? "", media?.AlbumTitle ?? "", media?.Subtitle ?? "", media?.TrackNumber ?? 0);
            track.Text = string.IsNullOrWhiteSpace(media?.Title) ? T("Track title unavailable", "Название трека недоступно") : media.Title;
            artist.Text = media?.Artist ?? "";
            track.ToolTip = track.Text;
            artist.ToolTip = artist.Text;
            bool newTrack = key != artworkKey;
            if (newTrack)
            {
                artworkKey = key;
                ++revision;
                seek = null;
                cover.Source = null;
            }
            RefreshPlayback();
            if (media?.Thumbnail is null || (!newTrack && cover.Source is not null)) return;
            var artwork = await ReadCoverAsync(media?.Thumbnail, request.Token);
            if (closing || !ReferenceEquals(metadata, request)) return;
            cover.Source = artwork;
            if (artwork is not null && IsVisible && SystemParameters.ClientAreaAnimation)
                cover.BeginAnimation(OpacityProperty, new DoubleAnimation(.25, 1, TimeSpan.FromMilliseconds(160)));
            RefreshPlayback();
        }
        catch (Exception ex) when (IsSessionError(ex)) { }
        finally
        {
            if (ReferenceEquals(metadata, request)) metadata = null;
            request.Dispose();
        }
    }

    private static async Task<ImageSource?> ReadCoverAsync(IRandomAccessStreamReference? thumbnail, CancellationToken cancellation)
    {
        if (thumbnail is null) return null;
        try
        {
            using var data = await thumbnail.OpenReadAsync().AsTask(cancellation);
            if (data.Size is 0 or > 8_000_000) return null;
            using var input = data.GetInputStreamAt(0);
            using var reader = new DataReader(input);
            var length = await reader.LoadAsync((uint)data.Size).AsTask(cancellation);
            var bytes = new byte[checked((int)length)];
            reader.ReadBytes(bytes);
            return await Task.Run(() =>
            {
                using var stream = new MemoryStream(bytes, writable: false);
                var picture = new BitmapImage();
                picture.BeginInit();
                picture.StreamSource = stream;
                picture.DecodePixelWidth = 192;
                picture.DecodePixelHeight = 192;
                picture.CacheOption = BitmapCacheOption.OnLoad;
                picture.EndInit();
                picture.Freeze();
                return picture;
            }, cancellation);
        }
        catch (Exception ex) when (ex is COMException or NotSupportedException or IOException or
            ArgumentException or InvalidOperationException or FormatException) { return null; }
    }

    private void RefreshPlayback()
    {
        try
        {
            var info = active?.GetPlaybackInfo();
            var controls = info?.Controls;
            playing = info?.PlaybackStatus == Playback.Playing;
            previous.IsEnabled = controls?.IsPreviousEnabled == true;
            next.IsEnabled = controls?.IsNextEnabled == true;
            toggle.IsEnabled = controls?.IsPlayPauseToggleEnabled == true ||
                (playing ? controls?.IsPauseEnabled == true : controls?.IsPlayEnabled == true);
            playSymbol.Data = playing ? MediaGlyphs.Pause : MediaGlyphs.Play;
            string action = playing ? T("Pause", "Пауза") : T("Play", "Воспроизвести");
            if (!Equals(toggle.ToolTip, action))
            {
                toggle.ToolTip = action;
                System.Windows.Automation.AutomationProperties.SetName(toggle, action);
            }
            var range = active?.GetTimelineProperties();
            timeline = range is null ? default : new(range.StartTime, range.EndTime,
                range.MinSeekTime > range.StartTime ? range.MinSeekTime : range.StartTime,
                range.MaxSeekTime < range.EndTime ? range.MaxSeekTime : range.EndTime);
            progress.IsEnabled = timeline.CanSeek && controls?.IsPlaybackPositionEnabled == true;
            double position = range is null ? 0 : timeline.Position(range.Position, range.LastUpdatedTime, DateTimeOffset.UtcNow, playing);
            if (seek is null)
            {
                progress.Maximum = Math.Max(1, timeline.Seconds);
                progress.Value = position;
            }
            RenderTime();
            UpdateStrip(position);
            SetTimerRate();
        }
        catch (Exception ex) when (IsSessionError(ex))
        {
            previous.IsEnabled = next.IsEnabled = toggle.IsEnabled = progress.IsEnabled = false;
            strip?.Suspend();
        }
    }

    private void UpdateStrip(double position)
    {
        if (!settings.Taskbar)
        {
            strip?.Close();
            strip = null;
            return;
        }
        if (active is null || cover.Source is null && string.IsNullOrWhiteSpace(artist.Text) &&
            track.Text == T("Track title unavailable", "Название трека недоступно"))
        {
            strip?.Suspend();
            return;
        }
        if (strip is null)
        {
            strip = new TaskbarMediaStrip(settings, Icon, Open, id => SendCommand(commands[id]), SeekFromStrip);
            strip.IsVisibleChanged += (_, _) => SetTimerRate();
        }
        string positionLabel = timeline.Seconds > 0 ? $"{FormatTime(position)} / {FormatTime(timeline.Seconds)}" : "–:––";
        strip.Present(track.Text, artist.Text, cover.Source, playing, toggle.IsEnabled, previous.IsEnabled, next.IsEnabled,
            progress.IsEnabled, position, timeline.Seconds, positionLabel, revision);
    }

    private Task SeekFromStrip(double fraction, int trackRevision)
    {
        if (trackRevision != revision || !progress.IsEnabled) return Task.CompletedTask;
        if (commandRunning)
        {
            pendingStripSeek = (fraction, trackRevision);
            return Task.CompletedTask;
        }
        long position = timeline.Seek(timeline.Seconds * fraction);
        return SendCommand(session => session.TryChangePlaybackPositionAsync(position).AsTask());
    }

    private void RenderTime() => time.Text = timeline.Seconds > 0
        ? $"{FormatTime(progress.Value)} / {FormatTime(timeline.Seconds)}" : "–:––";

    private static string FormatTime(double seconds)
    {
        var value = TimeSpan.FromSeconds(seconds);
        return value.TotalHours >= 1 ? $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}" :
            $"{value.Minutes}:{value.Seconds:00}";
    }

    private void BeginSeek()
    {
        if (progress.IsEnabled && active is not null) seek = (active, revision, timeline);
    }

    private Track? ProgressTrack() => progress.Template.FindName("PART_Track", progress) as Track;

    private void ReadPointer(Track rail, MouseEventArgs args)
    {
        double value = rail.ValueFromPoint(args.GetPosition(rail));
        if (double.IsFinite(value)) progress.Value = Math.Clamp(value, progress.Minimum, progress.Maximum);
    }

    private async Task EndSeek()
    {
        if (seek is not { } target) return;
        seek = null;
        if (target.Revision != revision || !ReferenceEquals(target.Session, active) ||
            timeline.Start != target.Timeline.Start || timeline.End != target.Timeline.End || !timeline.CanSeek) return;
        long position = timeline.Seek(progress.Value);
        await SendCommand(session => session.TryChangePlaybackPositionAsync(position).AsTask());
    }

    private static Task<bool> CommandPlayback(Session session)
    {
        var info = session.GetPlaybackInfo();
        if (info.Controls.IsPlayPauseToggleEnabled) return session.TryTogglePlayPauseAsync().AsTask();
        if (info.PlaybackStatus == Playback.Playing && info.Controls.IsPauseEnabled) return session.TryPauseAsync().AsTask();
        return info.Controls.IsPlayEnabled ? session.TryPlayAsync().AsTask() : Task.FromResult(false);
    }

    private async Task SendCommand(Func<Session, Task<bool>> command)
    {
        if (active is not { } target || commandRunning || closing) return;
        commandRunning = true;
        try
        {
            bool accepted = await command(target).WaitAsync(TimeSpan.FromSeconds(4), lifetime.Token);
            if (!closing && ReferenceEquals(target, active)) Status(accepted ? "" :
                T("The media app did not accept the command.", "Медиаприложение не приняло команду."));
        }
        catch (Exception ex) when (IsSessionError(ex) || ex is TimeoutException)
        {
            if (!closing) Status(T("Could not control the media session.", "Не удалось выполнить команду."));
        }
        finally
        {
            commandRunning = false;
            if (!closing) RefreshPlayback();
            if (pendingStripSeek is { } pending)
            {
                pendingStripSeek = null;
                if (!closing) _ = SeekFromStrip(pending.Fraction, pending.Revision);
            }
        }
    }

    private void Status(string value)
    {
        feedback.Text = value;
        feedback.Visibility = value.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static bool IsSessionError(Exception ex) =>
        ex is COMException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException;
}
