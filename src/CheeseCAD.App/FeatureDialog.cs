using System.Numerics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using CheeseCAD.Kernel;
using CheeseCAD.Model;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Model.Sketching;
using CheeseCAD.Rendering;
using CheeseSolutions.Avalonia;

namespace CheeseCAD.App;

/// <summary>A tool that owns the viewport while open, with a panel of its own (feature dialog, measure).</summary>
public interface IPanelTool : IViewportTool
{
    Control Panel { get; }

    /// <summary>After each build: refresh what the tool shows.</summary>
    void OnRebuilt();

    /// <summary>Extra geometry to draw after the model's bodies (e.g. pickable sketch profiles).</summary>
    IReadOnlyList<SceneBody> ExtraBodies { get; }

    /// <summary>What to highlight instead of the normal selection.</summary>
    IReadOnlyCollection<PickId> Highlighted { get; }

    /// <summary>Draw the model's bodies see-through and unclickable (e.g. so sketch profiles under a preview can be picked).</summary>
    bool GhostBodies => false;

    /// <summary>See-through bodies can still be clicked (e.g. edges of the input under a fillet preview).</summary>
    bool GhostPickable => false;

    /// <summary>Closes without keeping changes.</summary>
    void Cancel();
}

/// <summary>A linear drag handle: an arrow from <see cref="Base"/> along <see cref="Direction"/>, <see cref="Value"/> long.</summary>
public sealed record DragHandle(Vec3 Base, Vec3 Direction, double Value, double Min, Action<double> Set);

/// <summary>Draws a dialog's drag handles over the viewport.</summary>
public sealed class HandleOverlay : Control
{
    private static IPen Shaft => new Pen(AppTheme.Brush(ThemeKeys.Accent), 2);
    private static IBrush Knob => AppTheme.Brush(ThemeKeys.Accent);
    private static IBrush HotKnob => AppTheme.Brush(AppTheme.PreSelection);
    private readonly Viewport _viewport;

    public HandleOverlay(Viewport viewport)
    {
        _viewport = viewport;
        IsHitTestVisible = false;
        AppTheme.Follow(this);
    }

    public IReadOnlyList<DragHandle> Handles { get; set; } = [];
    public int Hot { get; set; } = -1;

    public static Vector3 V(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    public (Point Base, Point Tip)? Screen(DragHandle h)
    {
        var tipWorld = h.Base + h.Direction * h.Value;
        return _viewport.ToScreen(V(h.Base)) is { } a && _viewport.ToScreen(V(tipWorld)) is { } b ? (a, b) : null;
    }

    public override void Render(DrawingContext context)
    {
        for (var i = 0; i < Handles.Count; i++)
        {
            if (Screen(Handles[i]) is not { } s)
            {
                continue;
            }
            context.DrawLine(Shaft, s.Base, s.Tip);
            context.DrawEllipse(i == Hot ? HotKnob : Knob, new Pen(AppTheme.Brush(ThemeKeys.Background), 1.5), s.Tip, 6, 6);
        }
    }
}

/// <summary>
/// The dialog for creating or editing a feature. Changes preview live (the document is
/// edited without undo steps and rebuilt); OK records them as one undo step, Cancel
/// reverts. While a selection field is active the timeline is rolled back to just
/// before the feature, so the input geometry can be picked.
/// </summary>
public sealed class FeatureDialog : IPanelTool
{
    private static readonly ConditionalWeakTable<Shape, BodyGeometry> RegionGeometry = new();
    private static IBrush ActiveBrush => AppTheme.Brush(ThemeKeys.AccentMedium);

    private readonly DesignSession _session;
    private readonly Viewport _viewport;
    private readonly HandleOverlay _handles;
    private readonly Feature _feature;
    private readonly string _snapshot;
    private readonly bool _wasDirty;
    private readonly bool _isNew;
    private int? _baseMarker;
    private List<Gizmo> _gizmos = [];
    private int _gizmoStart;
    private SketchFeature? _holeSketch;
    private readonly Action _closed;
    private readonly Func<string, bool> _bodyHidden;
    private readonly StackPanel _rows = new() { Spacing = 4 };
    private readonly TextBlock _error = new() { Foreground = Ui.ErrorBrush, TextWrapping = TextWrapping.Wrap, FontSize = 12, IsVisible = false };
    private readonly TextBlock _hint = new() { Foreground = Ui.HeaderBrush, TextWrapping = TextWrapping.Wrap, FontSize = 11 };
    private readonly List<Row> _all = [];
    private readonly List<Selector> _selectors = [];
    private readonly List<RegionPick> _regions = [];
    private List<SceneBody> _extra = [];
    private List<PickId> _highlighted = [];
    private Selector? _active;
    private int _dragging = -1;
    private bool _refreshing;
    private bool _closedAlready;
    private string? _lastError;
    private ScriptEditorWindow? _editor;

    private sealed record Row(Control Control, Func<bool>? Visible, Action Refresh);

    private sealed class Selector
    {
        public required string Label { get; init; }
        public required Func<string> Describe { get; init; }
        /// <summary>Handles a pick; returns a message for the user, or null.</summary>
        public Func<PickId, Point, string?>? Toggle { get; init; }
        public Action? Clear { get; init; }
        public Func<IEnumerable<PickId>> Selected { get; init; } = () => [];
        public bool Regions { get; init; }
        /// <summary>Clickable planes/axes shown while this selector picks.</summary>
        public Func<List<Gizmo>>? Gizmos { get; init; }
        public Action<Gizmo>? GizmoPicked { get; init; }
        /// <summary>A new feature starts with this selector picking.</summary>
        public bool StartActive { get; init; }
        /// <summary>Bodies selected before the command don't fill it.</summary>
        public bool IgnoresPreselection { get; init; }
        public Button Button { get; set; } = null!;
    }

    private sealed record RegionPick(string SketchId, SketchResult Sketch, SketchRegion Region);

