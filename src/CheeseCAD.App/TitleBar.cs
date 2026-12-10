// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CheeseSolutions.Avalonia;

namespace CheeseCAD.App;

/// <summary>
/// Fusion-style title bar drawn by the app in place of the system one: app icon and menu on the left, the document name
/// centred, the suite's <see cref="CaptionButtons"/> on the right (CheeseSolutions.Avalonia, CheeseHub ADR 0018).
/// <see cref="CheeseWindowChrome.TitleBar"/> makes empty space drag the window and a double-click maximize it; the menu
/// handles its own presses, so clicking it never starts a drag. On macOS the system's traffic lights stay at the left
/// (<see cref="CheeseWindowChrome.TitleBarInset"/>).
/// </summary>
public sealed class TitleBar : UserControl
{
    public const double BarHeight = 34;
    public static IBrush BarBackground => AppTheme.Brush(ThemeKeys.Background);
    private static IBrush TitleForeground => AppTheme.Brush(ThemeKeys.TextMuted);

    private readonly TextBlock _title = new()
    {
        FontSize = 12.5,
        Foreground = TitleForeground,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        IsHitTestVisible = false,
    };

    public TitleBar(Window window, Menu menu)
    {
        // The brand mark: the app icon at 20 px (CheeseHub icons-branding.md).
        var logo = new Image
        {
            Source = MainWindow.AppIcon,
            Width = 20,
            Height = 20,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(9, 0, 4, 0),
            IsHitTestVisible = false,
        };
        RenderOptions.SetBitmapInterpolationMode(logo, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        menu.VerticalAlignment = VerticalAlignment.Center;
        menu.Background = Brushes.Transparent;

        var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = CheeseWindowChrome.TitleBarInset, Children = { logo, menu } };
        var captions = new CaptionButtons { Margin = new Thickness(0, 0, 2, 0) };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(captions, 2);
        row.Children.AddRange([_title, left, captions]);
        // The title is centred on the window, not on the gap, unless that would put it over the menu or the buttons
        // (a narrow window): then it fills the gap and is trimmed.
        void Place()
        {
            // Measured apart: measuring the title itself would upset the bar's layout.
            var probe = new TextBlock { Text = _title.Text, FontSize = _title.FontSize, FontFamily = _title.FontFamily };
            probe.Measure(Size.Infinity);
            var fits = probe.DesiredSize.Width / 2 + Math.Max(left.Bounds.Width, captions.Bounds.Width) + 8 <= row.Bounds.Width / 2;
            Grid.SetColumn(_title, fits ? 0 : 1);
            Grid.SetColumnSpan(_title, fits ? 3 : 1);
        }
        row.SizeChanged += (_, _) => Place();
        left.SizeChanged += (_, _) => Place();
        _title.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty)
            {
                Place();
            }
        };

        var bar = new Border
        {
            Background = BarBackground,
            Height = BarHeight,
            Child = row,
        };
        CheeseWindowChrome.TitleBar(window, bar);
        Content = bar;
    }

    public string Title
    {
        get => _title.Text ?? "";
        set => _title.Text = value;
    }
}
