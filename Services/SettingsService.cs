using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using TraiUsage.Usage;
using Windows.Storage;

namespace TraiUsage.Services;

/// <summary>
/// Typed wrapper over <see cref="ApplicationData.LocalSettings"/>. Every read falls back to a
/// default so a missing or corrupt value never crashes the app. Not for secrets: the only one this
/// app touches is Claude Code's sign-in, which it reads in place and never copies.
/// </summary>
/// <remarks>
/// LocalSettings values must be small (8 KB each) WinRT primitives. Store enums as int, and lists
/// or records as JSON through a source-generated <c>JsonSerializerContext</c> (trim-safe) with
/// <see cref="GetJson"/> / <see cref="SetJson"/>. Anything larger belongs in a file under
/// <c>ApplicationData.Current.LocalFolder</c>.
/// </remarks>
internal static class SettingsService
{
    /// <summary>False until the first launch has shown the flyout.</summary>
    public static bool HasLaunchedBefore
    {
        get => Get(nameof(HasLaunchedBefore), false);
        set => Set(nameof(HasLaunchedBefore), value);
    }

    /// <summary>The limits the tray icon draws bars for, as <see cref="TrayBarSelection"/> keys.</summary>
    public static IReadOnlyList<string> TrayBars
    {
        get => TrayBarSelection.Parse(Get<string?>(nameof(TrayBars), null));
        set => Set(nameof(TrayBars), TrayBarSelection.Format(value));
    }

    /// <summary>The order providers appear in the flyout, tray icon, and tray menu.</summary>
    public static IReadOnlyList<UsageProvider> ProviderOrder
    {
        get => Usage.ProviderOrder.Parse(Get<string?>(nameof(ProviderOrder), null));
        set => Set(nameof(ProviderOrder), Usage.ProviderOrder.Format(value));
    }

    /// <summary>Usage cards the user has collapsed in the flyout.</summary>
    public static IReadOnlyList<string> CollapsedUsageCards
    {
        get => UsageCardSelection.Parse(Get<string?>(nameof(CollapsedUsageCards), null));
        set => Set(nameof(CollapsedUsageCards), UsageCardSelection.Format(value));
    }

    /// <summary>Usage windows that should show a toast when they reset.</summary>
    public static IReadOnlyList<string> ResetNotifications
    {
        get => UsageCardSelection.Parse(Get<string?>(nameof(ResetNotifications), null));
        set => Set(nameof(ResetNotifications), UsageCardSelection.Format(value));
    }

    public static T? GetJson<T>(string key, JsonTypeInfo<T> typeInfo)
    {
        if (Get<string?>(key, null) is not { } json)
        {
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize(json, typeInfo);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    public static void SetJson<T>(string key, T? value, JsonTypeInfo<T> typeInfo) =>
        Set(key, value is null ? null : JsonSerializer.Serialize(value, typeInfo));

    private static T Get<T>(string key, T defaultValue)
    {
        try
        {
            return ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out object? value) && value is T typed
                ? typed
                : defaultValue;
        }
        catch
        {
            return defaultValue;
        }
    }

    private static void Set(string key, object? value)
    {
        try
        {
            if (value is null)
            {
                ApplicationData.Current.LocalSettings.Values.Remove(key);
            }
            else
            {
                ApplicationData.Current.LocalSettings.Values[key] = value;
            }
        }
        catch
        {
            // Settings are best-effort; ignore storage failures.
        }
    }
}
