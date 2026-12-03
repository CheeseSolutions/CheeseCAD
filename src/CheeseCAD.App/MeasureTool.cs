using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using CheeseCAD.Kernel;
using CheeseCAD.Model;
using CheeseCAD.Rendering;

namespace CheeseCAD.App;

/// <summary>
/// Measures one or two picked faces, edges, vertices or bodies: distance, angle,
/// area, length, diameter, volume and size. A third pick starts over.
/// </summary>
public sealed class MeasureTool : IPanelTool
{
    private readonly DesignSession _session;
    private readonly Viewport _viewport;
    private readonly Action _closed;
    private readonly Grid _results = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
    private readonly List<PickId> _picks = [];
    private readonly MeasureOverlay _overlay;

    public MeasureTool(DesignSession session, Viewport viewport, IEnumerable<PickId> preselection, Action closed)
    {
        _session = session;
        _viewport = viewport;
        _closed = closed;
        _picks.AddRange(preselection.Where(p => p.Body < session.Bodies.Count).Take(2));

        var clear = new Button { Content = "Clear", MinWidth = 70, HorizontalContentAlignment = HorizontalAlignment.Center };
        clear.Click += (_, _) =>
        {
            _picks.Clear();
            OnRebuilt();
        };
        var close = new Button { Content = "Close", MinWidth = 70, HorizontalContentAlignment = HorizontalAlignment.Center };
        close.Click += (_, _) => Cancel();
        _overlay = new MeasureOverlay(viewport);
        viewport.ToolCursor = Viewport.PickCursor;
        viewport.CameraChanged += _overlay.InvalidateVisual;
        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(235, 36, 38, 42)),
            BorderBrush = Brushes.Black,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Width = 300,
            Margin = new Thickness(8),
            Padding = new Thickness(10, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = "Measure", FontWeight = FontWeight.SemiBold },
                    _results,
                    new TextBlock
                    {
                        Text = "Click one or two faces, edges or vertices (a third click starts over). Esc closes.",
                        Foreground = Ui.HeaderBrush, TextWrapping = TextWrapping.Wrap, FontSize = 11,
                    },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { clear, close } },
                },
            },
        };
        // The card, over a layer that draws the measurements in the view.
        Panel = new Panel { Children = { _overlay, card } };
        OnRebuilt();
    }

    public Control Panel { get; }
    public IReadOnlyList<SceneBody> ExtraBodies => [];
    public IReadOnlyCollection<PickId> Highlighted => _picks;

    public void OnRebuilt()
    {
        // Indices of a rebuilt model may mean other topology.
        _picks.RemoveAll(p => p.Body >= _session.Bodies.Count);
        _results.Children.Clear();
        _results.RowDefinitions.Clear();
        IReadOnlyList<(string Label, string Value)> lines;
        try
        {
            var targets = _picks.Select(Target).ToList();
            lines = Measure.Of(targets);
            _overlay.Graphics = Measure.Graphics(targets);
        }
        catch (Exception e) when (e is KernelException or ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            lines = [("Error", e.Message)];
            _overlay.Graphics = [];
        }
        _overlay.InvalidateVisual();
        if (lines.Count == 0)
        {
            lines = [("", "Nothing picked yet.")];
        }
        foreach (var (label, value) in lines)
        {
            var row = _results.RowDefinitions.Count;
            _results.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = new TextBlock { Text = label, Foreground = Ui.HeaderBrush, FontSize = 12, Margin = new Thickness(0, 1, 10, 1) };
            var v = new SelectableTextBlock { Text = value, FontSize = 12, Margin = new Thickness(0, 1), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(l, row);
            Grid.SetRow(v, row);
            Grid.SetColumn(v, 1);
            _results.Children.Add(l);
            _results.Children.Add(v);
        }
    }

    private MeasureTarget Target(PickId pick)
    {
        var body = _session.Bodies[pick.Body].Body;
        return pick.Kind switch
        {
            PickKind.Face => new MeasureTarget(body, TopologyKind.Face, pick.Index),
            PickKind.Edge => new MeasureTarget(body, TopologyKind.Edge, pick.Index),
            PickKind.Vertex => new MeasureTarget(body, TopologyKind.Vertex, pick.Index),
            _ => MeasureTarget.Whole(body),
        };
    }

    public void Cancel()
    {
        _viewport.CameraChanged -= _overlay.InvalidateVisual;
        _viewport.HoverAt(null);
        _closed();
    }

    public void PointerMoved(Point position, KeyModifiers modifiers) => _viewport.HoverAt(position);

    public void PointerPressed(Point position, KeyModifiers modifiers, int clickCount) =>
        _viewport.PickAt(position, pick =>
        {
            if (pick is not { } p || p.Body >= _session.Bodies.Count)
            {
                return;
            }
            if (!_picks.Remove(p))
            {
                if (_picks.Count >= 2)
                {
                    _picks.Clear();
                }
                _picks.Add(p);
            }
            OnRebuilt();
            _viewport.SetHighlights(new Highlights(null, [.. _picks]));
        });

    public void PointerReleased(Point position, KeyModifiers modifiers)
    {
    }

    public bool KeyDown(Key key, KeyModifiers modifiers)
    {
        if (key == Key.Escape)
        {
            Cancel();
            return true;
        }
        return false;
    }
}

