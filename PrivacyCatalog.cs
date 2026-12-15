namespace CleanUninstaller;

// One registry value of a tweak: what it becomes when the protection is on,
// and what Windows has when nobody touched it (null = the value is not there).
public sealed record RegSetting(string Key, string Name, object Target, object? Default = null);

// A service switched to Disabled; Default is its start type on a fresh Windows.
public sealed record ServiceSetting(string Name, string Default);

// One privacy protection. Risk: 1 = nothing you use stops working, 2 = a feature may stop working,
// 3 = an important function is lost.
public sealed class PrivacyTweak
{
    public string Id { get; init; } = "";
    public string Group { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Effect { get; init; } = "";      // what you give up
    public int Risk { get; init; } = 1;
    public RegSetting[] Values { get; init; } = System.Array.Empty<RegSetting>();
    public ServiceSetting[] Services { get; init; } = System.Array.Empty<ServiceSetting>();
    public string[] Tasks { get; init; } = System.Array.Empty<string>();   // scheduled tasks switched off
}

// The protections offered by the Privacy page. Only settings that can be put back:
// nothing is removed from Windows and security features are not touched.
public static class PrivacyCatalog
{
    public const string Diagnostics = "Diagnostics", Ads = "Ads and suggestions", Search = "Search",
        Activity = "Activity and typing", Sharing = "Location and sharing", Ai = "AI", Edge = "Microsoft Edge";

    public static readonly string[] Groups = { Diagnostics, Ads, Search, Activity, Sharing, Ai, Edge };

    private const string Cdm = @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string Explorer = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string SearchSettings = @"HKCU\Software\Microsoft\Windows\CurrentVersion\SearchSettings";
    private const string DataPolicy = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection";
    private const string SystemPolicy = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\System";
    private const string EdgePolicy = @"HKLM\SOFTWARE\Policies\Microsoft\Edge";
    private const string Ceip = @"\Microsoft\Windows\Customer Experience Improvement Program\";
    private const string Appraiser = @"\Microsoft\Windows\Application Experience\";

    private static RegSetting V(string key, string name, object target, object? standard = null) =>
        new(key, name, target, standard);

    // A ContentDeliveryManager switch: Windows writes 1 when the user never changed it.
    private static RegSetting Off(string name) => new(Cdm, name, 0, 1);

