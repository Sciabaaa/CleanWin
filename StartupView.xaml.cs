using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace CleanUninstaller;

// "Startup": which apps and services start with Windows, each one with a switch.
// Apps are switched off the way Task Manager does it (nothing is deleted). Services go from Automatic to Manual.
public partial class StartupView : UserControl
{
    private List<StartupRow> _apps = new();
    private List<StartupRow> _services = new();
    private ListCollectionView? _appsView;
    private ListCollectionView? _servicesView;
    private bool _loading;
    private bool _busy;

    private Window? Host => Window.GetWindow(this);

    public StartupView()
    {
        InitializeComponent();
    }

    // Called each time the page is opened.
    public async void Opened() => await ReloadAsync();

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = ReloadAsync();

    private async Task ReloadAsync()
    {
        if (_loading || _busy) return;
        _loading = true;

        var expert = AppSettings.Current.ExpertMode;
        // Services can be opened only in Expert mode: in Guided the tab is there, but locked.
        TabServices.IsEnabled = expert;
        TabServices.ToolTip = expert ? null : "Expert mode only. Switch to Expert in Settings.";
        ServicesLock.Visibility = expert ? Visibility.Collapsed : Visibility.Visible;
        if (!expert && TabServices.IsChecked == true) TabApps.IsChecked = true;
        ItemsGrid.ItemsSource = null;
        EmptyText.Text = "Reading the startup items...";
        EmptyText.Visibility = Visibility.Visible;
        try
        {
            var apps = Task.Run(() => StartupApps.Read(expert));
            var services = Task.Run(() => StartupServices.Read(expert));
            _apps = await apps;
            _services = await services;
        }
        catch (Exception ex)
        {
            EmptyText.Text = "Could not read the startup items: " + ex.Message;
            _loading = false;
            return;
        }
        _loading = false;

        _appsView = new ListCollectionView(_apps) { Filter = Match };
        _servicesView = new ListCollectionView(_services) { Filter = Match };
        TabApps.Content = "Apps (" + _apps.Count + ")";
        ServicesLabel.Text = "Services (" + _services.Count + ")";
        ShowTab();
    }

    private bool Match(object item)
    {
        var text = SearchBox.Text.Trim();
        if (text.Length == 0) return true;
        var row = (StartupRow)item;
        return row.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
               || row.Summary.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    private void Tab_Checked(object sender, RoutedEventArgs e) => ShowTab();

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _appsView?.Refresh();
        _servicesView?.Refresh();
        UpdateEmpty();
    }

    private void ShowTab()
    {
        if (_appsView is null || _servicesView is null) return;

        var apps = TabApps.IsChecked == true;
        ItemsGrid.ItemsSource = apps ? _appsView : _servicesView;
        ServiceTools.Visibility = apps ? Visibility.Collapsed : Visibility.Visible;
        UpdateSelectionButtons();
        LastColumn.Header = apps ? "Source" : "Startup type";
        InfoText.Text = apps
            ? "Apps that start when you sign in to Windows. Switching one off does not delete it: you can switch it on again."
            : "Services that Windows starts in the background. Switching one off sets it to Manual, so it no longer starts "
              + "with Windows but can still be started when needed. The change applies from the next restart.";
        UpdateEmpty();
    }

