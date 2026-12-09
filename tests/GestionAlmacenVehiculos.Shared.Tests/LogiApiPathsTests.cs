using GestionAlmacenVehiculos.Shared.Dtos;
using Xunit;

namespace GestionAlmacenVehiculos.Shared.Tests;

/// <summary>
/// Contrato manual vs AAALogistics.Contracts.ApiRoutes (Logi Compass).
/// Si falla, revisar drift de rutas antes de publicar la app satélite.
/// </summary>
public sealed class LogiApiPathsTests
{
    [Theory]
    [InlineData(LogiApiPaths.Ping, "/api/v1/internal/ping")]
    [InlineData(LogiApiPaths.HealthLive, "/health/live")]
    [InlineData(LogiApiPaths.Login, "/api/v1/internal/auth/login")]
    [InlineData(LogiApiPaths.Refresh, "/api/v1/internal/auth/refresh")]
    [InlineData(LogiApiPaths.Logout, "/api/v1/internal/auth/logout")]
    [InlineData(LogiApiPaths.Me, "/api/v1/internal/me")]
    [InlineData(LogiApiPaths.Users, "/api/v1/internal/users")]
    [InlineData(LogiApiPaths.Warehouses, "/api/v1/internal/warehouses")]
    [InlineData(LogiApiPaths.Units, "/api/v1/internal/units")]
    [InlineData(LogiApiPaths.UnitsEnsureDefaults, "/api/v1/internal/units/ensure-defaults")]
    [InlineData(LogiApiPaths.Materials, "/api/v1/internal/materials")]
    [InlineData(LogiApiPaths.Stock, "/api/v1/internal/stock")]
    [InlineData(LogiApiPaths.StockMovements, "/api/v1/internal/stock/movements")]
    [InlineData(LogiApiPaths.StockPutaway, "/api/v1/internal/stock/putaway")]
    [InlineData(LogiApiPaths.StockLocationTransfers, "/api/v1/internal/stock/location-transfers")]
    [InlineData(LogiApiPaths.StockAdjustments, "/api/v1/internal/stock/adjustments/post")]
    [InlineData(LogiApiPaths.AuditEntries, "/api/v1/internal/audit/entries")]
    [InlineData(LogiApiPaths.AuditEntriesExport, "/api/v1/internal/audit/entries/export")]
    [InlineData(LogiApiPaths.LabelsPng, "/api/v1/internal/labels.png")]
    [InlineData(LogiApiPaths.ChatChannels, "/api/v1/internal/chat/channels")]
    [InlineData(LogiApiPaths.ChatDirect, "/api/v1/internal/chat/direct")]
    [InlineData(LogiApiPaths.ChatHub, "/hubs/chat")]
    public void Constant_matches_logi_ApiRoutes(string actual, string expected) =>
        Assert.Equal(expected, actual);

    [Fact]
    public void Templated_paths_match_logi_shape()
    {
        var wh = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var loc = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var mat = Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa");
        var ch = Guid.Parse("bbbbbbbb-cccc-dddd-eeee-ffffffffffff");

        Assert.Equal(
            $"/api/v1/internal/warehouses/{wh:D}/locations",
            LogiApiPaths.WarehouseLocations(wh));
        Assert.Equal(
            $"/api/v1/internal/warehouses/{wh:D}/locations/{loc:D}",
            LogiApiPaths.WarehouseLocationById(wh, loc));
        Assert.Equal(
            $"/api/v1/internal/materials/{mat:D}",
            LogiApiPaths.MaterialById(mat));
        Assert.Equal(
            $"/api/v1/internal/materials/{mat:D}/label.png",
            LogiApiPaths.MaterialLabelPng(mat));
        Assert.Equal(
            $"/api/v1/internal/chat/channels/{ch:D}/messages",
            LogiApiPaths.ChatMessages(ch));
        Assert.Equal(
            $"/api/v1/internal/chat/channels/{ch:D}/read",
            LogiApiPaths.ChatRead(ch));
    }
}
