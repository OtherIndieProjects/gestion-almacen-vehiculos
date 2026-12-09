using GestionAlmacenVehiculos.Shared.Dtos;
using GestionAlmacenVehiculos.Shared.Logi;
using Xunit;

namespace GestionAlmacenVehiculos.Shared.Tests;

public sealed class ParkingMapperLifecycleTests
{
    [Fact]
    public void IsOperationalCampa_requires_active_campa()
    {
        Assert.True(ParkingMapper.IsOperationalCampa(new LogiWarehouseRow
        {
            Id = Guid.NewGuid(),
            SiteKind = "Campa",
            IsActive = true,
            LifecycleStatus = "Active",
        }));

        Assert.False(ParkingMapper.IsOperationalCampa(new LogiWarehouseRow
        {
            SiteKind = "Almacen",
            IsActive = true,
            LifecycleStatus = "Active",
        }));

        Assert.False(ParkingMapper.IsOperationalCampa(new LogiWarehouseRow
        {
            SiteKind = "Campa",
            IsActive = false,
            LifecycleStatus = "Active",
        }));

        Assert.False(ParkingMapper.IsOperationalCampa(new LogiWarehouseRow
        {
            SiteKind = "Campa",
            IsActive = true,
            LifecycleStatus = "Deactivated",
        }));
    }

    [Fact]
    public void InferGrid_ignores_inactive_rows_and_positions()
    {
        var wh = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var locations = new List<LogiLocationRow>
        {
            new() { Id = rowId, WarehouseId = wh, Kind = "Row", Code = "R001", IsActive = true },
            new() { Id = Guid.NewGuid(), WarehouseId = wh, Kind = "Row", Code = "R002", IsActive = false },
            new() { Id = Guid.NewGuid(), WarehouseId = wh, ParentId = rowId, Kind = "Position", Code = "R001-P001", IsActive = true },
            new() { Id = Guid.NewGuid(), WarehouseId = wh, ParentId = rowId, Kind = "Position", Code = "R001-P002", IsActive = false },
        };

        var (rows, cols) = ParkingMapper.InferGrid(locations);
        Assert.Equal(1, rows);
        Assert.Equal(1, cols);
    }

    [Fact]
    public void Operational_filter_excludes_deactivated_from_lookup_set()
    {
        var active = new LogiWarehouseRow
        {
            Id = Guid.NewGuid(),
            SiteKind = "Campa",
            IsActive = true,
            LifecycleStatus = "Active",
        };
        var dead = new LogiWarehouseRow
        {
            Id = Guid.NewGuid(),
            SiteKind = "Campa",
            IsActive = true,
            LifecycleStatus = "Deactivated",
        };

        var map = new[] { active, dead }
            .Where(ParkingMapper.IsOperationalCampa)
            .ToDictionary(w => w.Id);

        Assert.True(map.ContainsKey(active.Id));
        Assert.False(map.ContainsKey(dead.Id));
    }

    [Fact]
    public void OccupancyName_never_exceeds_150()
    {
        Assert.Equal("WVWZZZ", ParkingMapper.OccupancyName("WVWZZZ", null));
        Assert.Equal("WVWZZZ · Rojo", ParkingMapper.OccupancyName("WVWZZZ", "  Rojo "));

        var binOnly = ParkingMapper.OccupancyName(new string('B', 180), null);
        Assert.Equal(150, binOnly.Length);

        var both = ParkingMapper.OccupancyName(new string('B', 180), new string('C', 80));
        Assert.True(both.Length <= 150);
        Assert.Contains(" · ", both);
    }

    [Fact]
    public void IsOpeningAlreadyConflict_matches_only_adjustment_0003()
    {
        Assert.True(ParkingMapper.IsOpeningAlreadyConflict(
            new InvalidOperationException("Conflict AAA-ADJUSTMENT-0003")));
        Assert.True(ParkingMapper.IsOpeningAlreadyConflict(
            new Exception("outer", new InvalidOperationException("aaa-adjustment-0003"))));
        Assert.False(ParkingMapper.IsOpeningAlreadyConflict(
            new InvalidOperationException("AAA-TRANSFER-0003")));
        Assert.False(ParkingMapper.IsOpeningAlreadyConflict(
            new InvalidOperationException("AAA-PUTAWAY-0003")));
        Assert.False(ParkingMapper.IsOpeningAlreadyConflict(
            new InvalidOperationException("AAA-ADJUSTMENT-0004")));
    }

