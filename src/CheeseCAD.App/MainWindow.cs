using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CheeseCAD.Kernel;
using CheeseCAD.Model;
using CheeseCAD.Model.Export;
using CheeseCAD.Rendering;

namespace CheeseCAD.App;

/// <summary>
/// Application shell: menu, model browser, viewport with view cube, parameters and
/// selection panels, timeline. A document given on the command line is opened and
/// reloaded whenever its file changes on disk (unless there are unsaved edits).
/// </summary>
public sealed class MainWindow : Window
{
    private static readonly Vector3[] Palette =
    [
        new(0.93f, 0.74f, 0.27f),
        new(0.62f, 0.70f, 0.78f),
        new(0.55f, 0.76f, 0.55f),
        new(0.85f, 0.55f, 0.45f),
        new(0.70f, 0.60f, 0.82f),
    ];

    private readonly Viewport _viewport = new();
    private readonly ViewCube _viewCube;
    private readonly BrowserPanel _browser = new();
    private readonly ParametersPanel _parameters = new();
    private readonly PropertiesPanel _properties = new();
    private readonly TimelineStrip _timeline = new();
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 3), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
    private readonly TextBlock _hoverInfo = new() { Margin = new Thickness(8, 3), VerticalAlignment = VerticalAlignment.Center, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right, Foreground = Brushes.Gray };
    private readonly HashSet<PickId> _selection = [];
    private readonly List<RelayCommand> _commands = [];
    private DesignSession _session;
    private FileSystemWatcher? _watcher;
    private string _glInfo = "";
    private string? _message;
    private bool _fitOnNextBuild = true;

    public MainWindow(string? path)
    {
        Width = 1400;
        Height = 860;
        _viewCube = new ViewCube(_viewport.Camera)
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 8, 0),
        };

        _session = new DesignSession(new Document(), null);
        Content = BuildLayout();
        WireEvents();

        if (path is not null)
        {
            Open(path);
        }
        else
        {
            Attach(_session);
            ShowMessage("Open a design with File ▸ Open (Ctrl+O), or run an example script and open its .cheese file.");
        }
    }

    // ---------------------------------------------------------------- layout

    private Control BuildLayout()
    {
        var right = new ScrollViewer
        {
            Content = new StackPanel { Children = { _parameters, new Separator { Margin = new Thickness(0, 8) }, _properties } },
            Background = Ui.PanelBackground,
        };
        var viewportArea = new Panel { Children = { _viewport, _viewCube } };

        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("240,4,*,4,330") };
        Grid.SetColumn(_browser, 0);
        var leftSplitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = Brushes.Black };
        Grid.SetColumn(leftSplitter, 1);
        Grid.SetColumn(viewportArea, 2);
        var rightSplitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = Brushes.Black };
        Grid.SetColumn(rightSplitter, 3);
        Grid.SetColumn(right, 4);
        middle.Children.AddRange([_browser, leftSplitter, viewportArea, rightSplitter, right]);

        var statusBar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { _status, _hoverInfo } };
        Grid.SetColumn(_hoverInfo, 1);

        var root = new DockPanel();
        var menu = BuildMenu();
        DockPanel.SetDock(menu, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        var timeline = new Border { Child = _timeline, BorderBrush = Brushes.Black, BorderThickness = new Thickness(0, 1, 0, 0), Height = 62 };
        DockPanel.SetDock(timeline, Dock.Bottom);
        root.Children.AddRange([menu, statusBar, timeline, middle]);
        return root;
    }

    private Menu BuildMenu()
    {
        MenuItem Item(string header, Action action, string? gesture = null, Func<bool>? enabled = null)
        {
            var command = new RelayCommand(action, enabled);
            _commands.Add(command);
            var item = new MenuItem { Header = header, Command = command };
            if (gesture is not null)
            {
                var keys = KeyGesture.Parse(gesture);
                item.InputGesture = keys;
                // Plain keys only act in the viewport, so typing in a text box isn't a shortcut.
                var target = keys.KeyModifiers == KeyModifiers.None ? _viewport.KeyBindings : KeyBindings;
                target.Add(new KeyBinding { Gesture = keys, Command = command });
            }
            return item;
        }

        MenuItem Toggle(string header, bool initial, Action<bool> changed)
        {
            var item = new MenuItem { Header = header, ToggleType = MenuItemToggleType.CheckBox, IsChecked = initial };
            item.Click += (_, _) => changed(item.IsChecked);
            return item;
        }

        MenuItem Filter(string header, PickFilter flag) => Toggle(header, true, on =>
        {
            _viewport.Filter = on ? _viewport.Filter | flag : _viewport.Filter & ~flag;
        });

        var file = new MenuItem
        {
            Header = "_File",
            Items =
            {
                Item("_New", NewDocument, "Ctrl+N"),
                Item("_Open…", () => _ = OpenDialog(), "Ctrl+O"),
                Item("_Save", () => _ = SaveAsync(false), "Ctrl+S"),
                Item("Save _As…", () => _ = SaveAsync(true), "Ctrl+Shift+S"),
                Item("_Reload from disk", () => Reload(), "Ctrl+R", () => _session.Path is not null),
                new Separator(),
                Item("_Export…", () => _ = ExportDialog(), "Ctrl+E", () => _session.Bodies.Count > 0),
                new Separator(),
                Item("_Quit", Close, "Ctrl+Q"),
            },
        };
        var edit = new MenuItem
        {
            Header = "_Edit",
            Items =
            {
                Item("_Undo", () => _session.Undo(), "Ctrl+Z", () => _session.Document.CanUndo),
                Item("_Redo", () => _session.Redo(), "Ctrl+Y", () => _session.Document.CanRedo),
                new Separator(),
                Item("Clear selection", ClearSelection, "Escape"),
            },
        };
        var view = new MenuItem
        {
            Header = "_View",
            Items =
            {
                Item("_Home", () => _viewport.ShowView(StandardView.Home), "H"),
                Item("_Fit all", () => _viewport.FitAll(), "F"),
                new Separator(),
                Item("Front", () => _viewport.ShowView(StandardView.Front), "D1"),
                Item("Back", () => _viewport.ShowView(StandardView.Back), "D2"),
                Item("Left", () => _viewport.ShowView(StandardView.Left), "D3"),
                Item("Right", () => _viewport.ShowView(StandardView.Right), "D4"),
                Item("Top", () => _viewport.ShowView(StandardView.Top), "D5"),
                Item("Bottom", () => _viewport.ShowView(StandardView.Bottom), "D6"),
                new Separator(),
                Toggle("_Orthographic", false, _viewport.SetOrthographic),
                Toggle("_Grid", true, on => _viewport.ShowGrid = on),
            },
        };
        var select = new MenuItem
        {
            Header = "_Select",
            Items = { Filter("Faces", PickFilter.Faces), Filter("Edges", PickFilter.Edges), Filter("Vertices", PickFilter.Vertices) },
        };
        return new Menu { Items = { file, edit, view, select } };
    }

    private void WireEvents()
    {
        _viewport.GlReady += gl => Dispatcher.UIThread.Post(() =>
        {
            _glInfo = gl;
            UpdateStatus();
        });
        _viewport.CameraChanged += _viewCube.InvalidateVisual;
        _viewCube.ViewRequested += _viewport.ShowView;
        _viewport.HoverChanged += hit => _hoverInfo.Text = hit is { } h ? HoverText(h) : "";
        _viewport.Clicked += OnClicked;
        _browser.VisibilityChanged += UpdateScene;
        _browser.BodyClicked += index =>
        {
            _selection.Clear();
            _selection.Add(new PickId(PickKind.Body, index, 0));
            SelectionChanged();
        };
        _parameters.Message += ShowMessage;
        _timeline.FeatureClicked += ShowFeature;
        _timeline.SuppressToggled += f => _session.Edit(f.Suppressed ? $"Unsuppress {f.Name}" : $"Suppress {f.Name}", d =>
        {
            if (d.Root.Find(f.Id) is { } feature)
            {
                feature.Suppressed = !feature.Suppressed;
            }
        });
        _timeline.DeleteRequested += f => _session.Edit($"Delete {f.Name}", d => d.Root.Features.RemoveAll(x => x.Id == f.Id));
    }

    // ---------------------------------------------------------------- documents

    private void Attach(DesignSession session)
    {
        _session = session;
        session.Rebuilt += OnRebuilt;
        session.StateChanged += UpdateTitle;
        _selection.Clear();
        _fitOnNextBuild = true;
        UpdateTitle();
        Watch();
        _ = session.RebuildAsync();
    }

    private void Open(string path)
    {
        try
        {
            Attach(DesignSession.Open(path));
            ShowMessage(null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ModelException or System.Text.Json.JsonException or InvalidDataException)
        {
            ShowMessage($"Could not open {path}: {e.Message}");
        }
    }

    private void NewDocument()
    {
        Attach(new DesignSession(new Document(), null));
    }

    private void Reload(bool quiet = false)
    {
        try
        {
            _session.Reload();
            if (!quiet)
            {
                ShowMessage("Reloaded from disk.");
            }
        }
        catch (Exception e) when (e is IOException or ModelException or System.Text.Json.JsonException or InvalidDataException)
        {
            ShowMessage($"Reload failed: {e.Message}");
        }
    }

    private static readonly FilePickerFileType CheeseFiles = new("CheeseCAD design") { Patterns = ["*.cheese", "*.json"] };

    private async Task OpenDialog()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open design",
            FileTypeFilter = [CheeseFiles],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            Open(path);
        }
    }

    private async Task SaveAsync(bool saveAs)
    {
        var path = _session.Path;
        if (saveAs || path is null)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save design",
                DefaultExtension = "cheese",
                FileTypeChoices = [CheeseFiles],
                SuggestedFileName = path is null ? "design.cheese" : Path.GetFileName(path),
            });
            path = file?.TryGetLocalPath();
            if (path is null)
            {
                return;
            }
        }
        try
        {
            _watcher?.Dispose();
            _session.Save(path);
            ShowMessage($"Saved {Path.GetFileName(path)}.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowMessage($"Save failed: {e.Message}");
        }
        Watch();
    }

    private async Task ExportDialog()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export",
            FileTypeChoices =
            [
                new("3MF (3D printing)") { Patterns = ["*.3mf"] },
                new("STEP") { Patterns = ["*.step", "*.stp"] },
                new("STL") { Patterns = ["*.stl"] },
            ],
            DefaultExtension = "3mf",
            SuggestedFileName = Path.GetFileNameWithoutExtension(_session.Path ?? "design") + ".3mf",
        });
        if (file?.TryGetLocalPath() is not { } path || _session.Result is not { } result)
        {
            return;
        }
        try
        {
            await Task.Run(() => Exporter.Export(result.State, path));
            ShowMessage($"Exported {Path.GetFileName(path)}.");
        }
        catch (Exception e) when (e is IOException or KernelException or ModelException or UnauthorizedAccessException)
        {
            ShowMessage($"Export failed: {e.Message}");
        }
    }

    private void Watch()
    {
        _watcher?.Dispose();
        _watcher = null;
        if (_session.Path is not { } path)
        {
            return;
        }
        _watcher = new FileSystemWatcher(Path.GetDirectoryName(path)!, Path.GetFileName(path))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };
        // Saves usually arrive as several events (or a rename over a temp file); debounce.
        IDisposable? debounce = null;
        void Changed(object? sender, FileSystemEventArgs e) => Dispatcher.UIThread.Post(() =>
        {
            debounce?.Dispose();
            debounce = DispatcherTimer.RunOnce(() =>
            {
                if (_session.Dirty)
                {
                    ShowMessage("The file changed on disk; you have unsaved edits. File ▸ Reload (Ctrl+R) to discard them.");
                }
                else
                {
                    Reload(quiet: true);
                    ShowMessage($"Reloaded {Path.GetFileName(path)} (changed on disk).");
                }
            }, TimeSpan.FromMilliseconds(200));
        });
        _watcher.Changed += Changed;
        _watcher.Created += Changed;
        _watcher.Renamed += (s, e) => Changed(s, e);
    }

    // ---------------------------------------------------------------- build results

    private bool _simulated;

    /// <summary>
    /// Developer aid for screenshots without input automation:
    /// CHEESECAD_CLICKS="x,y;x,y;..." clicks viewport points (all but the first with Ctrl)
    /// after the first build.
    /// </summary>
    private void SimulateClicks()
    {
        if (!_simulated && Environment.GetEnvironmentVariable("CHEESECAD_SPIN") is not null)
        {
            _viewport.StartSpinIfRequested();
        }
        if (_simulated || Environment.GetEnvironmentVariable("CHEESECAD_CLICKS") is not { } clicks)
        {
            return;
        }
        _simulated = true;
        var points = clicks.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray())
            .ToList();
        var delay = 1500;
        foreach (var (p, i) in points.Select((p, i) => (p, i)))
        {
            DispatcherTimer.RunOnce(() => _viewport.SimulateClick(new Point(p[0], p[1]), i == 0 ? KeyModifiers.None : KeyModifiers.Control),
                TimeSpan.FromMilliseconds(delay + 300 * i));
        }
    }

    private void OnRebuilt()
    {
        SimulateClicks();
        // Indices may now point at different topology; keep only whole-body selections that still exist.
        _selection.RemoveWhere(s => s.Kind != PickKind.Body || s.Body >= _session.Bodies.Count);
        UpdateScene();
        _viewport.SetHighlights(new Highlights(null, [.. _selection]));
        _browser.Update(_session);
        _parameters.Update(_session);
        _timeline.Update(_session);
        _properties.ShowSelection(_session, _selection);
        foreach (var command in _commands)
        {
            command.Refresh();
        }
        UpdateStatus();
    }

    private void UpdateScene()
    {
        var scene = _session.Bodies
            .Select((b, i) => new SceneBody(b.Geometry, Palette[i % Palette.Length], !_browser.Hidden.Contains(b.Body.Id)))
            .ToList();
        _viewport.SetScene(scene, _fitOnNextBuild && scene.Count > 0);
        if (scene.Count > 0)
        {
            _fitOnNextBuild = false;
        }
    }

    // ---------------------------------------------------------------- selection

    private void OnClicked(PickId? hit, KeyModifiers modifiers)
    {
        var additive = modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Shift);
        if (!additive)
        {
            _selection.Clear();
        }
        if (hit is { } h && !_selection.Remove(h))
        {
            _selection.Add(h);
        }
        SelectionChanged();
    }

    private void ClearSelection()
    {
        _selection.Clear();
        SelectionChanged();
    }

    private void SelectionChanged()
    {
        _viewport.SetHighlights(new Highlights(null, [.. _selection]));
        _properties.ShowSelection(_session, _selection);
        UpdateStatus();
    }

    private string HoverText(PickId hit)
    {
        if (hit.Body >= _session.Bodies.Count)
        {
            return "";
        }
        var body = _session.Bodies[hit.Body].Body;
        return hit.Kind switch
        {
            PickKind.Face when hit.Index < body.Faces.Count =>
                $"{body.Name} · {body.Faces[hit.Index].Type} face · {string.Join(", ", body.FaceNames[hit.Index].Order(StringComparer.Ordinal))}",
            PickKind.Edge when hit.Index < body.Edges.Count => $"{body.Name} · {body.Edges[hit.Index].Type} edge · {Ui.Mm(body.Edges[hit.Index].Length)} mm",
            PickKind.Vertex => $"{body.Name} · vertex",
            _ => body.Name,
        };
    }

    private void ShowFeature(Feature feature)
    {
        var status = _session.Result?.Features.FirstOrDefault(f => f.FeatureId == feature.Id);
        var json = System.Text.Json.JsonSerializer.Serialize(feature, Model.Serialization.DocumentJson.Options);
        _properties.ShowText($"{feature.DisplayType} {feature.Name} ({feature.Id})\n" +
            (status is null ? "" : $"{status.State}{(status.Message is null ? "" : ": " + status.Message)}\n") +
            "\n" + json);
    }

    // ---------------------------------------------------------------- status

    private void ShowMessage(string? message)
    {
        _message = message;
        UpdateStatus();
    }

    private void UpdateTitle()
    {
        var name = _session.Path is null ? "Untitled" : Path.GetFileName(_session.Path);
        Title = $"{(_session.Dirty ? "• " : "")}{name} — CheeseCAD";
    }

    private void UpdateStatus()
    {
        var parts = new List<string>();
        if (_message is not null)
        {
            parts.Add(_message);
        }
        if (_session.LastError is { } error)
        {
            parts.Add($"Build failed: {error}");
        }
        else if (_session.Result is { } result)
        {
            var errors = result.Errors.Count();
            parts.Add($"{_session.Bodies.Count} bodies · {_session.Bodies.Sum(b => b.Geometry.TriangleCount):N0} triangles · built in {_session.LastBuildTime.TotalMilliseconds:F0} ms" +
                (errors > 0 ? $" · {errors} failing feature(s)" : ""));
        }
        if (_selection.Count > 0)
        {
            parts.Add($"{_selection.Count} selected");
        }
        if (_glInfo.Length > 0)
        {
            parts.Add(_glInfo);
        }
        _status.Text = string.Join("  ·  ", parts);
    }

    protected override void OnClosed(EventArgs e)
    {
        _watcher?.Dispose();
        base.OnClosed(e);
    }
}
