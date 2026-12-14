using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Automation;

internal static class TaskbarControls
{
    private static readonly OrCondition Interactive = new(
        Match(ControlType.Button), Match(ControlType.CheckBox), Match(ControlType.ComboBox),
        Match(ControlType.Edit), Match(ControlType.Hyperlink), Match(ControlType.ListItem),
        Match(ControlType.MenuItem), Match(ControlType.TabItem));

    private static PropertyCondition Match(ControlType type) => new(AutomationElement.ControlTypeProperty, type);

    internal static Rectangle[]? Measure(TaskbarLayout layout)
    {
        try
        {
            var taskbar = AutomationElement.FromHandle(layout.Handle);
            var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
            cache.Add(AutomationElement.BoundingRectangleProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            var occupied = new List<Rectangle>();
            using (cache.Activate())
            {
                foreach (AutomationElement element in taskbar.FindAll(TreeScope.Descendants, Interactive))
                {
                    var item = element.Cached;
                    var bounds = item.BoundingRectangle;
                    if (item.IsOffscreen || bounds.IsEmpty || bounds.Height < layout.Scale * 12 ||
                        !double.IsFinite(bounds.X) || !double.IsFinite(bounds.Y) ||
                        !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom)) continue;
                    var rect = Rectangle.FromLTRB((int)Math.Floor(bounds.Left), (int)Math.Floor(bounds.Top),
                        (int)Math.Ceiling(bounds.Right), (int)Math.Ceiling(bounds.Bottom));
                    var overlap = Rectangle.Intersect(layout.Bar, rect);
                    if (overlap.Width > 0 && overlap.Height >= bounds.Height / 2) occupied.Add(overlap);
                }
            }
            foreach (var rect in occupied)
                if (rect.Left < layout.Tray.Left) return occupied.ToArray();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or
            ArgumentException or ElementNotAvailableException) { }
        return null;
    }
}
