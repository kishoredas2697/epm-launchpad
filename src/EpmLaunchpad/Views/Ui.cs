using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EpmLaunchpad.Views;

/// <summary>Small helpers to build themed forms in code.</summary>
internal static class Ui
{
    public static Brush B(string key) => (Brush)Application.Current.FindResource(key);
    public static Style S(string key) => (Style)Application.Current.FindResource(key);

    public static TextBlock H1(string t) => new() { Text = t, Style = S("H1"), Margin = new Thickness(0, 0, 0, 4) };
    public static TextBlock H2(string t) => new() { Text = t, Style = S("H2") };
    public static TextBlock Label(string t) => new() { Text = t, Style = S("Label") };
    public static TextBlock Hint(string t) => new() { Text = t, Style = S("Hint") };

    public static TextBlock Icon(string glyph, string? brushKey = null, double size = 13) => new()
    {
        Text = glyph,
        Style = S("Icon"),
        FontSize = size,
        Foreground = brushKey == null ? B("TextBrush") : B(brushKey)
    };

    public static Border Card(UIElement child) => new() { Style = S("Card"), Child = child };

    public static Button Btn(string text, Action onClick, string? styleKey = null, string? glyph = null)
    {
        var b = new Button { Margin = new Thickness(0, 0, 8, 0) };
        if (styleKey != null) b.Style = S(styleKey);
        if (glyph != null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var ic = Icon(glyph);
            ic.ClearValue(TextBlock.ForegroundProperty);   // inherit from the button
            ic.Margin = new Thickness(0, 0, 7, 0);
            sp.Children.Add(ic);
            sp.Children.Add(new TextBlock { Text = text });
            b.Content = sp;
        }
        else b.Content = text;
        b.Click += (_, _) => onClick();
        return b;
    }

    public static StackPanel Row(params UIElement[] children)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
        foreach (var c in children) sp.Children.Add(c);
        return sp;
    }

    public static Grid TwoColumns(UIElement left, UIElement right)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

    public static StackPanel Stack(params UIElement[] children)
    {
        var sp = new StackPanel();
        foreach (var c in children) sp.Children.Add(c);
        return sp;
    }

    /// <summary>Standard page: scrollable, left-aligned, max width.</summary>
    public static ScrollViewer Page(UIElement content, double maxWidth = 820) => new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Content = new Border { Padding = new Thickness(28, 24, 28, 24), MaxWidth = maxWidth, HorizontalAlignment = HorizontalAlignment.Left, Child = content }
    };

    public static bool Confirm(string text, string title = "EPM Launchpad")
        => MessageBox.Show(Application.Current.MainWindow, text, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public static void Info(string text, string title = "EPM Launchpad")
        => MessageBox.Show(Application.Current.MainWindow, text, title, MessageBoxButton.OK, MessageBoxImage.Information);
}

/// <summary>Item for "None" plus named choices in combo boxes.</summary>
internal sealed record Choice(string? Id, string Name)
{
    public override string ToString() => Name;
}
