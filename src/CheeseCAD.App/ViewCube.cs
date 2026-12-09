using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using CheeseCAD.Rendering;
using CheeseSolutions.Avalonia;
using CheeseSolutions.Theme;

namespace CheeseCAD.App;

/// <summary>
/// Navigation cube drawn over the viewport: it turns with the camera; clicking a face
/// shows that standard view, the house icon returns to the home view.
/// </summary>
public sealed class ViewCube : Control, Avalonia.Rendering.ICustomHitTest
{
    private sealed record CubeFace(StandardView View, string Label, Vector3 Normal, Vector3 U, Vector3 V);

    private static readonly CubeFace[] Faces =
    [
        new(StandardView.Front, "FRONT", -Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ),
        new(StandardView.Back, "BACK", Vector3.UnitY, -Vector3.UnitX, Vector3.UnitZ),
        new(StandardView.Right, "RIGHT", Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ),
        new(StandardView.Left, "LEFT", -Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ),
        new(StandardView.Top, "TOP", Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY),
        new(StandardView.Bottom, "BOTTOM", -Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitY),
    ];

    private readonly OrbitCamera _camera;
    private StandardView? _hover;
    private bool _hoverHome;

    public ViewCube(OrbitCamera camera)
    {
        _camera = camera;
        Width = 120;
        Height = 130;
        Cursor = new Cursor(StandardCursorType.Hand);
        AppTheme.Follow(this);
    }

    public event Action<StandardView>? ViewRequested;

    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    private const double Scale = 30;
    private static Point Center => new(60, 60);
    private static Rect HomeButton => new(4, 2, 22, 22);

    /// <summary>Projects a cube point into the control (view rotation only, orthographic).</summary>
    private Point Project(Vector3 p)
    {
        var view = _camera.View;
        var v = Vector3.TransformNormal(p, view);
        return new Point(Center.X + v.X * Scale, Center.Y - v.Y * Scale);
    }

    private float Facing(Vector3 normal) => Vector3.TransformNormal(normal, _camera.View).Z;

    private IEnumerable<(CubeFace Face, Point[] Corners)> VisibleFaces() =>
        Faces.Where(f => Facing(f.Normal) > 1e-3f)
            .OrderBy(f => Facing(f.Normal))
            .Select(f => (f, new[]
            {
                Project(f.Normal - f.U - f.V),
                Project(f.Normal + f.U - f.V),
                Project(f.Normal + f.U + f.V),
                Project(f.Normal - f.U + f.V),
            }));

    private static readonly IBrush LabelBrush = new SolidColorBrush(Tokens.Light.Text.ToColor());

    public override void Render(DrawingContext context)
    {
        var border = new Pen(AppTheme.Brush(ThemeKeys.TextFaint), 1);
        foreach (var (face, corners) in VisibleFaces())
        {
            var geometry = new PolylineGeometry(corners, isFilled: true);
            // A lit grey block in every variant, so its label is the light palette's text.
            var shade = (byte)(150 + 70 * Facing(face.Normal));
            var fill = face.View == _hover
                ? AppTheme.Brush(ThemeKeys.Accent)
                : new SolidColorBrush(Color.FromRgb(shade, shade, (byte)Math.Min(255, shade + 8)));
            context.DrawGeometry(fill, border, geometry);

            // Label drawn in the face's plane via an affine transform.
            var origin = Project(face.Normal);
            var ux = Project(face.Normal + face.U) - origin;
            var vy = Project(face.Normal + face.V) - origin;
            var text = new FormattedText(face.Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Typeface.Default, 10, LabelBrush)
            { TextAlignment = TextAlignment.Left };
            var unit = Scale;
            var m = new Matrix(ux.X / unit, ux.Y / unit, -vy.X / unit, -vy.Y / unit, origin.X, origin.Y);
            using (context.PushTransform(m))
            {
                context.DrawText(text, new Point(-text.Width / 2, -text.Height / 2));
            }
        }

        // Axis tripod in the corner.
        var axisOrigin = Project(new Vector3(-1.35f, -1.35f, -1.35f));
        foreach (var (axis, key) in new[] { (Vector3.UnitX, AppTheme.AxisX), (Vector3.UnitY, AppTheme.AxisY), (Vector3.UnitZ, AppTheme.AxisZ) })
        {
            var tip = Project(new Vector3(-1.35f) + axis * 0.9f);
            context.DrawLine(new Pen(AppTheme.Brush(key), 2), axisOrigin, tip);
        }

        // Home button.
        var home = HomeButton;
        context.DrawRectangle(_hoverHome ? AppTheme.Brush(ThemeKeys.Accent) : AppTheme.Brush(ThemeKeys.Hover), null, home, 3, 3);
        var c = home.Center;
        var house = new PolylineGeometry(
            [new(c.X - 7, c.Y), new(c.X, c.Y - 7), new(c.X + 7, c.Y), new(c.X + 5, c.Y), new(c.X + 5, c.Y + 6), new(c.X - 5, c.Y + 6), new(c.X - 5, c.Y)],
            isFilled: true);
        context.DrawGeometry(_hoverHome ? AppTheme.Brush(ThemeKeys.AccentForeground) : AppTheme.Brush(ThemeKeys.Text), null, house);
    }

    private StandardView? FaceAt(Point point)
    {
        StandardView? hit = null;
        foreach (var (face, corners) in VisibleFaces())
        {
            if (new PolylineGeometry(corners, isFilled: true).FillContains(point))
            {
                hit = face.View; // later faces are in front
            }
        }
        return hit;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        var face = FaceAt(p);
        var home = HomeButton.Contains(p);
        if (face != _hover || home != _hoverHome)
        {
            (_hover, _hoverHome) = (face, home);
            InvalidateVisual();
        }
        base.OnPointerMoved(e);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        (_hover, _hoverHome) = (null, false);
        InvalidateVisual();
        base.OnPointerExited(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var p = e.GetPosition(this);
        if (HomeButton.Contains(p))
        {
            ViewRequested?.Invoke(StandardView.Home);
            e.Handled = true;
        }
        else if (FaceAt(p) is { } view)
        {
            ViewRequested?.Invoke(view);
            e.Handled = true;
        }
        base.OnPointerPressed(e);
    }
}
