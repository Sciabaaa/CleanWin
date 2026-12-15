using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;

namespace CleanUninstaller;

// One line of the Privacy page.
public sealed class PrivacyRow : INotifyPropertyChanged
{
    private bool _on;
    private bool _changed;

    public PrivacyTweak Tweak { get; init; } = new();
    public bool Available { get; set; } = true;
    public bool ExpertMode { get; set; }

    public string Name => Tweak.Name;
    public string Description => Tweak.Description;

    // What is given up; for the green ones only when there is something to say.
    public string Effect => !Available ? "Not present on this version of Windows."
        : Tweak.Effect.Length == 0 ? ""
        : Tweak.Risk >= 2 ? "May affect: " + Tweak.Effect
        : "Note: " + Tweak.Effect;

    public Visibility EffectVisibility => Effect.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string EffectColor => !Available || Tweak.Risk == 1 ? "#555555" : Tweak.Risk == 2 ? Palette.Orange : Palette.Red;

    public string RiskColor => Tweak.Risk switch { 1 => Palette.Green, 2 => Palette.Yellow, _ => Palette.Red };
    public string RiskText => Tweak.Risk switch
    {
        1 => "1 · Safe: nothing you use stops working",
        2 => "2 · Check: a feature may stop working",
        _ => "3 · Careful: an important function is lost",
    };

    public bool IsOn
    {
        get => _on;
        set { _on = value; Changed(nameof(IsOn)); Changed(nameof(CanSwitch)); }
    }

    public bool ChangedByUs
    {
        get => _changed;
        set { _changed = value; Changed(nameof(ChangedVisibility)); }
    }

    public Visibility ChangedVisibility => ChangedByUs ? Visibility.Visible : Visibility.Collapsed;

    // The red ones are switched on only in Expert mode; switching them off is always possible.
    public bool Locked => Tweak.Risk >= 3 && !ExpertMode;
    public bool CanSwitch => Available && (!Locked || IsOn);
    public string? SwitchToolTip => !Available ? "Not present on this PC"
        : Locked && !IsOn ? "Switch to Expert mode in Settings to use this" : null;
    public Visibility LockVisibility => Locked && Available ? Visibility.Visible : Visibility.Collapsed;

    // Exactly what is changed in Windows.
    public string Details => string.Join("\n",
        Tweak.Values.Select(v => v.Key + "\n    " + v.Name + " = " + v.Target)
            .Concat(Tweak.Services.Select(s => "Service " + s.Name + " → Disabled"))
            .Concat(Tweak.Tasks.Select(t => "Scheduled task " + t + " → Disabled")));

    public bool Matches(string text) =>
        text.Length == 0
        || Name.Contains(text, StringComparison.OrdinalIgnoreCase)
        || Description.Contains(text, StringComparison.OrdinalIgnoreCase)
        || Tweak.Group.Contains(text, StringComparison.OrdinalIgnoreCase);

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class PrivacyGroup : INotifyPropertyChanged
{
    public string Name { get; init; } = "";
    public List<PrivacyRow> Rows { get; init; } = new();
    public string CountText => Rows.Count(r => r.IsOn) + " of " + Rows.Count(r => r.Available) + " on";

    public void Recount() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CountText)));
    public event PropertyChangedEventHandler? PropertyChanged;
}
