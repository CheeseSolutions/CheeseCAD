using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using CheeseCAD.Model.Expressions;
using CheeseSolutions.Avalonia;

namespace CheeseCAD.App;

/// <summary>
/// Suggests parameter names under a text box that takes an expression: typing filters them, Up/Down chooses,
/// Tab, Enter or a click fills one in, Esc closes the list, Ctrl+Space lists all.
/// </summary>
internal sealed class ReferenceSuggestions
{
    private const int MaxShown = 8;

    private readonly TextBox _box;
    private readonly Func<IReadOnlyList<(string Name, string Value)>> _parameters;
    private readonly StackPanel _items = new();
    private readonly Popup _popup;
    private ReferenceCompletion? _completion;
    private int _selected = -1;
    private bool _applying;

    /// <param name="parameters">The names that make sense here, with their values to show.</param>
    public ReferenceSuggestions(TextBox box, Func<IReadOnlyList<(string Name, string Value)>> parameters)
    {
        _box = box;
        _parameters = parameters;
        _popup = new Popup
        {
            PlacementTarget = box,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            // In the window itself: a popup window could take the focus from the box.
            ShouldUseOverlayLayer = true,
            Child = new Border
            {
                Background = AppTheme.Brush(ThemeKeys.Raised),
                BorderBrush = AppTheme.Brush(ThemeKeys.BorderStrong),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(2),
                Child = _items,
            },
        };
        View = new Panel { Children = { box, _popup } };
        // Tunnel: before the box's own handling, and before Enter or Esc mean commit or cancel.
        box.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        // The caret moves after the text changes; only typing opens the list, moving the caret away closes it.
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.CaretIndexProperty && _completion is { } c && (box.CaretIndex < c.Start || box.CaretIndex > c.Start + c.Length + 1))
            {
                Close();
            }
        };
        box.TextChanged += (_, _) =>
        {
            if (box.IsFocused && !_applying)
            {
                Show(all: false);
            }
        };
        box.LostFocus += (_, _) => Close();
    }

    /// <summary>The box with its list, to put in the layout.</summary>
    public Control View { get; }

    /// <summary>Sets the box's text without suggesting anything for it.</summary>
    public void SetText(string text)
    {
        _applying = true;
        _box.Text = text;
        _applying = false;
        Close();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Control)
        {
            Show(all: true);
            e.Handled = true;
            return;
        }
        if (!_popup.IsOpen || _completion is not { } completion || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }
        var count = _items.Children.Count;
        switch (e.Key)
        {
            case Key.Down:
                Select((_selected + 1) % count);
                break;
            case Key.Up:
                Select(_selected <= 0 ? count - 1 : _selected - 1);
                break;
            case Key.Enter or Key.Tab when _selected >= 0:
                Accept(completion.Names[_selected]);
                break;
            case Key.Escape:
                Close();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Show(bool all)
    {
        var parameters = _parameters();
        _completion = ReferenceCompletion.At(_box.Text ?? "", _box.CaretIndex, parameters.Select(p => p.Name), all);
        if (_completion is null)
        {
            Close();
            return;
        }
        var values = parameters.ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
        _items.Children.Clear();
        foreach (var name in _completion.Names.Take(MaxShown))
        {
            var value = new TextBlock { Text = values[name], FontSize = 12, Foreground = AppTheme.Brush(ThemeKeys.TextMuted), Margin = new Thickness(16, 0, 0, 0) };
            DockPanel.SetDock(value, Dock.Right);
            var item = new Border
            {
                Padding = new Thickness(6, 2),
                CornerRadius = new CornerRadius(2),
                Child = new DockPanel { Children = { value, new TextBlock { Text = name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Left } } },
            };
            var index = _items.Children.Count;
            item.PointerMoved += (_, _) => Select(index);
            item.PointerPressed += (_, e) =>
            {
                Accept(name);
                e.Handled = true;
            };
            _items.Children.Add(item);
        }
        // With a finished name typed (or nothing yet), Enter still means Enter until one is chosen.
        Select(_completion.Complete || _completion.Length == 0 ? -1 : 0);
        _popup.MinWidth = _box.Bounds.Width;
        _popup.IsOpen = true;
    }

    private void Select(int index)
    {
        _selected = index;
        for (var i = 0; i < _items.Children.Count; i++)
        {
            ((Border)_items.Children[i]).Background = i == index ? AppTheme.Brush(ThemeKeys.Hover) : Avalonia.Media.Brushes.Transparent;
        }
    }

    private void Accept(string name)
    {
        if (_completion is not { } completion)
        {
            return;
        }
        var (text, caret) = completion.Apply(_box.Text ?? "", name);
        SetText(text);
        _box.CaretIndex = caret;
        _box.Focus();
    }

    private void Close()
    {
        _completion = null;
        _selected = -1;
        _popup.IsOpen = false;
    }
}