/// <summary>Draws measurement lines and labels over the view (projected each frame the camera moves).</summary>
public sealed class MeasureOverlay : Control
{
    private static readonly IBrush Main = new SolidColorBrush(Color.FromRgb(255, 200, 60));
    private static readonly IBrush X = new SolidColorBrush(Color.FromRgb(235, 90, 90));
    private static readonly IBrush Y = new SolidColorBrush(Color.FromRgb(100, 210, 100));
    private static readonly IBrush Z = new SolidColorBrush(Color.FromRgb(100, 150, 255));
    private static readonly IBrush Guide = new SolidColorBrush(Color.FromArgb(170, 200, 200, 200));
    private static readonly IBrush LabelBack = new SolidColorBrush(Color.FromArgb(225, 24, 26, 30));
    private readonly Viewport _viewport;

    public MeasureOverlay(Viewport viewport)
    {
        _viewport = viewport;
        IsHitTestVisible = false;
    }

    public IReadOnlyList<MeasureGraphic> Graphics { get; set; } = [];

    private Point? Screen(Vec3 p) => _viewport.ToScreen(new System.Numerics.Vector3((float)p.X, (float)p.Y, (float)p.Z));

    public override void Render(DrawingContext context)
    {
        // The main measurement last, so it's on top.
        foreach (var g in Graphics.OrderBy(g => g.Kind == MeasureLineKind.Main))
        {
            if (Screen(g.A) is not { } a || Screen(g.B) is not { } b)
            {
                continue;
            }
            var brush = g.Kind switch
            {
                MeasureLineKind.X => X,
                MeasureLineKind.Y => Y,
                MeasureLineKind.Z => Z,
                MeasureLineKind.Guide => Guide,
                _ => Main,
            };
            if (a != b)
            {
                var pen = new Pen(brush, g.Kind == MeasureLineKind.Main ? 2 : 1.3, g.Kind == MeasureLineKind.Guide ? DashStyle.Dash : null);
                context.DrawLine(pen, a, b);
                if (g.Kind == MeasureLineKind.Main)
                {
                    context.DrawEllipse(brush, null, a, 3.5, 3.5);
                    context.DrawEllipse(brush, null, b, 3.5, 3.5);
                }
            }
            if (g.Label is { } label)
            {
                var text = new FormattedText(label, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    Typeface.Default, g.Kind == MeasureLineKind.Main ? 13 : 11, brush);
                var mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                var at = new Point(mid.X - text.Width / 2, mid.Y - text.Height / 2 - (a == b ? 0 : 10));
                context.FillRectangle(LabelBack, new Rect(at.X - 4, at.Y - 1, text.Width + 8, text.Height + 2), 3);
                context.DrawText(text, at);
            }
        }
    }
}