    [Fact]
    public void AggregateCurrent_collapses_duplicate_slot()
    {
        var wh = Guid.NewGuid();
        var other = Guid.NewGuid();
        var older = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var newer = older.AddHours(2);
        var rows = new[]
        {
            new VehicleUpdateDto
            {
                WarehouseId = wh, WarehouseName = "Norte", Row = 1, Position = 1,
                Model = "Viejo", CreatedAtUtc = older,
            },
            new VehicleUpdateDto
            {
                WarehouseId = wh, WarehouseName = "Norte", Row = 1, Position = 1,
                Model = "Nuevo", Bin = "BIN1234", CreatedAtUtc = newer,
            },
            new VehicleUpdateDto
            {
                WarehouseId = wh, WarehouseName = "Norte", Row = 1, Position = 2, Model = "Otro",
            },
            new VehicleUpdateDto
            {
                WarehouseId = other, WarehouseName = "Sur", Row = 1, Position = 1, Model = "Sur",
            },
        };

        var agg = ParkingMapper.AggregateCurrent(rows);
        Assert.Equal(3, agg.Count);
        Assert.Equal("Nuevo", agg.Single(v => v.WarehouseId == wh && v.Position == 1).Model);
        var dict = agg.Where(v => v.WarehouseId == wh).ToDictionary(v => (v.Row, v.Position));
        Assert.Equal(2, dict.Count);
    }

    [Theory]
    [InlineData("Adjustment", -1, true)]
    [InlineData("adjustment", -2, true)]
    [InlineData("Adjustment", 1, false)]
    [InlineData("LocationTransfer", -1, false)]
    [InlineData("Putaway", -1, false)]
    [InlineData("", -1, true)]
    [InlineData(null, 1, false)]
    public void CountsAsUnpark_only_negative_adjustment(string? type, int signed, bool expected)
    {
        Assert.Equal(expected, ParkingMapper.CountsAsUnpark(type, signed));
    }

    [Fact]
    public void Vehicle_putaway_is_one_when_root_has_a_unit()
    {
        Assert.Equal(0m, ParkingMapper.VehiclePutawayQuantity(0m));
        Assert.Equal(0m, ParkingMapper.VehiclePutawayQuantity(0.5m));
        Assert.Equal(1m, ParkingMapper.VehiclePutawayQuantity(1m));
        Assert.Equal(1m, ParkingMapper.VehiclePutawayQuantity(4m));
    }

    [Fact]
    public void RootAdjustmentQuantity_caps_at_available()
    {
        Assert.Equal(1m, ParkingMapper.RootAdjustmentQuantity(1m, 5m));
        Assert.Equal(2m, ParkingMapper.RootAdjustmentQuantity(4m, 2m));
        Assert.Equal(0m, ParkingMapper.RootAdjustmentQuantity(1m, 0m));
        Assert.Equal(0m, ParkingMapper.RootAdjustmentQuantity(0m, 3m));
    }

