using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

internal sealed partial class MusicPanel
{
    private readonly Forms.NotifyIcon tray = new();
    private readonly Forms.ContextMenuStrip trayMenu = new();
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private System.Drawing.Icon? icon;
    private HwndSource? windowSource;
    private readonly List<int> hotkeys = new();
    private bool exit;
    private Brush canvas = Brushes.Transparent, surface = Brushes.Transparent, ink = Brushes.Black,
        subtle = Brushes.Gray, accent = Brushes.Blue, border = Brushes.Gray;

    private void InitializeDesktop()
    {
        icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ??
            (System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone();
        Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        tray.Icon = icon;
        tray.Text = Product;
        tray.ContextMenuStrip = trayMenu;
        tray.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left) Dispatcher.BeginInvoke(Open);
        };
        tray.Visible = true;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        windowSource = HwndSource.FromHwnd(handle);
        windowSource?.AddHook(WindowMessage);
        ApplyHotkeys();
        SystemParameters.StaticPropertyChanged += OnSystemAppearance;
        LocationChanged += (_, _) => QueueSave();
        SizeChanged += (_, _) => QueueSave();
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); SaveWindow(); };
        Closing += (_, args) =>
        {
            SaveWindow();
            if (exit) return;
            args.Cancel = true;
            Hide();
        };
        Closed += (_, _) =>
        {
            closing = true;
            timer.Stop();
            saveTimer.Stop();
            lifetime.Cancel();
            SetSession(null);
            strip?.Close();
            SystemParameters.StaticPropertyChanged -= OnSystemAppearance;
            UnregisterHotkeys();
            tray.Dispose();
            trayMenu.Dispose();
            icon.Dispose();
            lifetime.Dispose();
            Application.Current.Shutdown();
        };
        Application.Current.SessionEnding += (_, _) => { exit = true; SaveWindow(); };
    }

    private void OnSystemAppearance(object? sender, PropertyChangedEventArgs args) =>
        Dispatcher.BeginInvoke(() => { if (!closing) Build(); });

    private void RestorePosition()
    {
        if (settings.Left is double left && double.IsFinite(left) && settings.Top is double top && double.IsFinite(top) &&
            left + 100 >= SystemParameters.VirtualScreenLeft &&
            left <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 &&
            top >= SystemParameters.VirtualScreenTop &&
            top <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    private void QueueSave()
    {
        if (!IsVisible || WindowState != WindowState.Normal) return;
        saveTimer.Stop();
        saveTimer.Start();
    }

    private void SaveWindow()
    {
        if (IsVisible && WindowState == WindowState.Normal && double.IsFinite(Left) && double.IsFinite(Top))
        {
            settings.Left = Left;
            settings.Top = Top;
            settings.Width = ActualWidth >= MinWidth ? ActualWidth : Width;
        }
        try { settings.Save(Product); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static Brush Hex(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }

    private void ApplyTheme()
    {
        bool dark = settings.Dark;
        canvas = dark ? Hex("#15141d") : Hex("#f6f4fb");
        surface = dark ? Hex("#221f2f") : Brushes.White;
        ink = dark ? Hex("#f5f1fc") : Hex("#211b31");
        subtle = dark ? Hex("#b5acc9") : Hex("#574f6e");
        accent = dark ? Hex("#c7b2ff") : Hex("#593799");
        border = dark ? Hex("#615774") : Hex("#9d91b5");
        if (SystemParameters.HighContrast)
        {
            canvas = surface = SystemColors.WindowBrush;
            ink = subtle = accent = border = SystemColors.WindowTextBrush;
        }
        int darkTitle = dark && !SystemParameters.HighContrast ? 1 : 0;
        if (windowSource is not null) DwmSetWindowAttribute(windowSource.Handle, 20, ref darkTitle, sizeof(int));
    }

    private static void Detach(FrameworkElement element)
    {
        if (element.Parent is Panel panel) panel.Children.Remove(element);
        if (element.Parent is Border parent) parent.Child = null;
    }

    private void Build()
    {
        ApplyTheme();
        Background = canvas;
        compactLayout = settings.Compact;
        foreach (var element in new FrameworkElement[] { track, artist, cover, source, time, progress, pointerSurface, feedback }) Detach(element);
        var layout = new StackPanel { Margin = new Thickness(compactLayout ? 13 : 20) };
        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, compactLayout ? 8 : 13) };
        var options = ButtonFor(T("Settings", "Настройки"), (_, _) => ShowPreferences(), false);
        DockPanel.SetDock(options, Dock.Right);
        header.Children.Add(options);
        header.Children.Add(new TextBlock
        {
            Text = "GALDREN STUDIO", Foreground = accent, FontWeight = FontWeights.SemiBold,
            FontSize = 11, VerticalAlignment = VerticalAlignment.Center
        });
        layout.Children.Add(header);

        var card = new StackPanel { Margin = new Thickness(compactLayout ? 9 : 13) };
        var meta = new DockPanel { LastChildFill = true };
        double artSize = compactLayout ? 39 : 67;
        var art = new Grid { Width = artSize, Height = artSize, Margin = new Thickness(0, 0, 12, 0), Background = canvas };
        art.Clip = new RectangleGeometry(new Rect(0, 0, artSize, artSize), 6, 6);
        art.Children.Add(new TextBlock
        {
            Text = "♪", Foreground = accent, FontSize = compactLayout ? 20 : 29,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        });
        art.Children.Add(cover);
        DockPanel.SetDock(art, Dock.Left);
        meta.Children.Add(art);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        track.FontSize = compactLayout ? 17 : 22;
        track.Foreground = ink;
        artist.Foreground = source.Foreground = time.Foreground = subtle;
        source.Visibility = compactLayout ? Visibility.Collapsed : Visibility.Visible;
        text.Children.Add(track);
        text.Children.Add(artist);
        text.Children.Add(source);
        meta.Children.Add(text);
        card.Children.Add(meta);

        var timelineRow = new DockPanel { Margin = new Thickness(0, compactLayout ? 5 : 10, 0, 0) };
        time.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(time, Dock.Right);
        timelineRow.Children.Add(time);
        AutomationProperties.SetName(progress, T("Playback position", "Позиция воспроизведения"));
        var seekArea = new Grid();
        seekArea.Children.Add(progress);
        seekArea.Children.Add(pointerSurface);
        timelineRow.Children.Add(seekArea);
        card.Children.Add(timelineRow);
        var row = new UniformGrid { Rows = 1, Margin = new Thickness(0, compactLayout ? 4 : 7, 0, 0) };
        previous = ButtonFor(T("Previous", "Назад"), async (_, _) => await SendCommand(commands[2]), false);
        toggle = ButtonFor(T("Play", "Играть"), async (_, _) => await SendCommand(commands[1]), true);
        next = ButtonFor(T("Next", "Вперёд"), async (_, _) => await SendCommand(commands[3]), false);
        foreach (var button in new[] { previous, toggle, next })
        {
            button.Margin = new Thickness(3, 0, 3, 0);
            row.Children.Add(button);
        }
        card.Children.Add(row);
        feedback.Foreground = accent;
        feedback.Margin = new Thickness(0, 8, 0, 0);
        card.Children.Add(feedback);
        layout.Children.Add(new Border { Background = surface, BorderBrush = border, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Child = card });
        Content = layout;
        if (active is null) ResetTrack();
        RefreshPlayback();
        foreach (Forms.ToolStripItem old in trayMenu.Items.Cast<Forms.ToolStripItem>().ToArray()) old.Dispose();
        trayMenu.Items.Add(T("Open Mini Player", "Открыть Mini Player"), null, (_, _) => Dispatcher.BeginInvoke(Open));
        trayMenu.Items.Add(T("Play or pause", "Воспроизведение или пауза"), null, async (_, _) => await SendCommand(commands[1]));
        trayMenu.Items.Add(T("Exit", "Выход"), null, (_, _) => Dispatcher.BeginInvoke(() => { exit = true; Close(); }));
    }

    private Button ButtonFor(string label, RoutedEventHandler action, bool primary)
    {
        var button = new Button
        {
            Content = label, Foreground = primary ? accent : ink, Background = primary ? surface : canvas,
            BorderBrush = border, BorderThickness = new Thickness(1), Padding = new Thickness(9, 4, 9, 4),
            MinHeight = 28, FontSize = 12, Cursor = Cursors.Hand
        };
        button.Click += action;
        return button;
    }

    private void ShowPreferences()
    {
        var dialog = new Window
        {
            Owner = this, Title = T("Mini Player settings", "Настройки Mini Player"), Width = 439,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Background = canvas, Foreground = ink, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var stack = new StackPanel { Margin = new Thickness(18) };
        dialog.Content = stack;
        string[] themes = ["system", "dark", "light"];
        string[] languages = ["system", "en", "ru"];
        ComboBox Pick(string label, string[] items, int current)
        {
            stack.Children.Add(new TextBlock { Text = label, Foreground = ink, Margin = new Thickness(0, 0, 0, 3) });
            var picker = new ComboBox { ItemsSource = items, SelectedIndex = Math.Max(0, current), Margin = new Thickness(0, 0, 0, 11) };
            AutomationProperties.SetName(picker, label);
            stack.Children.Add(picker);
            return picker;
        }
        CheckBox Check(string label, bool current)
        {
            var check = new CheckBox { Content = label, Foreground = ink, IsChecked = current, Margin = new Thickness(0, 3, 0, 5) };
            stack.Children.Add(check);
            return check;
        }
        var theme = Pick(T("Appearance", "Оформление"), [T("System", "Системное"), T("Dark", "Тёмное"), T("Light", "Светлое")],
            Array.IndexOf(themes, settings.Theme));
        var language = Pick(T("Language", "Язык"), [T("System", "Системный"), "English", "Русский"], Array.IndexOf(languages, settings.Language));
        var compact = Check(T("Compact mode", "Компактный режим"), settings.Compact);
        var top = Check(T("Always on top", "Поверх других окон"), settings.AlwaysOnTop);
        var global = Check(T("Global shortcuts (Ctrl+Alt+F9 / F10 / F11)", "Горячие клавиши (Ctrl+Alt+F9 / F10 / F11)"), settings.Hotkeys);
        var startup = Check(T("Start with Windows", "Запускать вместе с Windows"), DesktopSettings.StartsWithWindows(Product));
        var taskbar = Check(T("Show controls on the taskbar", "Управление на панели задач"), settings.Taskbar);
        if (TaskbarLayout.LegacyPlayerVisible())
            stack.Children.Add(new TextBlock
            {
                Text = T("Close the GALDREN WORKSTATION music panel to use this taskbar strip.",
                    "Закройте музыкальную панель GALDREN WORKSTATION, чтобы появилась новая полоска."),
                Foreground = subtle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 5)
            });
        var links = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        links.Children.Add(ButtonFor(T("Check for updates", "Проверить версию"), async (_, _) => await CheckUpdates(dialog), false));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button save = ButtonFor(T("Save", "Сохранить"), (_, _) =>
        {
            try
            {
                DesktopSettings.SetStartWithWindows(Product, startup.IsChecked == true);
                settings.Theme = themes[theme.SelectedIndex];
                settings.Language = languages[language.SelectedIndex];
                settings.Compact = compact.IsChecked == true;
                settings.AlwaysOnTop = top.IsChecked == true;
                settings.Hotkeys = global.IsChecked == true;
                settings.Taskbar = taskbar.IsChecked == true;
                settings.Save(Product);
                dialog.DialogResult = true;
            }
            catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException or COMException)
            {
                MessageBox.Show(dialog, T("Could not save settings.", "Не удалось сохранить настройки."), Product);
            }
        }, true);
        save.IsDefault = true;
        Button cancel = ButtonFor(T("Cancel", "Отмена"), (_, _) => dialog.Close(), false);
        cancel.IsCancel = true;
        actions.Children.Add(save);
        actions.Children.Add(cancel);
        stack.Children.Add(links);
        stack.Children.Add(actions);
        if (dialog.ShowDialog() != true) return;
        Topmost = settings.AlwaysOnTop;
        Build();
        ApplyHotkeys();
    }

    private async System.Threading.Tasks.Task CheckUpdates(Window owner)
    {
        try
        {
            var latest = await Releases.LatestAsync(Repo, lifetime.Token);
            if (!owner.IsVisible) return;
            if (latest > Releases.Current)
            {
                if (MessageBox.Show(owner, T($"Version {latest.ToString(3)} is available. Open GitHub Releases?",
                    $"Доступна версия {latest.ToString(3)}. Открыть GitHub Releases?"), Product,
                    MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes) Releases.Open(Repo);
            }
            else MessageBox.Show(owner, latest is null ? T("No stable release is available yet.", "Пока нет стабильного релиза.") :
                T("You are using the latest version.", "У вас последняя версия."), Product);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or
            InvalidOperationException or KeyNotFoundException or Win32Exception)
        {
            if (owner.IsVisible) MessageBox.Show(owner, T("Could not check for updates.", "Не удалось проверить версию."), Product);
        }
    }

    private void ApplyHotkeys()
    {
        UnregisterHotkeys();
        if (!settings.Hotkeys || windowSource is null) return;
        const uint CtrlAltNoRepeat = 0x4003;
        for (int id = 1; id <= 3; id++)
        {
            if (RegisterHotKey(windowSource.Handle, id, CtrlAltNoRepeat, (uint)(0x77 + id))) hotkeys.Add(id);
        }
        if (hotkeys.Count != 3) Status(T("Some shortcuts are already in use.", "Некоторые горячие клавиши уже заняты."));
    }

    private void UnregisterHotkeys()
    {
        if (windowSource is null) return;
        foreach (int id in hotkeys) UnregisterHotKey(windowSource.Handle, id);
        hotkeys.Clear();
    }

    private nint WindowMessage(nint handle, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int WmHotkey = 0x0312;
        if (message == WmHotkey && commands.TryGetValue((int)wParam, out var command))
        {
            handled = true;
            Dispatcher.BeginInvoke(async () => await SendCommand(command));
        }
        return 0;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint handle, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint handle, int id);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint handle, int attribute, ref int value, int size);
}
