// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace CheeseCAD.App;

/// <summary>
/// Fusion-style title bar drawn by the app in place of the system one: logo and menu on the
/// left, the document name centred, the window's caption buttons (drawn by the platform) on the
/// right. Empty space drags the window; double-clicking it maximizes, as with a native title bar.
/// </summary>
public sealed class TitleBar : UserControl
{
    public const double BarHeight = 34;
    public static readonly IBrush BarBackground = new SolidColorBrush(Color.FromRgb(30, 32, 36));
    private static readonly IBrush TitleForeground = new SolidColorBrush(Color.FromRgb(200, 204, 212));

    private readonly TextBlock _title = new()
    {
        FontSize = 12.5,
        Foreground = TitleForeground,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        IsHitTestVisible = false,
    };
    private readonly Border _captionSpace = new();

    public TitleBar(Window window, Menu menu)
    {
        var logo = new Image
        {
            Source = MainWindow.AppIcon,
            Width = 18,
            Height = 18,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 4, 0),
            IsHitTestVisible = false,
        };
        RenderOptions.SetBitmapInterpolationMode(logo, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        menu.VerticalAlignment = VerticalAlignment.Center;
        menu.Background = Brushes.Transparent;
        // The menu sits in the drag area but must get clicks itself.
        WindowDecorationProperties.SetElementRole(menu, WindowDecorationsElementRole.User);

        var left = new StackPanel { Orientation = Orientation.Horizontal, Children = { logo, menu } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(_captionSpace, 2);
        // The title spans the whole bar so it is centred on the window, not on the gap.
        Grid.SetColumnSpan(_title, 3);
        row.Children.AddRange([_title, left, _captionSpace]);

        var bar = new Border
        {
            Background = BarBackground,
            Height = BarHeight,
            Child = row,
        };
        WindowDecorationProperties.SetElementRole(bar, WindowDecorationsElementRole.TitleBar);
        Content = bar;

        // Where the platform doesn't draw them itself, Avalonia overlays its own title and
        // caption buttons: the title is ours, and full screen has no button in Fusion.
        WindowDrawnDecorations.SetTitleBarDecorations(window,
            TitleBarDecorations.MinimizeButton | TitleBarDecorations.MaximizeButton | TitleBarDecorations.CloseButton);

        // Keep clear of the caption buttons the platform draws over the client area.
        void Fit() => _captionSpace.Width = CaptionButtonsWidth(window);
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowDecorationMarginProperty || e.Property == Window.WindowStateProperty)
            {
                Fit();
            }
        };
        Fit();
    }

    public string Title
    {
        get => _title.Text ?? "";
        set => _title.Text = value;
    }

    /// <summary>
    /// Width reserved at the right for minimize/maximize/close. Platforms don't report it, so
    /// this is the Windows 11 size (3 × 46 px); the drawn decorations are about the same.
    /// </summary>
    private static double CaptionButtonsWidth(Window window) =>
        window.WindowState == WindowState.FullScreen ? 0 : 3 * 46;
}
