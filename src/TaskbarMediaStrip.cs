using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

internal sealed class TaskbarMediaStrip : Window
{
    private readonly DesktopSettings settings;
    private readonly Border shell = new() { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), ClipToBounds = true };
    private readonly TextBlock title = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock artist = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock elapsed = new() { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Image cover = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock coverFallback = new()
    {
        Text = "♪", FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Grid coverWell = new() { Width = 36, Height = 36, Margin = new Thickness(0, 0, 11, 0) };
    private readonly Grid playback = new() { Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Stretch };
    private readonly Border rail = new() { Height = 4, CornerRadius = new CornerRadius(2) };
    private readonly Border filled = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly Grid seekRegion = new() { Height = 15, Background = Brushes.Transparent };
    private readonly Border thumb = new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4),
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly DispatcherTimer placementTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer layoutEventTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(110) };
    private readonly Path playGlyph = new() { Width = 17, Height = 17, Stretch = Stretch.Uniform };
    private readonly Path previousGlyph = new() { Width = 17, Height = 17, Stretch = Stretch.Uniform };
    private readonly Path nextGlyph = new() { Width = 17, Height = 17, Stretch = Stretch.Uniform };
    private readonly Button previous, play, next;
    private readonly Border playRound = new() { Width = 33, Height = 33, CornerRadius = new CornerRadius(16.5) };
    private readonly Func<double, int, Task> seek;
    private nint handle;
    private nint locationHook, foregroundHook, watchedTaskbar;
    private readonly WinEvent callback;
    private TaskbarLayout? measuredLayout;
    private System.Drawing.Rectangle[]? occupied;
    private long observedAt;
    private bool measuring, eligible, closed;
    private System.Drawing.Rectangle appliedBounds;
    private bool? paintedDark, paintedContrast;
    private bool playing, seekable, dragging;
    private double fraction;
    private double pressX;
    private int revision, dragRevision;

    internal TaskbarMediaStrip(DesktopSettings settings, ImageSource? icon, Action open, Func<int, Task> command,
        Func<double, int, Task> seek)
    {
        this.settings = settings;
        this.seek = seek;
        callback = OnTaskbarMoved;
        placementTimer.Tick += (_, _) => RefreshPlacement();
        layoutEventTimer.Tick += (_, _) => { layoutEventTimer.Stop(); RefreshPlacement(); };
        Closed += (_, _) =>
        {
            closed = true;
            StopPlacement();
        };
        Icon = icon;
        Title = "GALDREN STUDIO Mini Player taskbar";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = ShowActivated = false;
        Topmost = true;
        UseLayoutRounding = true;

        coverWell.Clip = new RectangleGeometry(new Rect(0, 0, 36, 36), 6, 6);
        coverWell.Children.Add(coverFallback);
        coverWell.Children.Add(cover);
        coverWell.ToolTip = settings.Text("Open Mini Player", "Открыть Mini Player");
        coverWell.MouseLeftButtonUp += (_, _) => open();

        var metadata = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        metadata.Children.Add(title);
        metadata.Children.Add(artist);
        previousGlyph.Data = MediaGlyphs.Previous;
        nextGlyph.Data = MediaGlyphs.Next;
        playGlyph.Data = MediaGlyphs.Play;
        playRound.Child = playGlyph;
        previous = Control(previousGlyph, settings.Text("Previous track", "Предыдущий трек"), () => command(2));
        play = Control(playRound, settings.Text("Play or pause", "Воспроизведение или пауза"), () => command(1));
        next = Control(nextGlyph, settings.Text("Next track", "Следующий трек"), () => command(3));
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(previous);
        controls.Children.Add(play);
        controls.Children.Add(next);

        rail.VerticalAlignment = filled.VerticalAlignment = VerticalAlignment.Center;
        seekRegion.Children.Add(rail);
        seekRegion.Children.Add(filled);
        seekRegion.Children.Add(thumb);
        seekRegion.SizeChanged += (_, _) => Fill(fraction);
        AutomationProperties.SetName(playback, settings.Text("Playback position", "Позиция воспроизведения"));
        playback.Margin = new Thickness(8, 0, 0, 0);
        var playbackText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        playbackText.Children.Add(elapsed);
        playbackText.Children.Add(seekRegion);
        playback.Children.Add(playbackText);
        playback.PreviewMouseDown += StartSeek;
        playback.PreviewMouseMove += MoveSeek;
        playback.PreviewMouseUp += EndSeek;
        playback.LostMouseCapture += (_, _) => dragging = false;

        var row = new Grid { Margin = new Thickness(10, 0, 10, 0) };
        var columns = new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto };
        FrameworkElement[] parts = [coverWell, metadata, controls, playback];
        for (int i = 0; i < columns.Length; i++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = columns[i] });
            Grid.SetColumn(parts[i], i);
            row.Children.Add(parts[i]);
        }
        shell.Child = row;
        Content = shell;
        ContextMenu = new ContextMenu();
        var openMenu = new MenuItem { Header = settings.Text("Open Mini Player", "Открыть Mini Player") };
        openMenu.Click += (_, _) => open();
        ContextMenu.Items.Add(openMenu);
    }

    private static Button Control(UIElement glyph, string label, Func<Task> command)
    {
        var button = new Button { Content = glyph, Width = 38, Height = 36, Focusable = false, ToolTip = label };
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        var surface = new FrameworkElementFactory(typeof(Border));
        surface.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        surface.AppendChild(presenter);
        button.Template = new ControlTemplate(typeof(Button)) { VisualTree = surface };
        AutomationProperties.SetName(button, label);
        button.IsEnabledChanged += (_, _) => button.Opacity = button.IsEnabled ? 1 : .35;
        button.MouseEnter += (_, _) => button.Opacity = .74;
        button.MouseLeave += (_, _) => button.Opacity = button.IsEnabled ? 1 : .35;
        button.Click += async (_, _) => await command();
        return button;
    }

    internal void Present(string name, string performer, ImageSource? image, bool isPlaying, bool canPlay,
        bool canPrevious, bool canNext, bool canSeek, double position, double duration, string positionLabel, int trackRevision)
    {
        bool startPlacement = !eligible;
        eligible = true;
        title.Text = name;
        title.ToolTip = name;
        artist.Text = performer;
        artist.ToolTip = performer;
        cover.Source = image;
        elapsed.Text = positionLabel;
        previous.IsEnabled = canPrevious;
        next.IsEnabled = canNext;
        play.IsEnabled = canPlay;
        if (playing != isPlaying)
        {
            playing = isPlaying;
            playGlyph.Data = playing ? MediaGlyphs.Pause : MediaGlyphs.Play;
            play.ToolTip = playing ? settings.Text("Pause", "Пауза") : settings.Text("Play", "Играть");
            AutomationProperties.SetName(play, (string)play.ToolTip);
        }
        seekable = canSeek;
        playback.Cursor = seekable ? Cursors.Hand : Cursors.Arrow;
        thumb.Visibility = seekable ? Visibility.Visible : Visibility.Collapsed;
        seekRegion.Opacity = seekable ? 1 : .55;
        revision = trackRevision;
        if (!dragging) Fill(duration > 0 ? position / duration : 0);
        if (startPlacement)
        {
            const uint ForegroundChanged = 3;
            foregroundHook = SetWinEventHook(ForegroundChanged, ForegroundChanged, 0, callback, 0, 0, 0x0002);
            placementTimer.Start();
            RefreshPlacement();
        }
    }

    internal void Suspend()
    {
        eligible = false;
        StopPlacement();
        if (IsVisible) Hide();
    }

    private void StopPlacement()
    {
        placementTimer.Stop();
        layoutEventTimer.Stop();
        if (locationHook != 0) UnhookWinEvent(locationHook);
        if (foregroundHook != 0) UnhookWinEvent(foregroundHook);
        locationHook = foregroundHook = watchedTaskbar = 0;
        observedAt = 0;
        occupied = null;
    }

    private void RefreshPlacement()
    {
        if (!eligible || closed) return;
        var layout = TaskbarLayout.Read();
        if (layout is null || TaskbarLayout.LegacyPlayerVisible())
        {
            if (IsVisible) Hide();
            return;
        }
        WatchTaskbar(layout.Value.Handle);
        long age = Environment.TickCount64 - observedAt;
        if (!measuring && (measuredLayout != layout || age >= 1_300)) Measure(layout.Value);
        var bounds = measuredLayout == layout && age < 4_000 && occupied is not null
            ? layout.Value.Player(occupied, TaskbarLayout.BatteryStart(int.MaxValue))
            : System.Drawing.Rectangle.Empty;
        if (bounds.IsEmpty)
        {
            if (IsVisible) Hide();
            return;
        }

        Theme();
        if (!IsVisible || appliedBounds != bounds)
        {
            double width = bounds.Width / layout.Value.Scale;
            Width = width;
            Height = bounds.Height / layout.Value.Scale;
            bool narrow = width < 415;
            playback.Width = Math.Clamp(width / 3.65, narrow ? 65 : 94, 195);
            coverWell.Height = coverWell.Width = Math.Min(narrow ? 29 : 36, Height - 5);
            coverWell.Clip = new RectangleGeometry(new Rect(0, 0, coverWell.Width, coverWell.Height), 6, 6);
            previous.Width = play.Width = next.Width = narrow ? 30 : 38;
            previous.Height = play.Height = next.Height = Math.Min(36, Height - 4);
            playRound.Width = playRound.Height = Math.Min(narrow ? 27 : 33, Height - 5);
            playRound.CornerRadius = new CornerRadius(playRound.Width / 2);
            title.FontSize = Height < 34 ? 11 : 14;
            artist.FontSize = Height < 34 ? 9 : 12;
            elapsed.FontSize = Height < 34 ? 9 : 11;
            if (handle == 0)
            {
                handle = new WindowInteropHelper(this).EnsureHandle();
                SetWindowLongPtr(handle, -20, GetWindowLongPtr(handle, -20) | 0x08000080);
            }
            SetWindowPos(handle, new nint(-1), bounds.Left, bounds.Top, bounds.Width, bounds.Height, 0x0010);
            if (!IsVisible) Show();
            SetWindowPos(handle, new nint(-1), bounds.Left, bounds.Top, bounds.Width, bounds.Height, 0x0010);
            appliedBounds = bounds;
        }
        else if (TaskbarLayout.IsBehindTaskbar(handle, layout.Value.Handle))
            SetWindowPos(handle, new nint(-1), 0, 0, 0, 0, 0x0013);
    }

    private async void Measure(TaskbarLayout layout)
    {
        measuring = true;
        var measured = await Task.Run(() => TaskbarControls.Measure(layout));
        measuring = false;
        if (closed || !eligible) return;
        occupied = measured;
        measuredLayout = layout;
        observedAt = Environment.TickCount64;
        if (TaskbarLayout.Read() == layout) RefreshPlacement();
    }

    private void WatchTaskbar(nint taskbar)
    {
        if (watchedTaskbar == taskbar) return;
        if (locationHook != 0) UnhookWinEvent(locationHook);
        watchedTaskbar = taskbar;
        uint thread = GetWindowThreadProcessId(taskbar, out uint process);
        const uint ObjectShow = 0x8002, ObjectLocationChange = 0x800B;
        if (thread != 0)
            locationHook = SetWinEventHook(ObjectShow, ObjectLocationChange, 0, callback, process, 0, 0x0002);
    }

    private void OnTaskbarMoved(nint hook, uint type, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (closed || !eligible) return;
        if (type != 3 && window != watchedTaskbar && !IsChild(watchedTaskbar, window)) return;
        if (type == 3 || type == 0x800B && window == watchedTaskbar && objectId == 0 && childId == 0)
        {
            RefreshPlacement();
        }
        if (type is not (3 or 0x8002 or 0x8003 or 0x8004 or 0x800B)) return;
        // Keep the last measured gap until the new shell snapshot arrives.
        observedAt = Math.Min(observedAt, Environment.TickCount64 - 1_300);
        if (!layoutEventTimer.IsEnabled) layoutEventTimer.Start();
    }

    private void Theme()
    {
        bool dark = TaskbarLayout.Dark;
        bool highContrast = SystemParameters.HighContrast;
        if (paintedDark == dark && paintedContrast == highContrast) return;
        paintedDark = dark;
        paintedContrast = highContrast;
        Brush ink = highContrast ? SystemColors.WindowTextBrush : dark ? Brushes.WhiteSmoke : new SolidColorBrush(Color.FromRgb(28, 26, 34));
        Brush subtext = highContrast ? ink : dark ? new SolidColorBrush(Color.FromRgb(181, 178, 191)) :
            new SolidColorBrush(Color.FromRgb(75, 70, 87));
        Brush line = highContrast ? ink : dark ? new SolidColorBrush(Color.FromRgb(71, 68, 80)) :
            new SolidColorBrush(Color.FromRgb(185, 176, 200));
        shell.Background = highContrast ? SystemColors.WindowBrush : dark ?
            new LinearGradientBrush(Color.FromRgb(32, 32, 38), Color.FromRgb(17, 17, 22), 90) :
            new LinearGradientBrush(Color.FromRgb(253, 252, 255), Color.FromRgb(235, 230, 245), 90);
        shell.BorderBrush = line;
        title.Foreground = coverFallback.Foreground = playGlyph.Fill = previousGlyph.Fill = nextGlyph.Fill = filled.Background = thumb.Background = ink;
        artist.Foreground = elapsed.Foreground = subtext;
        playRound.Background = coverWell.Background = highContrast ? SystemColors.WindowBrush : line;
        rail.Background = line;
    }

    private void Fill(double value)
    {
        fraction = Math.Clamp(value, 0, 1);
        double width = seekRegion.ActualWidth * fraction;
        if (Math.Abs(filled.Width - width) < .35) return;
        filled.Width = width;
        thumb.Margin = new Thickness(Math.Clamp(width - 4, 0, Math.Max(0, seekRegion.ActualWidth - 8)), 0, 0, 0);
    }

    private async void StartSeek(object sender, MouseButtonEventArgs args)
    {
        if (args.ChangedButton != MouseButton.Left || !seekable || seekRegion.ActualWidth < 1) return;
        args.Handled = true;
        dragRevision = revision;
        pressX = args.GetPosition(seekRegion).X;
        dragging = playback.CaptureMouse();
        Fill(pressX / seekRegion.ActualWidth);
        await seek(fraction, dragRevision);
    }

    private void MoveSeek(object sender, MouseEventArgs args)
    {
        if (dragging) Fill(args.GetPosition(seekRegion).X / Math.Max(1, seekRegion.ActualWidth));
    }

    private async void EndSeek(object sender, MouseButtonEventArgs args)
    {
        if (args.ChangedButton != MouseButton.Left || !dragging) return;
        double x = args.GetPosition(seekRegion).X;
        Fill(x / Math.Max(1, seekRegion.ActualWidth));
        dragging = false;
        playback.ReleaseMouseCapture();
        args.Handled = true;
        if (seekable && dragRevision == revision && Math.Abs(x - pressX) >= 3)
            await seek(fraction, dragRevision);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool IsChild(nint parent, nint child);
    private delegate void WinEvent(nint hook, uint type, nint hwnd, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEvent callback,
        uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
}
