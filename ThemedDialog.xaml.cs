using System.Windows;
using System.Windows.Input;

namespace CleanUninstaller;

public enum DialogKind { Question, Info, Success, Warning, Error }

// Our own styled message window (replaces the plain Windows message box).
public partial class ThemedDialog : Window
{
    private ThemedDialog(string title, string message, string primary, string? secondary, DialogKind kind)
    {
        InitializeComponent();

        TitleText.Text = title;
        MessageText.Text = message;
        PrimaryBtn.Content = primary;

        if (secondary is null) SecondaryBtn.Visibility = Visibility.Collapsed;
        else SecondaryBtn.Content = secondary;

        var (glyph, fg, bg) = kind switch
        {
            DialogKind.Success => ("", Palette.Green, Palette.GreenSoft),
            DialogKind.Warning => ("", Palette.Orange, Palette.OrangeSoft),
            DialogKind.Error => ("", Palette.Red, Palette.RedSoft),
            DialogKind.Info => ("", Palette.Blue, Palette.BlueSoft),
            _ => ("", Palette.Blue, Palette.BlueSoft),
        };

        IconGlyph.Text = glyph;
        IconGlyph.Foreground = Palette.Brush(fg);
        IconCircle.Background = Palette.Brush(bg);
    }

    // Two buttons. Returns true if the person chose the primary button.
    public static bool Ask(Window? owner, string title, string message,
                           string primary, string secondary, DialogKind kind = DialogKind.Question)
    {
        var dialog = new ThemedDialog(title, message, primary, secondary, kind);
        Place(dialog, owner);
        return dialog.ShowDialog() == true;
    }

    // One button.
    public static void Notify(Window? owner, string title, string message,
                              DialogKind kind = DialogKind.Info, string button = "OK")
    {
        var dialog = new ThemedDialog(title, message, button, null, kind);
        Place(dialog, owner);
        dialog.ShowDialog();
    }

    private static void Place(ThemedDialog dialog, Window? owner)
    {
        if (owner is not null)
        {
            dialog.Owner = owner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }

    private void PrimaryBtn_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void SecondaryBtn_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) DialogResult = false;
    }
}
