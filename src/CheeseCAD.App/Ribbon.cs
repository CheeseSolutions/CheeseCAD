using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace CheeseCAD.App;

/// <summary>
/// Fusion-style ribbon: tabs (SOLID, SKETCH, INSPECT, ...) whose content is groups of
/// icon buttons with a caption underneath. Contextual tabs (SKETCH) appear on demand.
/// </summary>
public sealed class Ribbon : UserControl
{
    public static readonly IBrush Background1 = new SolidColorBrush(Color.FromRgb(44, 47, 52));
    public static readonly IBrush ActiveTool = new SolidColorBrush(Color.FromRgb(46, 104, 170));
    private static readonly IBrush TabActive = new SolidColorBrush(Color.FromRgb(90, 170, 255));
    private static readonly IBrush GroupCaption = new SolidColorBrush(Color.FromRgb(150, 155, 165));

    private readonly StackPanel _tabStrip = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly ContentControl _content = new();
    private readonly ScrollViewer _scroller;
    private readonly List<(string Name, Button Header, Control Content)> _tabs = [];
    private string? _selected;

    public Ribbon(Control quickAccess)
    {
        // Disabled buttons keep the flat look (Fluent would give them a grey plate).
        Styles.Add(new Avalonia.Styling.Style(x => x.OfType<Button>().Class(":disabled").Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>())
        {
            Setters = { new Avalonia.Styling.Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, Brushes.Transparent) },
        });
        var top = new DockPanel { Children = { quickAccess, _tabStrip }, Margin = new Thickness(4, 2, 4, 0) };
        DockPanel.SetDock(quickAccess, Dock.Left);
        Content = new Border
        {
            Background = Background1,
            BorderBrush = Brushes.Black,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new StackPanel { Children = { top, (_scroller = new ScrollViewer { Content = _content, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }) } },
        };
    }

    public string? Selected => _selected;

    public void AddTab(string name, Control content, bool visible = true)
    {
        var header = new Button
        {
            Content = name,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(12, 3),
            Background = Brushes.Transparent,
            Focusable = false,
            IsVisible = visible,
            BorderThickness = new Thickness(0, 0, 0, 2),
            CornerRadius = new CornerRadius(0),
        };
        header.Click += (_, _) => Select(name);
        _tabs.Add((name, header, content));
        _tabStrip.Children.Add(header);
        if (_selected is null && visible)
        {
            Select(name);
        }
    }

    public void SetTabVisible(string name, bool visible)
    {
        foreach (var tab in _tabs.Where(t => t.Name == name))
        {
            tab.Header.IsVisible = visible;
        }
    }

    public void SetTabContent(string name, Control content)
    {
        var i = _tabs.FindIndex(t => t.Name == name);
        _tabs[i] = _tabs[i] with { Content = content };
        if (_selected == name)
        {
            _content.Content = content;
        }
    }

    public void Select(string name)
    {
        _selected = name;
        foreach (var (tab, header, content) in _tabs)
        {
            var on = tab == name;
            header.BorderBrush = on ? TabActive : Brushes.Transparent;
            header.Foreground = on ? Brushes.White : GroupCaption;
            if (on)
            {
                _content.Content = content;
            }
        }
    }

    // ---------------------------------------------------------------- building blocks

    /// <summary>A captioned group of buttons (one row, or two rows of small ones).</summary>
    public static Control Group(string caption, params Control[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Top };
        row.Children.AddRange(items);
        return Framed(caption, row);
    }

    /// <summary>Small icon buttons in two rows (e.g. constraints).</summary>
    public static Control SmallGroup(string caption, params Control[] items)
    {
        var grid = new UniformGrid { Rows = 2, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.AddRange(items);
        return Framed(caption, grid);
    }

    private static Control Framed(string caption, Control body) => new Border
    {
        BorderBrush = new SolidColorBrush(Color.FromRgb(62, 66, 72)),
        BorderThickness = new Thickness(0, 0, 1, 0),
        Padding = new Thickness(4, 2, 6, 1),
        Child = new DockPanel
        {
            Children =
            {
                Docked(new TextBlock { Text = caption, FontSize = 10, Foreground = GroupCaption, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) }, Dock.Bottom),
                body,
            },
        },
    };

    private static T Docked<T>(T control, Dock dock) where T : Control
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    /// <summary>Icon over a caption; <paramref name="tip"/> includes the shortcut if any.</summary>
    public static Button Big(string icon, string label, string tip, ICommand? command = null, Action? click = null, MenuFlyout? menu = null)
    {
        var text = new TextBlock { Text = label + (menu is null ? "" : " ▾"), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
        var button = new Button
        {
            Content = new StackPanel { Spacing = 2, Children = { Center(Icons.Make(icon, 28)), text } },
            Padding = new Thickness(4, 4, 4, 2),
            MinWidth = 46,
            Background = Brushes.Transparent,
            Focusable = false,
            Command = command,
            VerticalAlignment = VerticalAlignment.Top,
        };
        Wire(button, tip, click, menu);
        return button;
    }

    /// <summary>A small icon-only button.</summary>
    public static Button Small(string icon, string tip, ICommand? command = null, Action? click = null)
    {
        var button = new Button
        {
            Content = Icons.Make(icon, 20),
            Padding = new Thickness(4),
            Margin = new Thickness(1),
            Background = Brushes.Transparent,
            Focusable = false,
            Command = command,
        };
        Wire(button, tip, click, null);
        return button;
    }

    private static Control Center(Control c)
    {
        c.HorizontalAlignment = HorizontalAlignment.Center;
        return c;
    }

    private static void Wire(Button button, string tip, Action? click, MenuFlyout? menu)
    {
        ToolTip.SetTip(button, tip);
        ToolTip.SetShowDelay(button, 350);
        if (click is not null)
        {
            button.Click += (_, _) => click();
        }
        if (menu is not null)
        {
            button.Flyout = menu;
        }
    }

    /// <summary>Marks a tool button as the active one (or not).</summary>
    public static void SetActive(Button button, bool active)
    {
        if (active)
        {
            button.Background = ActiveTool;
        }
        else
        {
            button.Background = Brushes.Transparent;
        }
    }
}
