#if ANDROID
using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Core.App;
#endif

namespace GestionAlmacenVehiculos.Mobile.Services;

/// <summary>Notificaciones locales del chat (canal Android "chat").</summary>
public static class ChatLocalNotifier
{
    public const string ChannelId = "chat";
    private static int _nextId = 1000;

    public static void EnsureChannel()
    {
#if ANDROID
        if (Build.VERSION.SdkInt < BuildVersionCodes.O) return;
        var ctx = Android.App.Application.Context;
        var mgr = (NotificationManager)ctx.GetSystemService(Context.NotificationService)!;
        var channel = new NotificationChannel(ChannelId, "Chat Logi", NotificationImportance.High)
        {
            Description = "Mensajes del chat mediado por Logi Compass",
        };
        channel.EnableVibration(true);
        mgr.CreateNotificationChannel(channel);
#endif
    }

    public static void Show(string title, string body)
    {
#if ANDROID
        EnsureChannel();
        var ctx = Android.App.Application.Context;
        var builder = new NotificationCompat.Builder(ctx, ChannelId)
            .SetContentTitle(title)
            .SetContentText(body)
            .SetStyle(new NotificationCompat.BigTextStyle().BigText(body))
            .SetSmallIcon(Android.Resource.Drawable.StatNotifyChat)
            .SetAutoCancel(true)
            .SetPriority(NotificationCompat.PriorityHigh);

        NotificationManagerCompat.From(ctx).Notify(Interlocked.Increment(ref _nextId), builder.Build());
#else
        _ = title;
        _ = body;
#endif
    }
}
