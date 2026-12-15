using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CleanUninstaller;

public partial class MainWindow : Window
{
    private const string DefaultStatus = "Ready";

    // An uninstaller that was started and whose result we are still watching for.
    private sealed class Watch
    {
        public required InstalledProgram Program { get; init; }
        public Process? Process { get; init; }
        public ProcessTree? Tree { get; init; } // the uninstaller and what it starts; null for launchers
        public required string Launcher { get; init; }
        public required HashSet<string> IdsAtStart { get; init; }
        public required RemovalCheck Check { get; init; }
        public required TraceProfile Traces { get; init; }
        public DateTime Started { get; } = DateTime.UtcNow;

        // true once the app is gone and its leftovers were shown; false if skipped or only updated.
        public TaskCompletionSource<bool> Outcome { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // After this long the interface is freed on its own. The program is still watched.
    private static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(5);

    // Several apps: an uninstaller with no questions that runs longer than this is considered stuck,
    // and one that has closed without removing the app is given this long before going on.
    private static readonly TimeSpan MaxSilent = TimeSpan.FromMinutes(15);
    private const int SecondsAfterExit = 30;

    private List<InstalledProgram> _all = new();
    private List<InstalledProgram> _store = new(); // read in the background: it takes a few seconds
    private ListCollectionView? _view;

    private readonly List<Watch> _watches = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private Watch? _waiting;      // the one shown in the status bar
    private bool _checking;       // a finished uninstall is being handled
    private bool _batch;          // several apps are being uninstalled, one after the other
    private bool _stopBatch;      // "Stop all" was pressed

    // With several apps nothing is shown in between: results and problems are kept for the end.
    private readonly List<(string App, List<Residue> Items)> _collected = new();

    // Several apps: the leftover searches run in the background while the next uninstaller works.
    private readonly List<Task> _scans = new();
    private readonly SemaphoreSlim _scanGate = new(2); // at most two searches at once: the disk is shared
    private readonly Dictionary<string, string> _problems = new(); // by app name
    private int _loadNumber;      // stops old background work after a refresh
    private bool _storeRead;      // the Store apps have arrived (or could not be read)

    private bool Expert => ExpertMode?.IsChecked == true;
    // Nothing of ours is running. System Repair and Get Apps count too: no uninstall in the middle of them.
    private bool Idle => _waiting is null && !_checking && !_batch && !RepairEngine.Busy && !WingetEngine.Busy;

    // The selected apps that are on screen, in the order shown. Nothing hidden is ever acted on.
    private List<InstalledProgram> Chosen()
    {
        if (ProgramsGrid is null || _view is null) return new List<InstalledProgram>();
        var selected = ProgramsGrid.SelectedItems.OfType<InstalledProgram>().ToHashSet();
        return _view.Cast<InstalledProgram>().Where(selected.Contains).ToList();
    }

    // The app of the details panel: only when exactly one is selected.
    private InstalledProgram? Selected => Chosen() is { Count: 1 } one ? one[0] : null;

    public MainWindow()
    {
        InitializeComponent();
        WindowStyler.UseDarkTitleBar(this);
        _timer.Tick += Timer_Tick;
        Closing += (_, e) =>
        {
            if (GetPanel.IsRunning)
            {
                if (!ThemedDialog.Ask(this, "Apps are being installed",
                        "Closing now stops the installer that is running, and the app could be left broken.",
                        "Close anyway", "Keep it open", DialogKind.Warning))
                {
                    e.Cancel = true;
                    return;
                }
                GetPanel.Stop();
            }
            if (!RepairPanel.IsRunning) return;
            if (!ThemedDialog.Ask(this, "Repair is running",
                    "A check is still running. Closing now stops it. Windows' own tools can be stopped safely, but the check will have to start again.",
                    "Close anyway", "Keep it open", DialogKind.Warning))
                e.Cancel = true;
            else
                RepairPanel.Stop();
        };
        Loaded += (_, _) =>
        {
            ShowSavedSettings();
            ApplyMode();
            LoadPrograms();
            SetStatus(DefaultStatus);
            _ = LoadStoreAsync();
            _timer.Start();
            GetPanel.Read += () =>
            {
                ApplyUpdates();
                UpdateDetails();
            };
            _ = GetPanel.CheckAsync(); // in the background: the list does not wait for it
            DebloatPanel.CanStart = () => Idle;
            TempPanel.CanStart = () => Idle;
            RepairPanel.CanStart = () => _waiting is null && !_checking && !_batch && !WingetEngine.Busy;
            GetPanel.CanStart = () => Idle;
            GetPanel.Screen = InstallScreen;
            InstallScreen.StopAfterAsked += () => { if (InstallScreen.Removing) StopWaiting_Click(this, new RoutedEventArgs()); };
            InstallScreen.ForceStopAsked += () => { if (InstallScreen.Removing) StopWaiting(); };
            GetPanel.FindIcon = name => _all.FirstOrDefault(p =>
                p.Icon is not null && p.Name.Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))?.Icon;
            GetPanel.Changed += () =>
            {
                LoadPrograms();
                _ = LoadStoreAsync();
            };
            DebloatPanel.Removed += () =>
            {
                LoadPrograms();
                _ = LoadStoreAsync();
            };
            VaultPanel.Restored += LoadPrograms; // a restored app is back in the list
            SearchPanel.AppsProvider = () => _all;
            SearchPanel.StartInBackground();
            _ = Task.Run(() =>
            {
                try { Quarantine.PurgeExpired(); }
                catch { /* try again next time */ }
            });
        };
    }

    // ---------- List ----------

