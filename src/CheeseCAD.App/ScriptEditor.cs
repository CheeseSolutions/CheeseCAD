using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Rendering;
using Microsoft.CodeAnalysis.Completion;

namespace CheeseCAD.App;

/// <summary>
/// Code editor for a script feature: C# highlighting, Roslyn completion (with docs) and
/// live diagnostics. Run (Ctrl+Enter) hands the code to the feature, which rebuilds.
/// </summary>
public sealed class ScriptEditorWindow : Window
{
    private readonly TextEditor _editor;
    private readonly ListBox _problems = new() { MaxHeight = 120, FontSize = 12 };
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = Ui.HeaderBrush, VerticalAlignment = VerticalAlignment.Center };
    private readonly DiagnosticRenderer _underlines = new();
    private readonly DispatcherTimer _diagnoseTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly Action<string> _run;
    private CompletionWindow? _completion;
    private string _lastRun;
    private int _requests;

    public ScriptEditorWindow(string title, string code, Action<string> run)
    {
        _run = run;
        _lastRun = code;
        Title = $"{title} — script";
        Width = 860;
        Height = 640;
        _editor = new TextEditor
        {
            Text = code,
            ShowLineNumbers = true,
            FontFamily = MonospaceFont(),
            FontSize = 13,
            SyntaxHighlighting = DarkCSharp(),
            Background = new SolidColorBrush(Color.FromRgb(28, 30, 34)),
            Foreground = new SolidColorBrush(Color.FromRgb(220, 222, 228)),
            LineNumbersForeground = new SolidColorBrush(Color.FromRgb(110, 115, 125)),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        _editor.Options.ConvertTabsToSpaces = true;
        _editor.Options.IndentationSize = 4;
        _editor.Options.HighlightCurrentLine = true;
        _editor.TextArea.TextView.BackgroundRenderers.Add(_underlines);
        _editor.TextArea.TextEntered += (_, e) =>
        {
            if (e.Text is [var c] && (c == '.' || (char.IsLetter(c) && _completion is null)))
            {
                _ = Complete(c);
            }
        };
        _editor.TextChanged += (_, _) =>
        {
            _diagnoseTimer.Stop();
            _diagnoseTimer.Start();
            _status.Text = _editor.Text == _lastRun ? "" : "Edited — Ctrl+Enter runs it";
        };
        _diagnoseTimer.Tick += (_, _) =>
        {
            _diagnoseTimer.Stop();
            _ = Diagnose();
        };
        _problems.SelectionChanged += (_, _) =>
        {
            if (_problems.SelectedItem is ListBoxItem { Tag: ScriptDiagnostic d })
            {
                _editor.CaretOffset = Math.Min(d.Start, _editor.Document.TextLength);
                _editor.TextArea.Caret.BringCaretToView();
                _editor.Focus();
            }
        };

        var runButton = new Button { Content = "Run (Ctrl+Enter)" };
        runButton.Classes.Add("accent");
        runButton.Click += (_, _) => Run();
        var close = new Button { Content = "Close" };
        close.Click += (_, _) => Close();
        var help = new TextBlock
        {
            Text = "Add(shape) outputs geometry. Inputs: Length(\"name\", 10), Angle(\"name\", 45), Count(\"name\", 3), Number(...) — set them in the feature dialog. " +
                   "Shapes: Shape.Box/Cylinder/Cone, a.Fuse(b), a.Cut(b), s.Transformed(Transform3.Rotation(...)); V(x, y, z); Body(\"f2\"). Ctrl+Space completes.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = Ui.HeaderBrush,
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { runButton, close } };
        var bottom = new DockPanel { Margin = new Thickness(0, 6, 0, 0), Children = { buttons, _status } };
        DockPanel.SetDock(buttons, Dock.Right);
        var root = new DockPanel { Margin = new Thickness(8) };
        foreach (var (control, dock) in new (Control, Dock)[] { (help, Dock.Top), (bottom, Dock.Bottom), (_problems, Dock.Bottom) })
        {
            DockPanel.SetDock(control, dock);
            root.Children.Add(control);
        }
        help.Margin = new Thickness(0, 0, 0, 6);
        root.Children.Add(new Border { BorderBrush = Brushes.Black, BorderThickness = new Thickness(1), Child = _editor });
        Content = root;
        Background = Ui.PanelBackground;

        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                Run();
                e.Handled = true;
            }
            else if (e.Key == Key.Space && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                _ = Complete(null);
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            _editor.Focus();
            _ = Diagnose();
        };
        Closing += (_, _) =>
        {
            // Keep the work: closing runs edits that weren't run yet.
            if (_editor.Text != _lastRun)
            {
                Run();
            }
        };
    }

    public string Code => _editor.Text;

    private static readonly string[] PreferredFonts =
        ["JetBrains Mono", "Fira Code", "Cascadia Mono", "Source Code Pro", "Hack", "DejaVu Sans Mono", "Adwaita Mono", "Liberation Mono", "Noto Sans Mono", "Consolas", "Menlo"];

    /// <summary>The first installed of the usual programming fonts.</summary>
    private static FontFamily MonospaceFont()
    {
        var installed = FontManager.Current.SystemFonts.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new FontFamily(PreferredFonts.FirstOrDefault(installed.Contains) ?? "monospace");
    }

    private static IHighlightingDefinition? _darkCSharp;

    /// <summary>The C# highlighting recoloured for a dark background (VS Code-like).</summary>
    private static IHighlightingDefinition? DarkCSharp()
    {
        if (_darkCSharp is not null || HighlightingManager.Instance.GetDefinition("C#") is not { } definition)
        {
            return _darkCSharp;
        }
        foreach (var color in definition.NamedHighlightingColors)
        {
            var name = color.Name ?? "";
            var rgb = name switch
            {
                _ when name.Contains("Comment", StringComparison.Ordinal) => Color.FromRgb(106, 153, 85),
                _ when name.Contains("String", StringComparison.Ordinal) || name == "Char" => Color.FromRgb(206, 145, 120),
                _ when name.Contains("Number", StringComparison.Ordinal) => Color.FromRgb(181, 206, 168),
                "MethodCall" => Color.FromRgb(220, 220, 170),
                "Preprocessor" => Color.FromRgb(155, 155, 155),
                "Punctuation" => Color.FromRgb(212, 212, 212),
                _ when name.Contains("Keyword", StringComparison.Ordinal) || name is "Modifiers" or "Visibility" or "TrueFalse" or "GetSetAddRemove" or "ParameterModifiers"
                    => Color.FromRgb(86, 156, 214),
                _ => Color.FromRgb(156, 220, 254),
            };
            color.Foreground = new SimpleHighlightingBrush(rgb);
            color.Background = null;
        }
        return _darkCSharp = definition;
    }

    private void Run()
    {
        _lastRun = _editor.Text;
        _status.Text = "Running…";
        _run(_lastRun);
    }

    /// <summary>Called by the dialog after a build: the feature's error, if any.</summary>
    public void ShowResult(string? error) =>
        _status.Text = _editor.Text != _lastRun ? "Edited — Ctrl+Enter runs it" : error is null ? "✓ Built" : $"✖ {error}";

    private async Task Diagnose()
    {
        var code = _editor.Text;
        IReadOnlyList<ScriptDiagnostic> diagnostics;
        try
        {
            diagnostics = await ScriptServices.Shared.DiagnoseAsync(code);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            return;
        }
        if (code != _editor.Text)
        {
            return;
        }
        _underlines.Diagnostics = diagnostics;
        _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        _problems.ItemsSource = diagnostics.Select(d => new ListBoxItem
        {
            Content = $"{(d.IsError ? "✖" : "⚠")} line {d.Line}: {d.Message}",
            Foreground = d.IsError ? Ui.ErrorBrush : Ui.WarningBrush,
            Tag = d,
        }).ToList();
        _problems.IsVisible = diagnostics.Count > 0;
    }

    private async Task Complete(char? typed)
    {
        var request = ++_requests;
        var code = _editor.Text;
        var caret = _editor.CaretOffset;
        IReadOnlyList<CompletionItem> items;
        Microsoft.CodeAnalysis.Text.TextSpan span;
        try
        {
            (items, span) = await ScriptServices.Shared.CompleteAsync(code, caret, typed);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            return;
        }
        // Stale (the user kept typing) or nothing to offer.
        if (request != _requests || items.Count == 0 || _editor.Text != code)
        {
            return;
        }
        _completion?.Close();
        var window = new CompletionWindow(_editor.TextArea)
        {
            StartOffset = Math.Min(span.Start, _editor.Document.TextLength),
            EndOffset = _editor.CaretOffset,
            CloseWhenCaretAtBeginning = true,
        };
        foreach (var item in items.OrderBy(i => i.SortText, StringComparer.Ordinal))
        {
            window.CompletionList.CompletionData.Add(new CompletionData(item, code));
        }
        window.Closed += (_, _) =>
        {
            if (_completion == window)
            {
                _completion = null;
            }
        };
        _completion = window;
        window.Show();
        // Preselect what was typed so far.
        if (span.Length > 0)
        {
            window.CompletionList.SelectItem(code.Substring(span.Start, Math.Min(span.Length, code.Length - span.Start)));
        }
    }

    private sealed class CompletionData(CompletionItem item, string code) : ICompletionData
    {
        private string? _description;

        public IImage? Image => null;
        public string Text => item.FilterText;
        public object Content => item.DisplayTextPrefix + item.DisplayText + item.DisplayTextSuffix + (item.InlineDescription.Length > 0 ? "  " + item.InlineDescription : "");

        public object Description
        {
            get
            {
                if (_description is null)
                {
                    _description = item.DisplayText;
                    _ = Load();
                }
                return _description;
            }
        }

        private async Task Load()
        {
            try
            {
                _description = await ScriptServices.Shared.DescribeAsync(code, item);
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException)
            {
            }
        }

        public double Priority => item.Rules.MatchPriority;

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs) =>
            textArea.Document.Replace(completionSegment, item.DisplayText);
    }

    /// <summary>Squiggly underlines under errors (red) and warnings (yellow).</summary>
    private sealed class DiagnosticRenderer : IBackgroundRenderer
    {
        private static readonly IPen Error = new Pen(new SolidColorBrush(Color.FromRgb(240, 80, 70)), 1.2);
        private static readonly IPen Warning = new Pen(new SolidColorBrush(Color.FromRgb(230, 180, 60)), 1.2);

        public IReadOnlyList<ScriptDiagnostic> Diagnostics { get; set; } = [];
        public KnownLayer Layer => KnownLayer.Selection;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid)
            {
                return;
            }
            var length = textView.Document.TextLength;
            foreach (var d in Diagnostics)
            {
                var start = Math.Min(d.Start, length);
                var end = Math.Min(d.Start + Math.Max(d.Length, 1), length);
                if (end <= start)
                {
                    (start, end) = (Math.Max(0, start - 1), start);
                }
                var segment = new TextSegment { StartOffset = start, EndOffset = end };
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                {
                    var geometry = new StreamGeometry();
                    using (var g = geometry.Open())
                    {
                        var y = rect.Bottom - 1;
                        g.BeginFigure(new Point(rect.Left, y), false);
                        for (var x = rect.Left; x < rect.Right; x += 3)
                        {
                            g.LineTo(new Point(x + 1.5, y - 2));
                            g.LineTo(new Point(x + 3, y));
                        }
                        g.EndFigure(false);
                    }
                    drawingContext.DrawGeometry(null, d.IsError ? Error : Warning, geometry);
                }
            }
        }
    }
}