    [Fact]
    public void OpenUnparkResiduals_subtracts_adjustments_already_posted()
    {
        var mat = Guid.NewGuid();
        var t0 = DateTimeOffset.Parse("2024-06-01T00:00:00Z");
        Assert.Empty(ParkingMapper.OpenUnparkResiduals(
        [
            (mat, "LocationTransfer", -1m, t0),
            (mat, "Adjustment", -1m, t0.AddMinutes(1)),
        ]));

        var left = Assert.Single(ParkingMapper.OpenUnparkResiduals(
        [
            (mat, "LocationTransfer", -2m, t0),
            (mat, "Adjustment", -1m, t0.AddMinutes(1)),
        ]));
        Assert.Equal(mat, left.MaterialId);
        Assert.Equal(1m, left.Quantity);

        var later = Assert.Single(ParkingMapper.OpenUnparkResiduals(
        [
            (mat, "Adjustment", -1m, t0),
            (mat, "LocationTransfer", -1m, t0.AddMinutes(5)),
        ]));
        Assert.Equal(1m, later.Quantity);

        Assert.Empty(ParkingMapper.OpenUnparkResiduals(
        [
            (mat, "TransferOut", -1m, t0),
            (mat, "TransferIn", 1m, t0),
            (mat, "Adjustment", -1m, t0.AddMinutes(1)),
        ]));

        var once = Assert.Single(ParkingMapper.OpenUnparkResiduals(
        [
            (mat, "TransferOut", -1m, t0),
            (mat, "TransferIn", 1m, t0.AddSeconds(1)),
        ]));
        Assert.Equal(1m, once.Quantity);

        var blank = Assert.Single(ParkingMapper.OpenUnparkResiduals(
        [
            (mat, "TransferOut", -1m, t0),
            (mat, null, -1m, t0.AddMinutes(1)),
        ]));
        Assert.Equal(2m, blank.Quantity);
    }

    [Fact]
    public void FindRoot_prefers_kind_root_over_earlier_default()
    {
        var root = new LogiLocationRow { Id = Guid.NewGuid(), Kind = "Root", Code = "ROOT" };
        var fallback = new LogiLocationRow { Id = Guid.NewGuid(), Kind = "Position", Code = "DEFAULT" };

        var found = ParkingMapper.FindRoot([fallback, root]);
        Assert.Equal(root.Id, found!.Id);

        var onlyDefault = ParkingMapper.FindRoot([fallback]);
        Assert.Equal(fallback.Id, onlyDefault!.Id);
        Assert.Null(ParkingMapper.FindRoot([]));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("  ", true)]
    [InlineData("Available", true)]
    [InlineData("available", true)]
    [InlineData("Blocked", false)]
    [InlineData("Quality", false)]
    [InlineData("Damaged", false)]
    public void IsAvailableStock_only_available(string? status, bool expected)
    {
        Assert.Equal(expected, ParkingMapper.IsAvailableStock(status));
    }

    [Fact]
    public void OccupancyHold_keeps_blocked_inactive_and_out_of_catalog_visible()
    {
        Assert.Null(ParkingMapper.OccupancyHold(true, true, true, "Available"));
        Assert.Null(ParkingMapper.OccupancyHold(true, true, true, null));
        Assert.Equal("Blocked", ParkingMapper.OccupancyHold(true, true, true, "blocked"));
        Assert.Equal("Quality", ParkingMapper.OccupancyHold(true, true, false, "Quality"));
        Assert.Equal("Damaged", ParkingMapper.OccupancyHold(false, false, false, "Damaged"));
        Assert.Equal("inactive", ParkingMapper.OccupancyHold(false, false, true, "Available"));
        Assert.Equal("inactive", ParkingMapper.OccupancyHold(true, false, true, null));
        Assert.Equal("out-of-catalog", ParkingMapper.OccupancyHold(true, true, false, "Available"));
        Assert.True(ParkingMapper.IsHeldOccupancy("Blocked"));
        Assert.True(ParkingMapper.IsHeldOccupancy("inactive"));
        Assert.True(ParkingMapper.IsHeldOccupancy("out-of-catalog"));
        Assert.False(ParkingMapper.IsHeldOccupancy(null));
        Assert.False(ParkingMapper.IsHeldOccupancy(""));
    }

    [Fact]
    public void AggregateCurrent_keeps_held_status_on_the_slot()
    {
        var wh = Guid.NewGuid();
        var rows = new[]
        {
            new VehicleUpdateDto
            {
                WarehouseId = wh, WarehouseName = "Norte", Row = 2, Position = 1,
                Model = "Vista", Bin = "BIN9999", CreatedAtUtc = DateTime.UnixEpoch,
            },
            new VehicleUpdateDto
            {
                WarehouseId = wh, WarehouseName = "Norte", Row = 2, Position = 1,
                Model = "Retenido", StockStatus = "Blocked",
            },
        };

        var agg = ParkingMapper.AggregateCurrent(rows);
        var slot = Assert.Single(agg);
        Assert.Equal("Vista", slot.Model);
        Assert.Equal("Blocked", slot.StockStatus);
    }

