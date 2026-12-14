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
    private readonly Border shell = new() { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14) };
    private readonly TextBlock title = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock artist = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock elapsed = new() { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Image cover = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock coverFallback = new()
    {
        Text = "♪", FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Grid coverWell = new() { Width = 36, Height = 36, Margin = new Thickness(0, 0, 11, 0) };
    private readonly StackPanel playback = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Border rail = new() { Height = 4, CornerRadius = new CornerRadius(2) };
    private readonly Border filled = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly Grid seekRegion = new() { Height = 11, Background = Brushes.Transparent };
    private readonly Path playGlyph = new() { Width = 17, Height = 17, Stretch = Stretch.Uniform };
    private readonly Path previousGlyph = new() { Width = 17, Height = 17, Stretch = Stretch.Uniform };
    private readonly Path nextGlyph = new() { Width = 17, Height = 17, Stretch = Stretch.Uniform };
    private readonly Button previous, play, next;
    private readonly Border playRound = new() { Width = 33, Height = 33, CornerRadius = new CornerRadius(16.5) };
    private readonly Func<double, int, Task> seek;
    private nint handle;
    private nint locationHook, watchedTaskbar;
    private readonly WinEvent callback;
    private TaskbarLayout? measuredLayout;
    private System.Drawing.Rectangle[]? occupied;
    private long observedAt;
    private bool measuring, eligible, closed;
    private System.Drawing.Rectangle appliedBounds;
    private bool? paintedDark, paintedContrast;
    private bool playing, seekable, dragging;
    private double fraction;
    private int revision, dragRevision;
    private static readonly Geometry Play = Geometry.Parse("M2,1 L13,7 L2,13 Z");
    private static readonly Geometry Pause = Geometry.Parse("M2,1 H6 V13 H2 Z M9,1 H13 V13 H9 Z");

    internal TaskbarMediaStrip(DesktopSettings settings, ImageSource? icon, Action open, Func<int, Task> command,
        Func<double, int, Task> seek)
    {
        this.settings = settings;
        this.seek = seek;
        callback = OnTaskbarMoved;
        Closed += (_, _) =>
        {
            closed = true;
            if (locationHook != 0) UnhookWinEvent(locationHook);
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
        previousGlyph.Data = Geometry.Parse("M1,1 H3 V13 H1 Z M13,1 L4,7 L13,13 Z");
        nextGlyph.Data = Geometry.Parse("M1,1 L10,7 L1,13 Z M11,1 H13 V13 H11 Z");
        playGlyph.Data = Play;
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
        seekRegion.MouseLeftButtonDown += StartSeek;
        seekRegion.MouseMove += MoveSeek;
        seekRegion.MouseLeftButtonUp += EndSeek;
        seekRegion.LostMouseCapture += (_, _) => dragging = false;
        seekRegion.SizeChanged += (_, _) => Fill(fraction);
        AutomationProperties.SetName(seekRegion, settings.Text("Playback position", "Позиция воспроизведения"));
        playback.Margin = new Thickness(11, 0, 0, 0);
        playback.Children.Add(elapsed);
        playback.Children.Add(seekRegion);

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
            playGlyph.Data = playing ? Pause : Play;
            play.ToolTip = playing ? settings.Text("Pause", "Пауза") : settings.Text("Play", "Играть");
            AutomationProperties.SetName(play, (string)play.ToolTip);
        }
        seekable = canSeek;
        seekRegion.Cursor = seekable ? Cursors.Hand : Cursors.Arrow;
        revision = trackRevision;
        if (!dragging) Fill(duration > 0 ? position / duration : 0);
        RefreshPlacement();
    }

    internal void Suspend()
    {
        eligible = false;
        if (IsVisible) Hide();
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
        if (!measuring && (measuredLayout != layout || age >= 400)) Measure(layout.Value);
        var bounds = measuredLayout == layout && age < 1_500 && occupied is not null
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
        occupied = await Task.Run(() => TaskbarControls.Measure(layout));
        measuredLayout = layout;
        observedAt = Environment.TickCount64;
        measuring = false;
        if (TaskbarLayout.Read() == layout) RefreshPlacement();
    }

    private void WatchTaskbar(nint taskbar)
    {
        if (watchedTaskbar == taskbar) return;
        if (locationHook != 0) UnhookWinEvent(locationHook);
        watchedTaskbar = taskbar;
        uint thread = GetWindowThreadProcessId(taskbar, out uint process);
        const uint ObjectLocationChange = 0x800B;
        if (thread != 0)
            locationHook = SetWinEventHook(ObjectLocationChange, ObjectLocationChange, 0, callback, process, thread, 0);
    }

    private void OnTaskbarMoved(nint hook, uint type, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (window != watchedTaskbar || objectId != 0 || childId != 0 || closed || !eligible) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Send, RefreshPlacement);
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
        title.Foreground = coverFallback.Foreground = playGlyph.Fill = previousGlyph.Fill = nextGlyph.Fill = filled.Background = ink;
        artist.Foreground = elapsed.Foreground = subtext;
        playRound.Background = coverWell.Background = highContrast ? SystemColors.WindowBrush : line;
        rail.Background = line;
    }

    private void Fill(double value)
    {
        fraction = Math.Clamp(value, 0, 1);
        filled.Width = seekRegion.ActualWidth * fraction;
    }

    private void StartSeek(object sender, MouseButtonEventArgs args)
    {
        if (!seekable || !seekRegion.CaptureMouse()) return;
        dragging = true;
        dragRevision = revision;
        MoveSeek(sender, args);
        args.Handled = true;
    }

    private void MoveSeek(object sender, MouseEventArgs args)
    {
        if (dragging) Fill(args.GetPosition(seekRegion).X / Math.Max(1, seekRegion.ActualWidth));
    }

    private async void EndSeek(object sender, MouseButtonEventArgs args)
    {
        if (!dragging) return;
        MoveSeek(sender, args);
        dragging = false;
        seekRegion.ReleaseMouseCapture();
        args.Handled = true;
        if (seekable && dragRevision == revision) await seek(fraction, dragRevision);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    private delegate void WinEvent(nint hook, uint type, nint hwnd, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEvent callback,
        uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
}
