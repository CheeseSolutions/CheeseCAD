using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using CheeseCAD.Kernel;
using CheeseCAD.Model.References;
using CheeseCAD.Rendering;
using CheeseSolutions.Avalonia;

namespace CheeseCAD.App;

/// <summary>
/// "Where to sketch?": shows the origin planes (and construction planes) at the origin,
/// Fusion-style; clicking one of them or a planar face of the model chooses the plane.
/// </summary>
public sealed class PlanePickTool : IPanelTool
{
    private readonly DesignSession _session;
    private readonly Viewport _viewport;
    private readonly Action<PlaneRef> _picked;
    private readonly Action _closed;
    private readonly TextBlock _message = new() { Foreground = Ui.HeaderBrush, TextWrapping = TextWrapping.Wrap, FontSize = 11 };
    private List<Gizmo> _gizmos = [];

    public PlanePickTool(DesignSession session, Viewport viewport, string title, Action<PlaneRef> picked, Action closed)
    {
        _session = session;
        _viewport = viewport;
        _picked = picked;
        _closed = closed;
        var cancel = new Button { Content = "Cancel", MinWidth = 70, HorizontalContentAlignment = HorizontalAlignment.Center };
        cancel.Click += (_, _) => Cancel();
        _message.Text = "Click a plane at the origin, or a planar face of the model. Esc cancels.";
        viewport.ToolCursor = Viewport.PickCursor;
        Panel = new Border
        {
            Background = AppTheme.Brush(ThemeKeys.Raised),
            BorderBrush = AppTheme.Brush(ThemeKeys.Border),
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
                    new TextBlock { Text = title, FontWeight = FontWeight.SemiBold },
                    _message,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel } },
                },
            },
        };
        OnRebuilt();
    }

    public Control Panel { get; }
    public IReadOnlyList<SceneBody> ExtraBodies => [.. _gizmos.Select(g => g.Body)];
    public IReadOnlyCollection<PickId> Highlighted => [];

    public void OnRebuilt() =>
        _gizmos = Gizmos.Planes(_session.Document, _session.Result?.State);

    public void Cancel()
    {
        _viewport.HoverAt(null);
        _closed();
    }

    public void PointerMoved(Point position, KeyModifiers modifiers) => _viewport.HoverAt(position);

    public void PointerPressed(Point position, KeyModifiers modifiers, int clickCount) =>
        _viewport.PickAt(position, pick =>
        {
            if (pick is not { } p)
            {
                return;
            }
            var bodies = _session.Bodies.Count;
            if (p.Body >= bodies && p.Body - bodies < _gizmos.Count)
            {
                Choose(_gizmos[p.Body - bodies].Plane!);
                return;
            }
            if (p.Body >= bodies || p.Kind != PickKind.Face || _session.Result is not { } result)
            {
                _message.Text = "Click a plane or a planar face.";
                return;
            }
            var body = _session.Bodies[p.Body].Body;
            if (body.Faces[p.Index].Type != SurfaceType.Plane)
            {
                _message.Text = "That face isn't flat: click a planar face or one of the planes.";
                return;
            }
            if (PickQueries.Face(result.State, body.Id, p.Index) is not { } face)
            {
                _message.Text = "That face can't be referenced reliably; try another.";
                return;
            }
            Choose(new FacePlane(face));
        });

    private void Choose(PlaneRef plane)
    {
        _viewport.HoverAt(null);
        _closed();
        _picked(plane);
    }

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
