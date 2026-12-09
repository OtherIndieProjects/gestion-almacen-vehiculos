namespace GestionAlmacenVehiculos.PC.Labels;

internal sealed record LabelMediaPreset(
    string Id,
    string DisplayName,
    double WidthMm,
    double HeightMm)
{
    public static IReadOnlyList<LabelMediaPreset> All { get; } =
    [
        new("50x30", "Pegatina 50×30 mm", 50, 30),
        new("58x40", "Térmica 58×40 mm", 58, 40),
        new("70x40", "70×40 mm", 70, 40),
        new("100x70", "100×70 mm", 100, 70),
        new("100x150", "100×150 mm", 100, 150),
        new("custom", "Personalizado", 70, 40),
    ];
}

internal static class LabelSymbology
{
    public static IReadOnlyList<string> Formats { get; } =
        ["auto", "code128", "qr"];

    public static string AutoFormat(string code)
    {
        var c = code ?? "";
        if (c.Contains("http", StringComparison.OrdinalIgnoreCase)
            || c.Length > 40)
            return "qr";
        return "code128";
    }
}
