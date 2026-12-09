namespace GestionAlmacenVehiculos.Shared.Dtos;

/// <summary>Fecha UTC para rejillas. En blanco si no hay marca de tiempo.</summary>
public static class TimestampText
{
    public static bool IsUnset(DateTime utc) =>
        utc == default || utc == DateTime.MinValue;

    public static string FormatLocal(DateTime utc)
    {
        if (IsUnset(utc))
            return "";
        try
        {
            return utc.ToLocalTime().ToString("g");
        }
        catch (ArgumentOutOfRangeException)
        {
            return "";
        }
    }
}