    private void UpdateEmpty()
    {
        var view = TabApps.IsChecked == true ? _appsView : _servicesView;
        if (view is null) return;
        EmptyText.Text = SearchBox.Text.Trim().Length > 0 ? "Nothing matches your search" : "Nothing found";
        EmptyText.Visibility = view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ItemsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelectionButtons();

    private List<StartupRow> SelectedServices() =>
        ItemsGrid.SelectedItems.OfType<StartupRow>().Where(r => r.IsService && !r.IsLocked).ToList();

    private void UpdateSelectionButtons()
    {
        var picked = SelectedServices();
        var off = picked.Count(r => r.Enabled);
        var on = picked.Count - off;
        SelOffButton.IsEnabled = off > 0 && !_busy;
        SelOnButton.IsEnabled = on > 0 && !_busy;
        SelOffButton.Content = off > 1 ? "Switch off " + off : "Switch off";
        SelOnButton.Content = on > 1 ? "Switch on " + on : "Switch on";
    }

    private void SelOff_Click(object sender, RoutedEventArgs e) =>
        _ = ApplyManyAsync(SelectedServices().Where(r => r.Enabled).ToList(), false);

    private void SelOn_Click(object sender, RoutedEventArgs e) =>
        _ = ApplyManyAsync(SelectedServices().Where(r => !r.Enabled).ToList(), true);

    // The preset: every green service that starts with Windows goes to Manual.
    private void SafePreset_Click(object sender, RoutedEventArgs e) =>
        _ = ApplyManyAsync(_services.Where(r => r.Risk == 1 && !r.IsLocked && r.Enabled).ToList(), false, preset: true);

    private async Task ApplyManyAsync(List<StartupRow> rows, bool enable, bool preset = false)
    {
        if (_busy || rows.Count == 0)
        {
            if (preset && rows.Count == 0)
                ThemedDialog.Notify(Host, "Nothing to switch off", "Every Safe service is already off.", DialogKind.Success);
            return;
        }

        var careful = rows.Count(r => r.Risk == 3);
        var check = rows.Count(r => r.Risk == 2);
        var names = string.Join("\n", rows.Take(8).Select(r => "· " + r.Name))
                    + (rows.Count > 8 ? "\n... and " + (rows.Count - 8) + " more" : "");
        var message = (enable ? "These services will start with Windows again:\n\n"
                              : "These services will be set to Manual: they will not start with Windows, "
                                + "but can start when needed.\n\n") + names;
        if (careful > 0) message += "\n\n" + Words.Count(careful, "service is", "services are") + " marked 3 · Careful.";
        else if (check > 0 && !enable) message += "\n\nSome features or apps may stop working without " + Words.Count(check, "of them", "of them") + ".";

        var title = (preset ? "Switch off all Safe services" : (enable ? "Switch on " : "Switch off ")
                     + Words.Count(rows.Count, "service", "services")) + "?";
        if (!ThemedDialog.Ask(Host, title, message, enable ? "Switch on" : "Switch off", "Cancel",
                careful > 0 ? DialogKind.Warning : DialogKind.Question)) return;

        _busy = true;
        UpdateSelectionButtons();
        var failed = new List<string>();
        try
        {
            await Task.Run(() =>
            {
                foreach (var row in rows)
                {
                    var error = StartupServices.Set(row, enable);
                    if (error.Length > 0) lock (failed) failed.Add(row.Name + ": " + error);
                }
            });
        }
        finally
        {
            _busy = false;
            UpdateSelectionButtons();
        }

        var done = rows.Count - failed.Count;
        StatusText.Text = Words.Count(done, "service", "services") + (enable ? " switched on" : " switched off");
        if (failed.Count > 0)
            ThemedDialog.Notify(Host, "Some changes were not made",
                Words.Count(failed.Count, "service was", "services were") + " not changed:\n\n"
                + string.Join("\n", failed.Take(6)), DialogKind.Error);
    }

    private async void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: StartupRow row }) return;
        var want = row.Enabled; // already updated by the binding
        if (_busy || row.IsLocked)
        {
            row.Enabled = !want;
            return;
        }

        // Something that matters asks first.
        if (row.IsService ? row.Risk >= 2 : row.Risk >= 3)
        {
            var message = row.Summary + "\n\n" + row.Reason + "\n\n"
                + (want ? "It will start with Windows again."
                        : row.IsService ? "It will be set to Manual: it will not start with Windows, but can start when needed."
                                        : "It will no longer start with Windows.");
            if (!ThemedDialog.Ask(Host, (want ? "Switch on " : "Switch off ") + row.Name + "?", message,
                    want ? "Switch on" : "Switch off", "Cancel",
                    row.Risk >= 3 ? DialogKind.Warning : DialogKind.Question))
            {
                row.Enabled = !want;
                return;
            }
        }

        _busy = true;
        string error;
        try
        {
            error = await Task.Run(() => row.IsService ? StartupServices.Set(row, want) : StartupApps.Set(row, want));
        }
        finally
        {
            _busy = false;
        }

        if (error.Length > 0)
        {
            row.Enabled = !want;
            ThemedDialog.Notify(Host, "The change was not made", row.Name + "\n\n" + error, DialogKind.Error);
            return;
        }
        StatusText.Text = row.Name + (want ? " will start with Windows" : " will no longer start with Windows");
    }
}