    private void LoadPrograms()
    {
        var selectedIds = Chosen().Select(p => p.Id).ToHashSet();
        var sorting = _view?.SortDescriptions.ToList() ?? new List<SortDescription>();
        var sortedColumns = ProgramsGrid.Columns
            .Where(c => c.SortDirection is not null)
            .Select(c => (Column: c, Direction: c.SortDirection))
            .ToList();

        var previous = _all.ToDictionary(p => p.Id);
        _all = ProgramScanner.Scan()
            .Concat(_store)
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Keep what is already known, so icons do not flicker on refresh.
        foreach (var p in _all)
        {
            if (!previous.TryGetValue(p.Id, out var old)) continue;
            p.Icon = old.Icon;
            if (p.SizeKb == 0) p.SizeKb = old.SizeKb;
            if (p.InstallDate.Length == 0) p.InstallDate = old.InstallDate;
        }

        foreach (var p in _all) p.ExpertView = Expert;

        _view = new ListCollectionView(_all) { Filter = item => IsShown((InstalledProgram)item) };
        foreach (var s in sorting) _view.SortDescriptions.Add(s);
        ProgramsGrid.ItemsSource = _view;
        foreach (var (column, direction) in sortedColumns) column.SortDirection = direction;

        ProgramsGrid.SelectedItems.Clear();
        foreach (var p in _all.Where(p => selectedIds.Contains(p.Id) && IsShown(p))) ProgramsGrid.SelectedItems.Add(p);

        ApplyUpdates();
        UpdateCount();
        UpdateDetails();
        _ = CompleteDetailsAsync(_all, ++_loadNumber);
    }

    private async Task LoadStoreAsync()
    {
        try
        {
            _store = await Task.Run(() => StoreApps.Scan());
            _storeRead = true;
            LoadPrograms();
        }
        catch (Exception ex)
        {
            _storeRead = true;
            UpdateCount();
            SetStatus("Store apps could not be read: " + ex.Message);
        }
    }

    // Icons and missing sizes are read in the background, so the list appears at once.
    private async Task CompleteDetailsAsync(List<InstalledProgram> programs, int load)
    {
        try
        {
            var folders = new Dictionary<string, ProgramFolder>();

            foreach (var p in programs)
            {
                var result = await Task.Run(() =>
                {
                    var folder = ProgramFolders.Resolve(p, programs);
                    var icon = p.Icon ?? IconLoader.Load(p, folder);

                    var date = p.InstallDate;
                    if (date.Length == 0 && folder.IsExclusive && Directory.Exists(folder.Root))
                    {
                        // No install date registered: the folder's creation date is the closest trace.
                        date = Directory.GetCreationTime(folder.Root)
                            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    }
                    return (folder, icon, date);
                });
                if (load != _loadNumber) return;

                folders[p.Id] = result.folder;
                p.Icon = result.icon;
                p.InstallDate = result.date;
                if (p == Selected) UpdateDetails();
            }

            // Measuring folders is the slow part, so it comes last.
            foreach (var p in programs)
            {
                var folder = folders[p.Id];
                if (p.SizeKb > 0 || !folder.IsExclusive) continue;

                var size = await Task.Run(() => FolderSize.Measure(folder.Root));
                if (load != _loadNumber) return;

                p.SizeKb = size;
                if (p == Selected) UpdateDetails();
            }
        }
        catch (Exception ex)
        {
            SetStatus("Some details could not be read: " + ex.Message);
        }
    }

