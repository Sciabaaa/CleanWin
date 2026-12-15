using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Threading;

namespace CleanUninstaller;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private readonly HashSet<string> _told = new(StringComparer.Ordinal);

    public App() => DispatcherUnhandledException += OnError;

    // Something nobody foresaw: say what happened, instead of closing without a word.
    private void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (MainWindow is not { IsLoaded: true } window) return; // it cannot even start: Windows reports it
        e.Handled = true;

        var what = e.Exception.GetType().Name + ": " + e.Exception.Message;
        if (!_told.Add(what)) return; // once is enough, also for something that repeats
        try
        {
            ThemedDialog.Notify(window, "Something went wrong",
                "That action was not completed. If CleanWin behaves oddly, close it and open it again.\n\n" + what,
                DialogKind.Error);
        }
        catch (InvalidOperationException)
        {
            MessageBox.Show(what, "CleanWin");
        }
    }
}
