using GestionAlmacenVehiculos.Shared.Catalog;
using Xunit;

namespace GestionAlmacenVehiculos.Shared.Tests;

public sealed class AppCatalogStoreTests
{
    [Fact]
    public void Operario_fail_closed_when_catalog_empty()
    {
        var path = Path.Combine(Path.GetTempPath(), "gav-catalog-tests", Guid.NewGuid().ToString("N"), "catalog.json");
        var store = new AppCatalogStore(path);
        var id = Guid.NewGuid();
        var rows = new[] { new { Id = id } };

        var filtered = store.FilterWarehouses(rows, r => r.Id, adminBypass: false);
        Assert.Empty(filtered);
    }

    [Fact]
    public void Admin_bypass_sees_all_and_include_persists()
    {
        var path = Path.Combine(Path.GetTempPath(), "gav-catalog-tests", Guid.NewGuid().ToString("N"), "catalog.json");
        var store = new AppCatalogStore(path);
        var id = Guid.NewGuid();
        var rows = new[] { new { Id = id } };

        Assert.Single(store.FilterWarehouses(rows, r => r.Id, adminBypass: true));

        store.IncludeWarehouse(id);
        var reloaded = new AppCatalogStore(path);
        Assert.True(reloaded.IncludesWarehouse(id));
        Assert.Single(reloaded.FilterWarehouses(rows, r => r.Id, adminBypass: false));
    }

    [Fact]
    public void ExportJson_ImportJson_roundtrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gav-catalog-tests", Guid.NewGuid().ToString("N"));
        var a = new AppCatalogStore(Path.Combine(dir, "a.json"));
        var wh = Guid.NewGuid();
        var mat = Guid.NewGuid();
        a.SetWarehouses([wh]);
        a.SetMaterials([mat]);

        var json = a.ExportJson();
        var b = new AppCatalogStore(Path.Combine(dir, "b.json"));
        var snap = b.ImportJson(json);

        Assert.Contains(wh, snap.WarehouseIds);
        Assert.Contains(mat, snap.MaterialIds);
        Assert.True(b.IncludesWarehouse(wh));
        Assert.True(b.IncludesMaterial(mat));
    }

    [Fact]
    public void ImportJson_empty_throws()
    {
        var path = Path.Combine(Path.GetTempPath(), "gav-catalog-tests", Guid.NewGuid().ToString("N"), "catalog.json");
        var store = new AppCatalogStore(path);
        Assert.Throws<InvalidOperationException>(() => store.ImportJson("  "));
    }

    [Fact]
    public void ImportJson_rejects_productos_and_accepts_vehiculos()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gav-catalog-tests", Guid.NewGuid().ToString("N"));
        var store = new AppCatalogStore(Path.Combine(dir, "catalog.json"));
        var wh = Guid.NewGuid();
        var productos = "{\"app\":\"productos\",\"warehouseIds\":[\"" + wh + "\"],\"materialIds\":[]}";
        var ex = Assert.Throws<InvalidOperationException>(() => store.ImportJson(productos));
        Assert.Contains("catalog_app_mismatch", ex.Message);
        Assert.False(store.IncludesWarehouse(wh));

        var vehiculos = "{\"app\":\"vehiculos\",\"warehouseIds\":[\"" + wh + "\"],\"materialIds\":[]}";
        var snap = store.ImportJson(vehiculos);
        Assert.Contains(wh, snap.WarehouseIds);

        var bare = "{\"warehouseIds\":[],\"materialIds\":[]}";
        var empty = store.ImportJson(bare);
        Assert.Empty(empty.WarehouseIds);
    }
}