    private bool IsShown(InstalledProgram p)
    {
        // Guided mode lists only programs that can be handled normally (plus the protected ones, locked).
        if (!Expert && (p.IsBroken || p.IsStoreApp)) return false;

        if (Expert)
        {
            if (FilterRemovable.IsChecked == true && (p.IsProtected || p.IsBroken || p.IsStoreApp)) return false;
            if (FilterStore.IsChecked == true && !p.IsStoreApp) return false;
            if (FilterProtected.IsChecked == true && !p.IsProtected) return false;
            if (FilterBroken.IsChecked == true && !p.IsBroken) return false;
        }

        var q = SearchBox.Text.Trim();
        return q.Length == 0
               || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
               || p.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshList()
    {
        if (_view is null) return;
        _view.Refresh();
        UpdateCount();
        UpdateDetails();
    }

    private void UpdateCount()
    {
        if (_view is null) return;
        CountText.Text = Words.Count(_view.Count, "app", "apps");
        NoMatchText.Text = SearchBox.Text.Trim().Length > 0 ? "No apps match your search"
            : Expert && FilterStore.IsChecked == true && !_storeRead ? "Reading the Store apps..."
            : "No apps in this view";
        NoMatchText.Visibility = _view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Both modes show the same sections: in Guided the Expert-only ones are locked (Store and Bloatware
    // do that in the XAML), never removed. Only the technical details of an app are hidden.
    private void ApplyMode()
    {
        foreach (var p in _all) p.ExpertView = Expert;
        FilterBar.IsEnabled = Expert;
        foreach (var chip in FilterBar.Children.OfType<RadioButton>())
            chip.ToolTip = Expert ? null : "Expert mode only. Switch to Expert in Settings.";
        TechnicalPanel.Visibility = Expert ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        AppSettings.Current.ExpertMode = Expert;
        AppSettings.Current.Save();
        ApplyMode();
        RefreshList();
    }

    // ---------- Settings ----------

    private void ShowSavedSettings()
    {
        if (AppSettings.Current.ExpertMode) ExpertMode.IsChecked = true;
        CheckSavedVaultDays();
        foreach (var choice in SearchPresetPanel.Children.OfType<RadioButton>())
            if ((string)choice.Tag == AppSettings.Current.SearchPreset) choice.IsChecked = true;
    }

    private static string SearchNote(string preset) => preset switch
    {
        "Light" => "Your user folder, Program Files and ProgramData, without cache folders. One thread at low priority. "
                   + "It indexes when you first open Find Files; the refresh button updates it.",
        "Heavy" => "Every file on every drive, with all processor cores. It indexes as soon as the app starts and "
                   + "updates itself when it is over 10 minutes old. It uses the most memory (roughly 100 MB per million files).",
        _ => "Every drive except Windows system folders. About half of your processor, at low priority. It indexes "
             + "15 seconds after the app starts and updates itself when it is over 30 minutes old.",
    };

    private void SearchPreset_Checked(object sender, RoutedEventArgs e)
    {
        var choice = (string)((RadioButton)sender).Tag;
        SearchPresetNote.Text = SearchNote(choice);
        if (choice == AppSettings.Current.SearchPreset) return;

        AppSettings.Current.SearchPreset = choice;
        AppSettings.Current.Save();
        SearchPanel.PresetChanged();
    }

    private void NavSearch_Checked(object sender, RoutedEventArgs e) => SearchPanel.Opened();

    private void CheckSavedVaultDays()
    {
        foreach (var choice in VaultDaysPanel.Children.OfType<RadioButton>())
            if (DaysOf(choice) == AppSettings.Current.VaultDays) choice.IsChecked = true;
    }

    private static int DaysOf(RadioButton choice) => int.Parse((string)choice.Tag, CultureInfo.InvariantCulture);

    private void VaultDays_Checked(object sender, RoutedEventArgs e)
    {
        var days = DaysOf((RadioButton)sender);
        if (days == AppSettings.Current.VaultDays) return;

        // A shorter time can make older items expire: that cannot be undone, so ask first.
        var expiring = 0;
        try { expiring = Quarantine.Load().Count(s => s.Created < DateTime.Now.AddDays(-days)); }
        catch { /* the vault cannot be read: nothing to warn about */ }

        if (expiring > 0 && !ThemedDialog.Ask(this, "Keep items for " + days + " days?",
                Words.Count(expiring, "removal", "removals") + " in the Safe Vault "
                + (expiring == 1 ? "is older than that. It" : "are older than that. They")
                + " will be deleted for good the next time CleanWin starts.",
                "Change", "Cancel", DialogKind.Warning))
        {
            CheckSavedVaultDays();
            return;
        }

        AppSettings.Current.VaultDays = days;
        AppSettings.Current.Save();
    }

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) RefreshList();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshList();

    private void ProgramsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateDetails();

    private void NavTemp_Checked(object sender, RoutedEventArgs e) => TempPanel.Opened();

    private void NavStartup_Checked(object sender, RoutedEventArgs e) => StartupPanel.Opened();

    private void NavVault_Checked(object sender, RoutedEventArgs e) => VaultPanel.Opened();

    private void NavDebloat_Checked(object sender, RoutedEventArgs e) => DebloatPanel.Opened();

    private void NavGet_Checked(object sender, RoutedEventArgs e) => GetPanel.Opened();

    private void NavPrivacy_Checked(object sender, RoutedEventArgs e) => PrivacyPanel.Opened();

    private void NavRepair_Checked(object sender, RoutedEventArgs e) => RepairPanel.Opened();

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        LoadPrograms();
        _ = LoadStoreAsync();
        _ = GetPanel.CheckAsync();
    }

    // ---------- Updates (winget, see Get Apps) ----------

    // Puts on each app of the list the newer version winget offers, if any.
    private void ApplyUpdates()
    {
        var names = _all.GroupBy(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var p in _all)
        {
            var (id, available) = GetPanel.Lookup(p.Name, p.Version, names[p.Name.Trim()] == 1);
            p.SetUpdate(id, available);
        }
    }

    // The link next to a version: the update runs in Get Apps, where its progress is shown.
    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        var link = (FrameworkElement)sender;
        if ((link.Tag ?? link.DataContext) is not InstalledProgram p || !p.HasUpdate) return;
        if (!Idle)
        {
            ThemedDialog.Notify(this, "Another job is running",
                "Wait until it has finished, then update.", DialogKind.Info);
            return;
        }
        NavGet.IsChecked = true;
        await GetPanel.UpdateAsync(p.UpdateId);
    }

    // ---------- Details ----------

    private static string Or(string text, string fallback = "Unknown") => text.Length > 0 ? text : fallback;

    private void UpdateDetails()
    {
        if (ProgramsGrid is null || DetailsPanel is null || EmptyState is null) return;

        var chosen = Chosen();
        var p = chosen.Count == 1 ? chosen[0] : null;
        EmptyState.Visibility = chosen.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MultiPanel.Visibility = chosen.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        DetailsPanel.Visibility = p is null ? Visibility.Collapsed : Visibility.Visible;
        if (chosen.Count > 1) ShowSeveral(chosen);
        if (p is null)
        {
            UpdateButtons();
            return;
        }

        DetName.Text = p.Name;
        DetPublisher.Text = Or(p.Publisher, "Unknown publisher");
        DetInitial.Text = p.Initial;
        DetBadge.Background = Palette.Brush(p.BadgeColor);
        DetBadge.Visibility = p.Icon is null ? Visibility.Visible : Visibility.Collapsed;
        DetIcon.Source = p.Icon;
        DetCompany.Text = Or(p.Publisher);
        DetVersion.Text = Or(p.Version);
        DetUpdate.Content = p.UpdateText;
        DetUpdate.Tag = p;
        DetUpdate.Visibility = p.HasUpdate ? Visibility.Visible : Visibility.Collapsed;
        DetCurrent.Visibility = !p.HasUpdate && p.UpdateId.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DetSize.Text = Or(p.SizeText);
        DetInstalled.Text = Or(p.InstallDate);

        DetSource.Text = p.Source;
        DetFolder.Text = Or(p.InstallLocation, "Not reported by the app");
        DetRegistry.Text = RegistryText(p);
        DetCommand.Text = CommandText(p);

        var launcher = ProgramFolders.LauncherName(p);
        var notice = p.IsProtected
                ? p.ProtectionKind + ": " + p.ProtectionReason + (Expert ? "" : " Locked in Guided mode.")
            : p.Health == ProgramHealth.Broken
                ? "Broken: the uninstaller is missing. Some files may still be there, and the app may still work."
            : p.Health == ProgramHealth.Orphaned
                ? "Orphaned: the app's files are gone, only its entry in the list is left."
            : p.Health == ProgramHealth.Offline
                ? "Offline: this app is on a drive that is not connected. Connect it and refresh the list."
            : p.IsStoreApp ? "Store app: Windows deletes its data together with it. It cannot be restored from the Safe Vault."
            : launcher.Length > 0 ? "Removed through " + launcher + ": you may have to confirm there."
            : "";
        NoticeText.Text = notice;
        NoticeBox.Visibility = notice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var folder = LocationOf(p);
        OpenFolderButton.IsEnabled = folder.Length > 0;
        OpenFolderButton.ToolTip = folder.Length > 0 ? folder : "This app does not say where it is installed";

        UpdateButtons();
    }

