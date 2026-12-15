using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using CheeseCAD.Model;
using CheeseCAD.Model.Expressions;
using CheeseSolutions.Avalonia;

namespace CheeseCAD.App;

/// <summary>
/// Editable parameter table: name, expression, value. Rows stay in place across rebuilds, so the focus and text
/// being typed survive them. Dragging a name reorders.
/// </summary>
public sealed class ParametersPanel : UserControl
{
    private const double DragThreshold = 4;

    private readonly StackPanel _list = new();
    private readonly List<Row> _rows = [];
    private readonly TextBlock _problem = new() { Foreground = Ui.ErrorBrush, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(8, 4, 8, 0), IsVisible = false };
    private readonly TextBox _newName;
    private readonly TextBox _newExpression;
    private readonly ReferenceSuggestions _newSuggestions;
    private DesignSession? _session;
    private ParameterValues _values = ParameterValues.Empty;
    private bool _updating;

    // What is wrong now, besides the rows' own problems; the text under the table is made from these.
    private string? _documentProblem;
    private string? _newProblem;
    private string? _notice;

    public ParametersPanel()
    {
        _newName = Box("name");
        _newName.MinWidth = 70;
        _newExpression = Box("= expression, Enter to add");
        _newSuggestions = new ReferenceSuggestions(_newExpression, () => Referable(_newName.Text?.Trim() ?? ""));
        var check = _newSuggestions.AfterTyping(() => SetNewProblem(NewProblem()));
        foreach (var box in new[] { _newName, _newExpression })
        {
            box.TextChanged += (_, _) =>
            {
                check.Stop();
                // Not for the app clearing the boxes.
                if (box.IsFocused)
                {
                    check.Start();
                }
            };
        }
        _newName.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _newExpression.Focus();
                e.Handled = true;
            }
            CancelNewOnEscape(e);
        };
        _newExpression.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                AddNew();
                e.Handled = true;
            }
            CancelNewOnEscape(e);
        };
        var newRow = RowGrid(_newName, _newSuggestions.View, null);
        newRow.Margin = new Thickness(0, 3, 0, 0);
        Grid.SetColumnSpan(_newSuggestions.View, 2);
        var table = new StackPanel { Margin = new Thickness(8, 0), Children = { _list, newRow } };
        Grid.SetIsSharedSizeScope(table, true);
        Content = new StackPanel { Children = { Ui.Header("Parameters"), table, _problem } };
    }

    /// <summary>Reports problems with an edit (e.g. a bad expression).</summary>
    public event Action<string>? Message;

    /// <summary>Editing was cancelled: the focus can go back to the view.</summary>
    public event Action? Left;

    public void Update(DesignSession session)
    {
        // Removing a row takes the focus from its box; that must not commit the text in it.
        _updating = true;
        try
        {
            if (_session != session)
            {
                _session = session;
                _rows.Clear();
                _list.Children.Clear();
                ClearNew();
            }
            string? error = null;
            try
            {
                _values = session.Document.EvaluateParameters();
            }
            catch (Exception e) when (e is ModelException or ExpressionException)
            {
                _values = ParameterValues.Empty;
                error = e.Message;
            }

            var parameters = session.Document.Parameters;
            foreach (var gone in _rows.Where(r => parameters.All(p => p.Name != r.Name)).ToList())
            {
                _rows.Remove(gone);
                _list.Children.Remove(gone.View);
            }
            for (var i = 0; i < parameters.Count; i++)
            {
                var row = _rows.Find(r => r.Name == parameters[i].Name);
                if (row is null)
                {
                    row = new Row(this, parameters[i].Name);
                    _rows.Add(row);
                    _list.Children.Insert(i, row.View);
                }
                else if (_list.Children.IndexOf(row.View) is var at && at != i)
                {
                    _list.Children.Move(at, i);
                }
                row.Show(parameters[i], _values);
            }
            _documentProblem = error;
            _notice = null;
            ShowProblems();
        }
        finally
        {
            _updating = false;
        }
    }

    private static TextBox Box(string? placeholder = null) => new()
    {
        PlaceholderText = placeholder,
        MinHeight = 24,
        FontSize = 12,
        Padding = new Thickness(4, 1),
        Margin = new Thickness(0, 1),
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    /// <summary>A table row; the name and value columns are as wide as their widest cell in any row.</summary>
    private static Grid RowGrid(Control name, Control expression, Control? value)
    {
        var grid = new Grid
        {
            Background = Brushes.Transparent,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto) { SharedSizeGroup = "name" },
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto) { SharedSizeGroup = "value" },
            },
            Children = { name, expression },
        };
        name.Margin = new Thickness(0, 1, 8, 1);
        Grid.SetColumn(expression, 1);
        if (value is not null)
        {
            Grid.SetColumn(value, 2);
            grid.Children.Add(value);
        }
        return grid;
    }

    /// <summary>Shows under the table everything that is wrong now.</summary>
    private void ShowProblems()
    {
        var problems = _rows.Select(r => r.Problem).Append(_newProblem).Append(_notice).Append(_documentProblem).OfType<string>().Distinct().ToList();
        _problem.Text = string.Join("\n", problems);
        _problem.IsVisible = problems.Count > 0;
    }

    private void SetNewProblem(string? problem)
    {
        _newProblem = problem;
        _notice = null;
        ShowProblems();
    }

    /// <summary>Says why something can't be done, until the next change.</summary>
    private void Report(string problem)
    {
        _notice = problem;
        ShowProblems();
        Message?.Invoke(problem);
    }

    private IReadOnlyList<(string Name, string Value)> Referable(string name) =>
        _session is null ? [] : ReferenceSuggestions.Parameters(_session.Document, name);

    private string ValueText(string name) => _values.All.TryGetValue(name, out var value) ? value.ToString() : "?";

    // ---------------------------------------------------------------- the row that adds one

    private void ClearNew()
    {
        _newName.Text = "";
        _newExpression.Text = "";
        SetNewProblem(null);
    }

    /// <summary>What is wrong with the row so far, leaving out what isn't typed yet.</summary>
    private string? NewProblem()
    {
        var name = _newName.Text?.Trim() ?? "";
        var expression = _newExpression.Text?.Trim() ?? "";
        if (name.Length > 0 && NameProblem(name) is { } problem)
        {
            return problem;
        }
        try
        {
            if (expression.Length > 0)
            {
                _session!.Document.EvaluateParameters().Evaluate(expression);
            }
            return null;
        }
        catch (Exception e) when (e is ModelException or ExpressionException)
        {
            return e.Message;
        }
    }

    private void CancelNewOnEscape(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !e.Handled)
        {
            ClearNew();
            Left?.Invoke();
            e.Handled = true;
        }
    }

    private void AddNew()
    {
        var name = _newName.Text?.Trim() ?? "";
        var expression = _newExpression.Text?.Trim() ?? "";
        if (NameProblem(name) is { } problem)
        {
            SetNewProblem(problem);
            Message?.Invoke(problem);
            _newName.Focus();
            return;
        }
        if (Change($"Add {name}", name, expression.Length == 0 ? "0 mm" : expression) is { } wrong)
        {
            SetNewProblem(wrong);
            return;
        }
        // Ready for the next one.
        ClearNew();
        _newName.Focus();
    }

    // ---------------------------------------------------------------- edits

    private string? NameProblem(string name) =>
        !ParameterEvaluator.IsValidName(name) ? $"'{name}' isn't a valid parameter name."
        : _session!.Document.Parameters.Any(p => p.Name == name) ? $"There already is a parameter '{name}'."
        : null;

    private void Rename(string name, string newName)
    {
        if (NameProblem(newName) is { } problem)
        {
            Report(problem);
            return;
        }
        _session!.Edit($"Rename {name} to {newName}", d => d.RenameParameter(name, newName));
        Update(_session);
    }

    private void Delete(string name)
    {
        var session = _session!;
        if (session.Document.ParameterUsers(name) is { Count: > 0 } users)
        {
            Report($"Can't delete {name}: {string.Join(", ", users)} use{(users.Count == 1 ? "s" : "")} it.");
            return;
        }
        session.Edit($"Delete {name}", d => d.RemoveParameter(name));
    }

    private void Move(string name, int index)
    {
        var session = _session!;
        var from = session.Document.Parameters.FindIndex(p => p.Name == name);
        if (from >= 0 && index != from && index >= 0 && index < session.Document.Parameters.Count)
        {
            session.Edit($"Move {name}", d => d.MoveParameter(name, index));
            Update(session);
        }
    }

    /// <summary>Why <paramref name="name"/> can't be <paramref name="expression"/> (syntax, unknown names, cycles, units), or null.</summary>
    private string? ExpressionProblem(string name, string expression)
    {
        try
        {
            var trial = new Parameter { Name = name, Expression = expression };
            ParameterEvaluator.Evaluate([.. _session!.Document.Parameters.Where(p => p.Name != name), trial]);
            return null;
        }
        catch (Exception e) when (e is ModelException or ExpressionException)
        {
            // Some messages name the parameter already.
            return e.Message.StartsWith("Parameter", StringComparison.Ordinal) ? e.Message : $"{name}: {e.Message}";
        }
    }

    /// <summary>Applies an expression; or, if it doesn't work, leaves the document alone and returns why.</summary>
    private string? Change(string undoName, string name, string expression)
    {
        var session = _session!;
        // Validate first so a bad expression never reaches the document.
        if (ExpressionProblem(name, expression) is { } problem)
        {
            Message?.Invoke(problem);
            return problem;
        }
        session.Edit(undoName, d => d.SetParameter(name, expression));
        Update(session);
        return null;
    }

    // ---------------------------------------------------------------- rows

    private sealed class Row
    {
        private readonly ParametersPanel _panel;
        private readonly ContentControl _nameCell = new() { VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _label;
        private readonly TextBox _box = Box();
        private readonly DispatcherTimer _check;
        private readonly TextBlock _value;
        private readonly Control _warning = Icons.Make("warning", 16, Ui.ErrorBrush);
        private string _expression = "";
        private string _result = "";
        private Point? _pressedAt;
        private bool _dragging;

        public Row(ParametersPanel panel, string name)
        {
            _panel = panel;
            Name = name;
            _label = new TextBlock
            {
                Text = name,
                MaxWidth = 130,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.SizeNorthSouth),
            };
            _value = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                FontSize = 12,
                Foreground = AppTheme.Brush(ThemeKeys.TextMuted),
            };
            _nameCell.Content = _label;
            _box.MinWidth = 60;
            var suggestions = new ReferenceSuggestions(_box, () => panel.Referable(name));
            _check = suggestions.AfterTyping(Check);
            _box.TextChanged += (_, _) =>
            {
                _check.Stop();
                if (_box.IsFocused)
                {
                    _check.Start();
                }
            };
            _warning.Margin = new Thickness(8, 0, 0, 0);
            _warning.VerticalAlignment = VerticalAlignment.Center;
            _warning.HorizontalAlignment = HorizontalAlignment.Left;
            View = RowGrid(_nameCell, suggestions.View, new Panel { Background = Brushes.Transparent, Children = { _value, _warning } });

            _label.DoubleTapped += (_, e) =>
            {
                StartRename();
                e.Handled = true;
            };
            HookDrag();
            _label.ContextMenu = new ContextMenu
            {
                Items =
                {
                    Item("Rename", StartRename),
                    Item("Move up", () => panel.Move(name, Index - 1)),
                    Item("Move down", () => panel.Move(name, Index + 1)),
                    Item("Delete", () => panel.Delete(name)),
                },
            };

            _box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    if (Commit())
                    {
                        _box.SelectAll();
                    }
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    Revert();
                    panel.Left?.Invoke();
                    e.Handled = true;
                }
            };
            _box.LostFocus += (_, _) =>
            {
                if (!panel._updating)
                {
                    Commit();
                }
            };
        }

        public string Name { get; }

        public Control View { get; }

        /// <summary>Why the expression in the box doesn't work, if it doesn't.</summary>
        public string? Problem { get; private set; }

        private int Index => _panel._list.Children.IndexOf(View);

        public void Show(Parameter parameter, ParameterValues values)
        {
            // Text being typed or still to be corrected stays; anything else follows the document (e.g. undo).
            var edited = Problem is not null || (_box.Text != _expression && _box.IsFocused);
            _expression = parameter.Expression.Text;
            if (!edited)
            {
                Revert();
            }
            var value = _panel.ValueText(Name);
            _result = value.Replace(" ", "", StringComparison.Ordinal) == _expression.Replace(" ", "", StringComparison.Ordinal) ? "" : value;
            MarkWrong(Problem);
            ToolTip.SetTip(_label, $"{Name}{(parameter.Comment is null ? "" : $": {parameter.Comment}")}\nDouble-click to rename, drag to reorder");
        }

        private static MenuItem Item(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            return item;
        }

        private void Revert()
        {
            if (_box.Text != _expression)
            {
                _box.Text = _expression;
            }
            _check.Stop();
            MarkWrong(null);
        }

        /// <summary>Shows a warning in place of the value while the box holds an expression that doesn't work.</summary>
        private void MarkWrong(string? problem)
        {
            Problem = problem;
            _value.Text = _result;
            _value.Opacity = problem is null ? 1 : 0;
            _warning.IsVisible = problem is not null;
            ToolTip.SetTip(_value.Parent as Control ?? _value, problem is null ? null : $"{problem}\nStill {_expression}. Esc in the box brings it back.");
            _panel.ShowProblems();
        }

        /// <summary>Says whether what's typed so far works, without applying it.</summary>
        private void Check()
        {
            var text = _box.Text?.Trim() ?? "";
            _panel._notice = null;
            MarkWrong(text.Length == 0 || text == _expression ? null : _panel.ExpressionProblem(Name, text));
        }

        /// <summary>Applies the typed expression; a bad one stays in the box, marked, to be corrected.</summary>
        private bool Commit()
        {
            _check.Stop();
            var text = _box.Text?.Trim() ?? "";
            if (text.Length == 0 || text == _expression)
            {
                Revert();
                return true;
            }
            if (_panel.Change($"Change {Name}", Name, text) is { } problem)
            {
                MarkWrong(problem);
                return false;
            }
            // The panel has updated to the new expression by now.
            Revert();
            return true;
        }

        private void StartRename()
        {
            var box = Box();
            box.Text = Name;
            box.MinWidth = 70;
            var done = false;
            void Finish(bool keep)
            {
                if (done)
                {
                    return;
                }
                done = true;
                _nameCell.Content = _label;
                var text = box.Text?.Trim() ?? "";
                if (keep && text.Length > 0 && text != Name)
                {
                    _panel.Rename(Name, text);
                }
            }
            box.KeyDown += (_, e) =>
            {
                if (e.Key is Key.Enter or Key.Escape)
                {
                    Finish(e.Key == Key.Enter);
                    _panel.Left?.Invoke();
                    e.Handled = true;
                }
            };
            box.LostFocus += (_, _) => Finish(!_panel._updating);
            _nameCell.Content = box;
            Dispatcher.UIThread.Post(() =>
            {
                box.Focus();
                box.SelectAll();
            }, DispatcherPriority.Loaded);
        }

        /// <summary>Dragging the name moves the row as it goes; releasing keeps it there.</summary>
        private void HookDrag()
        {
            var list = _panel._list;
            _label.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(_label).Properties.IsLeftButtonPressed && e.ClickCount == 1)
                {
                    _pressedAt = e.GetPosition(list);
                    e.Pointer.Capture(_label);
                }
            };
            _label.PointerMoved += (_, e) =>
            {
                if (_pressedAt is not { } from)
                {
                    return;
                }
                var y = e.GetPosition(list).Y;
                if (!_dragging && Math.Abs(y - from.Y) > DragThreshold)
                {
                    _dragging = true;
                    View.Opacity = 0.6;
                }
                var slot = list.Children.Count(c => c != View && c.Bounds.Center.Y < y);
                if (_dragging && slot != Index)
                {
                    list.Children.Move(Index, slot);
                }
            };
            _label.PointerReleased += (_, e) =>
            {
                var moved = _dragging;
                EndDrag();
                e.Pointer.Capture(null);
                if (moved)
                {
                    _panel.Move(Name, Index);
                }
            };
            _label.PointerCaptureLost += (_, _) =>
            {
                // Interrupted, not released: back to the document's order.
                if (_dragging)
                {
                    EndDrag();
                    _panel.Update(_panel._session!);
                }
            };
        }

        private void EndDrag()
        {
            _pressedAt = null;
            _dragging = false;
            View.Opacity = 1;
        }
    }
}
