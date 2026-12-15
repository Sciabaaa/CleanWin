using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace CleanUninstaller;

// What one item of the Safe Vault is, in words.
internal static class VaultText
{
    public const string Files = "Files and folders", Registry = "Registry", System = "Services and system";

    public static string Kind(QuarantineItem i) =>
        i.Type switch
        {
            "service" => "Service",
            "task" => "Scheduled task",
            "firewall" => "Firewall rule",
            "path" => "PATH entry",
            _ => i.Stored.Length > 0 ? (i.IsFolder ? "Folder" : "File")
                : i.Value is not null ? "Registry value" : "Registry key",
        };

    public static string Group(QuarantineItem i) =>
        i.Type.Length > 0 ? System : i.Stored.Length > 0 ? Files : Registry;

    // The short name, and where it was.
    public static (string Name, string Where) Describe(QuarantineItem i)
    {
        if (i.Type == "task") return (LastPart(i.Original), "Task Scheduler: " + i.Original);
        if (i.Type == "path") return (string.Join(";", i.Entries ?? Array.Empty<string>()), i.Original);
        if (i.Value is { } value)
        {
            var name = value.Name.Length == 0 ? "(default)" : value.Name;
            return (i.Type == "firewall" ? name : LastPart(name), i.Original + "   [value: " + name + "]");
        }
        return (LastPart(i.Original), i.Original);
    }

    private static string LastPart(string path)
    {
        var part = path.TrimEnd('\\');
        part = part.Substring(part.LastIndexOf('\\') + 1);
        return part.Length > 0 ? part : path;
    }

    // "2 folders, 6 registry values, 1 service"
    public static string Summary(IReadOnlyCollection<QuarantineItem> items) =>
        string.Join(", ", items.GroupBy(Kind).OrderByDescending(g => g.Count()).Select(g =>
        {
            var one = g.Key == "PATH entry" ? g.Key : g.Key.ToLowerInvariant();
            var many = g.Key == "PATH entry" ? "PATH entries" : g.Key == "Registry key" ? "registry keys" : one + "s";
            return Words.Count(g.Count(), one, many);
        }));

    public static string DaysLeft(DateTime created)
    {
        var days = (int)Math.Ceiling((created.AddDays(Quarantine.Days) - DateTime.Now).TotalDays);
        return days <= 0 ? "Expires today" : Words.Count(days, "day", "days") + " left";
    }

    public static string When(DateTime created) =>
        created.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
}

// A removal, as a card of the Safe Vault.
public sealed class VaultEntry : INotifyPropertyChanged
{
    private bool _selected;

    public QuarantineSession Session { get; init; } = new();
    public ImageSource? Icon { get; init; }

    public string Name => Session.Program;
    public string Initial => Name.Length > 0 ? Name.Substring(0, 1).ToUpperInvariant() : "?";
    public string BadgeColor => Palette.BadgeFor(Name);
    public Visibility LetterVisibility => Icon is null ? Visibility.Visible : Visibility.Collapsed;
    public string Contents => Words.Count(Session.Count, "item", "items") + "  ·  " + VaultText.Summary(Session.Items);
    public string WhenText => "Removed " + VaultText.When(Session.Created);
    public string LeftText => VaultText.DaysLeft(Session.Created);

    // How much of the time in the vault is still left, on a bar 140 wide.
    public double LeftWidth => 140 * Math.Clamp(
        1 - (DateTime.Now - Session.Created).TotalDays / Math.Max(1, Quarantine.Days), 0.02, 1);

    public bool IsSelected
    {
        get => _selected;
        set
        {
            _selected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

// One item inside a removal.
public sealed class VaultItemRow : INotifyPropertyChanged
{
    private bool _selected;
    private string _size = "";

    public QuarantineItem Item { get; init; } = new();
    public string Kind => VaultText.Kind(Item);
    public string Group => VaultText.Group(Item);
    public string Name => VaultText.Describe(Item).Name;
    public string Where => VaultText.Describe(Item).Where;

    public string SizeText
    {
        get => _size;
        set { _size = value; Changed(nameof(SizeText)); }
    }

    public bool IsSelected
    {
        get => _selected;
        set { _selected = value; Changed(nameof(IsSelected)); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
