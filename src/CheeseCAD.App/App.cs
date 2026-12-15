using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using CheeseSolutions.Avalonia;

namespace CheeseCAD.App;

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://CheeseCAD.App/"))
        {
            Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml"),
        });
        Styles.AddRange(ButtonStyles());
        // The suite theme (CheeseSolutions.Avalonia): the saved choice, System by default.
        AppTheme.Start(this, Settings.Load().Theme);
        // Keys such as Esc also arrive as text (a control character), which a text box would insert as a symbol.
        InputElement.TextInputEvent.AddClassHandler<TextBox>(
            (_, e) => e.Handled |= e.Text is { Length: > 0 } text && text.All(char.IsControl), RoutingStrategies.Tunnel);
    }

    /// <summary>
    /// The <c>primary</c> (accent) and <c>flat</c> button classes the suite's shared controls use (CheeseSolutions.Avalonia
    /// update banner and What's new).
    /// </summary>
    private static Style[] ButtonStyles()
    {
        static Style On(Func<Selector?, Selector> selector, params Setter[] setters)
        {
            var style = new Style(selector);
            foreach (var setter in setters)
            {
                style.Setters.Add(setter);
            }
            return style;
        }
        static Setter Use(AvaloniaProperty property, string key) => new(property, new DynamicResourceExtension(key));
        static Selector Classed(Selector? x, string name) => x.OfType<Button>().Class(name);
        var padding = new Setter(TemplatedControl.PaddingProperty, new Thickness(12, 4));
        return
        [
            On(x => Classed(x, "primary"), Use(TemplatedControl.BackgroundProperty, ThemeKeys.Accent),
                Use(TemplatedControl.ForegroundProperty, ThemeKeys.AccentForeground), padding),
            On(x => Classed(x, "primary").Class(":pointerover").Template().OfType<ContentPresenter>(),
                Use(ContentPresenter.BackgroundProperty, ThemeKeys.Accent), Use(ContentPresenter.ForegroundProperty, ThemeKeys.AccentForeground),
                new Setter(Visual.OpacityProperty, 0.9)),
            On(x => Classed(x, "primary").Class(":pressed").Template().OfType<ContentPresenter>(),
                Use(ContentPresenter.BackgroundProperty, ThemeKeys.Accent), Use(ContentPresenter.ForegroundProperty, ThemeKeys.AccentForeground),
                new Setter(Visual.OpacityProperty, 0.8)),
            On(x => Classed(x, "flat"), new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)), Use(TemplatedControl.ForegroundProperty, ThemeKeys.Text), padding),
            On(x => Classed(x, "flat").Class(":pointerover").Template().OfType<ContentPresenter>(),
                Use(ContentPresenter.BackgroundProperty, ThemeKeys.Hover), Use(ContentPresenter.ForegroundProperty, ThemeKeys.Text)),
        ];
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(desktop.Args is [var path, ..] && path.Length > 0 ? path : null);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
