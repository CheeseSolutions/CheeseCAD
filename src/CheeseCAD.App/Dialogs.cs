using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CheeseCAD.Model;
using CheeseCAD.Model.Export;
using CheeseCAD.Model.Regeneration;
using CheeseSolutions.Avalonia;
using CheeseSolutions.Avalonia.Updates;

namespace CheeseCAD.App;

/// <summary>Small modal dialogs built in code.</summary>
public static class Dialogs
{
    private static Window Frame(string title, Control content, double width = 420) => new()
    {
        Title = title,
        Width = width,
        SizeToContent = SizeToContent.Height,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        ShowInTaskbar = false,
        Content = new Border { Padding = new Thickness(16), Child = content, Background = Ui.PanelBackground },
    };

    private static StackPanel Buttons(params Button[] buttons)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
        };
        row.Children.AddRange(buttons);
        return row;
    }

    private static Button Button(string text, bool primary = false)
    {
        var button = new Button { Content = text, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = primary };
        if (primary)
        {
            button.Classes.Add("accent");
        }
        return button;
    }

    /// <summary>A message with buttons; returns the clicked button's text (null if closed).</summary>
    public static async Task<string?> Ask(Window owner, string title, string message, params string[] buttons)
    {
        string? answer = null;
        var panel = new StackPanel { Spacing = 8, Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap } } };
        var window = Frame(title, panel);
        var row = Buttons([.. buttons.Select((b, i) =>
        {
            var button = Button(b, i == 0);
            button.Click += (_, _) =>
            {
                answer = b;
                window.Close();
            };
            return button;
        })]);
        panel.Children.Add(row);
        await window.ShowDialog(owner);
        return answer;
    }

    /// <summary>
    /// Export: format, mesh quality, which bodies, one file per body. Asks for the file
    /// last, exports, and reports triangle counts and watertightness.
    /// </summary>
    public static async Task<string?> Export(Window owner, ModelState state, Settings settings, string suggestedName)
    {
        (string Label, string Extension)[] formats = [("3MF — 3D printing (recommended)", ".3mf"), ("STL — 3D printing", ".stl"), ("STEP — other CAD", ".step")];
        (string Label, string Name)[] qualities =
        [
            ("Draft (0.1 mm)", "draft"),
            ("Normal (0.01 mm)", "normal"),
            ("Fine (0.002 mm)", "fine"),
        ];
        var format = new ComboBox { ItemsSource = formats.Select(f => f.Label).ToList(), HorizontalAlignment = HorizontalAlignment.Stretch };
        format.SelectedIndex = Math.Max(0, Array.FindIndex(formats, f => f.Extension == settings.ExportFormat));
        var quality = new ComboBox { ItemsSource = qualities.Select(q => q.Label).ToList(), HorizontalAlignment = HorizontalAlignment.Stretch };
        quality.SelectedIndex = Math.Max(0, Array.FindIndex(qualities, q => q.Name == settings.ExportQuality));
        var separate = new CheckBox { Content = "One file per body", IsChecked = settings.ExportSeparateFiles };
        var bodies = state.Bodies.Select(b => new CheckBox
        {
            Content = $"{b.Name}  ({Ui.Mm(b.Shape.Bounds.Size.X)} × {Ui.Mm(b.Shape.Bounds.Size.Y)} × {Ui.Mm(b.Shape.Bounds.Size.Z)} mm)",
            IsChecked = true,
            Tag = b.Id,
        }).ToList();
        void Update()
        {
            var mesh = format.SelectedIndex is 0 or 1;
            quality.IsEnabled = mesh;
            separate.IsEnabled = bodies.Count > 1;
        }
        format.SelectionChanged += (_, _) => Update();
        Update();

        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Ui.HeaderBrush, FontSize = 12 };
        var export = Button("Export…", primary: true);
        var cancel = Button("Close");
        var panel = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Ui.Header("Format"), format,
                Ui.Header("Mesh quality (largest deviation from the true surface)"), quality,
                Ui.Header("Bodies"),
                BodyList(bodies),
                separate,
                status,
                Buttons(export, cancel),
            },
        };
        var window = Frame("Export", panel, 460);
        string? message = null;
        cancel.Click += (_, _) => window.Close();
        export.Click += async (_, _) =>
        {
            var chosen = bodies.Where(b => b.IsChecked == true).Select(b => (string)b.Tag!).ToList();
            if (chosen.Count == 0)
            {
                status.Text = "Select at least one body.";
                return;
            }
            var (label, extension) = formats[Math.Max(format.SelectedIndex, 0)];
            settings.ExportFormat = extension;
            settings.ExportQuality = qualities[Math.Max(quality.SelectedIndex, 0)].Name;
            settings.ExportSeparateFiles = separate.IsChecked == true;
            settings.Save();
            var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export to",
                DefaultExtension = extension.TrimStart('.'),
                FileTypeChoices = [new(label) { Patterns = [$"*{extension}"] }],
                SuggestedFileName = suggestedName + extension,
            });
            if (file?.TryGetLocalPath() is not { } path)
            {
                return;
            }
            if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                path += extension;
            }
            export.IsEnabled = false;
            status.Text = "Exporting…";
            try
            {
                var options = new ExportOptions
                {
                    Quality = MeshQuality.Named(settings.ExportQuality),
                    Bodies = chosen,
                    SeparateFiles = settings.ExportSeparateFiles,
                };
                var files = await Task.Run(() => Exporter.Export(state, path, options));
                var leaky = files.Where(f => f.Triangles > 0 && !f.Watertight).ToList();
                message = $"Exported {string.Join(", ", files.Select(f => Path.GetFileName(f.Path)))}" +
                    (files.Sum(f => f.Triangles) is var t and > 0 ? $" ({t:N0} triangles)" : "") +
                    (leaky.Count > 0 ? $"; warning: {string.Join(", ", leaky.Select(f => Path.GetFileName(f.Path)))} not watertight." : ".");
                window.Close();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ModelException or Kernel.KernelException)
            {
                status.Text = $"Export failed: {e.Message}";
                export.IsEnabled = true;
            }
        };
        await window.ShowDialog(owner);
        return message;
    }

    private static StackPanel BodyList(IEnumerable<Control> items)
    {
        var list = new StackPanel();
        list.Children.AddRange(items);
        return list;
    }

    /// <summary>The keyboard shortcuts, grouped by menu.</summary>
    public static Task Shortcuts(Window owner, IEnumerable<(string Menu, string Command, string Gesture)> commands)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 8) };
        void Row(Control a, Control b)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(a, row);
            Grid.SetRow(b, row);
            Grid.SetColumn(b, 1);
            grid.Children.Add(a);
            grid.Children.Add(b);
        }
        foreach (var group in commands.Where(c => c.Gesture.Length > 0).GroupBy(c => c.Menu))
        {
            Row(Ui.Header(group.Key), new Panel());
            foreach (var (_, command, gesture) in group)
            {
                Row(new TextBlock { Text = gesture, FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, 2, 24, 2) },
                    new TextBlock { Text = command, Margin = new Thickness(0, 2) });
            }
        }
        var close = Button("Close", primary: true);
        var panel = new StackPanel
        {
            Children =
            {
                new ScrollViewer { Content = grid, MaxHeight = 520 },
                new TextBlock
                {
                    Text = $"Change shortcuts in the \"shortcuts\" section of {Settings.FilePath}, e.g. \"Extrude\": \"Ctrl+E\" (restart to apply). Sketch tools: see the sketch toolbar's tooltips.",
                    TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Ui.HeaderBrush,
                },
                Buttons(close),
            },
        };
        var window = Frame("Keyboard shortcuts", panel, 460);
        close.Click += (_, _) => window.Close();
        return window.ShowDialog(owner);
    }

    /// <summary>What's new after an update (CheeseSolutions.Avalonia <see cref="WhatsNewView"/>): the release notes and "Got it".</summary>
    public static Window WhatsNew(UpdateBannerViewModel updates) => new()
    {
        Title = updates.WhatsNewTitle,
        Width = 560,
        Height = 520,
        MinWidth = 360,
        MinHeight = 240,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        ShowInTaskbar = false,
        Content = new Border { Background = Ui.PanelBackground, Child = new WhatsNewView { DataContext = updates } },
    };

    /// <summary>
    /// Edits settings; returns true when saved. Updates: "Check for updates at start" and "Nightly builds" are saved with
    /// the rest; "Check now" checks at once and offers what it finds in the update banner.
    /// </summary>
    public static async Task<bool> EditSettings(Window owner, Settings settings, UpdateBannerViewModel updates)
    {
        var autosave = new NumericUpDown { Minimum = 0, Maximum = 3600, Increment = 30, Value = settings.AutosaveSeconds, FormatString = "0", HorizontalAlignment = HorizontalAlignment.Stretch };
        var grid = new CheckBox { Content = "Show the grid", IsChecked = settings.ShowGrid };
        var ortho = new CheckBox { Content = "Orthographic projection", IsChecked = settings.Orthographic };
        var checkOnStart = new CheckBox { Content = "Check for updates at start", IsChecked = updates.CheckOnStart };
        // Untouched, an install follows the builds it came from (a nightly stays on nightlies).
        var followsNightlies = updates.NightlyBuilds;
        var nightlies = new CheckBox
        {
            Content = "Nightly builds (from the next start)",
            IsChecked = followsNightlies,
            IsVisible = updates.CanChooseNightlies,
        };
        ToolTip.SetTip(nightlies, "Daily builds of what is new, before it is released. Going back waits for a release newer than the nightly.");
        var checkNow = new Button { Content = "Check now", Command = updates.CheckNowCommand, IsVisible = updates.CanCheck };
        var updateStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Ui.HeaderBrush, VerticalAlignment = VerticalAlignment.Center };
        void ShowUpdateStatus() => updateStatus.Text = updates.StatusText ?? updates.ModeText;
        void OnUpdatesChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowUpdateStatus();
        updates.PropertyChanged += OnUpdatesChanged;
        ShowUpdateStatus();
        var checkRow = new DockPanel { Children = { checkNow, updateStatus } };
        DockPanel.SetDock(checkNow, Dock.Left);
        updateStatus.Margin = new Thickness(checkNow.IsVisible ? 8 : 0, 0, 0, 0);
        var mouse = new ComboBox
        {
            ItemsSource = new[] { "Middle-drag orbits, right-drag pans", "Fusion 360: middle-drag pans, Shift+middle orbits" },
            SelectedIndex = settings.Mouse == "fusion" ? 1 : 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        // The theme switches while choosing (a preview); Cancel goes back to the saved one.
        var theme = new ComboBox
        {
            ItemsSource = CheeseTheme.Choices,
            SelectedItem = CheeseTheme.Choices.Contains(settings.Theme) ? settings.Theme : CheeseTheme.System,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        theme.SelectionChanged += (_, _) => AppTheme.Current.Preview(theme.SelectedItem as string);
        var save = Button("Save", primary: true);
        var cancel = Button("Cancel");
        var saved = false;
        var panel = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Ui.Header("Theme"), theme,
                Ui.Header("Autosave unsaved work every (seconds, 0 = off)"), autosave,
                Ui.Header("Mouse"), mouse,
                Ui.Header("Viewport at start"), grid, ortho,
                Ui.Header("Updates"), checkOnStart, nightlies, checkRow,
                new TextBlock { Text = $"Settings file: {Settings.FilePath}", TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Ui.HeaderBrush },
                Buttons(save, cancel),
            },
        };
        var window = Frame("Settings", panel);
        cancel.Click += (_, _) => window.Close();
        save.Click += (_, _) =>
        {
            settings.AutosaveSeconds = (int)(autosave.Value ?? 60);
            settings.ShowGrid = grid.IsChecked == true;
            settings.Orthographic = ortho.IsChecked == true;
            updates.CheckOnStart = checkOnStart.IsChecked == true;
            if (nightlies.IsChecked == true != followsNightlies)
            {
                updates.NightlyBuilds = nightlies.IsChecked == true;
            }
            settings.Mouse = mouse.SelectedIndex == 1 ? "fusion" : "orbit-middle";
            settings.Theme = theme.SelectedItem as string ?? CheeseTheme.System;
            AppTheme.Current.Select(settings.Theme);
            settings.Save();
            saved = true;
            window.Close();
        };
        await window.ShowDialog(owner);
        updates.PropertyChanged -= OnUpdatesChanged;
        if (!saved)
        {
            AppTheme.Current.Preview(null);
        }
        return saved;
    }
}
