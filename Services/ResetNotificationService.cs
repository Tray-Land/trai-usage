using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using TraiUsage.Usage;
using Windows.Foundation;

namespace TraiUsage.Services;

/// <summary>
/// Schedules in-memory toasts for enabled usage-window resets. This is the one timer that keeps
/// running while the flyout is hidden: the user opts in per card, no network work is involved, and
/// the alert must fire when the reset happens rather than when the flyout is next opened.
/// </summary>
internal static class ResetNotificationService
{
    private readonly record struct PendingReset(
        string Key,
        UsageProvider Provider,
        UsageLimit Limit,
        DateTimeOffset ResetsAt);

    private static readonly HashSet<string> Delivered = [];
    private static DispatcherQueueTimer? _timer;
    private static PendingReset[] _pending = [];
    private static AppNotificationManager? _manager;
    private static TypedEventHandler<AppNotificationManager, AppNotificationActivatedEventArgs>? _invoked;

    // The COM activation argument in Package.appxmanifest; reset toasts don't carry actions.
    public static bool WasLaunchedByNotification =>
        Environment.GetCommandLineArgs().Contains("----AppNotificationActivated:", StringComparer.Ordinal);

    public static void Register(DispatcherQueue dispatcher, DispatcherQueueHandler showFlyout)
    {
        if (_timer is not null)
        {
            return;
        }

        _timer = dispatcher.CreateTimer();
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => NotifyDueResets();

        AppNotificationManager? manager = null;
        try
        {
            if (!AppNotificationManager.IsSupported())
            {
                Debug.WriteLine("Reset notifications are not supported when running as administrator.");
                return;
            }

            manager = AppNotificationManager.Default;
            _invoked = (_, _) => dispatcher.TryEnqueue(showFlyout);
            manager.NotificationInvoked += _invoked;
            manager.Register();
            _manager = manager;
        }
        catch (Exception ex)
        {
            if (manager is not null && _invoked is not null)
            {
                manager.NotificationInvoked -= _invoked;
                _invoked = null;
            }

            Debug.WriteLine($"Reset notification registration failed (0x{ex.HResult:X8}): {ex.Message}");
        }
    }

    public static void Unregister()
    {
        _timer?.Stop();
        if (_manager is { } manager)
        {
            _manager = null;
            try
            {
                manager.NotificationInvoked -= _invoked;
                manager.Unregister();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Reset notification unregistration failed (0x{ex.HResult:X8}): {ex.Message}");
            }
            finally
            {
                _invoked = null;
            }
        }
    }

    public static Task<bool> SendTestAsync()
    {
        if (_manager is not { } manager)
        {
            Debug.WriteLine("Cannot send a test notification: app notifications are not registered.");
            return Task.FromResult(false);
        }

        // Posting talks to Windows out of process; keep that work off the XAML click handler's thread.
        return Task.Run(() => TryShow(manager, "Test notification", "This is a test from Trai Usage.", "reset-test"));
    }

    /// <summary>Reconciles enabled reset notifications with the latest reports.</summary>
    public static void Update(IReadOnlyList<UsageReport>? reports = null)
    {
        if (_timer is null || _manager is null)
        {
            return;
        }

        HashSet<string> enabled = [.. SettingsService.ResetNotifications];
        _pending = [.. (reports ?? UsageProviders.Reports)
            .SelectMany(report => report.Limits
                .Where(limit => limit.ResetsAt is not null)
                .Select(limit => new PendingReset(
                    UsageCardSelection.KeyOf(report.Provider, limit),
                    report.Provider,
                    limit,
                    limit.ResetsAt!.Value)))
            .Where(reset => enabled.Contains(reset.Key))];
        Rearm(DateTimeOffset.UtcNow);
    }

    private static void NotifyDueResets()
    {
        if (_manager is not { } manager)
        {
            return;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (PendingReset reset in _pending)
        {
            string id = $"{reset.Key}@{reset.ResetsAt.UtcTicks}";
            if (reset.ResetsAt <= now && Delivered.Add(id))
            {
                TryShow(manager,
                    $"{UsageFormatter.ProviderName(reset.Provider)} usage reset",
                    $"{reset.Limit.Title} is ready for a new usage window.",
                    $"reset-{TagHash(reset.Key)}");
            }
        }

        Rearm(now);
    }

    private static void Rearm(DateTimeOffset now)
    {
        _timer!.Stop();
        DateTimeOffset[] pending = [.. _pending
            .Where(reset => !Delivered.Contains($"{reset.Key}@{reset.ResetsAt.UtcTicks}"))
            .Select(reset => reset.ResetsAt)];
        DateTimeOffset? next = pending.Length > 0 ? pending.Min() : null;
        if (next is null)
        {
            return;
        }

        _timer.Interval = next > now ? next.Value - now : TimeSpan.FromMilliseconds(100);
        _timer.Start();
    }

    private static bool TryShow(AppNotificationManager manager, string title, string message, string tag)
    {
        try
        {
            AppNotification notification = new AppNotificationBuilder()
                .AddText(title)
                .AddText(message)
                .BuildNotification();
            notification.Tag = tag;
            notification.ExpiresOnReboot = true;
            manager.Show(notification);
            if (notification.Id != 0)
            {
                return true;
            }

            Debug.WriteLine($"Windows did not accept app notification '{tag}'.");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not show app notification '{tag}' (0x{ex.HResult:X8}): {ex.Message}");
        }

        return false;
    }

    private static string TagHash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..16];
}
