namespace GestionAlmacenVehiculos.PC;

/// <summary>Notificación de chat: callback UI + sonido.</summary>
public static class ChatToast
{
    public static Action<string, string>? Handler { get; set; }

    public static void Show(string title, string body)
    {
        try { Handler?.Invoke(title, body); } catch { /* ignore */ }
        try { System.Media.SystemSounds.Asterisk.Play(); } catch { /* ignore */ }
    }
}