    public FeatureDialog(DesignSession session, Viewport viewport, HandleOverlay handles, Feature feature, bool isNew,
        IReadOnlyCollection<PickId> preselection, Action closed, Func<string, bool>? sketchShown = null, Func<string, bool>? bodyHidden = null)
    {
        _bodyHidden = bodyHidden ?? (_ => false);
        _sketchShown = sketchShown ?? (_ => false);
        _session = session;
        _viewport = viewport;
        _handles = handles;
        _feature = feature;
        _isNew = isNew;
        _closed = closed;
        _wasDirty = session.Dirty;
        _snapshot = session.Document.Snapshot();

        if (isNew)
        {
            ExcludeHidden();
        }
        BuildRows();
        // Selections made before the command (e.g. edges, then Fillet) fill the first picker.
        if (_selectors.FirstOrDefault(s => s.Toggle is not null && !s.IgnoresPreselection) is { } first)
        {
            foreach (var pick in preselection)
            {
                first.Toggle!(pick, default);
            }
        }
        _session.Preview(d =>
        {
            if (isNew)
            {
                d.Root.Add(feature);
            }
        });
        _baseMarker = session.Document.Root.Marker;
        // Edited features past the roll-back marker are shown while editing.
        if (_baseMarker is { } m && Index >= m)
        {
            _baseMarker = Index + 1;
        }

        var ok = new Button { Content = "OK", IsDefault = false, MinWidth = 70, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Click += (_, _) => Ok();
        var cancel = new Button { Content = "Cancel", MinWidth = 70, HorizontalContentAlignment = HorizontalAlignment.Center };
        cancel.Click += (_, _) => Cancel();
        var name = new TextBox { Text = feature.Name, FontSize = 12 };
        name.LostFocus += (_, _) => Rename(name.Text);
        name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Rename(name.Text);
                e.Handled = true;
            }
        };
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
                    new TextBlock { Text = (isNew ? "New " : "Edit ") + feature.DisplayType.ToLowerInvariant(), FontWeight = FontWeight.SemiBold },
                    Labelled("Name", name),
                    _rows,
                    _error,
                    _hint,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } },
                },
            },
        };
        Panel.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Escape && KeyDown(e.Key, e.KeyModifiers))
            {
                e.Handled = true;
            }
        };

        // New features that need a selection start picking it.
        if (isNew && (_selectors.FirstOrDefault(s => s.Regions)
                      ?? _selectors.FirstOrDefault(s => s.Toggle is not null && s.Describe().StartsWith("Select", StringComparison.Ordinal))
                      ?? _selectors.FirstOrDefault(s => s.StartActive)) is { } empty)
        {
            Activate(empty);
        }
        else
        {
            Activate(null);
        }
        RefreshRows();
    }

    public Control Panel { get; }
    public IReadOnlyList<SceneBody> ExtraBodies => _resultBodies.Count == 0 ? _extra : [.. _extra, .. _resultBodies.Select(b => b.Scene with { Visible = !_bodyHidden(b.Id) })];
    public IReadOnlyCollection<PickId> Highlighted => _highlighted;

    /// <summary>While picking profiles the feature stays built, drawn see-through over its profiles.</summary>
    public bool GhostBodies => _active is { Regions: true } || _resultBodies.Count > 0;

    public bool GhostPickable => _active is not { Regions: true };

    /// <summary>Redraws the scene without a rebuild (set by the window).</summary>
    public Action? SceneChanged { get; set; }

    // While picking, the model is rolled back to the feature's input (drawn see-through and
    // clickable); the result with the feature is built on the side and drawn solid under it.
    private readonly Regenerator _resultRegenerator = new();
    private List<(string Id, SceneBody Scene)> _resultBodies = [];
    private Func<RegenResult>? _pendingResult;
    private bool _resultRunning;

    private void UpdateResultPreview()
    {
        if (!Picking || _active is null or { Regions: true } || _baseMarker is { } m && m <= Index)
        {
            _pendingResult = null;
            if (_resultBodies.Count > 0)
            {
                _resultBodies = [];
                SceneChanged?.Invoke();
            }
            return;
        }
        var document = _session.Document;
        var options = Model.Serialization.DocumentJson.Options;
        var root = System.Text.Json.JsonSerializer.Deserialize<Component>(System.Text.Json.JsonSerializer.SerializeToNode(document.Root, options), options) ?? new Component();
        root.Marker = _baseMarker;
        var parameters = document.EvaluateParameters();
        var attachments = document.Attachments;
        _pendingResult = () => _resultRegenerator.Run(root, parameters, root.ActiveCount, attachments);
        if (!_resultRunning)
        {
            RunResultPreview();
        }
    }

    private void RunResultPreview()
    {
        if (_pendingResult is not { } run)
        {
            _resultRunning = false;
            return;
        }
        _pendingResult = null;
        _resultRunning = true;
        Task.Run(() =>
        {
            try
            {
                var result = run();
                // Only worth showing when the feature built; otherwise the input is all there is.
                return result.Features.Any(f => f.FeatureId == _feature.Id && f.State is FeatureState.Ok or FeatureState.Warning)
                    ? result.State.Bodies.Select(b => (b.Id, Geometry: DesignSession.GeometryFor(b.Shape))).ToList()
                    : [];
            }
            catch (Exception e) when (e is ModelException or KernelException)
            {
                return [];
            }
        }).ContinueWith(task => Dispatcher.UIThread.Post(() =>
        {
            if (!_closedAlready && Picking && _active is not null and not { Regions: true })
            {
                _resultBodies = [.. (task.IsCompletedSuccessfully ? task.Result : []).Select((b, i) => (b.Id, new SceneBody(b.Geometry, MainWindow.Palette[i % MainWindow.Palette.Length], Pickable: false)))];
                SceneChanged?.Invoke();
            }
            RunResultPreview();
        }), TaskScheduler.Default);
    }
    public string FeatureId => _feature.Id;

    private int Index => _session.Document.Root.Features.IndexOf(_feature);

    private ModelState? State => _session.Result?.State;

    private ParameterValues Values
    {
        get
        {
            try
            {
                return _session.Document.EvaluateParameters();
            }
            catch (Exception e) when (e is ModelException or ExpressionException)
            {
                return ParameterValues.Empty;
            }
        }
    }

    // ---------------------------------------------------------------- lifecycle

    /// <summary>A body was shown or hidden. A new feature follows that; an existing one keeps the bodies it was made with.</summary>
    public void OnVisibilityChanged()
    {
        if (_isNew && !_closedAlready && ExcludeHidden())
        {
            Changed();
        }
    }

    /// <summary>The bodies there are just before the feature.</summary>
    private System.Collections.Immutable.ImmutableList<Body> InputBodies()
    {
        if (_session.Result is not { } result)
        {
            return [];
        }
        // Not in the timeline yet: it goes to the end.
        var before = _session.Document.Root.Features.Take(Index < 0 ? int.MaxValue : Index).Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        return result.Features.LastOrDefault(f => before.Contains(f.FeatureId)) is { } last ? result.StateAfter(last.FeatureId).Bodies : [];
    }

    /// <summary>Makes the feature leave out the bodies hidden now; false if it already does.</summary>
    private bool ExcludeHidden()
    {
        if (_feature is not IBodyOperation operation)
        {
            return false;
        }
        var hidden = InputBodies().Select(b => b.Id).Where(_bodyHidden).ToList();
        if (hidden.SequenceEqual(operation.ExcludedBodies ?? []))
        {
            return false;
        }
        operation.ExcludedBodies = hidden.Count == 0 ? null : hidden;
        return true;
    }

    private void Changed()
    {
        if (_refreshing)
        {
            return;
        }
        _session.Preview(_ => { });
        RefreshRows();
    }

    private void Rename(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name) && name != _feature.Name)
        {
            _feature.Name = name.Trim();
            Changed();
        }
    }

    private void Ok()
    {
        if (_closedAlready)
        {
            return;
        }
        if (_editor is not null && _feature is ScriptFeature script)
        {
            script.Code = _editor.Code;
            ScriptRuntime.Trust(script.Code);
        }
        _closedAlready = true;
        _editor?.Close();
        _session.Document.Root.Marker = _baseMarker;
        _session.CommitSince($"{(_isNew ? "Create" : "Edit")} {_feature.Name}", _snapshot);
        Close();
    }

    public void Cancel()
    {
        if (_closedAlready)
        {
            return;
        }
        _closedAlready = true;
        _editor?.Close();
        _session.Revert(_snapshot, _wasDirty);
        Close();
    }

    private void Close()
    {
        _viewport.ToolCursor = null;
        _handles.Handles = [];
        _handles.InvalidateVisual();
        _viewport.HoverAt(null);
        _closed();
    }

    private void Activate(Selector? selector)
    {
        static bool Extras(Selector? s) => s is not null && (s.Regions || s.Gizmos is not null);
        var ghostChanged = Extras(_active) || Extras(selector);
        _active = selector;
        _viewport.ToolCursor = _active is null ? null : Viewport.PickCursor;
        foreach (var s in _selectors)
        {
            if (s == _active)
            {
                s.Button.Background = ActiveBrush;
            }
            else
            {
                s.Button.ClearValue(Button.BackgroundProperty);
            }
        }
        // Picking happens on the feature's input: roll back to just before it.
        // Profiles are picked with the feature still built (shown see-through), so the result is visible while choosing.
        var marker = _active is { Toggle: not null, Regions: false } ? Index : _baseMarker;
        if (_session.Document.Root.Marker != marker)
        {
            _session.Preview(d => d.Root.Marker = marker);
        }
        else if (ghostChanged && Index >= 0)
        {
            // Same timeline, different presentation (see-through bodies, profiles): rebuild the view.
            _session.Preview(_ => { });
        }
        _hint.Text = _active is null
            ? "Drag the arrows or type values. Enter = OK, Esc = Cancel."
            : _active.Regions
                ? "Click profiles to add or remove them (the result shows see-through). Esc ends picking."
                : _active.Gizmos is not null
                    ? $"Click {(_active.Label == "Plane" ? "a plane or a planar face" : "an axis, a sketch line or a straight edge")}. Esc ends picking."
                    : _active.Label == "Position"
                        ? "Click a planar face to put a hole there (click a hole's spot again to remove it). Esc ends picking; edit the new sketch to dimension the positions."
                        : $"Click to add or remove {_active.Label.ToLowerInvariant()}. Esc ends picking.";
        if (_active is null)
        {
            _viewport.HoverAt(null);
        }
    }

    public void OnRebuilt()
    {
        if (_closedAlready)
        {
            return;
        }
        if (_session.Result?.Features.FirstOrDefault(f => f.FeatureId == _feature.Id) is { } status)
        {
            _lastError = status.State is FeatureState.Error or FeatureState.Warning ? status.Message : null;
        }
        _error.Text = _lastError ?? "";
        // While picking the feature isn't built; its last error may already be stale.
        _error.IsVisible = _lastError is not null && !Picking;
        _error.Foreground = _lastError?.StartsWith("No p", StringComparison.Ordinal) == true ? Ui.HeaderBrush
            : _session.Result?.Features.FirstOrDefault(f => f.FeatureId == _feature.Id)?.State == FeatureState.Warning
                ? Ui.WarningBrush : Ui.ErrorBrush;
        _editor?.ShowResult(_error.IsVisible ? _lastError : null);
        UpdateRegions();
        UpdateResultPreview();
        UpdateHighlights();
        UpdateHandles();
        RefreshRows();
    }

    // ---------------------------------------------------------------- rows

    private static DockPanel Labelled(string label, Control editor)
    {
        var text = new TextBlock { Text = label, Width = 105, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
        var row = new DockPanel { Children = { text, editor } };
        DockPanel.SetDock(text, Dock.Left);
        return row;
    }

    private void Add(string label, Control editor, Func<bool>? visible, Action refresh)
    {
        var control = Labelled(label, editor);
        _all.Add(new Row(control, visible, refresh));
        _rows.Children.Add(control);
    }

    private void RefreshRows()
    {
        _refreshing = true;
        try
        {
            foreach (var row in _all)
            {
                row.Control.IsVisible = row.Visible?.Invoke() ?? true;
                row.Refresh();
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void ExprRow(string label, Func<Expr> get, Action<Expr> set, Func<bool>? visible = null)
    {
        // Plain numbers are in the row's unit (mm or degrees); shown inside the box.
        var unit = label.Contains("angle", StringComparison.OrdinalIgnoreCase) ? "°" : label == "Count" ? "" : "mm";
        var box = new TextBox
        {
            FontSize = 12,
            InnerRightContent = unit.Length == 0 ? null : new TextBlock { Text = unit, Foreground = Ui.HeaderBrush, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) },
        };
        ToolTip.SetTip(box, unit.Length == 0 ? "A number or an expression" : $"Plain numbers are {(unit == "°" ? "degrees" : "mm")}; also e.g. 1 in, wall * 2");
        var suggestions = new ReferenceSuggestions(box, () => ReferenceSuggestions.Parameters(_session.Document));
        DispatcherTimer timer = null!;
        void Commit()
        {
            timer.Stop();
            var text = box.Text?.Trim() ?? "";
            if (text.Length == 0 || text == get().Text)
            {
                return;
            }
            try
            {
                _ = new Expr(text).Parsed;
            }
            catch (ExpressionException)
            {
                box.BorderBrush = Ui.ErrorBrush;
                return;
            }
            box.BorderBrush = null;
            set(text);
            Changed();
        }
        timer = suggestions.AfterTyping(Commit);
        box.TextChanged += (_, _) =>
        {
            if (!_refreshing)
            {
                timer.Stop();
                timer.Start();
            }
        };
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
            }
        };
        Add(label, suggestions.View, visible, () =>
        {
            if (!box.IsFocused)
            {
                box.Text = get().Text;
            }
        });
    }

    private void EnumRow<T>(string label, Func<T> get, Action<T> set, Func<bool>? visible = null, IReadOnlyList<T>? options = null)
        where T : struct, Enum
    {
        var values = options ?? Enum.GetValues<T>();
        var combo = new ComboBox { ItemsSource = values.Select(v => Ui.Words(v.ToString())).ToList(), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        combo.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && combo.SelectedIndex >= 0 && !values[combo.SelectedIndex].Equals(get()))
            {
                set(values[combo.SelectedIndex]);
                Changed();
            }
        };
        Add(label, combo, visible, () => combo.SelectedIndex = values.ToList().IndexOf(get()));
    }

    private void BoolRow(string label, Func<bool> get, Action<bool> set, Func<bool>? visible = null)
    {
        var check = new CheckBox();
        check.IsCheckedChanged += (_, _) =>
        {
            if (!_refreshing && check.IsChecked != get())
            {
                set(check.IsChecked == true);
                Changed();
            }
        };
        Add(label, check, visible, () => check.IsChecked = get());
    }

    /// <summary>A fixed list of choices (planes, axes, sketches) that can also be extended by picking.</summary>
    private void ChoiceRow<T>(string label, Func<IReadOnlyList<(string Label, T Value)>> choices, Func<T> get, Action<T> set,
        Func<bool>? visible = null)
    {
        var combo = new ComboBox { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        IReadOnlyList<(string Label, T Value)> current = [];
        combo.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && combo.SelectedIndex >= 0 && combo.SelectedIndex < current.Count
                && !EqualityComparer<T>.Default.Equals(current[combo.SelectedIndex].Value, get()))
            {
                set(current[combo.SelectedIndex].Value);
                Changed();
            }
        };
        Add(label, combo, visible, () =>
        {
            current = choices();
            var value = get();
            var index = current.ToList().FindIndex(c => EqualityComparer<T>.Default.Equals(c.Value, value));
            var labels = current.Select(c => c.Label).ToList();
            if (index < 0)
            {
                labels.Add("(picked)");
                index = labels.Count - 1;
            }
            combo.ItemsSource = labels;
            combo.SelectedIndex = index;
        });
    }

    private void SelectorRow(Selector selector, Func<bool>? visible = null)
    {
        var button = new Button { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) => Activate(_active == selector ? null : selector);
        selector.Button = button;
        _selectors.Add(selector);
        Control editor = button;
        if (selector.Clear is { } clear)
        {
            var clearButton = new Button { Content = "✕", FontSize = 11, Padding = new Thickness(6, 2) };
            ToolTip.SetTip(clearButton, "Clear");
            clearButton.Click += (_, _) =>
            {
                clear();
                Changed();
                Activate(selector);
            };
            var dock = new DockPanel { Children = { clearButton, button } };
            DockPanel.SetDock(clearButton, Dock.Right);
            editor = dock;
        }
        Add(selector.Label, editor, visible, () => button.Content = selector.Describe());
    }

    // ---------------------------------------------------------------- selections

    private int SceneIndex(string bodyId)
    {
        for (var i = 0; i < _session.Bodies.Count; i++)
        {
            if (_session.Bodies[i].Body.Id == bodyId)
            {
                return i;
            }
        }
        return -1;
    }

    private Body? BodyAt(PickId pick) => pick.Body >= 0 && pick.Body < _session.Bodies.Count ? _session.Bodies[pick.Body].Body : null;

    private readonly Dictionary<string, int> _counts = [];

    private bool Picking => _session.Document.Root.Marker == Index && Index >= 0;

    /// <summary>
    /// How many entities a selection names. References only resolve on the feature's
    /// input, so while previewing (input consumed) the count from picking is shown.
    /// </summary>
    private string Counted(string one, int items, Func<int> resolve)
    {
        if (Picking || !_counts.ContainsKey(one))
        {
            if (Picking || items == 0)
            {
                _counts[one] = resolve();
            }
            else
            {
                return $"{items} selection{(items == 1 ? "" : "s")}";
            }
        }
        var n = _counts[one];
        return items > 0 && n == 0 ? "⚠ Missing — clear and reselect" : Count(n, one);
    }

    private static string Count(int n, string one) => n == 0 ? $"Select {one}s" : $"{n} {one}{(n == 1 ? "" : "s")}";

    private static List<T> Items<T, TUnion>(T? query, Func<TUnion, IReadOnlyList<T>> items) where T : class where TUnion : T =>
        query switch
        {
            null => [],
            TUnion union => [.. items(union)],
            _ => [query],
        };

    private Selector EdgeSelector(string label, Func<EdgeQuery> get, Action<EdgeQuery> set)
    {
        List<EdgeQuery> Current() => Items<EdgeQuery, EdgeUnion>(get(), u => u.Items);
        void Store(List<EdgeQuery> items) => set(PickQueries.Edges(items) ?? new EdgeUnion([]));
        IEnumerable<EdgeRef> Resolved(EdgeQuery q)
        {
            try
            {
                return State is { } s ? q.Resolve(s).ToList() : [];
            }
            catch (ModelException)
            {
                return [];
            }
        }
        return new Selector
        {
            Label = label,
            Describe = () => Counted("edge", Current().Count, () => Resolved(get()).Count()),
            Toggle = (pick, _) =>
            {
                if (State is not { } state || BodyAt(pick) is not { } body)
                {
                    return null;
                }
                var items = Current();
                if (pick.Kind == PickKind.Edge)
                {
                    var removed = items.RemoveAll(q => Resolved(q).Any(e => e.Body.Id == body.Id && e.Index == pick.Index));
                    if (removed == 0)
                    {
                        if (PickQueries.Edge(state, body.Id, pick.Index) is not { } query)
                        {
                            return "That edge can't be referenced reliably.";
                        }
                        items.Add(query);
                    }
                }
                else if (pick.Kind == PickKind.Face)
                {
                    if (PickQueries.Face(state, body.Id, pick.Index) is not { } face)
                    {
                        return "That face can't be referenced reliably.";
                    }
                    var all = new FaceEdges(face);
                    if (items.Remove(all) == false)
                    {
                        items.Add(all);
                    }
                }
                Store(items);
                return null;
            },
            Clear = () => set(new EdgeUnion([])),
            Selected = () => Resolved(get()).Select(e => new PickId(PickKind.Edge, SceneIndex(e.Body.Id), e.Index)),
        };
    }

    private Selector FaceSelector(string label, Func<FaceQuery> get, Action<FaceQuery> set)
    {
        List<FaceQuery> Current() => Items<FaceQuery, FaceUnion>(get(), u => u.Items);
        IEnumerable<FaceRef> Resolved(FaceQuery q)
        {
            try
            {
                return State is { } s ? q.Resolve(s).ToList() : [];
            }
            catch (ModelException)
            {
                return [];
            }
        }
        return new Selector
        {
            Label = label,
            Describe = () => Counted("face", Current().Count, () => Resolved(get()).Count()),
            Toggle = (pick, _) =>
            {
                if (State is not { } state || BodyAt(pick) is not { } body || pick.Kind != PickKind.Face)
                {
                    return null;
                }
                var items = Current();
                if (items.RemoveAll(q => Resolved(q).Any(f => f.Body.Id == body.Id && f.Index == pick.Index)) == 0)
                {
                    if (PickQueries.Face(state, body.Id, pick.Index) is not { } query)
                    {
                        return "That face can't be referenced reliably.";
                    }
                    items.Add(query);
                }
                set(PickQueries.Faces(items) ?? new FaceUnion([]));
                return null;
            },
            Clear = () => set(new FaceUnion([])),
            Selected = () => Resolved(get()).Select(f => new PickId(PickKind.Face, SceneIndex(f.Body.Id), f.Index)),
        };
    }

    private Selector BodySelector(string label, List<string> bodies, int max = int.MaxValue) => new()
    {
        Label = label,
        Describe = () => bodies.Count switch
        {
            0 => $"Select {(max == 1 ? "a body" : "bodies")}",
            1 => _session.Bodies.FirstOrDefault(b => b.Body.Id == bodies[0])?.Body.Name ?? $"⚠ Missing ({bodies[0]})",
            _ => $"{bodies.Count} bodies",
        },
        Toggle = (pick, _) =>
        {
            if (BodyAt(pick) is not { } body)
            {
                return null;
            }
            if (!bodies.Remove(body.Id))
            {
                if (bodies.Count >= max)
                {
                    bodies.Clear();
                }
                bodies.Add(body.Id);
            }
            return null;
        },
        Clear = bodies.Clear,
        Selected = () => bodies.Select(SceneIndex).Where(i => i >= 0).Select(i => new PickId(PickKind.Body, i, 0)),
    };

    /// <summary>Which bodies a join, cut or intersect applies to: those it touches, or the ones picked here.</summary>
    private void ParticipantsRow(IBodyOperation f)
    {
        var picked = BodySelector("Bodies", f.Participants);
        SelectorRow(new Selector
        {
            Label = picked.Label,
            Describe = () => f.Participants.Count > 0 ? picked.Describe()
                : f.ExcludedBodies is { Count: > 0 } excluded ? $"All but {(excluded.Count == 1 ? BodyName(excluded[0]) : $"{excluded.Count} hidden")}"
                : "All it touches",
            Toggle = picked.Toggle,
            Clear = () =>
            {
                f.Participants.Clear();
                ExcludeHidden();
            },
            Selected = picked.Selected,
            IgnoresPreselection = true,
        }, () => f.Operation != FeatureOperation.NewBody);
        ToolTip.SetTip(_selectors[^1].Button, "The bodies this joins, cuts or intersects: those it touches, without the ones hidden when it was made. "
            + "Click, then click bodies to choose them yourself; ✕ goes back to the visible ones it touches.");
    }

    private string BodyName(string id) =>
        _session.Document.Root.BodyNames?.GetValueOrDefault(id) ?? _session.Bodies.FirstOrDefault(b => b.Body.Id == id)?.Body.Name ?? "1 hidden";

    private Selector ProfileSelector(Func<ProfileRef> get, Action<ProfileRef> set) => new()
    {
        Label = "Profile",
        Regions = true,
        Describe = () =>
        {
            var profile = get();
            if (profile.SketchId.Length == 0)
            {
                return "Select profiles";
            }
            var name = _session.FeatureName(profile.SketchId);
            return profile.Points.Count == 0 ? $"{name}: all profiles" : $"{name}: {profile.Points.Count} profile{(profile.Points.Count == 1 ? "" : "s")}";
        },
        Toggle = (pick, at) =>
        {
            var index = pick.Body - _session.Bodies.Count;
            if (index < 0 || index >= _regions.Count)
            {
                return "Click a sketch profile (shown in blue).";
            }
            var region = _regions[index];
            var plane = region.Sketch.Plane;
            var (origin, direction) = _viewport.RayAt(at);
            var (o, d) = (new Vec3(origin.X, origin.Y, origin.Z), new Vec3(direction.X, direction.Y, direction.Z));
            var denominator = Vec3.Dot(d, plane.Normal);
            if (Math.Abs(denominator) < 1e-9)
            {
                return null;
            }
            var hit = o + d * (Vec3.Dot(plane.Origin - o, plane.Normal) / denominator);
            var local = (Math.Round(Vec3.Dot(hit - plane.Origin, plane.XDirection), 3), Math.Round(Vec3.Dot(hit - plane.Origin, plane.YDirection), 3));
            var profile = get();
            var values = Values;
            if (region.SketchId != profile.SketchId)
            {
                set(new ProfileRef { SketchId = region.SketchId, Points = [local] });
                return null;
            }
            if (profile.Points.Count == 0)
            {
                // "All profiles": spell them out, so the click can take one away.
                profile = profile with
                {
                    Points = [.. _regions.Where(r => r.SketchId == region.SketchId).Select(r => InteriorPoint(r)).OfType<(double, double)>().Select(p => (Expr2)p)],
                };
            }
            var inside = profile.Points.Where(p => region.Region.Face.Contains(plane.ToWorld(new Vec2(values.Evaluate(p.X, ValueKind.Length), values.Evaluate(p.Y, ValueKind.Length))))).ToList();
            var points = profile.Points.ToList();
            if (inside.Count > 0)
            {
                points.RemoveAll(inside.Contains);
            }
            else
            {
                points.Add(local);
            }
            set(points.Count == 0 ? new ProfileRef { SketchId = "" } : profile with { Points = points });
            return null;
        },
        Clear = () => set(new ProfileRef { SketchId = "" }),
    };

    private readonly Func<string, bool> _sketchShown;

    /// <summary>Profiles shown for picking: those of the feature's own sketch, of unused sketches and of shown ones.</summary>
    private void UpdateRegions()
    {
        _regions.Clear();
        _extra = [];
        _gizmos = [];
        AddRegions();
        if (_active?.Gizmos is { } gizmos)
        {
            _gizmoStart = _session.Bodies.Count + _extra.Count;
            _gizmos = gizmos();
            _extra.AddRange(_gizmos.Select(g => g.Body));
        }
        // Hole spots placed by clicking, shown as small crosses while the hole itself is rolled back.
        if (_feature is HoleFeature { SketchId.Length: > 0 } hole && _active?.Label == "Position" && State is { } st
            && st.Sketches.TryGetValue(hole.SketchId, out var points))
        {
            var r = (float)Math.Max(1.5, Values is var v ? SafeLength(v, hole.Diameter) / 2 : 1.5);
            foreach (var point in points.Curves.Values.OfType<PointCurve>())
            {
                var c = points.Plane.ToWorld(point.Position) + points.Plane.Normal * 0.05;
                var (x, y) = (points.Plane.XDirection * r, points.Plane.YDirection * r);
                System.Numerics.Vector3 N(Vec3 q) => new((float)q.X, (float)q.Y, (float)q.Z);
                _extra.Add(new SceneBody(BodyGeometry.Line(N(c - x), N(c + x)), AppTheme.Rgb(AppTheme.Construction), Pickable: false));
                _extra.Add(new SceneBody(BodyGeometry.Line(N(c - y), N(c + y)), AppTheme.Rgb(AppTheme.Construction), Pickable: false));
            }
        }
    }

    private static double SafeLength(ParameterValues values, Expr expr)
    {
        try
        {
            return values.Evaluate(expr, ValueKind.Length);
        }
        catch (ExpressionException)
        {
            return 3;
        }
    }

    private void AddRegions()
    {
        if (_active is not { Regions: true } || State is not { } state)
        {
            return;
        }
        var own = _feature switch
        {
            ExtrudeFeature e => e.Profile,
            RevolveFeature r => r.Profile,
            _ => null,
        };
        var used = UsedSketches(_session.Document, _feature.Id);
        var values = Values;
        IReadOnlyList<SketchRegion> selected = [];
        if (own is not null)
        {
            try
            {
                selected = own.Resolve(state, values).Regions;
            }
            catch (Exception e) when (e is ModelException or ExpressionException)
            {
            }
        }
        var offered = OfferedSketches(
            [.. state.Sketches.Where(s => s.Value.Regions.Count > 0).Select(s => s.Key)], own?.SketchId, used, _sketchShown);
        foreach (var (id, sketch) in state.Sketches)
        {
            if (!offered.Contains(id))
            {
                continue;
            }
            foreach (var region in sketch.Regions)
            {
                _regions.Add(new RegionPick(id, sketch, region));
                var color = selected.Contains(region) ? AppTheme.Rgb(AppTheme.Selection) : AppTheme.Rgb(ThemeKeys.TextMuted);
                _extra.Add(new SceneBody(Lifted(region.Face, sketch.Plane.Normal, state), color));
            }
        }
    }

    /// <summary>A point inside a region (sketch coordinates): the centre of its largest triangle.</summary>
    private static (double, double)? InteriorPoint(RegionPick region)
    {
        var geometry = DesignSession.GeometryFor(region.Region.Face);
        var (p, i) = (geometry.Positions, geometry.Indices);
        var best = (Area: -1.0, Point: default(Vec3));
        for (var t = 0; t + 2 < i.Length; t += 3)
        {
            Vec3 V(uint k) => new(p[3 * k], p[3 * k + 1], p[3 * k + 2]);
            var (a, b, c) = (V(i[t]), V(i[t + 1]), V(i[t + 2]));
            var area = Vec3.Cross(b - a, c - a).Length;
            if (area > best.Area)
            {
                best = (area, (a + b + c) * (1.0 / 3));
            }
        }
        if (best.Area < 0)
        {
            return null;
        }
        var local = region.Sketch.Plane.ToLocal(best.Point);
        return (Math.Round(local.X, 3), Math.Round(local.Y, 3));
    }

    /// <summary>
    /// The sketches (of <paramref name="withProfiles"/>) whose profiles a dialog offers: the feature's own, unused
    /// ones, and used ones shown in the browser, since one sketch can feed several features. With none of
    /// those, all of them, so picking never dead-ends.
    /// </summary>
    public static HashSet<string> OfferedSketches(IReadOnlyList<string> withProfiles, string? own, IReadOnlySet<string> used, Func<string, bool> shown)
    {
        var offered = withProfiles.Where(id => id == own || !used.Contains(id) || shown(id)).ToHashSet(StringComparer.Ordinal);
        return offered.Count > 0 ? offered : withProfiles.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Sketches referenced by any feature other than <paramref name="exceptId"/>.</summary>
    public static HashSet<string> UsedSketches(Document document, string? exceptId)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var feature in document.Root.Features)
        {
            if (feature.Id != exceptId)
            {
                used.UnionWith(document.Root.References(feature));
            }
        }
        return used;
    }

    /// <summary>A region drawn just above its plane, so it shows over a face it lies on.</summary>
    private static BodyGeometry Lifted(Shape face, Vec3 normal, ModelState state) =>
        RegionGeometry.GetValue(face, f =>
        {
            var size = state.Bounds?.Size.Length ?? 100;
            using var lifted = f.Transformed(Transform3.Translation(normal * Math.Max(size * 2e-4, 0.005)));
            return DesignSession.GeometryFor(lifted);
        });

    private void UpdateHighlights() =>
        _highlighted = _active is null ? [] : [.. _active.Selected().Where(p => p.Body >= 0)];

    // ---------------------------------------------------------------- viewport input

    public void PointerMoved(Point position, KeyModifiers modifiers)
    {
        if (_dragging >= 0 && _dragging < _handles.Handles.Count)
        {
            var handle = _handles.Handles[_dragging];
            var (origin, direction) = _viewport.RayAt(position);
            var (o, r) = (new Vec3(origin.X, origin.Y, origin.Z), new Vec3(direction.X, direction.Y, direction.Z));
            // Closest point on the handle's line to the pointer ray.
            var d = handle.Direction;
            var w = handle.Base - o;
            var (b, c, dd, e) = (Vec3.Dot(d, r), Vec3.Dot(r, r), Vec3.Dot(d, w), Vec3.Dot(r, w));
            var denominator = c - b * b;
            if (Math.Abs(denominator) > 1e-9)
            {
                var t = (b * e - c * dd) / denominator;
                var step = modifiers.HasFlag(KeyModifiers.Shift) ? 0.01 : 0.5;
                var value = Math.Max(handle.Min, Math.Round(t / step) * step);
                if (Math.Abs(value - handle.Value) > 1e-9)
                {
                    handle.Set(value);
                    _handles.Handles = [.. _handles.Handles.Select((h, i) => i == _dragging ? h with { Value = value } : h)];
                    _handles.InvalidateVisual();
                    Changed();
                }
            }
            return;
        }
        var hot = HandleAt(position);
        if (hot != _handles.Hot)
        {
            _handles.Hot = hot;
            _handles.InvalidateVisual();
        }
        _viewport.HoverAt(_active is not null && hot < 0 ? position : null);
    }

    private int HandleAt(Point position)
    {
        for (var i = 0; i < _handles.Handles.Count; i++)
        {
            if (_handles.Screen(_handles.Handles[i]) is { } s && Point.Distance(s.Tip, position) < 10)
            {
                return i;
            }
        }
        return -1;
    }

    public void PointerPressed(Point position, KeyModifiers modifiers, int clickCount)
    {
        if (HandleAt(position) is >= 0 and var handle)
        {
            _dragging = handle;
            return;
        }
        var selector = _active ?? _selectors.FirstOrDefault(s => s.Toggle is not null);
        if (selector?.Toggle is not { } toggle)
        {
            return;
        }
        if (_active is null)
        {
            // The first click only starts picking: the input geometry appears after the roll-back.
            Activate(selector);
            return;
        }
        _viewport.PickAt(position, pick =>
        {
            if (_closedAlready || _active != selector || pick is not { } p)
            {
                return;
            }
            if (p.Body >= _gizmoStart && p.Body < _gizmoStart + _gizmos.Count && _gizmos.Count > 0)
            {
                if (selector.GizmoPicked is { } picked)
                {
                    picked(_gizmos[p.Body - _gizmoStart]);
                    Changed();
                }
                return;
            }
            var message = toggle(p, position);
            _hint.Text = message ?? _hint.Text;
            Changed();
        });
    }

    public void PointerReleased(Point position, KeyModifiers modifiers) => _dragging = -1;

    public bool KeyDown(Key key, KeyModifiers modifiers)
    {
        switch (key)
        {
            case Key.Escape when _active is not null:
                Activate(null);
                return true;
            case Key.Escape:
                Cancel();
                return true;
            case Key.Enter when _active is not null:
                Activate(null);
                return true;
            case Key.Enter:
                Ok();
                return true;
            default:
                return false;
        }
    }

    // ---------------------------------------------------------------- handles

    private void UpdateHandles()
    {
        var handles = new List<DragHandle>();
        if (_active is null && State is { } state)
        {
            try
            {
                AddHandles(state, Values, handles);
            }
            catch (Exception e) when (e is ModelException or ExpressionException or KernelException or KeyNotFoundException)
            {
            }
        }
        _handles.Handles = handles;
        _handles.Hot = -1;
        _handles.InvalidateVisual();
    }

    private static string Mm(double value) => $"{Ui.Mm(value)} mm";

    private void AddHandles(ModelState state, ParameterValues values, List<DragHandle> handles)
    {
        switch (_feature)
        {
            case ExtrudeFeature { Extent: ExtentKind.Distance } extrude:
                var (sketch, regions) = extrude.Profile.Resolve(state, values);
                var center = regions.Select(r => r.Face.Bounds.Center).Aggregate((a, b) => a + b) * (1.0 / regions.Count);
                var direction = sketch.Plane.Normal * (extrude.Flip ? -1 : 1);
                handles.Add(new DragHandle(center, direction, values.Evaluate(extrude.Distance, ValueKind.Length), double.MinValue,
                    v => extrude.Distance = Mm(v)));
                break;
            case OffsetPlaneFeature plane:
                var basePlane = plane.Base.Resolve(state);
                handles.Add(new DragHandle(basePlane.Origin, basePlane.Normal, values.Evaluate(plane.Offset, ValueKind.Length), double.MinValue,
                    v => plane.Offset = Mm(v)));
                break;
            case HoleFeature { Extent: ExtentKind.Distance } hole when state.Sketches.TryGetValue(hole.SketchId, out var points):
                var point = points.Curves.FirstOrDefault(c => c.Value is PointCurve && (hole.Points.Count == 0 || hole.Points.Contains(c.Key)));
                if (point.Value is PointCurve p)
                {
                    handles.Add(new DragHandle(points.Plane.ToWorld(p.Position), points.Plane.Normal * (hole.Flip ? 1 : -1),
                        values.Evaluate(hole.Depth, ValueKind.Length), 0.1, v => hole.Depth = Mm(v)));
                }
                break;
            case PatternFeature { Kind: PatternKind.Linear } pattern when pattern.Bodies.Count > 0:
                var body = state.GetBody(pattern.Bodies[0]);
                var (_, axis) = pattern.Axis.Resolve(state);
                handles.Add(new DragHandle(body.Shape.Bounds.Center, axis.Normalized() * (pattern.Flip ? -1 : 1),
                    values.Evaluate(pattern.Spacing, ValueKind.Length), double.MinValue, v => pattern.Spacing = Mm(v)));
                break;
        }
    }

    // ---------------------------------------------------------------- scripts

    /// <summary>Opens the code editor (one per dialog).</summary>
    public void OpenEditor()
    {
        if (_feature is not ScriptFeature script)
        {
            return;
        }
        if (_editor is not null)
        {
            _editor.Activate();
            return;
        }
        ScriptServices.Warm();
        _editor = new ScriptEditorWindow(script.Name, script.Code, code =>
        {
            if (_closedAlready)
            {
                return;
            }
            // Code written here is the user's own: trust it.
            ScriptRuntime.Trust(code);
            script.Code = code;
            Changed();
        });
        _editor.Closed += (_, _) => _editor = null;
        if (TopLevel.GetTopLevel(Panel) is Window owner)
        {
            _editor.Show(owner);
        }
        else
        {
            _editor.Show();
        }
    }

    /// <summary>A row per input the code declares; rebuilt when the declarations change.</summary>
    private void ScriptInputRows(ScriptFeature script)
    {
        var panel = new StackPanel { Spacing = 4 };
        var shown = "";
        var header = new TextBlock { Text = "Inputs (blank = default)", FontSize = 11, Foreground = Ui.HeaderBrush };
        _all.Add(new Row(header, () => script.DeclaredInputs().Count > 0, () => { }));
        _rows.Children.Add(header);
        _all.Add(new Row(panel, null, () =>
        {
            var declared = script.DeclaredInputs();
            var key = string.Join("|", declared);
            if (key == shown)
            {
                return;
            }
            shown = key;
            panel.Children.Clear();
            foreach (var input in declared)
            {
                var unit = input.Kind switch { ValueKind.Length => " mm", ValueKind.Angle => "°", _ => "" };
                var box = new TextBox
                {
                    FontSize = 12,
                    Text = script.Inputs.TryGetValue(input.Name, out var value) ? value.Text : "",
                    PlaceholderText = $"{Ui.Mm(input.Default)}{unit}",
                };
                void Commit()
                {
                    var text = box.Text?.Trim() ?? "";
                    var current = script.Inputs.TryGetValue(input.Name, out var v) ? v.Text : "";
                    if (text == current)
                    {
                        return;
                    }
                    if (text.Length == 0)
                    {
                        script.Inputs.Remove(input.Name);
                    }
                    else
                    {
                        try
                        {
                            _ = new Expr(text).Parsed;
                        }
                        catch (ExpressionException)
                        {
                            box.BorderBrush = Ui.ErrorBrush;
                            return;
                        }
                        script.Inputs[input.Name] = text;
                    }
                    box.BorderBrush = null;
                    Changed();
                }
                var suggestions = new ReferenceSuggestions(box, () => ReferenceSuggestions.Parameters(_session.Document));
                box.LostFocus += (_, _) => Commit();
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter)
                    {
                        Commit();
                    }
                };
                panel.Children.Add(Labelled(input.Name, suggestions.View));
            }
        }));
        _rows.Children.Add(panel);
    }

    // ---------------------------------------------------------------- per-feature fields

    private Selector PlanePicker(Func<PlaneRef> get, Action<PlaneRef> set, bool startActive = false) => new()
    {
        Label = "Plane",
        StartActive = startActive,
        Describe = () => Gizmos.Describe(get(), _session.Document),
        Gizmos = () => Gizmos.Planes(_session.Document, State, Math.Max(Index, 0)),
        GizmoPicked = g =>
        {
            set(g.Plane!);
            Activate(null);
        },
        Selected = () => _gizmos.FindIndex(g => g.Plane == get()) is >= 0 and var i ? [new PickId(PickKind.Face, _gizmoStart + i, 0)] : [],
        Toggle = (pick, _) =>
        {
            if (State is not { } state || BodyAt(pick) is not { } body || pick.Kind != PickKind.Face)
            {
                return null;
            }
            if (body.Faces[pick.Index].Type != SurfaceType.Plane)
            {
                return "Pick a planar face.";
            }
            if (PickQueries.Face(state, body.Id, pick.Index) is not { } face)
            {
                return "That face can't be referenced reliably.";
            }
            set(new FacePlane(face));
            Activate(null);
            return null;
        },
    };

    private Selector AxisPicker(string label, Func<AxisRef> get, Action<AxisRef> set, Func<IEnumerable<string>> sketches) => new()
    {
        Label = label,
        Describe = () => Gizmos.Describe(get(), _session.Document),
        Gizmos = () => Gizmos.Axes(_session.Document, State, sketches()),
        GizmoPicked = g =>
        {
            set(g.Axis!);
            Activate(null);
        },
        Selected = () => _gizmos.FindIndex(g => g.Axis == get()) is >= 0 and var i ? [new PickId(PickKind.Edge, _gizmoStart + i, 0)] : [],
        Toggle = (pick, _) =>
        {
            if (State is not { } state || BodyAt(pick) is not { } body || pick.Kind != PickKind.Edge)
            {
                return pick.Kind == PickKind.Face ? "Click an axis, a sketch line or a straight edge." : null;
            }
            if (body.Edges[pick.Index].Type != CurveType.Line)
            {
                return "Pick a straight edge.";
            }
            if (PickQueries.Edge(state, body.Id, pick.Index) is not { } edge)
            {
                return "That edge can't be referenced reliably.";
            }
            set(new EdgeAxis(edge));
            Activate(null);
            return null;
        },
    };

    /// <summary>Sketches whose lines can serve as axes: the given one plus those no feature uses yet.</summary>
    private IEnumerable<string> AxisSketches(string? own)
    {
        var used = UsedSketches(_session.Document, _feature.Id);
        var ids = _session.Document.Root.Features.Take(Math.Max(Index, 0)).OfType<SketchFeature>().Where(s => !used.Contains(s.Id)).Select(s => s.Id);
        return own is { Length: > 0 } ? ids.Prepend(own) : ids;
    }

    /// <summary>Hole positions: clicking a planar face puts a point there (in a sketch on that face made for this hole).</summary>
    private Selector HolePositions(HoleFeature hole) => new()
    {
        Label = "Position",
        StartActive = true,
        Describe = () =>
        {
            if (hole.SketchId.Length == 0 || State?.Sketches.GetValueOrDefault(hole.SketchId) is not { } sketch)
            {
                return hole.SketchId.Length == 0 ? "Select a face (click to place holes)" : _session.FeatureName(hole.SketchId);
            }
            var count = sketch.Curves.Values.Count(c => c is PointCurve);
            return $"{_session.FeatureName(hole.SketchId)}: {count} point{(count == 1 ? "" : "s")}";
        },
        Toggle = (pick, at) =>
        {
            if (State is not { } state || BodyAt(pick) is not { } body || pick.Kind != PickKind.Face)
            {
                return "Click a planar face.";
            }
            if (body.Faces[pick.Index].Type != SurfaceType.Plane)
            {
                return "Holes go on planar faces.";
            }
            if (PickQueries.Face(state, body.Id, pick.Index) is not { } face)
            {
                return "That face can't be referenced reliably.";
            }
            var facePlane = new FacePlane(face);
            var plane = facePlane.Resolve(state);
            var (origin, direction) = _viewport.RayAt(at);
            var (o, d) = (new Vec3(origin.X, origin.Y, origin.Z), new Vec3(direction.X, direction.Y, direction.Z));
            var denominator = Vec3.Dot(d, plane.Normal);
            if (Math.Abs(denominator) < 1e-9)
            {
                return null;
            }
            var local = plane.ToLocal(o + d * (Vec3.Dot(plane.Origin - o, plane.Normal) / denominator));
            var root = _session.Document.Root;
            // Points go into this hole's own sketch (made here, or an existing points-only sketch on the same face).
            var own = _holeSketch is { } made && root.Find(made.Id) == made ? made
                : root.Find(hole.SketchId) is SketchFeature { Entities: var es } current && es.All(e => e is SketchPoint) ? current : null;
            if (own is { } existing && SameFace(existing.Plane, facePlane, state))
            {
                // Clicking an existing spot removes it.
                var near = existing.Entities.OfType<SketchPoint>().FirstOrDefault(e =>
                    state.Sketches.TryGetValue(existing.Id, out var built) && built.Curves.GetValueOrDefault(e.Id) is PointCurve pc
                    && _viewport.ToScreen(N(plane.ToWorld(pc.Position))) is { } screen && Math.Abs(screen.X - at.X) + Math.Abs(screen.Y - at.Y) < 10);
                if (near is not null)
                {
                    existing.Entities.Remove(near);
                    hole.Points.Clear();
                    if (existing.Entities.Count == 0 && existing == _holeSketch)
                    {
                        RemoveFeature(existing);
                        _holeSketch = null;
                        hole.SketchId = "";
                    }
                    return null;
                }
                existing.Entities.Add(new SketchPoint { Id = existing.NewEntityId(), Position = (Math.Round(local.X, 3), Math.Round(local.Y, 3)) });
                hole.Points.Clear();
                return null;
            }
            // A new face: a fresh sketch for this hole, just before it in the timeline.
            if (_holeSketch is { } old && root.Find(old.Id) == old)
            {
                RemoveFeature(old);
            }
            var sketchFeature = new SketchFeature { Plane = facePlane };
            sketchFeature.Entities.Add(new SketchPoint { Id = sketchFeature.NewEntityId(), Position = (Math.Round(local.X, 3), Math.Round(local.Y, 3)) });
            var holeIndex = Index;
            root.Add(sketchFeature);
            if (root.Features.IndexOf(sketchFeature) != holeIndex)
            {
                root.Features.Remove(sketchFeature);
                root.Features.Insert(holeIndex, sketchFeature);
            }
            if (_baseMarker is { } bm && bm > holeIndex)
            {
                _baseMarker = bm + 1;
            }
            _holeSketch = sketchFeature;
            hole.SketchId = sketchFeature.Id;
            hole.Points.Clear();
            return null;
        },
    };

    /// <summary>Whether two plane references name the same face (their queries may be spelled differently).</summary>
    private static bool SameFace(PlaneRef a, PlaneRef b, ModelState state)
    {
        if (a == b)
        {
            return true;
        }
        if (a is not FacePlane fa || b is not FacePlane fb)
        {
            return false;
        }
        try
        {
            return fa.Face.Resolve(state).ToList() is [var x] && fb.Face.Resolve(state).ToList() is [var y] && x.Body.Id == y.Body.Id && x.Index == y.Index;
        }
        catch (ModelException)
        {
            return false;
        }
    }

    private static System.Numerics.Vector3 N(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    private void RemoveFeature(Feature feature)
    {
        var root = _session.Document.Root;
        var index = root.Features.IndexOf(feature);
        root.Features.RemoveAt(index);
        if (root.Marker is { } m && m > index)
        {
            root.Marker = m - 1;
        }
        if (_baseMarker is { } bm && bm > index)
        {
            _baseMarker = bm - 1;
        }
    }

    private IReadOnlyList<(string, string)> SketchChoices(Func<SketchFeature, bool> filter) =>
    [
        .. _session.Document.Root.Features.Take(Math.Max(Index, 0)).OfType<SketchFeature>().Where(filter).Select(s => (s.Name, s.Id)),
    ];

    private static readonly FeatureOperation[] SolidOperations = [FeatureOperation.NewBody, FeatureOperation.Join, FeatureOperation.Cut, FeatureOperation.Intersect];
    private static readonly FeatureOperation[] CombineOperations = [FeatureOperation.Join, FeatureOperation.Cut, FeatureOperation.Intersect];

    private void BuildRows()
    {
        switch (_feature)
        {
            case ExtrudeFeature f:
                SelectorRow(ProfileSelector(() => f.Profile, p => f.Profile = p));
                EnumRow("Operation", () => f.Operation, v => f.Operation = v, options: SolidOperations);
                ParticipantsRow(f);
                EnumRow("Extent", () => f.Extent, v => f.Extent = v);
                ExprRow("Distance", () => f.Distance, v => f.Distance = v, () => f.Extent == ExtentKind.Distance);
                ExprRow("Start offset", () => f.StartOffset, v => f.StartOffset = v);
                BoolRow("Symmetric", () => f.Symmetric, v => f.Symmetric = v);
                BoolRow("Flip", () => f.Flip, v => f.Flip = v);
                break;
            case RevolveFeature f:
                SelectorRow(ProfileSelector(() => f.Profile, p => f.Profile = p));
                SelectorRow(AxisPicker("Axis", () => f.Axis, v => f.Axis = v, () => AxisSketches(f.Profile.SketchId)));
                EnumRow("Operation", () => f.Operation, v => f.Operation = v, options: SolidOperations);
                ParticipantsRow(f);
                ExprRow("Angle", () => f.Angle, v => f.Angle = v);
                BoolRow("Symmetric", () => f.Symmetric, v => f.Symmetric = v);
                BoolRow("Flip", () => f.Flip, v => f.Flip = v);
                break;
            case FilletFeature f:
                SelectorRow(EdgeSelector("Edges", () => f.Edges, v => f.Edges = v));
                ExprRow("Radius", () => f.Radius, v => f.Radius = v);
                break;
            case ChamferFeature f:
                SelectorRow(EdgeSelector("Edges", () => f.Edges, v => f.Edges = v));
                ExprRow("Distance", () => f.Distance, v => f.Distance = v);
                break;
            case ShellFeature f:
                SelectorRow(FaceSelector("Open faces", () => f.OpenFaces, v => f.OpenFaces = v));
                ExprRow("Thickness", () => f.Thickness, v => f.Thickness = v);
                break;
            case CombineFeature f:
                SelectorRow(new Selector
                {
                    Label = "Target body",
                    Describe = () => _session.Bodies.FirstOrDefault(b => b.Body.Id == f.Target)?.Body.Name ?? "Select a body",
                    Toggle = (pick, _) =>
                    {
                        if (BodyAt(pick) is { } body)
                        {
                            f.Target = body.Id;
                            f.Tools.Remove(body.Id);
                        }
                        return null;
                    },
                    Selected = () => SceneIndex(f.Target) is >= 0 and var i ? [new PickId(PickKind.Body, i, 0)] : [],
                });
                SelectorRow(BodySelector("Tool bodies", f.Tools));
                EnumRow("Operation", () => f.Operation, v => f.Operation = v, options: CombineOperations);
                BoolRow("Keep tools", () => f.KeepTools, v => f.KeepTools = v);
                break;
            case OffsetPlaneFeature f:
                SelectorRow(PlanePicker(() => f.Base, v => f.Base = v, startActive: true));
                ExprRow("Offset", () => f.Offset, v => f.Offset = v);
                break;
            case HoleFeature f:
                SelectorRow(HolePositions(f));
                ChoiceRow("Or points of", () => SketchChoices(s => s.Entities.OfType<SketchPoint>().Any()), () => f.SketchId, v =>
                {
                    f.SketchId = v;
                    f.Points.Clear();
                });
                ParticipantsRow(f);
                var presets = new ComboBox
                {
                    ItemsSource = HolePresets.All.Select(p => p.Name).ToList(),
                    PlaceholderText = "Apply a preset…",
                    FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                };
                presets.SelectionChanged += (_, _) =>
                {
                    if (!_refreshing && presets.SelectedIndex >= 0)
                    {
                        HolePresets.Apply(f, HolePresets.All[presets.SelectedIndex]);
                        Changed();
                    }
                };
                Add("Preset", presets, null, () => { });
                EnumRow("Type", () => f.Kind, v => f.Kind = v);
                ExprRow("Diameter", () => f.Diameter, v => f.Diameter = v);
                EnumRow("Extent", () => f.Extent, v => f.Extent = v);
                ExprRow("Depth", () => f.Depth, v => f.Depth = v, () => f.Extent == ExtentKind.Distance);
                ExprRow("Bore diameter", () => f.CounterboreDiameter, v => f.CounterboreDiameter = v, () => f.Kind == HoleKind.Counterbore);
                ExprRow("Bore depth", () => f.CounterboreDepth, v => f.CounterboreDepth = v, () => f.Kind == HoleKind.Counterbore);
                ExprRow("Sink diameter", () => f.CountersinkDiameter, v => f.CountersinkDiameter = v, () => f.Kind == HoleKind.Countersink);
                ExprRow("Sink angle", () => f.CountersinkAngle, v => f.CountersinkAngle = v, () => f.Kind == HoleKind.Countersink);
                BoolRow("Flip", () => f.Flip, v => f.Flip = v);
                break;
            case PatternFeature f:
                SelectorRow(BodySelector("Bodies", f.Bodies));
                EnumRow("Type", () => f.Kind, v => f.Kind = v);
                SelectorRow(AxisPicker("Direction", () => f.Axis, v => f.Axis = v, () => AxisSketches(null)), () => f.Kind == PatternKind.Linear);
                SelectorRow(AxisPicker("Axis", () => f.Axis, v => f.Axis = v, () => AxisSketches(null)), () => f.Kind == PatternKind.Circular);
                ExprRow("Count", () => f.Count, v => f.Count = v);
                ExprRow("Spacing", () => f.Spacing, v => f.Spacing = v, () => f.Kind == PatternKind.Linear);
                ExprRow("Angle", () => f.Angle, v => f.Angle = v, () => f.Kind == PatternKind.Circular);
                BoolRow("Flip", () => f.Flip, v => f.Flip = v);
                BoolRow("Join", () => f.Join, v => f.Join = v);
                break;
            case ImportFeature f:
                Add("Source", new TextBlock { Text = f.SourceFile ?? "(unknown)", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }, null, () => { });
                ExprRow("Move X", () => f.OffsetX, v => f.OffsetX = v);
                ExprRow("Move Y", () => f.OffsetY, v => f.OffsetY = v);
                ExprRow("Move Z", () => f.OffsetZ, v => f.OffsetZ = v);
                break;
            case ScriptFeature f:
                var edit = new Button { Content = "Edit code…", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
                edit.Click += (_, _) => OpenEditor();
                Add("Code", edit, null, () => { });
                EnumRow("Operation", () => f.Operation, v => f.Operation = v, options: SolidOperations);
                ParticipantsRow(f);
                ScriptInputRows(f);
                break;
            case MirrorFeature f:
                SelectorRow(BodySelector("Bodies", f.Bodies));
                SelectorRow(PlanePicker(() => f.Plane, v => f.Plane = v));
                BoolRow("Join", () => f.Join, v => f.Join = v);
                break;
        }
    }
}