    [Fact]
    public void Serialize_keeps_valid_json_under_500()
    {
        var notes = new string('n', 2000);
        var reason = ParkReason.Serialize(
            "BIN12345", "rojo", 3, 4, new string('u', 200),
            new DateTime(2024, 6, 1, 12, 0, 0, DateTimeKind.Utc),
            40.4, -3.7, notes);

        Assert.True(reason.Length <= 500);
        Assert.StartsWith(ParkingMapper.ParkReasonPrefix, reason);
        var json = reason[ParkingMapper.ParkReasonPrefix.Length..];
        Assert.StartsWith("{", json);
        Assert.EndsWith("}", json);
        var parsed = ParkReason.Parse(json);
        Assert.Equal(3, parsed.R);
        Assert.Equal(4, parsed.P);
        Assert.DoesNotContain(notes, reason);
    }

    [Fact]
    public void SerializeUnpark_keeps_valid_json_under_500()
    {
        var reason = ParkReason.SerializeUnpark(
            "BIN12345", new string('c', 400), 7, 8, new string('u', 400),
            new DateTime(2024, 6, 1, 12, 0, 0, DateTimeKind.Utc));

        Assert.True(reason.Length <= 500);
        Assert.StartsWith(ParkingMapper.UnparkReasonPrefix, reason);
        var json = reason[ParkingMapper.UnparkReasonPrefix.Length..];
        Assert.StartsWith("{", json);
        Assert.EndsWith("}", json);
        var parsed = ParkReason.Parse(json);
        Assert.Equal(7, parsed.R);
        Assert.Equal(8, parsed.P);
        Assert.Equal("unpark", parsed.N);
    }

    [Fact]
    public void BinFromScan_reads_json_url_label_and_rejects_short()
    {
        Assert.Equal("AB12CD", ParkingMapper.BinFromScan("{\"bin\":\"ab12cd\"}"));
        Assert.Equal("WXYZ99", ParkingMapper.BinFromScan("https://x.test/q?bin=wxyz99&x=1"));
        Assert.Equal("HELLO1", ParkingMapper.BinFromScan("BIN: hello1"));
        Assert.Equal("PLAIN9", ParkingMapper.BinFromScan("plain9 extra"));
        Assert.Null(ParkingMapper.BinFromScan("ab"));
        Assert.Null(ParkingMapper.BinFromScan(""));
        Assert.Null(ParkingMapper.BinFromScan(null));
    }

    [Fact]
    public void SpanGrid_keeps_inactive_edge_that_InferGrid_drops()
    {
        var wh = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var locations = new List<LogiLocationRow>
        {
            new() { Id = rowId, WarehouseId = wh, Kind = "Row", Code = "R001", IsActive = true },
            new() { Id = Guid.NewGuid(), WarehouseId = wh, Kind = "Row", Code = "R002", IsActive = false },
            new() { Id = Guid.NewGuid(), WarehouseId = wh, ParentId = rowId, Kind = "Position", Code = "R001-P001", IsActive = true },
            new() { Id = Guid.NewGuid(), WarehouseId = wh, ParentId = rowId, Kind = "Position", Code = "R002-P003", IsActive = false },
        };

        var (rows, cols) = ParkingMapper.InferGrid(locations);
        Assert.Equal(1, rows);
        Assert.Equal(1, cols);

        var span = ParkingMapper.SpanGrid(locations);
        Assert.Equal(2, span.Rows);
        Assert.Equal(3, span.Columns);
        Assert.Contains("2-3", span.Inactive);
    }
}

public sealed class TimestampTextTests
{
    [Fact]
    public void FormatLocal_is_blank_for_unset()
    {
        Assert.Equal("", TimestampText.FormatLocal(default));
        Assert.Equal("", TimestampText.FormatLocal(DateTime.MinValue));
        Assert.False(string.IsNullOrEmpty(
            TimestampText.FormatLocal(new DateTime(2024, 6, 1, 12, 0, 0, DateTimeKind.Utc))));
    }
}
