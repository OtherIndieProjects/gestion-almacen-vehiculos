using System.Text.Json;

namespace GestionAlmacenVehiculos.Shared.Catalog;

/// <summary>
/// Catálogo local de la app: subset de almacenes/materiales de Logi.
/// Operario = fail-closed si el Id no está incluido. Admin puede ampliar y auto-incluir.
/// </summary>
public sealed class AppCatalogStore
{
    public const string AppMarker = "vehiculos";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _path;
    private readonly object _gate = new();
    private AppCatalogDoc _doc = new();

    public AppCatalogStore(string? path = null)
    {
        _path = path
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GestionAlmacenVehiculos",
                "catalog.json");
        Load();
    }

    public string PathUsed => _path;

    public bool IsEmpty
    {
        get
        {
            lock (_gate)
            {
                return _doc.WarehouseIds.Count == 0 && _doc.MaterialIds.Count == 0;
            }
        }
    }

    public bool IncludesWarehouse(Guid warehouseId)
    {
        lock (_gate)
        {
            return _doc.WarehouseIds.Contains(warehouseId);
        }
    }

    public bool IncludesMaterial(Guid materialId)
    {
        lock (_gate)
        {
            return _doc.MaterialIds.Contains(materialId);
        }
    }

    /// <summary>
    /// Operario: solo Ids del catálogo. Si el catálogo está vacío, no deja pasar nada (fail-closed).
    /// Admin bypass: ve todo lo que llega de Logi.
    /// </summary>
    public IReadOnlyList<T> FilterWarehouses<T>(
        IEnumerable<T> rows,
        Func<T, Guid> idSelector,
        bool adminBypass)
    {
        if (adminBypass)
        {
            return rows.ToList();
        }

        lock (_gate)
        {
            var allowed = _doc.WarehouseIds;
            return rows.Where(row => allowed.Contains(idSelector(row))).ToList();
        }
    }

    public IReadOnlyList<T> FilterMaterials<T>(
        IEnumerable<T> rows,
        Func<T, Guid> idSelector,
        bool adminBypass)
    {
        if (adminBypass)
        {
            return rows.ToList();
        }

        lock (_gate)
        {
            var allowed = _doc.MaterialIds;
            return rows.Where(row => allowed.Contains(idSelector(row))).ToList();
        }
    }

    public void IncludeWarehouse(Guid warehouseId)
    {
        if (warehouseId == Guid.Empty)
        {
            return;
        }

        lock (_gate)
        {
            if (_doc.WarehouseIds.Add(warehouseId))
            {
                SaveUnlocked();
            }
        }
    }

    public void IncludeMaterial(Guid materialId)
    {
        if (materialId == Guid.Empty)
        {
            return;
        }

        lock (_gate)
        {
            if (_doc.MaterialIds.Add(materialId))
            {
                SaveUnlocked();
            }
        }
    }

    public void SetWarehouses(IEnumerable<Guid> ids)
    {
        lock (_gate)
        {
            _doc.WarehouseIds = ids.Where(id => id != Guid.Empty).ToHashSet();
            SaveUnlocked();
        }
    }

    public void SetMaterials(IEnumerable<Guid> ids)
    {
        lock (_gate)
        {
            _doc.MaterialIds = ids.Where(id => id != Guid.Empty).ToHashSet();
            SaveUnlocked();
        }
    }

    public AppCatalogSnapshot Snapshot()
    {
        lock (_gate)
        {
            return new AppCatalogSnapshot(
                _doc.WarehouseIds.ToArray(),
                _doc.MaterialIds.ToArray());
        }
    }

    /// <summary>Exporta el catálogo actual como JSON portable para móviles/otros PCs.</summary>
    public string ExportJson()
    {
        lock (_gate)
        {
            return JsonSerializer.Serialize(_doc, JsonOpts);
        }
    }

    /// <summary>Importa JSON y sustituye el catálogo local. Devuelve el snapshot resultante.</summary>
    public AppCatalogSnapshot ImportJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidOperationException("catalog_json_empty");

        var loaded = JsonSerializer.Deserialize<AppCatalogDoc>(json, JsonOpts)
            ?? throw new InvalidOperationException("catalog_json_invalid");
        loaded.WarehouseIds ??= [];
        loaded.MaterialIds ??= [];
        var app = string.IsNullOrWhiteSpace(loaded.App) ? null : loaded.App.Trim();
        if (app is not null
            && !string.Equals(app, AppMarker, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(app, "vehiculos", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("catalog_app_mismatch");
        }

        loaded.App = AppMarker;

        lock (_gate)
        {
            _doc = loaded;
            SaveUnlocked();
            return new AppCatalogSnapshot(
                _doc.WarehouseIds.ToArray(),
                _doc.MaterialIds.ToArray());
        }
    }

    /// <summary>Copia el contenido de otro store (misma forma JSON).</summary>
    public AppCatalogSnapshot ReplaceFrom(AppCatalogStore other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return ImportJson(other.ExportJson());
    }

    private void Load()
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (!File.Exists(_path))
            {
                _doc = new AppCatalogDoc();
                return;
            }

            var json = File.ReadAllText(_path);
            var loaded = JsonSerializer.Deserialize<AppCatalogDoc>(json, JsonOpts);
            _doc = loaded ?? new AppCatalogDoc();
            _doc.WarehouseIds ??= [];
            _doc.MaterialIds ??= [];
            if (string.IsNullOrWhiteSpace(_doc.App))
                _doc.App = AppMarker;
        }
        catch
        {
            _doc = new AppCatalogDoc { App = AppMarker };
        }
    }

    private void SaveUnlocked()
    {
        var dir = System.IO.Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        if (string.IsNullOrWhiteSpace(_doc.App))
            _doc.App = AppMarker;
        var json = JsonSerializer.Serialize(_doc, JsonOpts);
        File.WriteAllText(_path, json);
    }

    private sealed class AppCatalogDoc
    {
        public string App { get; set; } = AppMarker;

        public HashSet<Guid> WarehouseIds { get; set; } = [];

        public HashSet<Guid> MaterialIds { get; set; } = [];
    }
}

public sealed record AppCatalogSnapshot(
    IReadOnlyList<Guid> WarehouseIds,
    IReadOnlyList<Guid> MaterialIds);
