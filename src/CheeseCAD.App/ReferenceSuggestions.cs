using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using CheeseCAD.Model;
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
        // Only what the user types suggests anything, not text set by the app; the box has handled both events by now.
        box.AddHandler(InputElement.TextInputEvent, (_, e) =>
        {
            // Esc may arrive as text too.
            if (e.Text is { Length: > 0 } text && !char.IsControl(text[0]))
            {
                Show(all: false);
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        box.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.Back or Key.Delete)
            {
                Show(all: false);
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        box.LostFocus += (_, _) => Close();
    }

    /// <summary>The box with its list, to put in the layout.</summary>
    public Control View { get; }

    /// <summary>The open list uses this key; a box with its own tunnelling key handler leaves it alone.</summary>
    public bool Takes(Key key) => _popup.IsOpen && (key is Key.Escape or Key.Up or Key.Down || (key is Key.Enter or Key.Tab && _selected >= 0));

    /// <summary>A name is half typed and the list offers ways to finish it: too early to call it unknown.</summary>
    public bool Choosing => _popup.IsOpen && _completion is { Complete: false };

    /// <summary>The design's parameters that <paramref name="name"/> (or, without one, anything else) can refer to, with their values.</summary>
    public static IReadOnlyList<(string Name, string Value)> Parameters(Document document, string name = "")
    {
        ParameterValues values;
        try
        {
            values = document.EvaluateParameters();
        }
        catch (Exception e) when (e is ModelException or ExpressionException)
        {
            values = ParameterValues.Empty;
        }
        return [.. document.ReferableParameters(name).Select(n => (n, values.All.TryGetValue(n, out var v) ? v.ToString() : "?"))];
    }

    /// <summary>
    /// Runs <paramref name="check"/> shortly after the last change to the box, once no name is being chosen. The timer
    /// is returned so that committing can stop it.
    /// </summary>
    public DispatcherTimer AfterTyping(Action check)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        timer.Tick += (_, _) =>
        {
            if (!Choosing)
            {
                timer.Stop();
                check();
            }
        };
        return timer;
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
        _box.Text = text;
        Close();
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