    public static readonly PrivacyTweak[] All =
    {
        // ----- Diagnostics -----
        new() { Id = "diagnostic-data", Group = Diagnostics, Name = "Send only the required diagnostic data",
            Description = "Windows stops sending the optional data about how you use the PC and its apps.",
            Effect = "Settings shows that this is managed by your organization.",
            Values = new[] { V(DataPolicy, "AllowTelemetry", 1) } },
        new() { Id = "tailored-experiences", Group = Diagnostics, Name = "No tailored experiences",
            Description = "Microsoft no longer uses your diagnostic data to choose tips and ads for you.",
            Values = new[] { V(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy",
                "TailoredExperiencesWithDiagnosticDataEnabled", 0) } },
        new() { Id = "feedback", Group = Diagnostics, Name = "No feedback requests",
            Description = "Windows stops asking for your opinion.",
            Values = new[] { V(@"HKCU\Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0),
                V(DataPolicy, "DoNotShowFeedbackNotifications", 1) } },
        new() { Id = "ceip", Group = Diagnostics, Name = "Leave the Customer Experience Improvement Program",
            Description = "Turns off the program's policy and its scheduled tasks.",
            Values = new[] { V(@"HKLM\SOFTWARE\Policies\Microsoft\SQMClient\Windows", "CEIPEnable", 0) },
            Tasks = new[] { Ceip + "Consolidator", Ceip + "UsbCeip" } },
        new() { Id = "disk-data", Group = Diagnostics, Name = "No disk diagnostic reports",
            Description = "Turns off the task that sends information about your disks to Microsoft.",
            Tasks = new[] { @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector" } },
        new() { Id = "telemetry-service", Group = Diagnostics, Risk = 2, Name = "Turn off the telemetry service",
            Description = "Disables Connected User Experiences and Telemetry (DiagTrack) and its message service.",
            Effect = "Some Xbox achievements and the Windows Insider Program may stop working.",
            Services = new[] { new ServiceSetting("DiagTrack", "auto"), new ServiceSetting("dmwappushservice", "demand") } },
        new() { Id = "compatibility", Group = Diagnostics, Risk = 2, Name = "Turn off compatibility telemetry",
            Description = "Disables the tasks that take an inventory of your apps and drivers for Microsoft.",
            Effect = "Windows Update may not know whether the PC is ready for a new Windows version.",
            Tasks = new[] { Appraiser + "Microsoft Compatibility Appraiser", Appraiser + "Microsoft Compatibility Appraiser Exp",
                Appraiser + "ProgramDataUpdater", @"\Microsoft\Windows\Autochk\Proxy" } },
        new() { Id = "error-reporting", Group = Diagnostics, Risk = 2, Name = "Turn off Windows Error Reporting",
            Description = "Crash reports are no longer sent to Microsoft.",
            Effect = "A crashing app gets no automatic solution from Windows.",
            Values = new[] { V(@"HKLM\SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1) } },

        // ----- Ads and suggestions -----
        new() { Id = "advertising-id", Group = Ads, Name = "Turn off the advertising ID",
            Description = "Apps can no longer use an ID to show you personalised ads.",
            Values = new[] { V(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1) } },
        new() { Id = "start-ads", Group = Ads, Name = "No suggestions in Start",
            Description = "Hides recommended apps and tips in the Start menu.",
            Values = new[] { V(Explorer, "Start_IrisRecommendations", 0), Off("SystemPaneSuggestionsEnabled"),
                Off("SubscribedContent-338388Enabled") } },
        new() { Id = "app-installs", Group = Ads, Name = "No apps installed behind your back",
            Description = "Windows no longer installs promoted apps and games by itself.",
            Values = new[] { Off("SilentInstalledAppsEnabled"), Off("OemPreInstalledAppsEnabled"),
                Off("PreInstalledAppsEnabled") } },
        new() { Id = "settings-ads", Group = Ads, Name = "No suggested content in Settings",
            Description = "Removes Microsoft's offers from the Settings app.",
            Values = new[] { Off("SubscribedContent-338393Enabled"), Off("SubscribedContent-353694Enabled"),
                Off("SubscribedContent-353696Enabled") } },
        new() { Id = "tips", Group = Ads, Name = "No tips and suggestion pop-ups",
            Description = "Stops the notifications that promote Windows features.",
            Values = new[] { Off("SoftLandingEnabled"), Off("SubscribedContent-338389Enabled") } },
        new() { Id = "lock-screen", Group = Ads, Name = "No ads on the lock screen",
            Description = "Removes the facts, tips and offers shown over the lock screen picture.",
            Values = new[] { Off("RotatingLockScreenOverlayEnabled"), Off("SubscribedContent-338387Enabled") } },
        new() { Id = "welcome", Group = Ads, Name = "No \"finish setting up your PC\" screens",
            Description = "Stops the full-screen reminders and the welcome page after updates.",
            Values = new[] { V(@"HKCU\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement",
                "ScoobeSystemSettingEnabled", 0), Off("SubscribedContent-310093Enabled") } },
        new() { Id = "explorer-ads", Group = Ads, Name = "No offers in File Explorer",
            Description = "Hides the OneDrive and Microsoft 365 messages in File Explorer.",
            Values = new[] { V(Explorer, "ShowSyncProviderNotifications", 0, 1) } },

        // ----- Search -----
        new() { Id = "search-highlights", Group = Search, Name = "No search highlights",
            Description = "Removes the news and pictures from the search box.",
            Values = new[] { V(SearchSettings, "IsDynamicSearchBoxEnabled", 0, 1) } },
        new() { Id = "cloud-search", Group = Search, Name = "No account content in search",
            Description = "Start no longer searches the files and mail of your Microsoft or work account.",
            Values = new[] { V(SearchSettings, "IsMSACloudSearchEnabled", 0, 1),
                V(SearchSettings, "IsAADCloudSearchEnabled", 0, 1) } },
        new() { Id = "web-search", Group = Search, Risk = 2, Name = "No web results in Start",
            Description = "What you type in Start stays on the PC and is not sent to Bing.",
            Effect = "File Explorer also stops suggesting what you typed before.",
            Values = new[] { V(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1) } },

        // ----- Activity and typing -----
        new() { Id = "activity-history", Group = Activity, Name = "No activity history",
            Description = "Windows no longer records and uploads what you open and do.",
            Values = new[] { V(SystemPolicy, "EnableActivityFeed", 0), V(SystemPolicy, "PublishUserActivities", 0),
                V(SystemPolicy, "UploadUserActivities", 0) } },
        new() { Id = "app-tracking", Group = Activity, Name = "Do not track which apps you open",
            Description = "Windows stops counting app launches.",
            Effect = "Start no longer lists your most used apps.",
            Values = new[] { V(Explorer, "Start_TrackProgs", 0, 1) } },
        new() { Id = "typing", Group = Activity, Name = "No inking and typing collection",
            Description = "What you type and write is not used to build a personal dictionary or sent to Microsoft.",
            Values = new[] { V(@"HKCU\Software\Microsoft\Input\TIPC", "Enabled", 0),
                V(@"HKCU\Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1, 0),
                V(@"HKCU\Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1, 0),
                V(@"HKCU\Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0, 1),
                V(@"HKCU\Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", 0, 1) } },
        new() { Id = "online-speech", Group = Activity, Risk = 2, Name = "Turn off online speech recognition",
            Description = "Your voice is no longer sent to Microsoft to be turned into text.",
            Effect = "Voice typing (Windows key + H) stops working.",
            Values = new[] { V(@"HKCU\Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0) } },

        // ----- Location and sharing -----
        new() { Id = "language-list", Group = Sharing, Name = "Hide your language list from websites",
            Description = "Websites can no longer read which languages you have in Windows.",
            Values = new[] { V(@"HKCU\Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1) } },
        new() { Id = "delivery-sharing", Group = Sharing, Name = "Do not share updates with other PCs",
            Description = "Updates are downloaded only from Microsoft and are not uploaded to other computers.",
            Values = new[] { V(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0) } },
        new() { Id = "clipboard-sync", Group = Sharing, Risk = 2, Name = "Keep the clipboard on this PC",
            Description = "What you copy is not synchronised to your other devices.",
            Effect = "You can no longer paste on another device what you copied here.",
            Values = new[] { V(SystemPolicy, "AllowCrossDeviceClipboard", 0) } },
        new() { Id = "location", Group = Sharing, Risk = 3, Name = "Turn off location",
            Description = "No app or Windows feature can find out where the PC is.",
            Effect = "Maps, weather, automatic time zone and Find my device stop knowing where you are.",
            Values = new[] { V(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location",
                "Value", "Deny", "Allow") } },
        new() { Id = "find-my-device", Group = Sharing, Risk = 3, Name = "Turn off Find my device",
            Description = "The position of the PC is never saved to your Microsoft account.",
            Effect = "A lost or stolen PC can no longer be located.",
            Values = new[] { V(@"HKLM\SOFTWARE\Policies\Microsoft\FindMyDevice", "AllowFindMyDevice", 0) } },

        // ----- AI -----
        new() { Id = "recall", Group = Ai, Name = "No Recall snapshots",
            Description = "Windows may not save pictures of your screen (matters on Copilot+ PCs).",
            Values = new[] { V(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1),
                V(@"HKCU\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1) } },
        new() { Id = "click-to-do", Group = Ai, Name = "Turn off Click to Do",
            Description = "Windows no longer analyses what is on screen to suggest actions.",
            Values = new[] { V(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableClickToDo", 1),
                V(@"HKCU\Software\Policies\Microsoft\Windows\WindowsAI", "DisableClickToDo", 1) } },

        // ----- Microsoft Edge -----
        new() { Id = "edge-data", Group = Edge, Name = "Edge sends no diagnostic data",
            Description = "Turns off Edge's diagnostic data, ad personalisation and feedback requests.",
            Effect = "Edge shows that it is managed by your organization.",
            Values = new[] { V(EdgePolicy, "DiagnosticData", 0), V(EdgePolicy, "PersonalizationReportingEnabled", 0),
                V(EdgePolicy, "UserFeedbackAllowed", 0) } },
        new() { Id = "edge-ads", Group = Edge, Name = "No shopping and rewards in Edge",
            Description = "Turns off recommendations, the shopping assistant and Microsoft Rewards.",
            Effect = "Edge shows that it is managed by your organization.",
            Values = new[] { V(EdgePolicy, "ShowRecommendationsEnabled", 0), V(EdgePolicy, "EdgeShoppingAssistantEnabled", 0),
                V(EdgePolicy, "ShowMicrosoftRewards", 0) } },
    };
}
