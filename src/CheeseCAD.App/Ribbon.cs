using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using CheeseSolutions.Avalonia;

namespace CheeseCAD.App;

/// <summary>
/// Fusion-style ribbon: tabs (SOLID, SKETCH, INSPECT, ...) whose content is groups of
/// icon buttons with a caption underneath. Contextual tabs (SKETCH) appear on demand.
/// </summary>
public sealed class Ribbon : UserControl
{
    public static IBrush Background1 => AppTheme.Brush(ThemeKeys.Surface);
    public static IBrush ActiveTool => AppTheme.Brush(ThemeKeys.AccentMedium);
    private static IBrush TabActive => AppTheme.Brush(ThemeKeys.Accent);
    private static IBrush GroupCaption => AppTheme.Brush(ThemeKeys.TextMuted);

    private readonly StackPanel _tabStrip = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly TabDeck _content = new();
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
        // Never shown: the tallest building blocks a tab can use, so every tab (and the
        // ribbon outside sketch mode) is as tall as the SKETCH tab.
        _content.Add(Group(" ", Split(" ", [new Variant("line", " ", " ", () => { })]).Control));
        _content.Add(SmallGroup(" ", Small("line", " "), Small("line", " ")));
        _content.Show(null);
        var top = new DockPanel { Children = { quickAccess, _tabStrip }, Margin = new Thickness(4, 2, 4, 0) };
        DockPanel.SetDock(quickAccess, Dock.Left);
        Content = new Border
        {
            Background = Background1,
            BorderBrush = AppTheme.Brush(ThemeKeys.Border),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new StackPanel { Children = { top, (_scroller = new ScrollViewer { Content = _content, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }) } },
        };
    }

    public string? Selected => _selected;

    public void AddTab(string name, Control content, bool visible = true)
    {
        _content.Add(content);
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
        _content.Replace(_tabs[i].Content, content);
        _tabs[i] = _tabs[i] with { Content = content };
        if (_selected == name)
        {
            _content.Show(content);
        }
    }

    public void Select(string name)
    {
        _selected = name;
        foreach (var (tab, header, content) in _tabs)
        {
            var on = tab == name;
            header.BorderBrush = on ? TabActive : Brushes.Transparent;
            header.Foreground = on ? AppTheme.Brush(ThemeKeys.Text) : GroupCaption;
            if (on)
            {
                _content.Show(content);
            }
        }
    }

    /// <summary>
    /// Holds every tab's content and shows one, as tall as the tallest, so the ribbon (and
    /// the viewport under it) keeps its height when switching tabs or entering a sketch. Hidden tabs stay in
    /// layout, transparent and not hit-testable; the width is the shown tab's.
    /// </summary>
    public sealed class TabDeck : Panel
    {
        private Control? _shown;

        /// <summary>Adds a tab's content, hidden unless it's the one shown.</summary>
        public void Add(Control content)
        {
            Children.Add(content);
            Apply(content);
        }

        /// <summary>Puts <paramref name="content"/> where <paramref name="old"/> was, hidden unless it's shown.</summary>
        public void Replace(Control old, Control content)
        {
            Children[Children.IndexOf(old)] = content;
            Apply(content);
        }

        public void Show(Control? content)
        {
            _shown = content;
            foreach (var child in Children)
            {
                Apply(child);
            }
            InvalidateMeasure();
        }

        private void Apply(Control child)
        {
            var on = child == _shown;
            child.Opacity = on ? 1 : 0;
            child.IsHitTestVisible = on;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var (width, height) = (0.0, 0.0);
            foreach (var child in Children)
            {
                child.Measure(availableSize);
                height = Math.Max(height, child.DesiredSize.Height);
                if (child == _shown)
                {
                    width = child.DesiredSize.Width;
                }
            }
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (var child in Children)
            {
                child.Arrange(new Rect(0, 0, child == _shown ? finalSize.Width : child.DesiredSize.Width, finalSize.Height));
            }
            return finalSize;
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

    private static Border Framed(string caption, Control body) => new Border
    {
        BorderBrush = AppTheme.Brush(ThemeKeys.Border),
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

    /// <summary>One choice of a <see cref="Split"/> button.</summary>
    public sealed record Variant(string Icon, string Label, string Tip, Action Run);

    /// <summary>
    /// A Fusion-style button for a family of tools (e.g. rectangle: two-point, centre): clicking
    /// runs the current variant; the ▾ strip below lists them all, and the one picked becomes
    /// the current one. Returns the main button (for highlighting) and the whole control.
    /// </summary>
    public static (Button Main, Control Control) Split(string label, IReadOnlyList<Variant> variants)
    {
        var current = variants[0];
        var icon = new ContentControl { Content = Icons.Make(current.Icon, 28), HorizontalAlignment = HorizontalAlignment.Center };
        var main = new Button
        {
            Content = new StackPanel { Spacing = 2, Children = { icon, new TextBlock { Text = label, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center } } },
            Padding = new Thickness(4, 4, 4, 0),
            MinWidth = 50,
            Background = Brushes.Transparent,
            Focusable = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        void Show()
        {
            icon.Content = Icons.Make(current.Icon, 28);
            ToolTip.SetTip(main, $"{current.Tip}\nMore in ▾ below.");
        }
        Show();
        ToolTip.SetShowDelay(main, 350);
        main.Click += (_, _) => current.Run();
        var menu = new MenuFlyout();
        foreach (var variant in variants)
        {
            var item = new MenuItem { Header = variant.Label, Icon = Icons.Make(variant.Icon, 18) };
            ToolTip.SetTip(item, variant.Tip);
            item.Click += (_, _) =>
            {
                current = variant;
                Show();
                variant.Run();
            };
            menu.Items.Add(item);
        }
        var more = new Button
        {
            Content = new TextBlock { Text = "▾", FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center },
            Padding = new Thickness(0, -2, 0, 0),
            Height = 13,
            MinHeight = 0,
            Background = Brushes.Transparent,
            Focusable = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Flyout = menu,
        };
        ToolTip.SetTip(more, $"{label}: {string.Join(", ", variants.Select(v => v.Label))}");
        var control = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Children = { main, more } };
        return (main, control);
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
