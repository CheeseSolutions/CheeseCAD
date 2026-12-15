using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CheeseCAD.Kernel;
using CheeseCAD.Model;
using CheeseCAD.Model.Export;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Sketching;
using CheeseCAD.Rendering;
using CheeseSolutions.Avalonia;
using CheeseSolutions.Avalonia.Updates;

namespace CheeseCAD.App;

/// <summary>
/// Application shell: menu, model browser, viewport with view cube, parameters and
/// selection panels, timeline. A document given on the command line is opened and
/// reloaded whenever its file changes on disk (unless there are unsaved edits).
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "An Avalonia window releases what it owns in OnClosed, not through IDisposable.")]
public sealed class MainWindow : Window
{
    internal static Vector3[] Palette => AppTheme.BodyColors;

    private readonly Viewport _viewport = new();
    private readonly ViewCube _viewCube;
    private readonly BrowserPanel _browser = new();
    private readonly ParametersPanel _parameters = new();
    private readonly PropertiesPanel _properties = new();
    private readonly TimelineStrip _timeline = new();
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 3), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
    private readonly TextBlock _hoverInfo = new() { Margin = new Thickness(8, 3), VerticalAlignment = VerticalAlignment.Center, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right, Foreground = AppTheme.Brush(ThemeKeys.TextMuted) };
    private readonly HashSet<PickId> _selection = [];
    private readonly SketchOverlay _sketchOverlay;
    private readonly Canvas _inputLayer = new();
    // Right margin keeps the sketch toolbar clear of the view cube.
    private readonly Panel _toolbarHost = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 130, 0) };
    private SketchMode? _sketchMode;
    private readonly HandleOverlay _handles;
    // Fills the view (tool cards align themselves top-left; measure draws over the whole view).
    private readonly Panel _panelHost = new();
    private IPanelTool? _panelTool;
    private readonly Settings _settings = Settings.Load();
    private readonly List<(string Menu, string Command, string Gesture)> _shortcuts = [];
    private readonly MenuItem _recentMenu = new() { Header = "Open _recent" };
    private readonly string _recoverySlot = Recovery.NewSlot();
    private readonly DispatcherTimer _autosave = new();
    private string? _autosavedJson;
    private bool _closeConfirmed;
    private readonly List<RelayCommand> _commands = [];
    private readonly Dictionary<string, (RelayCommand Command, string Gesture)> _named = new(StringComparer.Ordinal);
    private Ribbon _ribbon = null!;
    private TitleBar _titleBar = null!;
    private DesignSession _session;
    private FileSystemWatcher? _watcher;
    private readonly UpdateBannerViewModel _updates;
    private Window? _whatsNew;
    private string _glInfo = "";
    private string? _message;
    private bool _fitOnNextBuild = true;

    /// <summary>
    /// Without the native shims the app starts but dies on the first solve or kernel call,
    /// typically in the middle of an edit; say so up front instead.
    /// </summary>
    private async Task WarnAboutMissingNativeLibraries()
    {
        var missing = new List<string>();
        foreach (var (name, assembly) in new[] { ("cheese_occt", typeof(KernelException).Assembly), ("cheese_gcs", typeof(Sketch.ConstraintSystem).Assembly) })
        {
            if (System.Runtime.InteropServices.NativeLibrary.TryLoad(name, assembly, null, out var handle))
            {
                System.Runtime.InteropServices.NativeLibrary.Free(handle);
            }
            else
            {
                missing.Add(name);
            }
        }
        if (missing.Count > 0)
        {
            var hint = OperatingSystem.IsWindows()
                ? "powershell -ExecutionPolicy Bypass -File native/build.ps1"
                : "cmake -S native -B native/build && cmake --build native/build";
            await Dialogs.Ask(this, "Native libraries missing",
                $"Could not load {string.Join(" and ", missing)}. Modelling and sketching will fail until they are built:\n\n{hint}\n\nthen rebuild the app.",
                "OK");
        }
    }

    /// <summary>The app icon: CheeseSolutions.Sdk renders it from packaging/icon/icon.svg and embeds it.</summary>
    public static readonly Bitmap AppIcon = CheeseSolutions.Avalonia.AppIcon.Bitmap(typeof(MainWindow).Assembly);

    private readonly DesktopEntryViewModel _menuEntry;

    public MainWindow(string? path)
    {
        _menuEntry = new DesktopEntryViewModel(LauncherEntry.Info, typeof(MainWindow).Assembly, ShowMessage);
        _updates = AppUpdates.CreateBanner(_settings, new AppUpdateHost(ConfirmDiscard, PrepareRestart, ShowMessage,
            url => Launcher.LaunchUriAsync(new Uri(url))));
        _updates.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UpdateBannerViewModel.WhatsNewOpen))
            {
                ShowWhatsNew();
            }
        };
        Icon = new WindowIcon(AppIcon);
        Width = 1400;
        Height = 860;
        // The window reopens where it was left (CheeseSolutions.Avalonia).
        WindowPlacement.Track(this, _settings.Window, placement =>
        {
            _settings.Window = placement;
            _settings.Save();
        });
        // Frameless look: our own title bar (TitleBar: menu, document name, caption buttons) replaces the system one;
        // the native border, shadow and snapping stay (CheeseSolutions.Avalonia CheeseWindowChrome).
        CheeseWindowChrome.MakeBorderless(this);
        _sketchOverlay = new SketchOverlay(_viewport);
        _handles = new HandleOverlay(_viewport);
        _viewCube = new ViewCube(_viewport.Camera)
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 8, 0),
        };

        Scripting.RoslynScriptHost.Install();
        ScriptRuntime.TrustHashes(_settings.TrustedScripts);
        _session = new DesignSession(new Document(), null);
        Content = BuildLayout();
        WireEvents();
        _viewport.ShowGrid = _settings.ShowGrid;
        _viewport.SetOrthographic(_settings.Orthographic);
        _viewport.MiddleOrbits = _settings.Mouse != "fusion";
        _autosave.Tick += (_, _) => Autosave();
        RestartAutosave();
        Opened += async (_, _) =>
        {
            await WarnAboutMissingNativeLibraries();
            await AskToTrustScripts();
            await OfferRecovery();
            if (LauncherEntry.ShouldHint(_menuEntry, _settings))
            {
                ShowMessage("Add CheeseCAD to your applications menu from Help ▸ Add to applications menu.");
            }
            _updates.ShowWhatsNewIfUpdated();
            try
            {
                await _updates.CheckOnStartAsync();
            }
            catch (Exception e)
            {
                // The start-up check stays quiet: an unexpected updater error must not take the window down.
                Program.UpdateCheckFailed(Program.Logs.CreateLogger("Updates"), e);
            }
        };

        if (path is not null)
        {
            Open(path);
        }
        else
        {
            Attach(_session);
            ShowMessage("Open a design with File ▸ Open (Ctrl+O), or run an example script and open its .cheesecad file.");
        }
    }

    // ---------------------------------------------------------------- layout

    private Border BuildLayout()
    {
        var right = new ScrollViewer
        {
            Content = new StackPanel { Children = { _parameters, new Separator { Margin = new Thickness(0, 8) }, _properties } },
            Background = Ui.PanelBackground,
        };
        var viewportArea = new Panel { Children = { _viewport, _sketchOverlay, _handles, _inputLayer, _toolbarHost, _panelHost, _viewCube } };

        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("240,4,*,4,330") };
        Grid.SetColumn(_browser, 0);
        var leftSplitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = AppTheme.Brush(ThemeKeys.Border) };
        Grid.SetColumn(leftSplitter, 1);
        Grid.SetColumn(viewportArea, 2);
        var rightSplitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = AppTheme.Brush(ThemeKeys.Border) };
        Grid.SetColumn(rightSplitter, 3);
        Grid.SetColumn(right, 4);
        middle.Children.AddRange([_browser, leftSplitter, viewportArea, rightSplitter, right]);

        var statusBar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { _status, _hoverInfo } };
        Grid.SetColumn(_hoverInfo, 1);

        var root = new DockPanel();
        _titleBar = new TitleBar(this, BuildMenu());
        DockPanel.SetDock(_titleBar, Dock.Top);
        _ribbon = BuildRibbon();
        DockPanel.SetDock(_ribbon, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        // The update banner (CheeseSolutions.Avalonia) sits above the status bar while an update is offered.
        var updateBanner = new UpdateBanner { DataContext = _updates };
        DockPanel.SetDock(updateBanner, Dock.Bottom);
        var timeline = new Border { Child = _timeline, BorderBrush = AppTheme.Brush(ThemeKeys.Border), BorderThickness = new Thickness(0, 1, 0, 0), Height = 62 };
        DockPanel.SetDock(timeline, Dock.Bottom);
        root.Children.AddRange([_titleBar, _ribbon, statusBar, updateBanner, timeline, middle]);

        // Resize grips over the edges, and on Linux a 1 px outline where the window manager draws no border.
        var grips = new Panel { Children = { root } };
        CheeseWindowChrome.ResizeGrips(this, grips);
        var frame = new Border { Child = grips };
        CheeseWindowChrome.Outline(this, frame);
        return frame;
    }

    private Menu BuildMenu()
    {
        var menu = "";
        MenuItem Item(string header, Action action, string? gesture = null, Func<bool>? enabled = null)
        {
            var command = new RelayCommand(action, enabled);
            _commands.Add(command);
            var item = new MenuItem { Header = header, Command = command };
            var name = header.Replace("_", "").TrimEnd('…');
            if (_settings.Shortcuts.TryGetValue(name, out var custom))
            {
                gesture = custom.Length == 0 ? null : custom;
            }
            KeyGesture? parsed = null;
            try
            {
                parsed = gesture is null ? null : KeyGesture.Parse(gesture);
            }
            catch (ArgumentException)
            {
            }
            var shown = System.Text.RegularExpressions.Regex.Replace(parsed?.ToString() ?? "", @"\bD(\d)\b", "$1");
            _shortcuts.Add((menu, name, shown));
            _named[name] = (command, shown);
            if (parsed is not null)
            {
                var keys = parsed;
                item.InputGesture = keys;
                // Plain keys only act in the viewport, so typing in a text box isn't a shortcut.
                var target = keys.KeyModifiers == KeyModifiers.None ? _viewport.KeyBindings : KeyBindings;
                // Avalonia runs key bindings before the key is routed, so the active tool (sketcher,
                // dialog, measure) gets first refusal here; otherwise e.g. Esc would only clear the selection.
                var key = new RelayCommand(() =>
                {
                    if (!ToolTakesKey(keys) && (enabled?.Invoke() ?? true))
                    {
                        action();
                    }
                }, () => !IsTyping(keys) && (_viewport.Tool is not null || (enabled?.Invoke() ?? true)));
                _commands.Add(key);
                target.Add(new KeyBinding { Gesture = keys, Command = key });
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

        menu = "File";
        _recentMenu.SubmenuOpened += (_, _) => FillRecent();
        _recentMenu.Items.Add(new MenuItem { Header = "(none)", IsEnabled = false });
        var file = new MenuItem
        {
            Header = "_File",
            Items =
            {
                Item("_New", () => _ = NewDocument(), "Ctrl+N"),
                Item("_Open…", () => _ = OpenDialog(), "Ctrl+O"),
                _recentMenu,
                Item("_Save", () => _ = SaveAsync(false), "Ctrl+S"),
                Item("Save _As…", () => _ = SaveAsync(true), "Ctrl+Shift+S"),
                Item("_Reload from disk", () => Reload(), "Ctrl+R", () => _session.Path is not null),
                new Separator(),
                Item("_Import STEP…", () => _ = ImportDialog(), "Ctrl+I", () => _panelTool is null && _session.Result is not null),
                Item("_Export…", () => _ = ExportDialog(), "Ctrl+E", () => _session.Bodies.Count > 0 && _panelTool is null),
                new Separator(),
                Item("Se_ttings…", () => _ = EditSettings()),
                new Separator(),
                Item("_Quit", Close, "Ctrl+Q"),
            },
        };
        menu = "Edit";
        var edit = new MenuItem
        {
            Header = "_Edit",
            Items =
            {
                Item("_Undo", () => _session.Undo(), "Ctrl+Z", () => _session.Document.CanUndo && _panelTool is not FeatureDialog),
                Item("_Redo", () => _session.Redo(), "Ctrl+Y", () => _session.Document.CanRedo && _panelTool is not FeatureDialog),
                new Separator(),
                Item("Clear selection", ClearSelection, "Escape"),
            },
        };
        menu = "View";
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
                Toggle("_Orthographic", _settings.Orthographic, _viewport.SetOrthographic),
                Toggle("_Grid", _settings.ShowGrid, on => _viewport.ShowGrid = on),
            },
        };
        menu = "Sketch";
        var sketch = new MenuItem
        {
            Header = "S_ketch",
            Items =
            {
                Item("_Create sketch…", CreateSketch, "S", () => _panelTool is null && _session.Result is not null),
                new Separator(),
                Item("New sketch on _XY", () => NewSketch(PlaneRef.XY), null, () => _session.LastError is null),
                Item("New sketch on X_Z", () => NewSketch(PlaneRef.XZ), null, () => _session.LastError is null),
                Item("New sketch on _YZ", () => NewSketch(PlaneRef.YZ), null, () => _session.LastError is null),
                Item("New sketch on selected _face", NewSketchOnFace, null, () => SelectedPlanarFace() is not null),
                new Separator(),
                Item("_Finish sketch", ExitSketch, "Ctrl+Enter", () => _sketchMode is not null),
            },
        };
        Func<bool> canCreate = () => _panelTool is null && _session.Result is not null;
        menu = "Solid";
        var solid = new MenuItem
        {
            Header = "S_olid",
            Items =
            {
                Item("_Extrude…", () => Create("extrude"), "E", canCreate),
                Item("_Revolve…", () => Create("revolve"), null, canCreate),
                Item("_Hole…", () => Create("hole"), "Shift+H", canCreate),
                new Separator(),
                Item("_Fillet…", () => Create("fillet"), "Shift+F", canCreate),
                Item("_Chamfer…", () => Create("chamfer"), null, canCreate),
                Item("_Shell…", () => Create("shell"), null, canCreate),
                Item("C_ombine…", () => Create("combine"), null, canCreate),
                new Separator(),
                Item("_Linear pattern…", () => Create("linear"), null, canCreate),
                Item("C_ircular pattern…", () => Create("circular"), null, canCreate),
                Item("_Mirror…", () => Create("mirror"), null, canCreate),
                new Separator(),
                Item("Offset _plane…", () => Create("plane"), null, canCreate),
                new Separator(),
                Item("_Script…", () => Create("script"), null, canCreate),
            },
        };
        menu = "Inspect";
        var inspect = new MenuItem
        {
            Header = "_Inspect",
            Items = { Item("_Measure…", OpenMeasure, "I", () => _panelTool is null && _session.Bodies.Count > 0) },
        };
        var select = new MenuItem
        {
            Header = "_Select",
            Items = { Filter("Faces", PickFilter.Faces), Filter("Edges", PickFilter.Edges), Filter("Vertices", PickFilter.Vertices) },
        };
        menu = "Help";
        // Only an AppImage the launcher lacks offers it (CheeseSolutions.Avalonia DesktopEntryViewModel).
        var addToMenu = Item("Add to _applications menu", () => _menuEntry.Register());
        addToMenu.IsVisible = _menuEntry.CanRegister;
        _menuEntry.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DesktopEntryViewModel.CanRegister))
            {
                addToMenu.IsVisible = _menuEntry.CanRegister;
            }
        };
        var help = new MenuItem
        {
            Header = "_Help",
            Items =
            {
                Item("_Keyboard shortcuts", () => _ = Dialogs.Shortcuts(this, _shortcuts), "F1"),
                Item("Check for _updates", () => _ = CheckForUpdatesNow()),
                addToMenu,
            },
        };
        return new Menu { Items = { file, edit, view, sketch, solid, inspect, select, help } };
    }

    /// <summary>The ribbon: SOLID, SKETCH (while editing a sketch) and INSPECT tabs, plus quick-access buttons.</summary>
    private Ribbon BuildRibbon()
    {
        string Tip(string name, string text) => _named.TryGetValue(name, out var c) && c.Gesture.Length > 0 ? $"{text} ({c.Gesture})" : text;
        RelayCommand? Command(string name) => _named.TryGetValue(name, out var c) ? c.Command : null;
        Button Big(string icon, string label, string name, string tip) => Ribbon.Big(icon, label, Tip(name, tip), Command(name));
        Button Small(string icon, string name, string tip) => Ribbon.Small(icon, Tip(name, tip), Command(name));

        var quick = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 16, 0),
            Children =
            {
                Small("new", "New", "New design"),
                Small("open", "Open", "Open a design"),
                Small("save", "Save", "Save"),
                Small("undo", "Undo", "Undo"),
                Small("redo", "Redo", "Redo"),
            },
        };

        // Sketch: on the selected planar face, else click a plane or face.
        var sketch = Ribbon.Big("sketch", "Sketch", Tip("Create sketch", "Create a sketch: click a plane at the origin or a planar face (or select a face first)"),
            Command("Create sketch"));
        var patternMenu = new MenuFlyout
        {
            Items =
            {
                new MenuItem { Header = "Linear pattern", Command = Command("Linear pattern"), Icon = Icons.Make("linear", 16) },
                new MenuItem { Header = "Circular pattern", Command = Command("Circular pattern"), Icon = Icons.Make("circular", 16) },
            },
        };
        var pattern = Ribbon.Big("circular", "Pattern", "Linear or circular pattern of bodies", menu: patternMenu);
        if (Command("Linear pattern") is RelayCommand linear)
        {
            // A menu button has no command of its own: follow the pattern commands' availability.
            linear.CanExecuteChanged += (_, _) => pattern.IsEnabled = linear.CanExecute(null);
            pattern.IsEnabled = linear.CanExecute(null);
        }

        var solid = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                Ribbon.Group("CREATE",
                    sketch,
                    Big("extrude", "Extrude", "Extrude", "Extrude sketch profiles into a solid, or cut with them"),
                    Big("revolve", "Revolve", "Revolve", "Revolve sketch profiles around an axis"),
                    Big("hole", "Hole", "Hole", "Holes at sketch points, with printing presets (clearance, counterbore, inserts)"),
                    pattern,
                    Big("mirror", "Mirror", "Mirror", "Mirror bodies about a plane"),
                    Big("script", "Script", "Script", "Geometry from C# code, with inputs that can use the parameters")),
                Ribbon.Group("MODIFY",
                    Big("fillet", "Fillet", "Fillet", "Round edges (select edges first, or pick them)"),
                    Big("chamfer", "Chamfer", "Chamfer", "Bevel edges"),
                    Big("shell", "Shell", "Shell", "Hollow a body, leaving the picked faces open"),
                    Big("combine", "Combine", "Combine", "Join, cut or intersect bodies")),
                Ribbon.Group("CONSTRUCT",
                    Big("plane", "Offset plane", "Offset plane", "A plane offset from an origin plane or a planar face")),
                Ribbon.Group("INSPECT",
                    Big("measure", "Measure", "Measure", "Measure sizes, distances and angles")),
                Ribbon.Group("INSERT",
                    Big("import", "Import", "Import STEP", "Import a STEP or BREP file as a body"),
                    Big("export", "Export", "Export", "Export STL, 3MF, STEP or BREP")),
            },
        };
        var inspect = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                Ribbon.Group("INSPECT", Big("measure", "Measure", "Measure", "Measure sizes, distances and angles")),
                Ribbon.Group("UTILITIES",
                    Big("settings", "Settings", "Settings", "Autosave, export defaults, mouse buttons"),
                    Big("parameters", "Shortcuts", "Keyboard shortcuts", "List of keyboard shortcuts")),
            },
        };
        var ribbon = new Ribbon(quick);
        ribbon.AddTab("SOLID", solid);
        ribbon.AddTab("SKETCH", new Panel(), visible: false);
        ribbon.AddTab("INSPECT", inspect);
        return ribbon;
    }

    /// <summary>Whether a shortcut such as Shift+H is a capital being typed in a text box.</summary>
    private bool IsTyping(KeyGesture keys) =>
        keys.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift && FocusManager?.GetFocusedElement() is TextBox;

    /// <summary>Offers a shortcut key to the active tool first (not while typing in a text box).</summary>
    private bool ToolTakesKey(KeyGesture keys) =>
        _viewport.Tool is { } tool && FocusManager?.GetFocusedElement() is not TextBox && tool.KeyDown(keys.Key, keys.KeyModifiers);

    private void WireEvents()
    {
        // Keys go to the active tool (sketcher, dialog) wherever the focus is, unless typing in a text box.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Handled || _viewport.Tool is not { } tool || FocusManager?.GetFocusedElement() is TextBox)
            {
                return;
            }
            if (tool.KeyDown(e.Key, e.KeyModifiers))
            {
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _viewport.ContextClick += ShowViewportMenu;
        _viewport.GlReady += gl => Dispatcher.UIThread.Post(() =>
        {
            _glInfo = gl;
            UpdateStatus();
        });
        _viewport.CameraChanged += _viewCube.InvalidateVisual;
        _viewport.CameraChanged += _sketchOverlay.InvalidateVisual;
        _browser.SketchEditRequested += EnterSketch;
        _timeline.EditRequested += EditFeature;
        _timeline.MoveRequested += (f, index) =>
        {
            try
            {
                _session.Edit($"Move {f.Name}", d => d.Root.Move(f.Id, index));
            }
            catch (ModelException e)
            {
                ShowMessage(e.Message);
                _timeline.Update(_session);
            }
        };
        _timeline.MarkerMoved += index => _session.Edit(index is null ? "Roll to end" : "Roll back", d => d.Root.Marker = index);
        _viewCube.ViewRequested += _viewport.ShowView;
        _viewport.HoverChanged += hit => _hoverInfo.Text = hit is { } h ? HoverText(h) : "";
        _viewport.Clicked += OnClicked;
        _browser.VisibilityChanged += () =>
        {
            UpdateScene();
            UpdateSketchDisplay();
            (_panelTool as FeatureDialog)?.OnVisibilityChanged();
        };
        _browser.SketchShownByDefault = id => !ConsumedSketches().Contains(id);
        _browser.BodyRenamed += (id, name) => _session.Edit("Rename body", d =>
        {
            d.Root.BodyNames ??= new Dictionary<string, string>(StringComparer.Ordinal);
            d.Root.BodyNames[id] = name;
        });
        _browser.SketchRenamed += (id, name) => _session.Edit("Rename sketch", d =>
        {
            if (d.Root.Find(id) is { } feature)
            {
                feature.Name = name;
            }
        });
        _browser.BodyClicked += index =>
        {
            _selection.Clear();
            _selection.Add(new PickId(PickKind.Body, index, 0));
            SelectionChanged();
        };
        _parameters.Message += ShowMessage;
        _parameters.Left += () => _viewport.Focus();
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
        _panelTool?.Cancel();
        ExitSketch();
        _session = session;
        session.Rebuilt += OnRebuilt;
        session.StateChanged += UpdateTitle;
        _selection.Clear();
        _fitOnNextBuild = true;
        UpdateTitle();
        Watch();
        _ = session.RebuildAsync();
        if (IsVisible)
        {
            _ = AskToTrustScripts();
        }
    }

    private void Open(string path)
    {
        try
        {
            DropRecovery();
            Attach(DesignSession.Open(path));
            _settings.AddRecent(path);
            ShowMessage(null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ModelException or System.Text.Json.JsonException or InvalidDataException)
        {
            ShowMessage($"Could not open {path}: {e.Message}");
        }
    }

    private async Task NewDocument()
    {
        if (await ConfirmDiscard())
        {
            DropRecovery();
            Attach(new DesignSession(new Document(), null));
        }
    }

    // ---------------------------------------------------------------- updates

    /// <summary>
    /// Help ▸ Check for updates: an update found is offered in the banner (CheeseSolutions.Avalonia
    /// <see cref="UpdateBannerViewModel"/>); the result goes to the status bar.
    /// </summary>
    private async Task CheckForUpdatesNow()
    {
        if (!_updates.CanCheck)
        {
            ShowMessage(_updates.ModeText);
            return;
        }
        ShowMessage("Checking for updates…");
        await _updates.CheckNowCommand.ExecuteAsync();
        ShowMessage(_updates.LastCheck);
    }

    /// <summary>"Restart now" goes ahead (the document is saved or discarded): no second question on close, no recovery file.</summary>
    private void PrepareRestart(bool restarting)
    {
        _closeConfirmed = restarting;
        if (restarting)
        {
            _autosave.Stop();
            DropRecovery();
        }
        else
        {
            RestartAutosave();
        }
    }

    /// <summary>What's new after an update, in a dialog; it closes with "Got it".</summary>
    private void ShowWhatsNew()
    {
        if (!_updates.WhatsNewOpen)
        {
            _whatsNew?.Close();
            return;
        }
        if (_whatsNew is not null)
        {
            return;
        }
        _whatsNew = Dialogs.WhatsNew(_updates);
        _whatsNew.Closed += (_, _) =>
        {
            _whatsNew = null;
            _updates.WhatsNewOpen = false;
        };
        _whatsNew.Show(this);
    }

    /// <summary>Asks before unsaved changes are lost; false means "don't".</summary>
    private async Task<bool> ConfirmDiscard()
    {
        if (!_session.Dirty)
        {
            return true;
        }
        var name = _session.Path is null ? "this design" : Path.GetFileName(_session.Path);
        var answer = await Dialogs.Ask(this, "Unsaved changes", $"Save the changes to {name}?", "Save", "Don't save", "Cancel");
        switch (answer)
        {
            case "Save":
                await SaveAsync(false);
                return !_session.Dirty;
            case "Don't save":
                return true;
            default:
                return false;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed || !_session.Dirty)
        {
            return;
        }
        e.Cancel = true;
        _ = CloseAfterConfirm();
    }

    private async Task CloseAfterConfirm()
    {
        if (await ConfirmDiscard())
        {
            _closeConfirmed = true;
            Close();
        }
    }

    // ---------------------------------------------------------------- autosave and recovery

    private void RestartAutosave()
    {
        _autosave.Stop();
        if (_settings.AutosaveSeconds > 0)
        {
            _autosave.Interval = TimeSpan.FromSeconds(_settings.AutosaveSeconds);
            _autosave.Start();
        }
    }

    private void Autosave()
    {
        // Not in the middle of a dialog's live preview: that state may be cancelled.
        if (!_session.Dirty || _panelTool is FeatureDialog)
        {
            return;
        }
        var json = _session.Document.ToJson();
        if (json == _autosavedJson)
        {
            return;
        }
        try
        {
            Recovery.Write(_recoverySlot, _session.Document, _session.Path);
            _autosavedJson = json;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowMessage($"Autosave failed: {e.Message}");
        }
    }

    private void DropRecovery()
    {
        Recovery.Delete(_recoverySlot);
        _autosavedJson = null;
    }

    /// <summary>After a crash, offers the work autosaved by the previous run.</summary>
    private async Task OfferRecovery()
    {
        foreach (var entry in Recovery.Leftovers())
        {
            var name = entry.OriginalPath is null ? "an unsaved design" : Path.GetFileName(entry.OriginalPath);
            var answer = await Dialogs.Ask(this, "Recover unsaved work",
                $"CheeseCAD didn't close properly. Recover the changes to {name} autosaved at {entry.SavedAt:g}?",
                "Recover", "Discard", "Later");
            if (answer == "Recover")
            {
                if (!await ConfirmDiscard())
                {
                    return;
                }
                try
                {
                    var session = new DesignSession(Document.Load(entry.File), entry.OriginalPath);
                    session.MarkDirty();
                    Attach(session);
                    Recovery.Delete(entry.File);
                    ShowMessage($"Recovered {name}; save it to keep it.");
                    Autosave();
                }
                catch (Exception e) when (e is IOException or ModelException or System.Text.Json.JsonException or InvalidDataException or FormatException)
                {
                    ShowMessage($"Could not recover {name}: {e.Message}");
                }
                return;
            }
            if (answer == "Discard")
            {
                Recovery.Delete(entry.File);
            }
            else
            {
                return;
            }
        }
    }

    private void FillRecent()
    {
        _recentMenu.Items.Clear();
        foreach (var path in _settings.RecentFiles)
        {
            var item = new MenuItem { Header = path.Replace("_", "__"), IsEnabled = File.Exists(path) };
            item.Click += async (_, _) =>
            {
                if (await ConfirmDiscard())
                {
                    Open(path);
                }
            };
            _recentMenu.Items.Add(item);
        }
        if (_recentMenu.Items.Count == 0)
        {
            _recentMenu.Items.Add(new MenuItem { Header = "(none)", IsEnabled = false });
        }
    }

    private async Task EditSettings()
    {
        if (await Dialogs.EditSettings(this, _settings, _updates))
        {
            RestartAutosave();
            _viewport.MiddleOrbits = _settings.Mouse != "fusion";
        }
    }

    private async Task ImportDialog()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import",
            FileTypeFilter = [new FilePickerFileType("STEP or BREP") { Patterns = ["*.step", "*.stp", "*.STEP", "*.STP", "*.brep"] }],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return;
        }
        ExitSketch();
        ShowMessage($"Importing {Path.GetFileName(path)}…");
        try
        {
            var document = _session.Document;
            var feature = await Task.Run(() => Model.Features.ImportFeature.FromFile(document, path));
            _session.Edit($"Import {Path.GetFileName(path)}", d => d.Root.Add(feature));
            _fitOnNextBuild = true;
            ShowMessage($"Imported {Path.GetFileName(path)}.");
        }
        catch (Exception e) when (e is IOException or KernelException or ModelException or UnauthorizedAccessException)
        {
            ShowMessage($"Import failed: {e.Message}");
        }
    }

    private void Reload(bool quiet = false)
    {
        ExitSketch();
        try
        {
            _session.Reload();
            _ = AskToTrustScripts();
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

    private static readonly FilePickerFileType CheeseFiles = new("CheeseCAD design") { Patterns = ["*.cheesecad", "*.json"] };

    private async Task OpenDialog()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open design",
            FileTypeFilter = [CheeseFiles],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path && await ConfirmDiscard())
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
                DefaultExtension = "cheesecad",
                FileTypeChoices = [CheeseFiles],
                SuggestedFileName = path is null ? "design.cheesecad" : Path.GetFileName(path),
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
            _settings.AddRecent(path);
            DropRecovery();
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
        if (_session.Result is not { } result)
        {
            return;
        }
        var name = Path.GetFileNameWithoutExtension(_session.Path ?? "design");
        if (await Dialogs.Export(this, result.State, _settings, name) is { } message)
        {
            ShowMessage(message);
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
        var tool = Environment.GetEnvironmentVariable("CHEESECAD_TOOL");
        var editName = Environment.GetEnvironmentVariable("CHEESECAD_EDIT");
        var clicks = Environment.GetEnvironmentVariable("CHEESECAD_CLICKS");
        if (_simulated || (clicks is null && tool is null && editName is null))
        {
            return;
        }
        clicks ??= "";
        _simulated = true;
        // CHEESECAD_TOOL=<extrude|hole|fillet|...|measure> opens that dialog; CHEESECAD_EDIT=<feature name> edits a feature.
        DispatcherTimer.RunOnce(() =>
        {
            if (tool == "measure")
            {
                OpenMeasure();
            }
            else if (tool == "sketch")
            {
                CreateSketch();
            }
            else if (tool == "export")
            {
                _ = ExportDialog();
            }
            else if (tool == "shortcuts")
            {
                _ = Dialogs.Shortcuts(this, _shortcuts);
            }
            else if (tool is not null)
            {
                Create(tool);
            }
            if (editName is not null && _session.Document.Root.Features.FirstOrDefault(f => f.Name == editName) is { } edited)
            {
                EditFeature(edited);
            }
        }, TimeSpan.FromMilliseconds(800));
        // CHEESECAD_SKETCH=<sketch name or id> opens that sketch for editing first.
        // (or XY / XZ / YZ for a new sketch on that plane).
        if (Environment.GetEnvironmentVariable("CHEESECAD_SKETCH") is { } sketchName)
        {
            if (sketchName is "XY" or "XZ" or "YZ")
            {
                NewSketch(new OriginPlane(sketchName));
            }
            else if (_session.Document.Root.Features.FirstOrDefault(f => f.Name == sketchName || f.Id == sketchName) is { } sketch)
            {
                EnterSketch(sketch.Id);
            }
        }
        // Entries are "x,y" clicks or key presses such as "key:L" or "ctrl:A" (sent to the active tool).
        var steps = clicks.Split(';', StringSplitOptions.RemoveEmptyEntries);
        var delay = 1500;
        foreach (var (step, i) in steps.Select((p, i) => (p, i)))
        {
            // raw:press|release|move:x,y (viewport coordinates) and rawkey:Key go through the platform's input pipeline, like real input.
            if (step.StartsWith("raw", StringComparison.Ordinal))
            {
                DispatcherTimer.RunOnce(() => DevInput.Send(this, _viewport, step), TimeSpan.FromMilliseconds(delay + 300 * i));
                continue;
            }
            // ribbon:Label clicks a ribbon button; focused:Key sends a key to the focused element (as typing would); log prints focus and tool.
            if (step.StartsWith("ribbon:", StringComparison.Ordinal) || step.StartsWith("focused:", StringComparison.Ordinal) || step == "log")
            {
                DispatcherTimer.RunOnce(() =>
                {
                    var focused = FocusManager?.GetFocusedElement();
                    if (step == "log")
                    {
                        Console.Error.WriteLine($"STATE focus={focused?.GetType().Name ?? "null"}{(focused is TextBox tb ? $"[{tb.PlaceholderText}|{tb.Text}|attached={TopLevel.GetTopLevel(tb) is not null}]" : "")} tool={_sketchMode?.Editor.Tool.ToString() ?? "-"}");
                    }
                    else if (step.StartsWith("ribbon:", StringComparison.Ordinal))
                    {
                        var label = step[7..];
                        var button = this.GetVisualDescendants().OfType<Button>()
                            .FirstOrDefault(b => b.IsEffectivelyVisible && b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == label));
                        button?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    }
                    else
                    {
                        var target = focused as Avalonia.Interactivity.Interactive ?? this;
                        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Enum.Parse<Key>(step[8..]) });
                    }
                }, TimeSpan.FromMilliseconds(delay + 300 * i));
                continue;
            }
            // move:x,y moves the pointer; type:text fills the focused text box; box:Key presses a key in it.
            if (step.StartsWith("move:", StringComparison.Ordinal) || step.StartsWith("type:", StringComparison.Ordinal) || step.StartsWith("box:", StringComparison.Ordinal))
            {
                var (kind, arg) = (step[..step.IndexOf(':')], step[(step.IndexOf(':') + 1)..]);
                DispatcherTimer.RunOnce(() =>
                {
                    if (kind == "move")
                    {
                        var m = arg.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                        _viewport.Tool?.PointerMoved(new Point(m[0], m[1]), KeyModifiers.None);
                    }
                    else if (FocusManager?.GetFocusedElement() is TextBox box)
                    {
                        if (kind == "type")
                        {
                            box.Text = arg;
                        }
                        else
                        {
                            box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Enum.Parse<Key>(arg) });
                        }
                    }
                }, TimeSpan.FromMilliseconds(delay + 300 * i));
                continue;
            }
            var keyStep = !step.StartsWith("drag:", StringComparison.Ordinal) && step.Split(':') is [var mod, var key] ? (mod switch
            {
                "ctrl" => KeyModifiers.Control,
                "shift" => KeyModifiers.Shift,
                _ => KeyModifiers.None,
            }, Enum.Parse<Key>(key)) : ((KeyModifiers, Key)?)null;
            if (step.StartsWith("drag:", StringComparison.Ordinal))
            {
                // drag:x1,y1,x2,y2 drags with the left button (tools only).
                var d = step[5..].Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                DispatcherTimer.RunOnce(() =>
                {
                    var (from, to) = (new Point(d[0], d[1]), new Point(d[2], d[3]));
                    _viewport.Tool?.PointerMoved(from, KeyModifiers.None);
                    _viewport.Tool?.PointerPressed(from, KeyModifiers.None, 1);
                    for (var t = 1; t <= 10; t++)
                    {
                        _viewport.Tool?.PointerMoved(from + (to - from) * (t / 10.0), KeyModifiers.None);
                    }
                    _viewport.Tool?.PointerReleased(to, KeyModifiers.None);
                }, TimeSpan.FromMilliseconds(delay + 300 * i));
                continue;
            }
            Action action = keyStep is { } k
                ? () => _viewport.Tool?.KeyDown(k.Item2, k.Item1)
                : () =>
                {
                    var p = step.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    _viewport.SimulateClick(new Point(p[0], p[1]), i == 0 || _viewport.Tool is not null ? KeyModifiers.None : KeyModifiers.Control);
                };
            DispatcherTimer.RunOnce(action, TimeSpan.FromMilliseconds(delay + 300 * i));
        }
    }

    private void OnRebuilt()
    {
        _consumed = null;
        // Indices may now point at different topology; keep only whole-body selections that still exist.
        _selection.RemoveWhere(s => s.Kind != PickKind.Body || s.Body >= _session.Bodies.Count);
        // First: it knows what's hidden, which the tool and the scene ask for.
        _browser.Update(_session);
        _panelTool?.OnRebuilt();
        UpdateScene();
        _viewport.SetHighlights(new Highlights(null, [.. _panelTool?.Highlighted ?? _selection]));
        _parameters.Update(_session);
        _timeline.Update(_session);
        _properties.ShowSelection(_session, _selection);
        UpdateSketchDisplay();
        RefreshCommands();
        UpdateStatus();
        SimulateClicks();
    }

    private void UpdateScene()
    {
        var ghost = _panelTool?.GhostBodies == true;
        var pickable = !ghost || _panelTool?.GhostPickable == true;
        var scene = _session.Bodies
            .Select((b, i) => new SceneBody(b.Geometry, Palette[i % Palette.Length], !_browser.Hidden.Contains(b.Body.Id),
                Opacity: ghost ? 0.3f : 1, Pickable: pickable))
            .Concat(_panelTool?.ExtraBodies ?? [])
            .ToList();
        _viewport.SetScene(scene, _fitOnNextBuild && scene.Count > 0);
        if (scene.Count > 0)
        {
            _fitOnNextBuild = false;
        }
    }

    // ---------------------------------------------------------------- sketching

    /// <summary>Sketches some other feature refers to (profile, axis, hole points, ...): hidden unless the user shows them.</summary>
    private HashSet<string>? _consumed;

    private HashSet<string> ConsumedSketches() => _consumed ??= FindConsumedSketches();

    private HashSet<string> FindConsumedSketches()
    {
        var options = Model.Serialization.DocumentJson.Options;
        var features = _session.Document.Root.Features;
        var json = features.ToDictionary(f => f.Id, f => System.Text.Json.JsonSerializer.Serialize(f, options));
        return [.. features.OfType<SketchFeature>()
            .Where(sketch => json.Any(kv => kv.Key != sketch.Id && kv.Value.Contains($"\"{sketch.Id}\"", StringComparison.Ordinal)))
            .Select(sketch => sketch.Id)];
    }

    /// <summary>Sketches not used by any feature yet are shown (dimmed) like in Fusion; the browser can show or hide any.</summary>
    private void UpdateSketchDisplay()
    {
        var displays = new List<SketchDisplay>();
        if (_session.Result is { } result)
        {
            foreach (var feature in _session.Document.Root.Features.OfType<SketchFeature>())
            {
                if (!_browser.SketchShown(feature.Id) || feature.Id == _sketchMode?.SketchId || feature.Suppressed || !result.State.Sketches.TryGetValue(feature.Id, out var sketch))
                {
                    continue;
                }
                var construction = feature.Entities.Where(e => e.Construction).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
                displays.Add(new SketchDisplay(sketch.Plane, sketch.Curves, construction));
            }
        }
        _sketchOverlay.Inactive = displays;
        _sketchOverlay.InvalidateVisual();
    }

    private void NewSketch(PlaneRef plane)
    {
        if (_session.Result is not { } result)
        {
            return;
        }
        Plane3 resolved;
        try
        {
            resolved = plane.Resolve(result.State);
        }
        catch (ModelException e)
        {
            ShowMessage($"Can't sketch there: {e.Message}");
            return;
        }
        ExitSketch();
        string? id = null;
        _session.Edit("New sketch", d => id = d.Root.Add(new SketchFeature { Plane = plane }).Id);
        EnterSketch(id!, resolved);
    }

    /// <summary>The single selected planar face, as a reference that names exactly that face.</summary>
    private FacePlane? SelectedPlanarFace()
    {
        if (_selection.Count != 1 || _selection.First() is not { Kind: PickKind.Face } pick || _session.Result is not { } result
            || pick.Body >= _session.Bodies.Count)
        {
            return null;
        }
        var body = _session.Bodies[pick.Body].Body;
        if (pick.Index >= body.Faces.Count || body.Faces[pick.Index].Type != SurfaceType.Plane)
        {
            return null;
        }
        foreach (var name in body.FaceNames[pick.Index].OrderByDescending(n => n.Length))
        {
            var query = new NamedFaces(name);
            if (query.Resolve(result.State).ToList() is [var only] && only.Body.Id == body.Id && only.Index == pick.Index)
            {
                return new FacePlane(query);
            }
        }
        return null;
    }

    /// <summary>Sketch: on the selected planar face, else let the user click a plane or face.</summary>
    private void CreateSketch()
    {
        if (_panelTool is not null || _session.Result is null)
        {
            return;
        }
        if (SelectedPlanarFace() is { } face)
        {
            NewSketch(face);
            return;
        }
        ExitSketch();
        OpenTool(new PlanePickTool(_session, _viewport, "Create sketch", NewSketch, CloseTool));
    }

    private void NewSketchOnFace()
    {
        if (SelectedPlanarFace() is { } plane)
        {
            NewSketch(plane);
        }
        else
        {
            ShowMessage("Select one planar face to sketch on.");
        }
    }

    private void EnterSketch(string sketchId) => EnterSketch(sketchId, null);

    private void EnterSketch(string sketchId, Plane3? plane)
    {
        ExitSketch();
        if (_session.Document.Root.Find(sketchId) is not SketchFeature feature)
        {
            return;
        }
        if (plane is null)
        {
            try
            {
                plane = _session.Result?.State.Sketches.TryGetValue(sketchId, out var built) == true
                    ? built.Plane
                    : _session.Result is { } r ? feature.Plane.Resolve(r.State) : null;
            }
            catch (ModelException e)
            {
                ShowMessage($"Can't edit {feature.Name}: {e.Message}");
                return;
            }
        }
        if (plane is not { } p)
        {
            ShowMessage($"Can't edit {feature.Name} until the design builds.");
            return;
        }
        try
        {
            _sketchMode = new SketchMode(_session, sketchId, p, _viewport, _sketchOverlay, _inputLayer, ExitSketch);
        }
        catch (Exception e) when (e is ModelException or Model.Expressions.ExpressionException)
        {
            ShowMessage($"Can't edit {feature.Name}: {e.Message}");
            return;
        }
        _selection.Clear();
        SelectionChanged();
        _viewport.Tool = _sketchMode;
        _sketchOverlay.Active = _sketchMode;
        _toolbarHost.Children.Add(_sketchMode.Status);
        _ribbon.SetTabContent("SKETCH", _sketchMode.RibbonTab);
        _ribbon.SetTabVisible("SKETCH", true);
        _ribbon.Select("SKETCH");

        // Look straight at the sketch, framing its geometry (or the current view size).
        var points = _sketchMode.Editor.AllPoints().Select(x => x.Position).ToList();
        var (min, max) = (new Vec2(points.Min(q => q.X), points.Min(q => q.Y)), new Vec2(points.Max(q => q.X), points.Max(q => q.Y)));
        var radius = points.Count > 1 ? (max - min).Length / 2 * 1.3 : 0;
        _viewport.LookAt(p, p.ToWorld((min + max) * 0.5), radius);
        _viewport.Focus();
        UpdateSketchDisplay();
        RefreshCommands();
    }

    private void ExitSketch()
    {
        if (_sketchMode is not { } mode)
        {
            return;
        }
        _sketchMode = null;
        mode.Dispose();
        _viewport.Tool = null;
        _sketchOverlay.Active = null;
        _toolbarHost.Children.Clear();
        _ribbon.SetTabVisible("SKETCH", false);
        _ribbon.SetTabContent("SKETCH", new Panel());
        _ribbon.Select("SOLID");
        UpdateSketchDisplay();
        RefreshCommands();
    }

    // ---------------------------------------------------------------- feature dialogs

    private void OpenTool(IPanelTool tool)
    {
        _panelTool = tool;
        _viewport.Tool = tool;
        if (tool is FeatureDialog dialog)
        {
            dialog.SceneChanged = UpdateScene;
        }
        _panelHost.Children.Add(tool.Panel);
        tool.OnRebuilt();
        UpdateScene();
        _viewport.SetHighlights(new Highlights(null, [.. tool.Highlighted]));
        RefreshCommands();
        _viewport.Focus();
    }

    private void CloseTool()
    {
        if (_panelTool is null)
        {
            return;
        }
        _panelTool = null;
        _viewport.Tool = null;
        _panelHost.Children.Clear();
        RememberTrustedScripts();
        UpdateScene();
        SelectionChanged();
        RefreshCommands();
        _viewport.Focus();
    }

    private void OpenMeasure()
    {
        ExitSketch();
        OpenTool(new MeasureTool(_session, _viewport, _selection, CloseTool));
    }

    private void EditFeature(Feature feature)
    {
        if (feature is SketchFeature)
        {
            _panelTool?.Cancel();
            EnterSketch(feature.Id);
            return;
        }
        if (_panelTool is not null)
        {
            ShowMessage("Finish the open dialog first.");
            return;
        }
        ExitSketch();
        if (_session.Document.Root.Find(feature.Id) is { } current)
        {
            OpenTool(new FeatureDialog(_session, _viewport, _handles, current, false, [], CloseTool, _browser.SketchShown, _browser.Hidden.Contains));
        }
    }

    /// <summary>The sketch a new feature should use: the one being edited, else the newest unused one.</summary>
    private SketchFeature? DefaultSketch(string? preferred, Func<SketchFeature, SketchResult, bool> usable)
    {
        if (_session.Result is not { } result)
        {
            return null;
        }
        var root = _session.Document.Root;
        var used = FeatureDialog.UsedSketches(_session.Document, null);
        var candidates = root.Features.Take(root.ActiveCount).OfType<SketchFeature>()
            .Where(s => !s.Suppressed && result.State.Sketches.TryGetValue(s.Id, out var built) && usable(s, built))
            .ToList();
        return candidates.FirstOrDefault(s => s.Id == preferred)
            ?? candidates.LastOrDefault(s => !used.Contains(s.Id))
            ?? candidates.LastOrDefault();
    }

    private List<string> SelectedBodies() =>
    [
        .. _selection.Where(p => p.Body < _session.Bodies.Count).Select(p => _session.Bodies[p.Body].Body.Id).Distinct(),
    ];

    private string? _lastCreated;

    private static readonly Dictionary<string, string> KindNames = new(StringComparer.Ordinal)
    {
        ["extrude"] = "Extrude",
        ["revolve"] = "Revolve",
        ["hole"] = "Hole",
        ["fillet"] = "Fillet",
        ["chamfer"] = "Chamfer",
        ["shell"] = "Shell",
        ["combine"] = "Combine",
        ["linear"] = "Linear pattern",
        ["circular"] = "Circular pattern",
        ["mirror"] = "Mirror",
        ["script"] = "Script",
        ["plane"] = "Offset plane",
    };

    /// <summary>Right click in the viewport: the commands that make sense here.</summary>
    private void ShowViewportMenu(Point at)
    {
        var items = new List<Control>();
        MenuItem Entry(string header, string? icon, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled, Icon = icon is null ? null : Icons.Make(icon, 16) };
            item.Click += (_, _) =>
            {
                action();
                _viewport.Focus();
            };
            return item;
        }
        if (_sketchMode is { } sketch)
        {
            var editor = sketch.Editor;
            items.Add(Entry("Finish sketch", "finish", ExitSketch));
            if (editor.Tool != Model.Sketching.Editing.SketchTool.Select)
            {
                items.Add(Entry("Stop the tool (Esc)", "select", () => editor.Cancel()));
            }
            items.Add(new Separator());
            items.Add(Entry("Line", "line", () => editor.Tool = Model.Sketching.Editing.SketchTool.Line));
            items.Add(Entry("Rectangle", "rectangle", () => editor.Tool = Model.Sketching.Editing.SketchTool.Rectangle));
            items.Add(Entry("Circle", "circle", () => editor.Tool = Model.Sketching.Editing.SketchTool.Circle));
            items.Add(Entry("Dimension", "dimension", () => editor.Tool = Model.Sketching.Editing.SketchTool.Dimension));
            if (editor.Selection.Count > 0)
            {
                items.Add(new Separator());
                items.Add(Entry("Toggle construction", "construction", () => editor.ToggleConstruction()));
                items.Add(Entry("Delete", "delete", () => editor.DeleteSelection()));
            }
        }
        else if (_panelTool is not null)
        {
            items.Add(Entry("Cancel the command", "delete", () => _panelTool?.Cancel()));
        }
        else
        {
            if (_lastCreated is { } last && KindNames.TryGetValue(last, out var name))
            {
                items.Add(Entry($"Repeat {name}", last == "linear" || last == "circular" ? last : last, () => Create(last)));
                items.Add(new Separator());
            }
            if (SelectedPlanarFace() is not null)
            {
                items.Add(Entry("Sketch on this face", "sketch", NewSketchOnFace));
            }
            var edges = _selection.Any(p => p.Kind == PickKind.Edge);
            items.Add(Entry("Extrude", "extrude", () => Create("extrude")));
            if (edges)
            {
                items.Add(Entry("Fillet", "fillet", () => Create("fillet")));
                items.Add(Entry("Chamfer", "chamfer", () => Create("chamfer")));
            }
            items.Add(Entry("Measure", "measure", OpenMeasure, _session.Bodies.Count > 0));
            items.Add(new Separator());
            items.Add(Entry("Fit all (F)", null, () => _viewport.FitAll()));
            items.Add(Entry("Home view (H)", null, () => _viewport.ShowView(StandardView.Home)));
            if (_selection.Count > 0)
            {
                items.Add(Entry("Clear selection (Esc)", null, ClearSelection));
            }
        }
        var menu = new ContextMenu { ItemsSource = items };
        menu.Open(_viewport);
    }

    private void Create(string kind)
    {
        if (_panelTool is not null || _session.Result is null)
        {
            return;
        }
        _lastCreated = kind;
        var preferredSketch = _sketchMode?.SketchId;
        ExitSketch();
        var bodies = SelectedBodies();
        // Hidden bodies are left out, as if they weren't there.
        var visible = _session.Bodies.Select(b => b.Body.Id).Where(id => !_browser.Hidden.Contains(id)).ToList();
        if (bodies.Count == 0 && visible.Count == 1)
        {
            bodies.Add(visible[0]);
        }
        IReadOnlyCollection<PickId> preselection = [];
        Feature? feature;
        switch (kind)
        {
            case "extrude" or "revolve":
                if (DefaultSketch(preferredSketch, (_, r) => r.Regions.Count > 0) is not { } profileSketch)
                {
                    ShowMessage("Draw a closed profile in a sketch first.");
                    return;
                }
                // One profile: take it. Several: let the user click the ones they mean.
                var single = _session.Result.State.Sketches.TryGetValue(profileSketch.Id, out var built) && built.Regions.Count == 1;
                var profile = new ProfileRef { SketchId = single ? profileSketch.Id : "" };
                var hasBodies = visible.Count > 0;
                feature = kind == "extrude"
                    ? new ExtrudeFeature { Profile = profile, Operation = hasBodies ? FeatureOperation.Join : FeatureOperation.NewBody }
                    : new RevolveFeature
                    {
                        Profile = profile,
                        Operation = hasBodies ? FeatureOperation.Join : FeatureOperation.NewBody,
                        Axis = profileSketch.Entities.OfType<SketchLine>().FirstOrDefault(l => l.Construction) is { } axis
                            ? new SketchLineAxis(profileSketch.Id, axis.Id)
                            : AxisRef.Y,
                    };
                break;
            case "hole":
                // Points of a sketch made for holes, else click faces to place them.
                var pointSketch = DefaultSketch(preferredSketch, (s, _) => s.Entities.OfType<SketchPoint>().Any() && !s.Entities.Any(e => e is not SketchPoint && !e.Construction));
                feature = new HoleFeature { SketchId = pointSketch?.Id ?? "" };
                HolePresets.Apply((HoleFeature)feature, HolePresets.All.Single(p => p.Name == "M3 clearance"));
                break;
            case "fillet":
                feature = new FilletFeature { Edges = new EdgeUnion([]), Radius = 1 };
                preselection = _selection;
                break;
            case "chamfer":
                feature = new ChamferFeature { Edges = new EdgeUnion([]), Distance = 1 };
                preselection = _selection;
                break;
            case "shell":
                feature = new ShellFeature { OpenFaces = new FaceUnion([]), Thickness = 2 };
                preselection = _selection;
                break;
            case "combine":
                if (_session.Bodies.Count < 2)
                {
                    ShowMessage("Combine needs at least two bodies.");
                    return;
                }
                var target = bodies.FirstOrDefault() ?? _session.Bodies[0].Body.Id;
                feature = new CombineFeature { Target = target, Tools = [.. bodies.Skip(1)] };
                break;
            case "linear" or "circular":
                var size = bodies.Count > 0 ? _session.Result.State.GetBody(bodies[0]).Shape.Bounds.Size.X : 10;
                feature = new PatternFeature
                {
                    Bodies = bodies,
                    Kind = kind == "linear" ? PatternKind.Linear : PatternKind.Circular,
                    Axis = kind == "linear" ? AxisRef.X : AxisRef.Z,
                    Count = kind == "linear" ? 3 : 6,
                    Spacing = $"{Ui.Mm(Math.Ceiling(size * 1.2))} mm",
                };
                break;
            case "mirror":
                feature = new MirrorFeature { Bodies = bodies, Plane = PlaneRef.YZ };
                break;
            case "script":
                feature = new ScriptFeature { Code = ScriptTemplate, Operation = visible.Count > 0 ? FeatureOperation.Join : FeatureOperation.NewBody };
                ScriptRuntime.Trust(ScriptTemplate);
                break;
            case "plane":
                feature = new OffsetPlaneFeature { Base = SelectedPlanarFace() ?? PlaneRef.XY, Offset = 10 };
                break;
            default:
                return;
        }
        var dialog = new FeatureDialog(_session, _viewport, _handles, feature, true, preselection, CloseTool, _browser.SketchShown, _browser.Hidden.Contains);
        OpenTool(dialog);
        if (feature is ScriptFeature)
        {
            dialog.OpenEditor();
        }
    }

    private const string ScriptTemplate = """
        // Build shapes and Add(...) them. Inputs like Length("size", 20) show up in the
        // feature dialog, where they can use the design's parameters.
        var size = Length("size", 10);
        var count = Count("count", 4);
        for (var i = 0; i < count; i++)
        {
            var angle = 2 * PI * i / count;
            Add(Shape.Cylinder(V(30 * Cos(angle), 30 * Sin(angle), 0), V(0, 0, 1), size / 2, size));
        }
        """;

    /// <summary>Remembers the scripts of the open design that are trusted now (so they run next time too).</summary>
    private void RememberTrustedScripts()
    {
        var hashes = _session.Document.Root.Features.OfType<ScriptFeature>()
            .Where(s => ScriptRuntime.IsTrusted(s.Code))
            .Select(s => ScriptRuntime.Hash(s.Code))
            .Where(h => !_settings.TrustedScripts.Contains(h))
            .ToList();
        if (hashes.Count > 0)
        {
            _settings.TrustedScripts.UnionWith(hashes);
            _settings.Save();
        }
    }

    /// <summary>Asks before running a design's scripts that this user hasn't allowed yet.</summary>
    private async Task AskToTrustScripts()
    {
        var session = _session;
        var untrusted = ScriptRuntime.Untrusted(session.Document);
        if (untrusted.Count == 0)
        {
            return;
        }
        var names = string.Join(", ", untrusted.Select(s => s.Name));
        var answer = await Dialogs.Ask(this, "Run scripts?",
            $"This design contains script features ({names}): C# code that runs with your permissions and can do anything you can. " +
            "Only allow it if you trust where the design came from. Until then those features stay red.",
            "Don't run", "Allow scripts");
        if (answer == "Allow scripts" && session == _session)
        {
            foreach (var script in untrusted)
            {
                ScriptRuntime.Trust(script.Code);
            }
            RememberTrustedScripts();
            _ = session.RebuildAsync();
        }
    }

    private void RefreshCommands()
    {
        foreach (var command in _commands)
        {
            command.Refresh();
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
        _titleBar.Title = Title;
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
        _sketchMode?.Dispose();
        _sketchMode = null;
        _autosave.Stop();
        DropRecovery();
        base.OnClosed(e);
    }
}
