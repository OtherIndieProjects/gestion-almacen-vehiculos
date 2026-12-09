using ClosedXML.Excel;
using GestionAlmacenVehiculos.Shared.Dtos;

namespace GestionAlmacenVehiculos.PC.Map;

public sealed class LayoutExcelService
{
    public void Export(
        string filePath,
        string warehouseCode,
        string warehouseName,
        int rows,
        int cols,
        WarehouseLayoutDoc layout,
        IReadOnlyList<VehicleUpdateDto> occupancy)
    {
        using var wb = new XLWorkbook();
        var layoutSheet = wb.Worksheets.Add("Layout");
        layoutSheet.Cell(1, 1).Value = "WarehouseCode";
        layoutSheet.Cell(1, 2).Value = "WarehouseName";
        layoutSheet.Cell(1, 3).Value = "Row";
        layoutSheet.Cell(1, 4).Value = "Col";
        layoutSheet.Cell(1, 5).Value = "Zone";
        layoutSheet.Cell(1, 6).Value = "ZoneColor";
        layoutSheet.Cell(1, 7).Value = "Notes";
        layoutSheet.Row(1).Style.Font.Bold = true;

        var r = 2;
        for (var row = 1; row <= rows; row++)
        {
            for (var col = 1; col <= cols; col++)
            {
                var zone = WarehouseLayoutStore.FindZone(layout, row, col);
                layoutSheet.Cell(r, 1).Value = warehouseCode;
                layoutSheet.Cell(r, 2).Value = warehouseName;
                layoutSheet.Cell(r, 3).Value = row;
                layoutSheet.Cell(r, 4).Value = col;
                layoutSheet.Cell(r, 5).Value = zone?.Name ?? "";
                layoutSheet.Cell(r, 6).Value = zone?.ColorHex ?? "";
                layoutSheet.Cell(r, 7).Value = layout.Meta.Notes ?? "";
                r++;
            }
        }
        layoutSheet.Columns().AdjustToContents();

        var occSheet = wb.Worksheets.Add("Ocupacion");
        occSheet.Cell(1, 1).Value = "Row";
        occSheet.Cell(1, 2).Value = "Col";
        occSheet.Cell(1, 3).Value = "Bin";
        occSheet.Cell(1, 4).Value = "Color";
        occSheet.Cell(1, 5).Value = "Model";
        occSheet.Cell(1, 6).Value = "User";
        occSheet.Cell(1, 7).Value = "Time";
        occSheet.Row(1).Style.Font.Bold = true;
        var or = 2;
        foreach (var v in occupancy)
        {
            occSheet.Cell(or, 1).Value = v.Row;
            occSheet.Cell(or, 2).Value = v.Position;
            occSheet.Cell(or, 3).Value = v.Bin;
            occSheet.Cell(or, 4).Value = v.Color ?? "";
            occSheet.Cell(or, 5).Value = v.Model;
            occSheet.Cell(or, 6).Value = v.UserDisplayName;
            occSheet.Cell(or, 7).Value = TimestampText.FormatLocal(v.CreatedAtUtc);
            or++;
        }
        occSheet.Columns().AdjustToContents();

        // Plano: dibujo técnico de zonas (solo diseño; no se importa ocupación).
        var plano = wb.Worksheets.Add("Plano");
        plano.Cell(1, 1).Value = "Plano zonas (diseño)";
        plano.Cell(1, 1).Style.Font.Bold = true;
        plano.Range(1, 1, 1, Math.Max(2, cols + 1)).Merge();
        plano.Cell(2, 1).Value = "Fila\\Col";
        plano.Cell(2, 1).Style.Font.Bold = true;
        for (var col = 1; col <= cols; col++)
        {
            plano.Cell(2, col + 1).Value = col;
            plano.Cell(2, col + 1).Style.Font.Bold = true;
            plano.Cell(2, col + 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        for (var row = 1; row <= rows; row++)
        {
            plano.Cell(row + 2, 1).Value = row;
            plano.Cell(row + 2, 1).Style.Font.Bold = true;
            for (var col = 1; col <= cols; col++)
            {
                var cell = plano.Cell(row + 2, col + 1);
                var zone = WarehouseLayoutStore.FindZone(layout, row, col);
                cell.Value = zone?.Name ?? "";
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                if (zone is not null && TryParseHex(zone.ColorHex, out var color))
                {
                    cell.Style.Fill.BackgroundColor = XLColor.FromColor(color);
                    cell.Style.Font.FontColor = ContrastInk(color);
                }
            }
        }

        plano.Column(1).Width = 10;
        for (var col = 1; col <= cols; col++)
            plano.Column(col + 1).Width = 12;
        for (var row = 1; row <= rows; row++)
            plano.Row(row + 2).Height = 22;

        wb.SaveAs(filePath);
    }

    public (WarehouseLayoutDoc Layout, int MaxRow, int MaxCol, string? WarehouseCode) ImportLayout(string filePath, Guid warehouseId)
    {
        using var wb = new XLWorkbook(filePath);
        var sheet = wb.Worksheets.FirstOrDefault(w =>
                        string.Equals(w.Name, "Layout", StringComparison.OrdinalIgnoreCase))
                    ?? wb.Worksheets.FirstOrDefault(w =>
                        string.Equals(w.Name, "Plano", StringComparison.OrdinalIgnoreCase))
                    ?? wb.Worksheets.First();

        if (string.Equals(sheet.Name, "Plano", StringComparison.OrdinalIgnoreCase))
            return ImportPlano(sheet, warehouseId);

        var header = sheet.Row(1);
        int Col(string name)
        {
            for (var c = 1; c <= 20; c++)
            {
                var v = header.Cell(c).GetString().Trim();
                if (string.Equals(v, name, StringComparison.OrdinalIgnoreCase))
                    return c;
            }
            return -1;
        }

        var cCode = Col("WarehouseCode");
        var cRow = Col("Row");
        var cCol = Col("Col");
        var cZone = Col("Zone");
        var cColor = Col("ZoneColor");
        var cNotes = Col("Notes");
        if (cRow < 0 || cCol < 0)
            throw new InvalidOperationException("excel_layout_invalid");

        var doc = new WarehouseLayoutDoc { WarehouseId = warehouseId };
        var zonesByName = new Dictionary<string, ZoneDef>(StringComparer.OrdinalIgnoreCase);
        var maxRow = 0;
        var maxCol = 0;
        string? whCode = null;
        string? notes = null;

        var last = sheet.LastRowUsed()?.RowNumber() ?? 1;
        for (var r = 2; r <= last; r++)
        {
            if (!int.TryParse(sheet.Cell(r, cRow).GetString(), out var row) || row < 1) continue;
            if (!int.TryParse(sheet.Cell(r, cCol).GetString(), out var col) || col < 1) continue;
            maxRow = Math.Max(maxRow, row);
            maxCol = Math.Max(maxCol, col);
            if (cCode > 0)
            {
                var code = sheet.Cell(r, cCode).GetString().Trim();
                if (!string.IsNullOrWhiteSpace(code))
                    whCode ??= code;
            }
            if (cNotes > 0 && notes is null)
            {
                var n = sheet.Cell(r, cNotes).GetString().Trim();
                if (!string.IsNullOrWhiteSpace(n))
                    notes = n;
            }

            var zoneName = cZone > 0 ? sheet.Cell(r, cZone).GetString().Trim() : "";
            if (string.IsNullOrWhiteSpace(zoneName))
                continue;

            if (!zonesByName.TryGetValue(zoneName, out var zone))
            {
                var color = cColor > 0 ? sheet.Cell(r, cColor).GetString().Trim() : "";
                if (string.IsNullOrWhiteSpace(color) || !color.StartsWith('#'))
                    color = PickColor(zonesByName.Count);
                zone = new ZoneDef { Name = zoneName, ColorHex = color };
                zonesByName[zoneName] = zone;
                doc.Zones.Add(zone);
            }
            else if (cColor > 0)
            {
                var color = sheet.Cell(r, cColor).GetString().Trim();
                if (!string.IsNullOrWhiteSpace(color) && color.StartsWith('#'))
                    zone.ColorHex = color;
            }

            WarehouseLayoutStore.AssignCell(doc, zone, row, col);
        }

        doc.Meta.Notes = notes ?? "";
        return (doc, maxRow, maxCol, whCode);
    }

    private static (WarehouseLayoutDoc Layout, int MaxRow, int MaxCol, string? WarehouseCode) ImportPlano(
        IXLWorksheet sheet,
        Guid warehouseId)
    {
        // Matriz: fila 2 = cabeceras de columna; col 1 = nº de fila; celdas = nombre de zona.
        var doc = new WarehouseLayoutDoc { WarehouseId = warehouseId };
        var zonesByName = new Dictionary<string, ZoneDef>(StringComparer.OrdinalIgnoreCase);
        var maxRow = 0;
        var maxCol = 0;
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 2;
        var lastCol = sheet.LastColumnUsed()?.ColumnNumber() ?? 1;

        for (var excelRow = 3; excelRow <= lastRow; excelRow++)
        {
            if (!int.TryParse(sheet.Cell(excelRow, 1).GetString(), out var row) || row < 1)
                continue;
            maxRow = Math.Max(maxRow, row);
            for (var excelCol = 2; excelCol <= lastCol; excelCol++)
            {
                var colHeader = sheet.Cell(2, excelCol).GetString().Trim();
                if (!int.TryParse(colHeader, out var col) || col < 1)
                    col = excelCol - 1;
                maxCol = Math.Max(maxCol, col);

                var cell = sheet.Cell(excelRow, excelCol);
                var zoneName = cell.GetString().Trim();
                if (string.IsNullOrWhiteSpace(zoneName))
                    continue;

                if (!zonesByName.TryGetValue(zoneName, out var zone))
                {
                    var fill = cell.Style.Fill.BackgroundColor;
                    var color = fill.ColorType == XLColorType.Color
                        ? $"#{fill.Color.R:X2}{fill.Color.G:X2}{fill.Color.B:X2}"
                        : PickColor(zonesByName.Count);
                    zone = new ZoneDef { Name = zoneName, ColorHex = color };
                    zonesByName[zoneName] = zone;
                    doc.Zones.Add(zone);
                }

                WarehouseLayoutStore.AssignCell(doc, zone, row, col);
            }
        }

        return (doc, maxRow, maxCol, null);
    }

    private static string PickColor(int index)
    {
        string[] palette =
        [
            "#0F766E", "#B45309", "#1D4ED8", "#7C3AED", "#BE123C", "#047857", "#A16207", "#334155"
        ];
        return palette[index % palette.Length];
    }

    private static bool TryParseHex(string? hex, out System.Drawing.Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex) || hex.Length < 7 || hex[0] != '#')
            return false;
        try
        {
            var r = Convert.ToByte(hex.Substring(1, 2), 16);
            var g = Convert.ToByte(hex.Substring(3, 2), 16);
            var b = Convert.ToByte(hex.Substring(5, 2), 16);
            color = System.Drawing.Color.FromArgb(r, g, b);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static XLColor ContrastInk(System.Drawing.Color fill)
    {
        var luminance = (0.299 * fill.R) + (0.587 * fill.G) + (0.114 * fill.B);
        return luminance > 160 ? XLColor.Black : XLColor.White;
    }
}