    private void ShowSeveral(List<InstalledProgram> chosen)
    {
        MultiTitle.Text = chosen.Count + " apps selected";
        MultiNames.Text = Lines(chosen.Select(x => x.Name).ToList(), 15);

        var left = chosen.Count(x => !IsEligible(x));
        MultiNote.Text = left == 0 ? "They are uninstalled one after the other, silently where possible."
            : Words.Count(left, "app", "apps") + " cannot be uninstalled now and will be left out.";
    }

    private static string Lines(List<string> names, int most) =>
        string.Join("\n", names.Take(most))
        + (names.Count > most ? "\nand " + (names.Count - most) + " more" : "");

    private static string RegistryText(InstalledProgram p) =>
        p.IsStoreApp ? "None (Store app)" : p.RegistryPath;

    private static string CommandText(InstalledProgram p) =>
        p.IsStoreApp ? "Remove-AppxPackage -Package " + p.PackageFullName : Or(p.UninstallCommand, "None");

    private bool IsUninstallable(InstalledProgram p) =>
        !p.IsLocked && !p.IsBroken && (!p.IsStoreApp || Expert);

    // Never while its own uninstaller is still being watched: it may be halfway through.
    private bool IsCleanable(InstalledProgram p) =>
        Expert && p.CanCleanUp && _watches.All(w => w.Program.Id != p.Id);

    private bool IsEligible(InstalledProgram p) => IsUninstallable(p) || IsCleanable(p);

    private bool CanUninstall(InstalledProgram? p) => p is not null && Idle && IsUninstallable(p);

    private bool CanRemoveLeftovers(InstalledProgram? p) => p is not null && Idle && IsCleanable(p);

    private bool CanAct(List<InstalledProgram> chosen) => Idle && chosen.Any(IsEligible);

    private string ActionName(List<InstalledProgram> chosen)
    {
        if (chosen.Count == 1) return chosen[0].IsBroken ? "Remove leftovers" : "Uninstall";
        var count = chosen.Count(IsEligible);
        return count == 0 ? "Uninstall" : "Uninstall " + Words.Count(count, "app", "apps");
    }

    private void UpdateButtons()
    {
        if (UninstallButton is null || MultiButton is null || BusyBar is null) return;

        var chosen = Chosen();
        UninstallButton.IsEnabled = CanAct(chosen);
        UninstallLabel.Text = ActionName(chosen);
        MultiButton.IsEnabled = CanAct(chosen);
        MultiLabel.Text = ActionName(chosen);
        BusyBar.Visibility = Idle ? Visibility.Hidden : Visibility.Visible;
        StopWaitingButton.Visibility = _waiting is not null || _batch ? Visibility.Visible : Visibility.Collapsed;
        StopWaitingButton.Content = _batch ? "Stop all" : "Stop waiting";
        StopWaitingButton.IsEnabled = !_stopBatch;
        SkipButton.Visibility = _batch && _waiting is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetStatus(string text)
    {
        if (StatusText is null) return;
        StatusText.Text = text.Replace("\r", " ").Replace("\n", " ");
        StatusText.ToolTip = StatusText.Text;
    }

    // ---------- Open location and copy ----------

    private string LocationOf(InstalledProgram p)
    {
        var folder = ProgramFolders.Resolve(p, _all).Root;
        // Windows keeps Store apps in a locked folder: opening it would ask to change its permissions.
        if (p.IsStoreApp && folder.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) return "";
        if (folder.Length > 0 && Directory.Exists(folder)) return folder;

        // Otherwise the folder of the registered icon, if it is a program file.
        var icon = IconLoader.ParseIconPath(p.DisplayIcon).File;
        if (icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(icon)
            && !icon.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetDirectoryName(icon) ?? "";
        }
        return "";
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } p) return;

        var folder = LocationOf(p);
        if (folder.Length == 0) return;

        try
        {
            // The trailing backslash makes sure Windows opens a folder, never a file.
            Process.Start(new ProcessStartInfo { FileName = folder + @"\", UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus("Could not open the folder: " + ex.Message);
        }
    }

    private void Copy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            SetStatus("Copied to the clipboard");
        }
        catch (Exception ex)
        {
            SetStatus("Could not copy: " + ex.Message);
        }
    }

    private void CopyName_Click(object sender, RoutedEventArgs e)
    {
        var chosen = Chosen();
        if (chosen.Count > 0) Copy(string.Join(Environment.NewLine, chosen.Select(p => p.Name)));
    }

    private void CopyDetails_Click(object sender, RoutedEventArgs e)
    {
        var chosen = Chosen();
        if (chosen.Count > 0) Copy(string.Join(Environment.NewLine + Environment.NewLine, chosen.Select(DetailsText)));
    }

    private static string DetailsText(InstalledProgram p) => string.Join(Environment.NewLine,
        "Name: " + p.Name,
        "Publisher: " + Or(p.Publisher),
        "Version: " + Or(p.Version),
        "Size: " + Or(p.SizeText),
        "Installed on: " + Or(p.InstallDate),
        "Install folder: " + Or(p.InstallLocation),
        "Registry key: " + RegistryText(p),
        "Uninstall command: " + CommandText(p));

    private void ClearSelection_Click(object sender, RoutedEventArgs e) => ProgramsGrid.UnselectAll();

    // Right-click on a selected row keeps the whole selection; on another row it selects only that one.
    private void ProgramsGrid_RightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element is not null && element is not DataGridRow)
        {
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }
        if (element is not DataGridRow row) return;

        if (!row.IsSelected)
        {
            ProgramsGrid.UnselectAll();
            row.IsSelected = true;
        }
        e.Handled = true; // otherwise the grid may reduce the selection to this row
    }

    private void ProgramsGrid_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var chosen = Chosen();
        if (chosen.Count == 0)
        {
            e.Handled = true;
            return;
        }

        var one = chosen.Count == 1;
        MenuUninstall.Header = ActionName(chosen);
        MenuUninstall.IsEnabled = CanAct(chosen);
        MenuOpen.Visibility = one ? Visibility.Visible : Visibility.Collapsed;
        MenuOpen.IsEnabled = one && LocationOf(chosen[0]).Length > 0;
        MenuCopyName.Header = one ? "Copy name" : "Copy names";
        MenuCopyDetails.Header = one ? "Copy all details" : "Copy details of all";
    }

    // ---------- Uninstall (runs the program's OWN uninstaller) ----------

    private async void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (RepairEngine.Busy)
        {
            ThemedDialog.Notify(this, "Repair is running",
                "Wait until the check in Repair is finished, then uninstall.", DialogKind.Info);
            return;
        }
        if (WingetEngine.Busy)
        {
            ThemedDialog.Notify(this, "Apps are being installed",
                "Wait until Install & Update has finished, then uninstall.", DialogKind.Info);
            return;
        }
        var chosen = Chosen();
        if (chosen.Count > 1)
        {
            await UninstallSeveralAsync(chosen);
            return;
        }
        if (Selected is { } broken && CanRemoveLeftovers(broken))
        {
            await RemoveLeftoversAsync(broken);
            return;
        }
        if (Selected is not { } p || !CanUninstall(p)) return;
        if (p.IsStoreApp)
        {
            await UninstallStoreAppAsync(p);
            return;
        }

        var launcher = ProgramFolders.LauncherName(p);
        var silent = SilentUninstall.Plan(p) is not null;
        var message = launcher.Length > 0
            ? "This app is removed through " + launcher + ". Confirm the removal in its window."
            : silent
                ? "It is uninstalled here in CleanWin, without other windows. If the app is running, it is closed first."
                : "This app's uninstaller has no silent way, so its own window opens. If the app is running, it is closed first.";

        var kind = DialogKind.Question;
        if (p.IsProtected) // only reachable in Expert mode
        {
            message = p.ProtectionKind + ": " + p.ProtectionReason + "\n\n" + message;
            kind = DialogKind.Warning;
        }

        if (!ThemedDialog.Ask(this, "Uninstall " + p.Name + "?", message, "Uninstall", "Cancel", kind)) return;

        await UninstallOneAsync(p, silent);
    }

    // One app: the screen covers the window until the uninstaller has done its part.
    private async Task UninstallOneAsync(InstalledProgram p, bool silent)
    {
        InstallScreen.BeginRemoval(new[] { p });
        ShowRemoval(p, silent);
        var watch = StartUninstaller(p, Expert, silent);
        if (watch is null)
        {
            InstallScreen.Dismiss();
            return;
        }

        var closedFor = 0;
        var gaveUp = false;
        while (!watch.Outcome.Task.IsCompleted)
        {
            await Task.WhenAny(watch.Outcome.Task, Task.Delay(1000));
            var running = watch.Tree?.IsRunning();
            if (_checking || _waiting != watch) continue; // being finished, or no longer waited for

            // A silent uninstaller that ends and leaves the app there has failed without saying it.
            closedFor = silent && running == false && UninstallRunner.EntryExists(p) ? closedFor + 1 : 0;
            if (closedFor >= SecondsAfterExit)
            {
                gaveUp = true;
                StopWaiting();
            }
        }
        InstallScreen.Dismiss();

        if (gaveUp && ThemedDialog.Ask(this, p.Name + " was not removed",
                "Its silent uninstaller ended without removing it. Open the app's own uninstaller, with its windows?",
                "Open it", "Not now", DialogKind.Warning) && CanUninstall(p))
            StartUninstaller(p, Expert, silent: false);
    }

    private void ShowRemoval(InstalledProgram p, bool silent)
    {
        var plan = silent ? SilentUninstall.Plan(p) : null;
        InstallScreen.StartRemoval(p, silent,
            p.IsStoreApp ? "Remove-AppxPackage " + p.Name
            : plan is { } quiet ? quiet.Exe + " " + quiet.Args : p.UninstallCommand);
    }

    // Starts the app's own uninstaller and begins watching it. null: it could not start.
    private Watch? StartUninstaller(InstalledProgram p, bool expert, bool silent)
    {
        var launcher = ProgramFolders.LauncherName(p);
        var check = new RemovalCheck(p, _all); // before starting: remembers what exists now
        var traces = TraceProfile.Capture(p, _all);
        var ids = _all.Select(x => x.Id).ToHashSet();
        ForceClose.For(p, _all); // forced: a running app must not block its own removal
        var process = UninstallRunner.Start(p, expert, silent, out var error);
        if (process is null && error.Length > 0)
        {
            if (_batch) _problems[p.Name] = error;
            else ThemedDialog.Notify(this, "The uninstaller could not start", p.Name + "\n\n" + error, DialogKind.Error);
            SetStatus(error);
            return null;
        }

        // We never wait for the process to close: a launcher such as Steam stays open for hours.
        // RemovalCheck looks for proof that the app is gone.
        _watches.RemoveAll(w => w.Program.Id == p.Id);
        ProcessTree? tree = null;
        try
        {
            if (process is not null && launcher.Length == 0) tree = new ProcessTree(process.Id);
        }
        catch (InvalidOperationException) { /* no process to follow */ }

        var watch = new Watch
        {
            Program = p, Process = process, Tree = tree, Launcher = launcher,
            IdsAtStart = ids, Check = check, Traces = traces,
        };
        _waiting = watch;
        _watches.Add(watch);

        SetStatus(launcher.Length > 0
            ? "Waiting for " + launcher + " to remove " + p.Name + "..."
            : "Waiting for " + p.Name + " to be uninstalled...");
        UpdateButtons();
        return watch;
    }

    // ---------- Several apps, one after the other ----------

    private async Task UninstallSeveralAsync(List<InstalledProgram> chosen)
    {
        if (!Idle) return;

        var expert = Expert;
        var eligible = chosen.Where(IsEligible).ToList();
        var leftOut = chosen.Where(p => !IsEligible(p)).ToList();

        // Those that need no answer go first, so most of the work is done unattended.
        // Broken apps come at the very end: each has its own window to choose what goes.
        var silent = eligible.Where(p => !p.IsBroken && (p.IsStoreApp || SilentUninstall.Plan(p) is not null)).ToList();
        var asking = eligible.Where(p => !p.IsBroken && !silent.Contains(p)).ToList();
        var broken = eligible.Where(p => p.IsBroken).ToList();
        var queue = silent.Concat(asking).ToList();
        if (eligible.Count == 0 || !ConfirmSeveral(eligible, asking, leftOut)) return;

        var removed = new List<string>();
        var notRemoved = new List<string>();
        var stopped = false;
        _collected.Clear();
        _problems.Clear();
        _batch = true;
        _stopBatch = false;
        UpdateButtons();
        InstallScreen.BeginRemoval(queue);
        try
        {
            for (var i = 0; i < queue.Count; i++)
            {
                while (_checking) await Task.Delay(100);
                if (_stopBatch)
                {
                    notRemoved.AddRange(queue.Skip(i).Select(p => p.Name));
                    break;
                }

                var done = await UninstallOneOfSeveralAsync(queue[i], i + 1, queue.Count, expert);
                InstallScreen.DoneRemoval(queue[i], done, _problems.TryGetValue(queue[i].Name, out var why) ? why : "");
                (done ? removed : notRemoved).Add(queue[i].Name);
            }
            while (_checking) await Task.Delay(100); // a search may still be running
        }
        catch (Exception ex)
        {
            ThemedDialog.Notify(this, "The uninstall stopped", ex.Message, DialogKind.Error);
        }
        finally
        {
            if (_scans.Count > 0)
            {
                SetStatus("Searching for leftovers...");
                InstallScreen.SearchingLeftovers();
                await Task.WhenAll(_scans.ToArray()); // each one handles its own errors
                _scans.Clear();
            }
            InstallScreen.Dismiss();
            stopped = _stopBatch;
            _batch = false;
            _stopBatch = false;
            _waiting = null;
            LoadPrograms();
            UpdateButtons();
        }
        SetStatus(DefaultStatus);

        if (notRemoved.Count > 0)
            ThemedDialog.Notify(this, "Some apps were not removed",
                Lines(notRemoved.Select(n => _problems.TryGetValue(n, out var why) ? n + ": " + why : n).ToList(), 10)
                    + "\n\nYou can uninstall them one by one to see what their uninstaller says.",
                DialogKind.Warning);

        var shown = ShowCollected(removed.Count, expert);

        foreach (var app in broken)
        {
            if (stopped)
            {
                notRemoved.Add(app.Name);
                continue;
            }
            await CleanUpAsync(app);
            (_all.All(x => x.Id != app.Id) ? removed : notRemoved).Add(app.Name);
        }

        // Said only when nothing else has already told how it ended.
        if (broken.Count > 0 || (!shown && notRemoved.Count == 0))
            ThemedDialog.Notify(this, "Finished", removed.Count + " of " + eligible.Count + " removed.",
                removed.Count == eligible.Count ? DialogKind.Success : DialogKind.Warning);
    }

    // All the leftovers of the group in one window. Nothing is removed until the person chooses.
    private bool ShowCollected(int count, bool expert)
    {
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var found = new Dictionary<string, Residue>(StringComparer.OrdinalIgnoreCase);
        foreach (var (app, items) in _collected)
        {
            foreach (var item in items)
            {
                // Found for two apps: the more cautious of the two ratings counts.
                if (found.TryGetValue(item.Location, out var existing) && existing.Risk >= item.Risk) continue;
                found[item.Location] = item;
                owners[item.Location] = app;
            }
        }

        var names = _collected.Select(c => c.App).ToList();
        _collected.Clear();
        if (found.Count == 0) return false;

        var label = string.Join(", ", names.Take(3)) + (names.Count > 3 ? " and " + (names.Count - 3) + " more" : "");
        var list = found.Values.OrderBy(r => r.Risk).ThenBy(r => r.Location, StringComparer.OrdinalIgnoreCase).ToList();
        ResultWindow.Present(this, new InstalledProgram { Name = label }, list, expert,
            title: "Leftovers of " + Words.Count(Math.Max(count, names.Count), "removed app", "removed apps"),
            owners: owners);
        LoadPrograms();
        return true;
    }

    // One confirmation for the whole group, and a second one if protected items are in it.
    private bool ConfirmSeveral(List<InstalledProgram> apps, List<InstalledProgram> asking,
                                List<InstalledProgram> leftOut)
    {
        var message = Lines(apps.Select(p => p.Name).ToList(), 8)
            + "\n\nThey are uninstalled automatically, one after the other. The leftovers are shown together at the end."
            + (asking.Count > 0
                ? "\n\nThese cannot be uninstalled silently, so their uninstaller will ask you (they go last):\n"
                  + Lines(asking.Select(p => p.Name).ToList(), 5)
                : "")
            + (apps.Any(p => p.IsStoreApp)
                ? "\n\nStore apps are removed with their data, which cannot be restored from the Safe Vault." : "")
            + (apps.Any(p => p.IsBroken)
                ? "\n\nBroken apps have no uninstaller: at the very end you choose what to remove for each." : "")
            + (leftOut.Count > 0 ? "\n\nLeft out: " + Words.Count(leftOut.Count, "app", "apps")
                + " that cannot be uninstalled now." : "");
        if (!ThemedDialog.Ask(this, "Uninstall " + Words.Count(apps.Count, "app", "apps") + "?", message,
                "Uninstall", "Cancel", apps.Any(p => p.IsStoreApp) ? DialogKind.Warning : DialogKind.Question))
            return false;

        var risky = apps.Where(p => p.IsProtected).ToList(); // only reachable in Expert mode
        return risky.Count == 0 || ThemedDialog.Ask(this, "Uninstall protected items too?",
            Lines(risky.Select(p => p.Name + " (" + p.ProtectionKind + ")").ToList(), 8)
                + "\n\nRemoving them can stop Windows, your hardware or other apps from working.",
            "Uninstall anyway", "Cancel", DialogKind.Warning);
    }

    // true if the app was removed. Not used for broken apps.
    private async Task<bool> UninstallOneOfSeveralAsync(InstalledProgram chosen, int number, int total, bool expert)
    {
        LoadPrograms(); // fresh: an earlier uninstall may have removed or changed this one too
        var p = _all.FirstOrDefault(x => x.Id == chosen.Id);
        if (p is null) return true; // already gone
        if (p.IsBroken)
        {
            _problems[p.Name] = "its uninstaller is no longer there";
            return false;
        }
        if (p.IsStoreApp)
        {
            ShowRemoval(p, silent: true);
            return await RemoveStoreAppAsync(p);
        }

        var silent = SilentUninstall.Plan(p) is not null;
        ShowRemoval(p, silent);
        var watch = StartUninstaller(p, expert, silent);
        if (watch is null) return false;

        // Without a process to follow (or with a launcher) only Skip can end the wait.
        var tree = watch.Tree;

        var step = "(" + number + " of " + total + ") ";
        var status = silent
            ? step + "Uninstalling " + p.Name + "..."
            : step + p.Name + " needs your answer in its uninstaller window.";
        SetStatus(status);

        var closedFor = 0;
        while (!watch.Outcome.Task.IsCompleted)
        {
            await Task.WhenAny(watch.Outcome.Task, Task.Delay(1000));
            var running = tree?.IsRunning();
            if (_checking || _waiting != watch) continue; // being finished, or skipped

            closedFor = running == false && UninstallRunner.EntryExists(p) ? closedFor + 1 : 0;
            if (closedFor >= SecondsAfterExit)
            {
                _problems[p.Name] = "its uninstaller closed without removing it";
                StopWaiting();
            }
            else if (silent && DateTime.UtcNow - watch.Started > MaxSilent)
            {
                _problems[p.Name] = "its uninstaller did not finish";
                StopWaiting();
            }
        }
        var done = await watch.Outcome.Task;

        // Let it close completely before the next one starts. One with windows may sit on its
        // last page until someone clicks, so it is not waited for as long.
        for (var i = 0; done && i < (silent ? 600 : 30) && tree?.IsRunning() == true; i++) await Task.Delay(100);
        return done;
    }

    // ---------- Store apps (removed by Windows itself) ----------

    private async Task UninstallStoreAppAsync(InstalledProgram p)
    {
        if (!ThemedDialog.Ask(this, "Uninstall " + p.Name + "?",
                "Windows removes the app together with its data, such as settings and saves. "
                + "This cannot be restored from the Safe Vault.",
                "Uninstall", "Cancel", DialogKind.Warning)) return;

        InstallScreen.BeginRemoval(new[] { p });
        ShowRemoval(p, silent: true);
        await RemoveStoreAppAsync(p);
        InstallScreen.Dismiss();
    }

    // true if the app was removed.
    private async Task<bool> RemoveStoreAppAsync(InstalledProgram p)
    {
        var removed = false;
        _checking = true;
        UpdateButtons();
        try
        {
            SetStatus("Windows is removing " + p.Name + "...");
            var error = await Task.Run(() => StoreApps.Remove(p));
            if (error.Length > 0)
            {
                if (!_batch) InstallScreen.Dismiss();
                SetStatus(error);
                if (_batch) _problems[p.Name] = error;
                else ThemedDialog.Notify(this, "The app was not removed", p.Name + "\n\n" + error, DialogKind.Error);
                return false;
            }
            removed = true;
            InstallScreen.Removed(p);

            SetStatus("Searching for what " + p.Name + " left behind...");
            await LoadStoreAsync();
            var installed = _all;
            var residues = await Task.Run(() => ResidueScanner.ScanStoreApp(p, installed));
            SetStatus(DefaultStatus);
            if (_batch) _collected.Add((p.Name, residues));
            else
            {
                InstallScreen.Dismiss();
                ResultWindow.Present(this, p, residues, expert: true);
            }
        }
        catch (Exception ex)
        {
            if (!_batch) InstallScreen.Dismiss();
            SetStatus("The removal failed: " + ex.Message);
            if (_batch) _problems[p.Name] = ex.Message;
            else ThemedDialog.Notify(this, "The removal failed", ex.Message, DialogKind.Error);
        }
        finally
        {
            _checking = false;
            UpdateButtons();
        }
        return removed;
    }

    // ---------- Broken apps (no uninstaller to run) ----------

    private async Task RemoveLeftoversAsync(InstalledProgram chosen)
    {
        var message = (chosen.Health == ProgramHealth.Orphaned
                          ? "The app's files are gone. CleanWin will search for what is left."
                          : "There is no uninstaller to run, and the app may still work. CleanWin will search for its files.")
                      + "\n\nNothing is removed until you choose it in the next window.";
        if (!ThemedDialog.Ask(this, "Remove leftovers of " + chosen.Name + "?", message, "Search", "Cancel",
                chosen.Health == ProgramHealth.Orphaned ? DialogKind.Question : DialogKind.Warning)) return;

        await CleanUpAsync(chosen);
    }

    private async Task CleanUpAsync(InstalledProgram chosen)
    {
        _checking = true;
        UpdateButtons();
        try
        {
            LoadPrograms(); // fresh: the situation may have changed since the list was read
            var p = _all.FirstOrDefault(x => x.Id == chosen.Id);
            if (p is null || !p.CanCleanUp)
            {
                ThemedDialog.Notify(this, "The list has changed",
                    chosen.Name + " is no longer in the same state. Check the list and try again.");
                return;
            }

            SetStatus("Searching the whole PC for what belongs to " + p.Name + ". This can take a minute...");
            var installed = _all;
            var residues = await Task.Run(() =>
                ResidueScanner.Scan(p, installed, TraceProfile.Capture(p, installed)));
            SetStatus(DefaultStatus);
            ResultWindow.Present(this, p, residues, expert: true);
            LoadPrograms();
        }
        catch (Exception ex)
        {
            SetStatus("The leftover scan failed: " + ex.Message);
            ThemedDialog.Notify(this, "The leftover scan failed", ex.Message, DialogKind.Error);
        }
        finally
        {
            _checking = false;
            UpdateButtons();
        }
    }

    private void StopWaiting_Click(object sender, RoutedEventArgs e)
    {
        if (_batch)
        {
            _stopBatch = true;
            SetStatus("Stopping: no other uninstaller will be started.");
        }
        StopWaiting();
        UpdateButtons();
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => StopWaiting();

    private void StopWaiting()
    {
        if (_waiting is not { } watch) return;
        SetStatus("Stopped waiting. If " + watch.Program.Name + " is removed later, you will still see the result.");
        _waiting = null;
        watch.Outcome.TrySetResult(false); // the watch itself stays in the list
        UpdateButtons();
    }

    private async void Timer_Tick(object? sender, EventArgs e)
    {
        foreach (var w in _watches) w.Tree?.IsRunning(); // notes the new processes while they appear
        if (_checking) return;

        var done = _watches.FirstOrDefault(w => w.Check.IsRemoved());
        if (done is null)
        {
            // With several apps nothing is given up automatically: the next uninstaller must not
            // start while this one may still be running.
            if (!_batch && _waiting is not null && DateTime.UtcNow - _waiting.Started > (InstallScreen.Removing ? MaxSilent : MaxWait)) StopWaiting();
            return;
        }

        _checking = true;
        _watches.Remove(done);
        if (_waiting == done) _waiting = null;
        UpdateButtons();

        var removed = true; // the entry is gone, even if the search below fails
        try
        {
            removed = await FinishAsync(done);
        }
        catch (Exception ex)
        {
            SetStatus("The leftover scan failed: " + ex.Message);
            if (!_batch) ThemedDialog.Notify(this, "The leftover scan failed", ex.Message, DialogKind.Error);
        }
        finally
        {
            done.Process?.Dispose();
            _checking = false;
            UpdateButtons();
            done.Outcome.TrySetResult(removed);
        }
    }

    // The program is gone from the list: look for leftovers without making the person wait.
    // false if the app turned out to be only updated.
    private async Task<bool> FinishAsync(Watch watch)
    {
        var p = watch.Program;
        LoadPrograms(); // it leaves the list at once
        InstallScreen.Removed(p);
        SetStatus(p.Name + " was uninstalled. Searching for leftovers...");

        // A short moment for the uninstaller to close: at most 3 seconds, none if it already has.
        for (var i = 0; i < 60 && watch.Tree?.IsRunning() == true; i++) await Task.Delay(50);
        await Task.Delay(150);

        LoadPrograms();
        if (WasUpdated(watch)) return false;

        var installed = _all;
        if (_batch)
        {
            // Not waited for: the next uninstaller starts now, and the results are gathered at the end.
            _scans.Add(ScanInBackgroundAsync(p, installed, watch.Traces));
            return true;
        }

        var residues = await Task.Run(() => ResidueScanner.Scan(p, installed, watch.Traces)
            .Where(StillThere) // the uninstaller may have deleted some while we were searching
            .ToList());

        LoadPrograms();
        if (WasUpdated(watch)) return false; // the new version may have appeared during the search
        SetStatus(DefaultStatus);
        // Another app may be on the screen: one given up earlier can finish meanwhile.
        if (_waiting is null) InstallScreen.Dismiss();
        ResultWindow.Present(this, p, residues, Expert);
        return true;
    }

    // Several apps: searches for the leftovers of one app without holding up the others.
    private async Task ScanInBackgroundAsync(InstalledProgram p, List<InstalledProgram> installed, TraceProfile traces)
    {
        try
        {
            await _scanGate.WaitAsync();
            List<Residue> residues;
            try
            {
                residues = await Task.Run(() => ResidueScanner.Scan(p, installed, traces)
                    .Where(StillThere) // the uninstaller may have deleted some while we were searching
                    .ToList());
            }
            finally
            {
                _scanGate.Release();
            }
            _collected.Add((p.Name, residues)); // back on the interface thread here
        }
        catch (Exception ex)
        {
            SetStatus("The leftover scan of " + p.Name + " failed: " + ex.Message);
        }
    }

    // A new entry with the same name and another version means it was updated, not removed.
    private bool WasUpdated(Watch watch)
    {
        var p = watch.Program;
        if (!_all.Any(x => x.Name == p.Name && x.Version != p.Version && !watch.IdsAtStart.Contains(x.Id)))
            return false;

        SetStatus(p.Name + " was updated, not uninstalled.");
        return true;
    }

    private static bool StillThere(Residue r) =>
        r.Kind is not (ResidueKind.Folder or ResidueKind.File)
        || Directory.Exists(r.Location) || File.Exists(r.Location);
}
