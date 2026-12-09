using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using GestionAlmacenVehiculos.Shared.Catalog;
using GestionAlmacenVehiculos.Shared.Dtos;

namespace GestionAlmacenVehiculos.Shared.Logi;

/// <summary>Mapea almacenes y stock de Logi Compass a aparcamiento de vehículos.</summary>
public sealed class ParkingMapper
{
    private const string OccupancySeparator = " · ";
    internal const string ParkReasonPrefix = "vehiculos:";
    internal const string UnparkReasonPrefix = "vehiculos-unpark:";
    private const string ClearReason = "vehiculos-clear";
    private const string LegacyParkReasonPrefix = "kngloo:";
    private const string LegacyUnparkReasonPrefix = "kngloo-unpark:";

    private readonly LogiClient _logi;
    private readonly LocalParkHistory _history;
    private readonly AppCatalogStore _catalog;

    public ParkingMapper(
        LogiClient logi,
        string? historyPath = null,
        AppCatalogStore? catalog = null)
    {
        _logi = logi;
        _history = new LocalParkHistory(historyPath);
        _catalog = catalog ?? new AppCatalogStore();
    }

    public LogiClient Client => _logi;

    public AppCatalogStore Catalog => _catalog;

    public async Task<List<WarehouseDto>> GetWarehousesAsync(CancellationToken ct = default)
    {
        var warehouses = (await _logi.ListWarehousesAsync("Campa", ct))
            .Where(IsOperationalCampa)
            .ToList();
        warehouses = _catalog.FilterWarehouses(
            warehouses,
            w => w.Id,
            adminBypass: _logi.IsAdminOrGerente).ToList();

        var result = new List<WarehouseDto>(warehouses.Count);
        foreach (var wh in warehouses)
        {
            var locations = await _logi.ListLocationsAsync(wh.Id, ct);
            var (rows, cols) = InferGrid(locations);
            var (spanRows, spanCols, inactive) = SpanGrid(locations);
            result.Add(new WarehouseDto
            {
                Id = wh.Id,
                Code = wh.Code,
                Name = wh.Name,
                SiteKind = wh.SiteKind,
                Rows = rows,
                Columns = cols,
                SpanRows = Math.Max(rows, spanRows),
                SpanColumns = Math.Max(cols, spanCols),
                InactiveSlots = inactive,
            });
        }

        return result;
    }

    public async Task<WarehouseDto> CreateWarehouseAsync(CreateWarehouseRequest req, CancellationToken ct = default)
    {
        var name = (req.Name ?? "").Trim();
        if (name.Length < 1 || req.Rows < 1 || req.Columns < 1)
            throw new InvalidOperationException("invalid_warehouse");

        var code = MakeWarehouseCode(name);
        var created = await _logi.CreateWarehouseAsync(code, name, "Campa", ct);
        await EnsureGridAsync(created.Id, req.Rows, req.Columns, ct);
        _catalog.IncludeWarehouse(created.Id);
        var locations = await _logi.ListLocationsAsync(created.Id, ct);
        var (rows, cols) = InferGrid(locations);
        return new WarehouseDto
        {
            Id = created.Id,
            Code = created.Code,
            Name = created.Name,
            SiteKind = created.SiteKind,
            Rows = rows,
            Columns = cols,
        };
    }

    public async Task EnsureGridAsync(Guid warehouseId, int rows, int columns, CancellationToken ct = default)
    {
        if (rows < 1 || columns < 1)
            throw new InvalidOperationException("invalid_grid");

        var locations = await _logi.ListLocationsAsync(warehouseId, ct);
        var root = FindRoot(locations);
        Guid? parentForRows = root?.Id;

        for (var r = 1; r <= rows; r++)
        {
            var rowCode = RowCode(r);
            var rowNode = locations.FirstOrDefault(l =>
                string.Equals(l.Kind, "Row", StringComparison.OrdinalIgnoreCase)
                && string.Equals(l.Code, rowCode, StringComparison.OrdinalIgnoreCase));

            if (rowNode is null)
            {
                rowNode = await _logi.CreateLocationAsync(
                    warehouseId, rowCode, $"Fila {r}", "Row", parentForRows, ct);
                locations.Add(rowNode);
            }

            for (var c = 1; c <= columns; c++)
            {
                var posCode = PositionCode(r, c);
                if (locations.Any(l =>
                        string.Equals(l.Kind, "Position", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(l.Code, posCode, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var pos = await _logi.CreateLocationAsync(
                    warehouseId, posCode, DefaultPositionName(r, c), "Position", rowNode.Id, ct);
                locations.Add(pos);
            }
        }
    }

    public async Task<VehicleUpdateDto> ParkAsync(VehicleUpdateRequest req, CancellationToken ct = default)
    {
        if (!_logi.CanPark)
            throw new InvalidOperationException("permission_denied");

        var modelDisplay = (req.Model ?? "").Trim();
        var model = NormalizeModel(modelDisplay);
        var bin = (req.Bin ?? "").Trim().ToUpperInvariant();
        var color = string.IsNullOrWhiteSpace(req.Color) ? null : req.Color.Trim();

        if (model.Length < 1)
            throw new InvalidOperationException("model_required");
        if (bin.Length < 4)
            throw new InvalidOperationException("bin_min_4");
        if (req.Row < 1 || req.Position < 1)
            throw new InvalidOperationException("invalid_slot");

        if (!_logi.IsAdminOrGerente && !_catalog.IncludesWarehouse(req.WarehouseId))
            throw new InvalidOperationException("warehouse_not_in_catalog");

        var warehouses = await _logi.ListWarehousesAsync("Campa", ct);
        var warehouse = warehouses.FirstOrDefault(w => w.Id == req.WarehouseId && IsOperationalCampa(w))
            ?? throw new InvalidOperationException("warehouse_not_found");

        var locations = await _logi.ListLocationsAsync(req.WarehouseId, ct);
        var (maxRows, maxCols) = InferGrid(locations);
        if (maxRows < req.Row || maxCols < req.Position)
        {
            await EnsureGridAsync(req.WarehouseId, Math.Max(maxRows, req.Row), Math.Max(maxCols, req.Position), ct);
            locations = await _logi.ListLocationsAsync(req.WarehouseId, ct);
        }

        var posCode = PositionCode(req.Row, req.Position);
        var position = locations.FirstOrDefault(l =>
            string.Equals(l.Kind, "Position", StringComparison.OrdinalIgnoreCase)
            && string.Equals(l.Code, posCode, StringComparison.OrdinalIgnoreCase)
            && l.IsActive)
            ?? throw new InvalidOperationException("position_not_found");

        var root = FindRoot(locations)
            ?? throw new InvalidOperationException("root_not_found");

        var now = DateTime.UtcNow;
        var material = await EnsureMaterialAsync(model, modelDisplay, ct);
        var opKeys = new OpIdempotencyKeys();

        var binElsewhere = MatchingBinPositions(locations, bin, position.Id);
        await EnsureReleasableAsync(req.WarehouseId, binElsewhere.Prepend(position), ct);
        await EnsureOtherCampasReleasableAsync(req.WarehouseId, bin, ct);

        var parkReason = ParkReason.Serialize(
            bin, color, req.Row, req.Position, _logi.UserName, now, req.Latitude, req.Longitude, req.Notes);

        var freed = new List<FreedOccupant>();
        freed.AddRange(await FreePositionAsync(
            req.WarehouseId, position, root.Id, locations, opKeys, ct,
            keepMaterialId: material.Id,
            reuseSameMaterial: true,
            renameLocation: false));
        freed.AddRange(await FreeBinElsewhereAsync(
            req.WarehouseId, bin, position.Id, root.Id, locations, opKeys, ct,
            keepMaterialId: material.Id,
            renameLocation: false));

        var reusedAtDest = freed
            .Where(line => line.Reused && line.PositionId == position.Id)
            .Select(line => (position, line.Quantity))
            .ToList();

        try
        {
            await SyncStockOrThrowAsync(
                material.Id, req.WarehouseId, position.Id, root.Id, parkReason, opKeys, ct,
                keepMaterialId: material.Id,
                releaseReason: ReleaseReasonFor(position));
            // El BIN nuevo se escribe en el mismo intento que el stock. Si el rename falla,
            // se reintenta o se deshace el putaway: no devolver error con el BIN viejo en el coche nuevo.
            await RenameDestinationOrRollbackAsync(
                req.WarehouseId, position, bin, color, material.Id, root.Id, reusedAtDest, opKeys, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await RestoreFreedAsync(freed, opKeys, ct);
            throw;
        }

        // Los nombres de origen solo cambian cuando el stock y el nombre del destino ya están verificados.
        foreach (var src in freed.Where(line => line.PositionId != position.Id).DistinctBy(line => line.PositionId))
        {
            var locs = src.WarehouseId == req.WarehouseId
                ? locations
                : new List<LogiLocationRow> { src.Position };
            await RenameToDefaultAsync(src.WarehouseId, src.Position, locs, ct);
        }

        var dto = new VehicleUpdateDto
        {
            Id = Guid.NewGuid(),
            WarehouseId = warehouse.Id,
            WarehouseName = warehouse.Name,
            Model = string.IsNullOrWhiteSpace(material.DisplayName) ? model : material.DisplayName,
            Bin = bin,
            Color = color,
            Row = req.Row,
            Position = req.Position,
            UserDisplayName = _logi.UserName,
            CreatedAtUtc = now,
            Latitude = req.Latitude,
            Longitude = req.Longitude,
            Notes = req.Notes,
        };
        _history.Append(dto);
        return dto;
    }

    public async Task<VehicleUpdateDto> UnparkAsync(
        Guid warehouseId,
        int row,
        int position,
        CancellationToken ct = default)
    {
        if (!_logi.CanPark)
            throw new InvalidOperationException("permission_denied");

        if (row < 1 || position < 1)
            throw new InvalidOperationException("invalid_slot");

        var warehouses = await _logi.ListWarehousesAsync("Campa", ct);
        var warehouse = warehouses.FirstOrDefault(w => w.Id == warehouseId && IsOperationalCampa(w))
            ?? throw new InvalidOperationException("warehouse_not_found");
        if (!_logi.IsAdminOrGerente && !_catalog.IncludesWarehouse(warehouseId))
            throw new InvalidOperationException("warehouse_not_in_catalog");

        var locations = await _logi.ListLocationsAsync(warehouseId, ct);
        var posCode = PositionCode(row, position);
        var pos = locations.FirstOrDefault(l =>
            string.Equals(l.Kind, "Position", StringComparison.OrdinalIgnoreCase)
            && string.Equals(l.Code, posCode, StringComparison.OrdinalIgnoreCase)
            && l.IsActive)
            ?? throw new InvalidOperationException("position_not_found");

        var root = FindRoot(locations)
            ?? throw new InvalidOperationException("root_not_found");

        var (bin, color) = ParseOccupancyName(pos.Name);
        var materials = (await _logi.ListMaterialsAsync(ct)).ToDictionary(m => m.Id);
        var stockAtPos = (await _logi.ListStockAsync(ct))
            .Where(s => s.WarehouseId == warehouseId && s.LocationId == pos.Id && s.Quantity > 0)
            .ToList();

        string model = "";
        if (stockAtPos.Count > 0 && materials.TryGetValue(stockAtPos[0].MaterialId, out var mat))
            model = !string.IsNullOrWhiteSpace(mat.DisplayName) ? mat.DisplayName : mat.Code;

        var now = DateTime.UtcNow;
        var unparkReason = ParkReason.SerializeUnpark(bin, color, row, position, _logi.UserName, now);
        var opKeys = new OpIdempotencyKeys();
        if (!_logi.IsAdminOrGerente)
        {
            foreach (var line in stockAtPos)
            {
                if (!materials.TryGetValue(line.MaterialId, out var held) || !held.IsActive)
                    throw new InvalidOperationException("position_occupied");
                if (!_catalog.IncludesMaterial(line.MaterialId))
                    throw new InvalidOperationException("position_occupied");
            }
        }

        ThrowIfOperatorBlockedStock(stockAtPos);

        if (stockAtPos.Count == 0)
        {
            // Reintento: la plaza ya se vació pero el ajuste en root pudo quedar a medias.
            await SettleOpenUnparkAsync(warehouseId, root.Id, row, position, pos.Name, opKeys, ct);
        }
        else
        {
            foreach (var line in stockAtPos)
            {
                await _logi.PostLocationTransferAsync(
                    line.MaterialId,
                    warehouseId,
                    pos.Id,
                    root.Id,
                    line.Quantity,
                    unparkReason,
                    idempotencyKey: opKeys.Next(),
                    ct: ct);
                // Sale de campa: no dejar Available fantasma en root (mapa solo muestra Position).
                await PostNegativeAdjustmentAsync(
                    line.MaterialId,
                    warehouseId,
                    root.Id,
                    line.Quantity,
                    unparkReason,
                    opKeys,
                    ct);
            }

            var stillThere = (await _logi.ListStockAsync(ct))
                .Any(s => s.WarehouseId == warehouseId && s.LocationId == pos.Id && s.Quantity > 0);
            if (stillThere)
                throw new InvalidOperationException("stock_sync_failed");
        }

        await _logi.UpdateLocationAsync(
            warehouseId,
            pos.Id,
            DefaultPositionName(row, position),
            pos.IsActive,
            ct);

        var dto = new VehicleUpdateDto
        {
            Id = Guid.NewGuid(),
            WarehouseId = warehouse.Id,
            WarehouseName = warehouse.Name,
            Model = model,
            Bin = bin,
            Color = color,
            Row = row,
            Position = position,
            UserDisplayName = _logi.UserName,
            CreatedAtUtc = now,
            Notes = "unpark",
        };
        _history.Append(dto);
        return dto;
    }

    /// <summary>Mueve el vehículo de una plaza a otra sin ampliar la rejilla.</summary>
    public async Task<VehicleUpdateDto> MoveAsync(
        Guid warehouseId,
        int fromRow,
        int fromPosition,
        int toRow,
        int toPosition,
        CancellationToken ct = default)
    {
        if (!_logi.CanPark)
            throw new InvalidOperationException("permission_denied");
        if (fromRow < 1 || fromPosition < 1 || toRow < 1 || toPosition < 1
            || (fromRow == toRow && fromPosition == toPosition))
            throw new InvalidOperationException("invalid_slot");

        var warehouses = await GetWarehousesAsync(ct);
        var wh = warehouses.FirstOrDefault(w => w.Id == warehouseId)
            ?? throw new InvalidOperationException("warehouse_not_found");
        if (wh.Rows < 1 || wh.Columns < 1 || toRow > wh.Rows || toPosition > wh.Columns)
            throw new InvalidOperationException("slot_out_of_grid");

        var current = await GetCurrentAsync(ct);
        var src = current.FirstOrDefault(v =>
            v.WarehouseId == warehouseId && v.Row == fromRow && v.Position == fromPosition);
        if (src is null || string.IsNullOrWhiteSpace(src.Bin))
            throw new InvalidOperationException("position_not_found");

        return await ParkAsync(new VehicleUpdateRequest
        {
            WarehouseId = warehouseId,
            Model = src.Model,
            Bin = src.Bin,
            Color = src.Color,
            Row = toRow,
            Position = toPosition,
            Notes = "move",
        }, ct);
    }

    /// <summary>Alterna Location.IsActive. Devuelve true si la plaza queda activa.</summary>
    public async Task<bool> ToggleSlotActiveAsync(
        Guid warehouseId,
        int row,
        int position,
        CancellationToken ct = default)
    {
        if (!_logi.HasPermission(LogiPermissions.LocationManage))
            throw new InvalidOperationException("permission_denied");
        if (row < 1 || position < 1)
            throw new InvalidOperationException("invalid_slot");
        if (!_logi.IsAdminOrGerente && !_catalog.IncludesWarehouse(warehouseId))
            throw new InvalidOperationException("warehouse_not_in_catalog");

        var warehouses = await _logi.ListWarehousesAsync("Campa", ct);
        _ = warehouses.FirstOrDefault(w => w.Id == warehouseId && IsOperationalCampa(w))
            ?? throw new InvalidOperationException("warehouse_not_found");

        var locations = await _logi.ListLocationsAsync(warehouseId, ct);
        var code = PositionCode(row, position);
        var pos = locations.FirstOrDefault(l =>
            string.Equals(l.Kind, "Position", StringComparison.OrdinalIgnoreCase)
            && string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("position_not_found");

        var next = !pos.IsActive;
        await _logi.UpdateLocationAsync(warehouseId, pos.Id, pos.Name, next, ct);
        return next;
    }

    /// <summary>Root con stock, plazas con cantidad distinta de 1 y plazas inactivas.</summary>
    public async Task<List<CampaOrphanDto>> FindOrphansAsync(CancellationToken ct = default)
    {
        var warehouses = (await _logi.ListWarehousesAsync("Campa", ct))
            .Where(IsOperationalCampa)
            .ToList();
        warehouses = _catalog.FilterWarehouses(warehouses, w => w.Id, _logi.IsAdminOrGerente).ToList();
        var stock = await _logi.ListStockAsync(ct);
        var result = new List<CampaOrphanDto>();
        foreach (var wh in warehouses)
        {
            var locs = await _logi.ListLocationsAsync(wh.Id, ct);
            var root = FindRoot(locs);
            if (root is not null)
            {
                foreach (var line in stock.Where(s =>
                    s.WarehouseId == wh.Id && s.LocationId == root.Id && s.Quantity > 0))
                {
                    result.Add(new CampaOrphanDto
                    {
                        Kind = "root",
                        WarehouseId = wh.Id,
                        WarehouseName = wh.Name,
                        Slot = root.Code,
                        Detail = $"{LabelOf(line)} × {line.Quantity.ToString(CultureInfo.InvariantCulture)}",
                    });
                }
            }

            foreach (var pos in locs.Where(l =>
                string.Equals(l.Kind, "Position", StringComparison.OrdinalIgnoreCase)))
            {
                var (row, col) = ParseSlot(pos.Code);
                var slot = row > 0 && col > 0 ? $"F{row}-P{col}" : pos.Code;
                var lines = stock.Where(s =>
                    s.WarehouseId == wh.Id && s.LocationId == pos.Id && s.Quantity > 0).ToList();
                if (!pos.IsActive)
                {
                    var qty = lines.Sum(s => s.Quantity);
                    result.Add(new CampaOrphanDto
                    {
                        Kind = "inactive",
                        WarehouseId = wh.Id,
                        WarehouseName = wh.Name,
                        Slot = slot,
                        Detail = qty > 0
                            ? $"{pos.Name} × {qty.ToString(CultureInfo.InvariantCulture)}"
                            : pos.Name,
                    });
                }

                foreach (var line in lines)
                {
                    if (line.Quantity == 1m) continue;
                    result.Add(new CampaOrphanDto
                    {
                        Kind = "qty",
                        WarehouseId = wh.Id,
                        WarehouseName = wh.Name,
                        Slot = slot,
                        Detail = $"{LabelOf(line)} × {line.Quantity.ToString(CultureInfo.InvariantCulture)}",
                    });
                }
            }
        }

        return result;
    }

    private static string LabelOf(LogiStockRow line) =>
        string.IsNullOrWhiteSpace(line.MaterialCode) ? line.MaterialId.ToString("D")[..8] : line.MaterialCode;

    public async Task<List<VehicleUpdateDto>> GetCurrentAsync(CancellationToken ct = default)
    {
        var warehouseList = (await _logi.ListWarehousesAsync("Campa", ct))
            .Where(IsOperationalCampa)
            .ToList();
        if (!_logi.IsAdminOrGerente)
            warehouseList = _catalog.FilterWarehouses(warehouseList, w => w.Id, adminBypass: false).ToList();

        var warehouses = warehouseList.ToDictionary(w => w.Id);
        // Inactivos y fuera de catálogo se quedan en el mapa (retenidos), no como plaza libre.
        var materials = (await _logi.ListMaterialsAsync(ct))
            .GroupBy(m => m.Id)
            .ToDictionary(g => g.Key, g => g.First());
        var admin = _logi.IsAdminOrGerente;
        var stock = await _logi.ListStockAsync(ct);
        var parkEvents = await LoadParkEventsAsync(500, ct);
        var locationCache = new Dictionary<Guid, List<LogiLocationRow>>();
        var result = new List<VehicleUpdateDto>();

        foreach (var line in stock.Where(s => s.Quantity > 0 && s.LocationId is not null))
        {
            if (!warehouses.TryGetValue(line.WarehouseId, out var warehouse))
                continue;

            materials.TryGetValue(line.MaterialId, out var material);
            var inCatalog = admin || _catalog.IncludesMaterial(line.MaterialId);
            var hold = OccupancyHold(
                material is not null,
                material?.IsActive == true,
                inCatalog,
                line.Status);

            if (!locationCache.TryGetValue(line.WarehouseId, out var locs))
            {
                locs = await _logi.ListLocationsAsync(line.WarehouseId, ct);
                locationCache[line.WarehouseId] = locs;
            }

            var position = locs.FirstOrDefault(l =>
                l.Id == line.LocationId
                && l.IsActive
                && string.Equals(l.Kind, "Position", StringComparison.OrdinalIgnoreCase));
            if (position is null)
                continue;

            var (row, col) = ParseSlot(position.Code);
            if (row < 1 || col < 1)
                continue;

            var (bin, color) = ParseOccupancyName(position.Name);
            var model = material is null
                ? (string.IsNullOrWhiteSpace(line.MaterialCode) ? "—" : line.MaterialCode)
                : (!string.IsNullOrWhiteSpace(material.DisplayName) ? material.DisplayName : material.Code);

            var ev = parkEvents.FirstOrDefault(e =>
                e.WarehouseId == line.WarehouseId
                && e.MaterialId == line.MaterialId
                && e.Payload.R == row
                && e.Payload.P == col
                && !e.IsUnpark);

            result.Add(new VehicleUpdateDto
            {
                Id = line.LocationId!.Value,
                WarehouseId = warehouse.Id,
                WarehouseName = warehouse.Name,
                Model = model,
                Bin = string.IsNullOrWhiteSpace(bin) ? (ev?.Payload.B ?? "") : bin,
                Color = color ?? ev?.Payload.C,
                Row = row,
                Position = col,
                UserDisplayName = ev?.Payload.U ?? "",
                CreatedAtUtc = ev?.PostedUtc ?? default,
                Latitude = ev?.Payload.Lat,
                Longitude = ev?.Payload.Lon,
                Notes = ev?.Payload.N,
                StockStatus = hold,
            });
        }

        return AggregateCurrent(result);
    }

    /// <summary>Historial de aparcamientos y, si hay permiso, auditoría de Logi.</summary>
    public async Task<(List<ActivityLogEntryDto> Entries, bool AuditLimited)> GetActivityLogAsync(
        string? filter = null,
        string? kindFilter = null,
        int take = 300,
        CancellationToken ct = default)
    {
        take = take is < 1 or > 1000 ? 300 : take;
        var entries = new List<ActivityLogEntryDto>();
        var users = new Dictionary<Guid, UserDto>();
        if (_logi.CanReadUsers)
        {
            try
            {
                users = (await _logi.GetUsersAsync(ct)).ToDictionary(u => u.Id);
            }
            catch (InvalidOperationException ex) when (
                string.Equals(ex.Message, "permission_denied", StringComparison.OrdinalIgnoreCase))
            {
                // Audit mapping continues without user directory.
            }
        }

        var (warehouses, materials) = await LoadScopedMastersAsync(ct);

        foreach (var ev in await LoadParkEventsAsync(Math.Max(take, 200), ct))
        {
            if (!warehouses.ContainsKey(ev.WarehouseId) || !materials.ContainsKey(ev.MaterialId))
                continue;
            materials.TryGetValue(ev.MaterialId, out var mat);
            warehouses.TryGetValue(ev.WarehouseId, out var wh);
            var model = mat is null
                ? ""
                : (!string.IsNullOrWhiteSpace(mat.DisplayName) ? mat.DisplayName : mat.Code);
            var kind = ev.IsUnpark ? "unpark" : "park";
            var bin = ev.Payload.B ?? "";
            var detail = $"{model} · F{ev.Payload.R}-P{ev.Payload.P}"
                + (string.IsNullOrWhiteSpace(ev.Payload.C) ? "" : $" · {ev.Payload.C}");
            entries.Add(new ActivityLogEntryDto
            {
                Utc = ev.PostedUtc,
                UserDisplayName = ev.Payload.U ?? "",
                Kind = kind,
                Detail = detail,
                WarehouseName = wh?.Name,
                Bin = bin,
                Source = "stock",
            });
        }

        var auditLimited = false;
        try
        {
            var audit = await _logi.ListAuditEntriesAsync(
                pageSize: Math.Min(take, 500),
                page: 1,
                includePayloads: true,
                ct: ct);
            foreach (var a in audit.Items)
            {
                var mapped = MapAuditEntry(a, users);
                if (mapped is null) continue;
                if (!AuditEntryInCatalog(a, warehouses, materials))
                    continue;
                entries.Add(mapped);
            }
        }
        catch (InvalidOperationException ex) when (
            string.Equals(ex.Message, "permission_denied", StringComparison.OrdinalIgnoreCase))
        {
            auditLimited = true;
        }

        IEnumerable<ActivityLogEntryDto> q = entries;
        if (!string.IsNullOrWhiteSpace(kindFilter)
            && !string.Equals(kindFilter, "all", StringComparison.OrdinalIgnoreCase))
        {
            var k = kindFilter.Trim();
            q = q.Where(e => string.Equals(e.Kind, k, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filter))
        {
            var f = filter.Trim();
            q = q.Where(e =>
                e.Detail.Contains(f, StringComparison.OrdinalIgnoreCase)
                || e.UserDisplayName.Contains(f, StringComparison.OrdinalIgnoreCase)
                || (e.Bin?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false)
                || (e.WarehouseName?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false)
                || e.Kind.Contains(f, StringComparison.OrdinalIgnoreCase));
        }

        return (q.OrderByDescending(e => e.Utc).Take(take).ToList(), auditLimited);
    }

    /// <summary>
    /// Operador: login/logout se conservan; almacén, ubicación y material solo si caen en el catálogo.
    /// Admin y gerente ya cargan el maestro completo.
    /// </summary>
    private bool AuditEntryInCatalog(
        LogiAuditEntryRow entry,
        IReadOnlyDictionary<Guid, LogiWarehouseRow> warehouses,
        IReadOnlyDictionary<Guid, LogiMaterialRow> materials)
    {
        if (_logi.IsAdminOrGerente)
            return true;

        var table = (entry.TableName ?? "").Trim();
        if (string.Equals(table, "auth_sessions", StringComparison.OrdinalIgnoreCase))
            return true;

        var blob = $"{entry.RecordId} {entry.NewJson} {entry.OldJson}";
        if (string.Equals(table, "warehouses", StringComparison.OrdinalIgnoreCase))
        {
            if (Guid.TryParse(entry.RecordId, out var warehouseId))
                return warehouses.ContainsKey(warehouseId);
            return warehouses.Keys.Any(id => BlobHasId(blob, id));
        }

        if (string.Equals(table, "materials", StringComparison.OrdinalIgnoreCase))
        {
            if (Guid.TryParse(entry.RecordId, out var materialId))
                return materials.ContainsKey(materialId);
            return materials.Keys.Any(id => BlobHasId(blob, id))
                || materials.Values.Any(m =>
                    m.Code.Length >= 3
                    && blob.Contains(m.Code, StringComparison.OrdinalIgnoreCase));
        }

        if (string.Equals(table, "location_nodes", StringComparison.OrdinalIgnoreCase))
            return warehouses.Keys.Any(id => BlobHasId(blob, id));

        return warehouses.Keys.Any(id => BlobHasId(blob, id))
            || materials.Keys.Any(id => BlobHasId(blob, id));
    }

    private static bool BlobHasId(string blob, Guid id) =>
        id != Guid.Empty
        && (blob.Contains(id.ToString("D"), StringComparison.OrdinalIgnoreCase)
            || blob.Contains(id.ToString("N"), StringComparison.OrdinalIgnoreCase));

    private static ActivityLogEntryDto? MapAuditEntry(
        LogiAuditEntryRow a,
        IReadOnlyDictionary<Guid, UserDto> users)
    {
        var table = (a.TableName ?? "").Trim();
        string kind;
        string label;
        if (string.Equals(table, "auth_sessions", StringComparison.OrdinalIgnoreCase))
        {
            kind = string.Equals(a.Action, "LOGIN", StringComparison.OrdinalIgnoreCase) ? "login"
                : string.Equals(a.Action, "LOGOUT", StringComparison.OrdinalIgnoreCase) ? "logout"
                : "auth";
            label = a.Action;
        }
        else if (string.Equals(table, "warehouses", StringComparison.OrdinalIgnoreCase))
        {
            kind = "warehouse";
            label = $"{a.Action} warehouse";
        }
        else if (string.Equals(table, "location_nodes", StringComparison.OrdinalIgnoreCase))
        {
            kind = "location";
            label = $"{a.Action} location";
        }
        else if (string.Equals(table, "materials", StringComparison.OrdinalIgnoreCase))
        {
            kind = "material";
            label = $"{a.Action} material";
        }
        else if (string.Equals(table, "units", StringComparison.OrdinalIgnoreCase)
                 || table.StartsWith("unit", StringComparison.OrdinalIgnoreCase))
        {
            kind = "audit";
            label = $"{a.Action} {table}";
        }
        else
        {
            if (table.Contains("stock", StringComparison.OrdinalIgnoreCase)
                || table.Contains("refresh", StringComparison.OrdinalIgnoreCase)
                || table.Contains("idempotency", StringComparison.OrdinalIgnoreCase))
                return null;
            kind = "audit";
            label = $"{a.Action} {table}";
        }

        var userName = !string.IsNullOrWhiteSpace(a.UserName)
            ? a.UserName!.Trim()
            : "";
        if (string.IsNullOrWhiteSpace(userName) && a.UserId is Guid uid && users.TryGetValue(uid, out var u))
            userName = string.IsNullOrWhiteSpace(u.DisplayName) ? u.Username : u.DisplayName;
        else if (string.IsNullOrWhiteSpace(userName) && a.UserId is Guid id)
            userName = id.ToString("D")[..8];

        var detail = $"{label} · {a.RecordId}";
        var payloadSnippet = ClipJsonSnippet(a.NewJson) ?? ClipJsonSnippet(a.OldJson);
        if (!string.IsNullOrWhiteSpace(payloadSnippet))
            detail += $" · {payloadSnippet}";
        if (!string.IsNullOrWhiteSpace(a.Ip))
            detail += $" · IP {a.Ip}";

        return new ActivityLogEntryDto
        {
            Utc = a.Utc.UtcDateTime,
            UserDisplayName = userName,
            Kind = kind,
            Detail = detail,
            Source = "audit",
        };
    }

    private static string? ClipJsonSnippet(string? json, int max = 120)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        var t = json.Trim().Replace('\r', ' ').Replace('\n', ' ');
        while (t.Contains("  ", StringComparison.Ordinal))
            t = t.Replace("  ", " ", StringComparison.Ordinal);
        if (t.Length <= max) return t;
        return t[..max] + "…";
    }

    public async Task<List<VehicleUpdateDto>> GetHistoryAsync(string? binFilter = null, int take = 300, CancellationToken ct = default)
    {
        take = take is < 1 or > 1000 ? 300 : take;
        var (warehouses, materials) = await LoadScopedMastersAsync(ct);
        var events = await LoadParkEventsAsync(Math.Max(take, 200), ct);
        var result = new List<VehicleUpdateDto>();

        foreach (var ev in events)
        {
            if (!warehouses.ContainsKey(ev.WarehouseId) || !materials.ContainsKey(ev.MaterialId))
                continue;
            materials.TryGetValue(ev.MaterialId, out var mat);
            warehouses.TryGetValue(ev.WarehouseId, out var wh);
            var model = mat is null
                ? ""
                : (!string.IsNullOrWhiteSpace(mat.DisplayName) ? mat.DisplayName : mat.Code);
            var bin = ev.Payload.B ?? "";
            var color = ev.Payload.C;

            if (!string.IsNullOrWhiteSpace(binFilter))
            {
                var f = binFilter.Trim();
                if (bin.IndexOf(f, StringComparison.OrdinalIgnoreCase) < 0
                    && model.IndexOf(f, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
            }

            result.Add(new VehicleUpdateDto
            {
                Id = ev.MovementId,
                WarehouseId = ev.WarehouseId,
                WarehouseName = wh?.Name ?? ev.WarehouseId.ToString("D"),
                Model = model,
                Bin = bin,
                Color = color,
                Row = ev.Payload.R,
                Position = ev.Payload.P,
                UserDisplayName = ev.Payload.U ?? "",
                CreatedAtUtc = ev.PostedUtc,
                Latitude = ev.Payload.Lat,
                Longitude = ev.Payload.Lon,
                Notes = ev.IsUnpark ? "unpark" : ev.Payload.N,
            });
        }

        // Never substitute an empty server window with the local park-history.json cache.
        return result
            .OrderByDescending(v => v.CreatedAtUtc)
            .Take(take)
            .ToList();
    }

    private async Task<List<ParkEvent>> LoadParkEventsAsync(int limit, CancellationToken ct)
    {
        // Always take the API max so product receipts do not crowd out vehiculos: reasons.
        var movements = await _logi.ListMovementsAsync(1000, ct);
        var list = new List<ParkEvent>();
        foreach (var mv in movements.OrderByDescending(m => m.PostedUtc))
        {
            var reason = mv.Reason ?? "";
            var unparkPrefix = MatchPrefix(reason, UnparkReasonPrefix, LegacyUnparkReasonPrefix);
            var parkPrefix = unparkPrefix is null
                ? MatchPrefix(reason, ParkReasonPrefix, LegacyParkReasonPrefix)
                : null;
            var isUnpark = unparkPrefix is not null;
            var isPark = parkPrefix is not null;
            if (!isPark && !isUnpark)
                continue;

            if (isUnpark)
            {
                if (mv.SignedQuantity >= 0)
                    continue;
                // Ajuste de salida o traslado TransferOut: los dos pueden llevar vehiculos-unpark:.
                if (!CountsAsUnpark(mv.Type, mv.SignedQuantity) && !IsDepartureTransfer(mv.Type))
                    continue;
            }
            else if (mv.SignedQuantity <= 0)
            {
                continue;
            }

            var usedPrefix = isUnpark ? unparkPrefix! : parkPrefix!;
            var json = reason[usedPrefix.Length..];
            var payload = ParkReason.Parse(json);
            if (isUnpark && (payload.R < 1 || payload.P < 1))
                continue;
            list.Add(new ParkEvent(
                mv.Id,
                mv.MaterialId,
                mv.WarehouseId,
                mv.PostedUtc.UtcDateTime,
                payload,
                isUnpark,
                IsDepartureTransfer(mv.Type)));
        }

        return CollapseReplacePairs(list);
    }

    private static bool IsDepartureTransfer(string? type) =>
        !string.IsNullOrWhiteSpace(type)
        && type.Contains("Transfer", StringComparison.OrdinalIgnoreCase);

    /// <summary>Un replace publica traslado y ajuste con el mismo motivo. El historial se queda con el ajuste.</summary>
    private static List<ParkEvent> CollapseReplacePairs(List<ParkEvent> list)
    {
        var kept = new List<ParkEvent>(list.Count);
        foreach (var ev in list.OrderBy(e => e.PostedUtc))
        {
            if (ev.IsUnpark && ev.IsTransfer)
            {
                var twin = list.Any(o =>
                    o.IsUnpark
                    && !o.IsTransfer
                    && o.MaterialId == ev.MaterialId
                    && o.WarehouseId == ev.WarehouseId
                    && o.Payload.R == ev.Payload.R
                    && o.Payload.P == ev.Payload.P
                    && (o.PostedUtc - ev.PostedUtc).Duration() <= TimeSpan.FromMinutes(2));
                if (twin)
                    continue;
            }

            kept.Add(ev);
        }

        return kept;
    }

    private static string? MatchPrefix(string reason, params string[] prefixes)
    {
        foreach (var prefix in prefixes)
        {
            if (reason.StartsWith(prefix, StringComparison.Ordinal))
                return prefix;
        }
        return null;
    }

    private async Task<LogiMaterialRow> EnsureMaterialAsync(
        string modelCode,
        string modelDisplay,
        CancellationToken ct)
    {
        var materials = await _logi.ListMaterialsAsync(ct);
        var existing = materials.FirstOrDefault(m =>
            string.Equals(m.Code, modelCode, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (!existing.IsActive)
                throw new InvalidOperationException("material_inactive");
            if (!_logi.IsAdminOrGerente && !_catalog.IncludesMaterial(existing.Id))
                throw new InvalidOperationException("material_not_in_catalog");
            if (_logi.IsAdminOrGerente)
                _catalog.IncludeMaterial(existing.Id);
            return existing;
        }

        if (!_logi.IsAdminOrGerente && !_logi.CanManageMaterial)
            throw new InvalidOperationException("material_not_in_catalog");

        var unitId = await ResolveUnitIdAsync(ct);
        var displayName = string.IsNullOrWhiteSpace(modelDisplay) ? modelCode : modelDisplay;
        var created = await _logi.CreateMaterialAsync(modelCode, displayName, unitId, ct);
        _catalog.IncludeMaterial(created.Id);
        return created;
    }

    private readonly record struct FreedOccupant(
        Guid WarehouseId,
        Guid PositionId,
        Guid RootId,
        Guid MaterialId,
        decimal Quantity,
        bool Reused,
        LogiLocationRow Position);

    private async Task<List<FreedOccupant>> FreePositionAsync(
        Guid warehouseId,
        LogiLocationRow position,
        Guid rootId,
        List<LogiLocationRow> locations,
        OpIdempotencyKeys opKeys,
        CancellationToken ct,
        Guid? keepMaterialId = null,
        bool reuseSameMaterial = false,
        bool renameLocation = true)
    {
        var stock = (await _logi.ListStockAsync(ct))
            .Where(s =>
                s.WarehouseId == warehouseId
                && s.LocationId == position.Id
                && s.Quantity > 0)
            .ToList();

        if (stock.Count > 0)
        {
            var materials = (await _logi.ListMaterialsAsync(ct)).ToDictionary(m => m.Id);
            foreach (var line in stock)
            {
                if (!materials.TryGetValue(line.MaterialId, out var mat) || !mat.IsActive)
                    throw new InvalidOperationException("position_occupied");
                if (!_logi.IsAdminOrGerente && !_catalog.IncludesMaterial(line.MaterialId))
                    throw new InvalidOperationException("position_occupied");
                if (!_logi.IsAdminOrGerente && !IsAvailableStock(line.Status))
                    throw new InvalidOperationException("position_occupied");
            }
        }

        var clearReason = ReleaseReasonFor(position);

        var freed = new List<FreedOccupant>();
        foreach (var line in stock)
        {
            await _logi.PostLocationTransferAsync(
                line.MaterialId,
                warehouseId,
                position.Id,
                rootId,
                line.Quantity,
                clearReason,
                idempotencyKey: opKeys.Next(),
                ct: ct);
            // Solo la plaza de destino reutiliza el mismo modelo. En otra campa se saca: no se copia.
            var reuse = reuseSameMaterial
                && keepMaterialId is Guid keep
                && line.MaterialId == keep;
            if (!reuse)
            {
                await PostNegativeAdjustmentAsync(
                    line.MaterialId,
                    warehouseId,
                    rootId,
                    line.Quantity,
                    clearReason,
                    opKeys,
                    ct);
            }

            freed.Add(new FreedOccupant(
                warehouseId,
                position.Id,
                rootId,
                line.MaterialId,
                line.Quantity,
                reuse,
                position));
        }

        if (renameLocation)
            await RenameToDefaultAsync(warehouseId, position, locations, ct);

        return freed;
    }

    /// <summary>Motivo de salida de una plaza. Sin fila/puesto válidos se queda en vehiculos-clear.</summary>
    private string ReleaseReasonFor(LogiLocationRow position)
    {
        var (row, col) = ParseSlot(position.Code);
        if (row < 1 || col < 1)
            return ClearReason;
        var (bin, color) = ParseOccupancyName(position.Name);
        return ParkReason.SerializeUnpark(bin, color, row, col, _logi.UserName, DateTime.UtcNow);
    }

    private async Task EnsureOtherCampasReleasableAsync(
        Guid warehouseId,
        string bin,
        CancellationToken ct)
    {
        var campas = (await _logi.ListWarehousesAsync("Campa", ct)).Where(IsOperationalCampa).ToList();
        foreach (var campa in campas)
        {
            if (campa.Id == warehouseId) continue;
            var otherLocs = await _logi.ListLocationsAsync(campa.Id, ct);
            var matches = MatchingBinPositions(otherLocs, bin, Guid.Empty);
            if (matches.Count == 0) continue;
            await EnsureReleasableAsync(campa.Id, matches, ct);
        }
    }

    private async Task<List<FreedOccupant>> FreeBinElsewhereAsync(
        Guid warehouseId,
        string bin,
        Guid keepPositionId,
        Guid rootId,
        List<LogiLocationRow> locations,
        OpIdempotencyKeys opKeys,
        CancellationToken ct,
        Guid? keepMaterialId = null,
        bool renameLocation = true)
    {
        var freed = new List<FreedOccupant>();
        foreach (var pos in MatchingBinPositions(locations, bin, keepPositionId))
        {
            if (pos.WarehouseId == Guid.Empty)
                pos.WarehouseId = warehouseId;
            freed.AddRange(await FreePositionAsync(
                warehouseId, pos, rootId, locations, opKeys, ct, keepMaterialId,
                reuseSameMaterial: false,
                renameLocation: renameLocation));
        }

        // Same BIN in another campa is also two cars — clear those too.
        var campas = (await _logi.ListWarehousesAsync("Campa", ct)).Where(IsOperationalCampa).ToList();
        foreach (var campa in campas)
        {
            if (campa.Id == warehouseId) continue;
            var otherLocs = await _logi.ListLocationsAsync(campa.Id, ct);
            var otherRoot = FindRoot(otherLocs);
            if (otherRoot is null) continue;
            foreach (var pos in MatchingBinPositions(otherLocs, bin, Guid.Empty))
            {
                if (pos.WarehouseId == Guid.Empty)
                    pos.WarehouseId = campa.Id;
                freed.AddRange(await FreePositionAsync(
                    campa.Id, pos, otherRoot.Id, otherLocs, opKeys, ct, keepMaterialId,
                    reuseSameMaterial: false,
                renameLocation: renameLocation));
            }
        }

        return freed;
    }

    private async Task RenameToDefaultAsync(
        Guid warehouseId,
        LogiLocationRow position,
        List<LogiLocationRow> locations,
        CancellationToken ct)
    {
        var (row, col) = ParseSlot(position.Code);
        if (row < 1 || col < 1)
            return;

        var updated = await _logi.UpdateLocationAsync(
            warehouseId,
            position.Id,
            DefaultPositionName(row, col),
            position.IsActive,
            ct);
        var idx = locations.FindIndex(l => l.Id == position.Id);
        if (idx >= 0)
            locations[idx] = updated;
        else
            position.Name = updated.Name;
    }

    /// <summary>
    /// Escribe el BIN en el destino. Si el rename falla, reintenta y, si sigue fallando,
    /// deshace el putaway antes de devolver error.
    /// </summary>
    private async Task RenameDestinationOrRollbackAsync(
        Guid warehouseId,
        LogiLocationRow position,
        string bin,
        string? color,
        Guid materialId,
        Guid rootId,
        IReadOnlyList<(LogiLocationRow Position, decimal KeptQty)> restore,
        OpIdempotencyKeys opKeys,
        CancellationToken ct)
    {
        var name = OccupancyName(bin, color);
        Exception? last = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                await _logi.UpdateLocationAsync(warehouseId, position.Id, name, position.IsActive, ct);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
            }
        }

        var keptQty = 0m;
        foreach (var item in restore)
            keptQty += item.KeptQty;

        try
        {
            await RollbackPutawayAsync(
                materialId, warehouseId, position.Id, rootId, keptQty, opKeys, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var stillThere = (await _logi.ListStockAsync(ct))
                .Any(s =>
                    s.MaterialId == materialId
                    && s.WarehouseId == warehouseId
                    && s.LocationId == position.Id
                    && s.Quantity > 0);
            if (!stillThere)
                throw;

            // El coche sigue en la plaza: un rename más evita el error con el BIN anterior.
            await _logi.UpdateLocationAsync(warehouseId, position.Id, name, position.IsActive, ct);
            return;
        }

        throw new InvalidOperationException("update_location_failed", last);
    }

    /// <summary>
    /// Devuelve el putaway a root. Solo ajusta a cero la parte que no hay que reponer en las plazas de origen.
    /// </summary>
    private async Task RollbackPutawayAsync(
        Guid materialId,
        Guid warehouseId,
        Guid destinationId,
        Guid rootId,
        decimal keptQty,
        OpIdempotencyKeys opKeys,
        CancellationToken ct)
    {
        var lines = (await _logi.ListStockAsync(ct))
            .Where(s =>
                s.MaterialId == materialId
                && s.WarehouseId == warehouseId
                && s.LocationId == destinationId
                && s.Quantity > 0)
            .ToList();

        decimal moved = 0m;
        foreach (var line in lines)
        {
            await _logi.PostLocationTransferAsync(
                materialId,
                warehouseId,
                destinationId,
                rootId,
                line.Quantity,
                ClearReason,
                idempotencyKey: opKeys.Next(),
                ct: ct);
            moved += line.Quantity;
        }

        if (moved <= 0) return;

        var rootQty = await ReadRootAvailableAsync(materialId, warehouseId, rootId, ct);
        var spare = rootQty - keptQty;
        if (spare > moved) spare = moved;
        if (spare <= 0) return;

        try
        {
            await PostNegativeAdjustmentAsync(
                materialId, warehouseId, rootId, spare, ClearReason, opKeys, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var back = spare < moved ? spare : moved;
            if (back > 0)
            {
                await _logi.PostLocationTransferAsync(
                    materialId,
                    warehouseId,
                    rootId,
                    destinationId,
                    back,
                    ClearReason,
                    idempotencyKey: opKeys.Next(),
                    ct: ct);
            }

            throw;
        }
    }

    /// <summary>
    /// Si el aparcamiento falla, cada salida vuelve a su campa: el modelo reutilizado baja de root
    /// y el que se había sacado se repone antes de volver a la plaza.
    /// </summary>
    private async Task RestoreFreedAsync(
        IReadOnlyList<FreedOccupant> freed,
        OpIdempotencyKeys opKeys,
        CancellationToken ct)
    {
        for (var index = freed.Count - 1; index >= 0; index--)
        {
            var line = freed[index];
            if (line.Quantity <= 0) continue;
            try
            {
                if (!line.Reused)
                {
                    await _logi.PostAdjustmentAsync(
                        line.MaterialId,
                        line.WarehouseId,
                        line.Quantity,
                        "Adjustment",
                        ClearReason,
                        idempotencyKey: opKeys.Next(),
                        ct: ct);
                }

                var available = await ReadRootAvailableAsync(
                    line.MaterialId, line.WarehouseId, line.RootId, ct);
                var move = line.Quantity < available ? line.Quantity : available;
                if (move <= 0) continue;
                await _logi.PostLocationTransferAsync(
                    line.MaterialId,
                    line.WarehouseId,
                    line.RootId,
                    line.PositionId,
                    move,
                    ClearReason,
                    idempotencyKey: opKeys.Next(),
                    ct: ct);
            }
            catch
            {
                // Best-effort: el nombre de la plaza no se ha tocado; el siguiente intento reubica el stock.
            }
        }
    }

    private async Task<Guid> ResolveUnitIdAsync(CancellationToken ct)
    {
        await _logi.EnsureDefaultUnitsAsync(ct);
        var units = await _logi.ListUnitsAsync(ct);
        var unit = units.FirstOrDefault(u =>
            string.Equals(u.Code, "UN", StringComparison.OrdinalIgnoreCase)
            || string.Equals(u.Code, "EA", StringComparison.OrdinalIgnoreCase)
            || string.Equals(u.Code, "UDS", StringComparison.OrdinalIgnoreCase))
            ?? units.FirstOrDefault()
            ?? throw new InvalidOperationException("no_units");
        return unit.Id;
    }

    private async Task SyncStockOrThrowAsync(
        Guid materialId,
        Guid warehouseId,
        Guid destinationLocationId,
        Guid rootId,
        string parkReason,
        OpIdempotencyKeys opKeys,
        CancellationToken ct,
        Guid? keepMaterialId = null,
        string? releaseReason = null)
    {
        var slotRelease = string.IsNullOrWhiteSpace(releaseReason) ? ClearReason : releaseReason;
        var stock = (await _logi.ListStockAsync(ct))
            .Where(s => s.MaterialId == materialId && s.WarehouseId == warehouseId && s.Quantity > 0)
            .ToList();

        var atDest = stock.Where(s => s.LocationId == destinationLocationId).ToList();
        if (atDest.Count > 0)
        {
            var reuse = keepMaterialId is Guid keep && keep == materialId;
            foreach (var line in atDest)
            {
                await _logi.PostLocationTransferAsync(
                    line.MaterialId,
                    warehouseId,
                    destinationLocationId,
                    rootId,
                    line.Quantity,
                    slotRelease,
                    idempotencyKey: opKeys.Next(),
                    ct: ct);
                // Otro modelo: sacar la cantidad real de root. El mismo se reusa en el putaway.
                if (!reuse)
                {
                    await PostNegativeAdjustmentAsync(
                        line.MaterialId,
                        warehouseId,
                        rootId,
                        line.Quantity,
                        slotRelease,
                        opKeys,
                        ct);
                }
            }
        }

        var rootQty = await EnsureRootUnitAsync(materialId, warehouseId, rootId, opKeys, ct);
        // El mismo modelo se acumuló en root al liberar plazas. Deja exactamente 1 para el putaway.
        if (keepMaterialId is Guid keptId && keptId == materialId && rootQty > 1m)
        {
            await PostNegativeAdjustmentAsync(
                materialId,
                warehouseId,
                rootId,
                rootQty - 1m,
                ClearReason,
                opKeys,
                ct);
            rootQty = await ReadRootAvailableAsync(materialId, warehouseId, rootId, ct);
        }

        var putawayQty = VehiclePutawayQuantity(rootQty);
        if (putawayQty < 1m)
            throw new InvalidOperationException("stock_sync_failed");

        await _logi.PostPutawayAsync(
            materialId,
            warehouseId,
            destinationLocationId,
            putawayQty,
            parkReason,
            idempotencyKey: opKeys.Next(),
            ct: ct);

        var verify = (await _logi.ListStockAsync(ct))
            .Any(s =>
                s.MaterialId == materialId
                && s.WarehouseId == warehouseId
                && s.LocationId == destinationLocationId
                && s.Quantity > 0);
        if (!verify)
            throw new InvalidOperationException("stock_sync_failed");
    }

    /// <summary>Deja al menos 1 en root. Si la apertura ya existe, compensa con un ajuste +1.</summary>
    private async Task<decimal> EnsureRootUnitAsync(
        Guid materialId,
        Guid warehouseId,
        Guid rootId,
        OpIdempotencyKeys opKeys,
        CancellationToken ct)
    {
        var rootQty = await ReadRootAvailableAsync(materialId, warehouseId, rootId, ct);
        if (rootQty >= 1m)
            return rootQty;

        try
        {
            await _logi.PostOpeningAsync(
                materialId, warehouseId, 1m, idempotencyKey: opKeys.Next(), ct: ct);
        }
        catch (Exception ex) when (IsOpeningAlreadyConflict(ex))
        {
            rootQty = await ReadRootAvailableAsync(materialId, warehouseId, rootId, ct);
            if (rootQty < 1m)
            {
                await _logi.PostAdjustmentAsync(
                    materialId,
                    warehouseId,
                    1m,
                    "Adjustment",
                    "opening",
                    idempotencyKey: opKeys.Next(),
                    ct: ct);
                rootQty = await ReadRootAvailableAsync(materialId, warehouseId, rootId, ct);
                if (rootQty < 1m)
                {
                    try
                    {
                        await _logi.PostAdjustmentAsync(
                            materialId,
                            warehouseId,
                            -1m,
                            "Adjustment",
                            "opening",
                            idempotencyKey: opKeys.Next(),
                            ct: ct);
                    }
                    catch (Exception reverseEx) when (reverseEx is not OperationCanceledException)
                    {
                        // El +1 no llegó a root; se deshace si el servidor lo permite.
                    }

                    throw new InvalidOperationException("stock_sync_failed");
                }
            }
        }

        return await ReadRootAvailableAsync(materialId, warehouseId, rootId, ct);
    }

    private async Task PostNegativeAdjustmentAsync(
        Guid materialId,
        Guid warehouseId,
        Guid rootId,
        decimal quantity,
        string reason,
        OpIdempotencyKeys opKeys,
        CancellationToken ct)
    {
        if (quantity <= 0) return;
        var before = await ReadRootAvailableAsync(materialId, warehouseId, rootId, ct);
        var capped = RootAdjustmentQuantity(quantity, before);
        if (capped <= 0)
            throw new InvalidOperationException("stock_sync_failed");

        try
        {
            await _logi.PostAdjustmentAsync(
                materialId,
                warehouseId,
                -capped,
                "Adjustment",
                reason,
                idempotencyKey: opKeys.Next(),
                ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var rootQty = await ReadRootAvailableAsync(materialId, warehouseId, rootId, ct);
            var dropped = before - rootQty;
            if (dropped < 0) dropped = 0;
            if (dropped <= 0)
                throw new InvalidOperationException("stock_sync_failed");

            var still = capped - dropped;
            var adj = RootAdjustmentQuantity(still, rootQty);
            if (adj <= 0) return;
            await _logi.PostAdjustmentAsync(
                materialId,
                warehouseId,
                -adj,
                "Adjustment",
                reason,
                idempotencyKey: opKeys.Next(),
                ct: ct);
            var afterRetry = await ReadRootAvailableAsync(materialId, warehouseId, rootId, ct);
            if (afterRetry >= rootQty)
                throw new InvalidOperationException("stock_sync_failed");
            return;
        }

        var after = await ReadRootAvailableAsync(materialId, warehouseId, rootId, ct);
        if (after >= before)
            throw new InvalidOperationException("stock_sync_failed");
    }

    private async Task<decimal> ReadRootAvailableAsync(
        Guid materialId,
        Guid warehouseId,
        Guid rootId,
        CancellationToken ct)
    {
        var stock = await _logi.ListStockAsync(ct);
        decimal sum = 0;
        foreach (var line in stock)
        {
            if (line.MaterialId != materialId || line.WarehouseId != warehouseId || line.LocationId != rootId)
                continue;
            if (line.Quantity > 0)
                sum += line.Quantity;
        }

        return sum;
    }

    private async Task EnsureReleasableAsync(
        Guid warehouseId,
        IEnumerable<LogiLocationRow> positions,
        CancellationToken ct)
    {
        var ids = positions.Select(p => p.Id).ToHashSet();
        if (ids.Count == 0) return;

        var lines = (await _logi.ListStockAsync(ct))
            .Where(s =>
                s.WarehouseId == warehouseId
                && s.LocationId is Guid lid
                && ids.Contains(lid)
                && s.Quantity > 0)
            .ToList();
        if (lines.Count == 0) return;

        var materials = (await _logi.ListMaterialsAsync(ct))
            .GroupBy(m => m.Id)
            .ToDictionary(g => g.Key, g => g.First());
        foreach (var line in lines)
        {
            if (!materials.TryGetValue(line.MaterialId, out var mat) || !mat.IsActive)
                throw new InvalidOperationException("position_occupied");
            if (!_logi.IsAdminOrGerente && !_catalog.IncludesMaterial(line.MaterialId))
                throw new InvalidOperationException("position_occupied");
            if (!_logi.IsAdminOrGerente && !IsAvailableStock(line.Status))
                throw new InvalidOperationException("position_occupied");
        }
    }

    /// <summary>El operario no libera stock Quality/Blocked/Damaged. El admin sí puede vaciarlo.</summary>
    private void ThrowIfOperatorBlockedStock(IEnumerable<LogiStockRow> lines)
    {
        if (_logi.IsAdminOrGerente) return;
        foreach (var line in lines)
        {
            if (!IsAvailableStock(line.Status))
                throw new InvalidOperationException("position_occupied");
        }
    }

    private async Task SettleOpenUnparkAsync(
        Guid warehouseId,
        Guid rootId,
        int row,
        int position,
        string positionName,
        OpIdempotencyKeys opKeys,
        CancellationToken ct)
    {
        List<LogiMovementRow> movements;
        try
        {
            movements = await _logi.ListMovementsAsync(1000, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Sin movimientos no se ve el residual: la salida no se da por hecha.
            throw new InvalidOperationException("stock_sync_failed", ex);
        }

        var matched = new List<(Guid MaterialId, string? Type, decimal SignedQuantity, DateTimeOffset PostedUtc)>();
        foreach (var mv in movements)
        {
            if (mv.WarehouseId != warehouseId) continue;
            if (!TryReadUnparkSlot(mv.Reason, out var slotRow, out var slotPos)) continue;
            if (slotRow != row || slotPos != position) continue;
            matched.Add((mv.MaterialId, mv.Type, mv.SignedQuantity, mv.PostedUtc));
        }

        if (matched.Count == 0
            && !string.Equals(positionName, DefaultPositionName(row, position), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("stock_sync_failed");

        var reason = ParkReason.SerializeUnpark("", null, row, position, _logi.UserName, DateTime.UtcNow);
        foreach (var (materialId, quantity) in OpenUnparkResiduals(matched))
        {
            await PostNegativeAdjustmentAsync(
                materialId, warehouseId, rootId, quantity, reason, opKeys, ct);
        }
    }

    private static List<LogiLocationRow> MatchingBinPositions(
        IEnumerable<LogiLocationRow> locations,
        string bin,
        Guid exceptPositionId) =>
        locations
            .Where(l =>
                l.Id != exceptPositionId
                && string.Equals(l.Kind, "Position", StringComparison.OrdinalIgnoreCase)
                && NameStartsWithBin(l.Name, bin))
            .ToList();

    private static bool TryReadUnparkSlot(string? reason, out int row, out int position)
    {
        row = 0;
        position = 0;
        var text = reason ?? "";
        var prefix = MatchPrefix(text, UnparkReasonPrefix, LegacyUnparkReasonPrefix);
        if (prefix is null) return false;
        var payload = ParkReason.Parse(text[prefix.Length..]);
        if (payload.R < 1 || payload.P < 1) return false;
        row = payload.R;
        position = payload.P;
        return true;
    }

    /// <summary>Vacío o Available cuenta como stock utilizable. Quality, Blocked y Damaged no.</summary>
    public static bool IsAvailableStock(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return true;
        return string.Equals(status.Trim(), "Available", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Retención visible: el puesto no está libre.</summary>
    public static bool IsHeldOccupancy(string? stockStatus) =>
        !string.IsNullOrWhiteSpace(stockStatus);

    /// <summary>
    /// Marca de ocupación que el mapa no puede pintar como libre.
    /// Prioridad: estado de stock no Available, luego inactivo, luego fuera de catálogo.
    /// </summary>
    public static string? OccupancyHold(bool materialKnown, bool materialActive, bool inCatalog, string? stockStatus)
    {
        if (!IsAvailableStock(stockStatus))
            return CanonicalStockStatus(stockStatus);
        if (!materialKnown || !materialActive)
            return "inactive";
        if (!inCatalog)
            return "out-of-catalog";
        return null;
    }

    private static string CanonicalStockStatus(string? status)
    {
        var text = (status ?? "").Trim();
        if (text.Equals("Quality", StringComparison.OrdinalIgnoreCase)) return "Quality";
        if (text.Equals("Blocked", StringComparison.OrdinalIgnoreCase)) return "Blocked";
        if (text.Equals("Damaged", StringComparison.OrdinalIgnoreCase)) return "Damaged";
        return text;
    }

    private async Task<(Dictionary<Guid, LogiWarehouseRow> Warehouses, Dictionary<Guid, LogiMaterialRow> Materials)> LoadScopedMastersAsync(
        CancellationToken ct)
    {
        var warehouseList = (await _logi.ListWarehousesAsync("Campa", ct))
            .Where(IsOperationalCampa)
            .ToList();
        var materialList = (await _logi.ListMaterialsAsync(ct))
            .Where(m => m.IsActive)
            .ToList();
        warehouseList = _catalog.FilterWarehouses(warehouseList, w => w.Id, _logi.IsAdminOrGerente).ToList();
        materialList = _catalog.FilterMaterials(materialList, m => m.Id, _logi.IsAdminOrGerente).ToList();
        return (warehouseList.ToDictionary(w => w.Id), materialList.ToDictionary(m => m.Id));
    }

    public static bool IsOperationalCampa(LogiWarehouseRow w)
    {
        if (!w.IsActive) return false;
        if (!string.Equals(w.SiteKind, "Campa", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!string.IsNullOrWhiteSpace(w.LifecycleStatus)
            && !string.Equals(w.LifecycleStatus, "Active", StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    public static (int Rows, int Columns) InferGrid(IReadOnlyList<LogiLocationRow> locations)
    {
        var rows = locations.Count(l =>
            l.IsActive && string.Equals(l.Kind, "Row", StringComparison.OrdinalIgnoreCase));
        if (rows == 0) return (0, 0);

        var cols = locations
            .Where(l => l.IsActive && string.Equals(l.Kind, "Position", StringComparison.OrdinalIgnoreCase))
            .GroupBy(l => l.ParentId)
            .Select(g => g.Count())
            .DefaultIfEmpty(0)
            .Max();
        return (rows, cols);
    }

    /// <summary>Extensión real de códigos, incluidas plazas inactivas, y la lista "fila-puesto".</summary>
    internal static (int Rows, int Columns, List<string> Inactive) SpanGrid(IReadOnlyList<LogiLocationRow> locations)
    {
        var rows = 0;
        var cols = 0;
        var inactive = new List<string>();
        foreach (var location in locations)
        {
            if (string.Equals(location.Kind, "Row", StringComparison.OrdinalIgnoreCase))
            {
                var m = Regex.Match(location.Code ?? "", @"^R(\d+)$", RegexOptions.IgnoreCase);
                if (m.Success
                    && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var row)
                    && row > rows)
                    rows = row;
                continue;
            }

            if (!string.Equals(location.Kind, "Position", StringComparison.OrdinalIgnoreCase))
                continue;
            var (r, c) = ParseSlot(location.Code ?? "");
            if (r > rows) rows = r;
            if (c > cols) cols = c;
            if (!location.IsActive && r > 0 && c > 0)
                inactive.Add($"{r}-{c}");
        }

        return (rows, cols, inactive);
    }

    internal static string RowCode(int row) =>
        $"R{row.ToString("D3", CultureInfo.InvariantCulture)}";

    internal static string PositionCode(int row, int col) =>
        $"{RowCode(row)}-P{col.ToString("D3", CultureInfo.InvariantCulture)}";

    internal static string DefaultPositionName(int row, int col) =>
        $"Fila {row} Puesto {col}";

    internal static string OccupancyName(string bin, string? color)
    {
        const int max = 150;
        var b = (bin ?? "").Trim();
        if (string.IsNullOrWhiteSpace(color))
            return b.Length <= max ? b : b[..max];

        var c = color.Trim();
        if (b.Length + OccupancySeparator.Length + c.Length <= max)
            return b + OccupancySeparator + c;

        var colorBudget = Math.Min(c.Length, 40);
        var binBudget = max - OccupancySeparator.Length - colorBudget;
        if (binBudget < 1)
            return b.Length <= max ? b : b[..max];
        if (b.Length > binBudget)
            b = b[..binBudget];
        var colorRoom = max - b.Length - OccupancySeparator.Length;
        if (colorRoom <= 0)
            return b;
        if (c.Length > colorRoom)
            c = c[..colorRoom];
        return b + OccupancySeparator + c;
    }

    internal static bool IsOpeningAlreadyConflict(Exception ex)
    {
        for (var cur = ex; cur is not null; cur = cur.InnerException)
        {
            var msg = cur.Message;
            if (!string.IsNullOrEmpty(msg)
                && msg.Contains("AAA-ADJUSTMENT-0003", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>Una plaza = un vehículo. Evita claves duplicadas al pintar el mapa.</summary>
    internal static List<VehicleUpdateDto> AggregateCurrent(IEnumerable<VehicleUpdateDto> rows) =>
        rows
            .GroupBy(v => (v.WarehouseId, v.Row, v.Position))
            .Select(g =>
            {
                var pick = g
                    .OrderByDescending(v => v.CreatedAtUtc)
                    .ThenByDescending(v => string.IsNullOrWhiteSpace(v.Bin) ? 0 : 1)
                    .First();
                if (!IsHeldOccupancy(pick.StockStatus))
                {
                    var held = g.Select(v => v.StockStatus).FirstOrDefault(IsHeldOccupancy);
                    if (held is not null)
                        pick.StockStatus = held;
                }

                return pick;
            })
            .OrderBy(v => v.WarehouseName)
            .ThenBy(v => v.Row)
            .ThenBy(v => v.Position)
            .ToList();

    /// <summary>Un vehículo ocupa 1. Si root no llega a 1, no hay putaway.</summary>
    internal static decimal VehiclePutawayQuantity(decimal rootAvailable) =>
        rootAvailable >= 1m ? 1m : 0m;

    /// <summary>Ajuste de salida: nunca más que lo trasladado ni que el Available real en root.</summary>
    internal static decimal RootAdjustmentQuantity(decimal transferred, decimal rootAvailable)
    {
        if (transferred <= 0 || rootAvailable <= 0) return 0m;
        return Math.Min(transferred, rootAvailable);
    }

    internal static bool IsAdjustmentType(string? type) =>
        string.Equals(type, "Adjustment", StringComparison.OrdinalIgnoreCase);

    /// <summary>Historial de salida: solo ajustes negativos. Sin tipo, se acepta el signo.</summary>
    internal static bool CountsAsUnpark(string? type, decimal signedQuantity)
    {
        if (signedQuantity >= 0) return false;
        if (string.IsNullOrWhiteSpace(type)) return true;
        return IsAdjustmentType(type);
    }

    /// <summary>
    /// Saldo en root de una salida: una pata de traslado (la salida) menos ajustes negativos, en orden.
    /// TransferIn positivo no se suma otra vez. Tipo vacío y TransferOut no liquidan.
    /// Un ajuste antiguo no cancela un traslado posterior.
    /// </summary>
    internal static List<(Guid MaterialId, decimal Quantity)> OpenUnparkResiduals(
        IEnumerable<(Guid MaterialId, string? Type, decimal SignedQuantity, DateTimeOffset PostedUtc)> movements)
    {
        var open = new Dictionary<Guid, decimal>();
        foreach (var mv in movements.OrderBy(m => m.PostedUtc))
        {
            if (mv.SignedQuantity == 0) continue;
            var qty = Math.Abs(mv.SignedQuantity);
            open.TryGetValue(mv.MaterialId, out var bal);
            if (IsAdjustmentType(mv.Type))
            {
                if (mv.SignedQuantity < 0)
                    bal = Math.Max(0, bal - qty);
            }
            else if (IsTransferMovement(mv.Type))
            {
                // Solo la pata negativa (TransferOut, o tipo vacío). La entrada duplicaría el Abs.
                if (mv.SignedQuantity < 0)
                    bal += qty;
            }
            else
            {
                bal += qty;
            }

            open[mv.MaterialId] = bal;
        }

        return open
            .Where(kv => kv.Value > 0)
            .Select(kv => (kv.Key, kv.Value))
            .ToList();
    }

    /// <summary>Traslado, TransferOut/In, o tipo vacío (no es un ajuste de liquidación).</summary>
    private static bool IsTransferMovement(string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
            return true;
        return type.Contains("Transfer", StringComparison.OrdinalIgnoreCase);
    }

    internal static (string Bin, string? Color) ParseOccupancyName(string? name)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0)
            return ("", null);

        if (n.StartsWith("Fila ", StringComparison.OrdinalIgnoreCase))
            return ("", null);

        var sep = n.IndexOf(OccupancySeparator, StringComparison.Ordinal);
        if (sep < 0)
            return (n, null);

        var bin = n[..sep].Trim();
        var color = n[(sep + OccupancySeparator.Length)..].Trim();
        return (bin, string.IsNullOrWhiteSpace(color) ? null : color);
    }

    internal static bool NameStartsWithBin(string? name, string bin)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0 || string.IsNullOrWhiteSpace(bin))
            return false;
        if (n.Equals(bin, StringComparison.OrdinalIgnoreCase))
            return true;
        return n.StartsWith(bin + OccupancySeparator, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>BIN leído de un código, un QR JSON o una URL con bin=.</summary>
    public static string? BinFromScan(string? raw)
    {
        var text = (raw ?? "").Trim().Trim('\uFEFF');
        if (text.Length == 0)
            return null;

        if (text.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                foreach (var name in new[] { "b", "bin", "B", "Bin" })
                {
                    if (!doc.RootElement.TryGetProperty(name, out var prop)
                        || prop.ValueKind != JsonValueKind.String)
                        continue;
                    var fromJson = CleanBinToken(prop.GetString());
                    if (fromJson is not null)
                        return fromJson;
                }
            }
            catch (JsonException)
            {
                // Texto que parece JSON pero no lo es: se trata como BIN plano.
            }
        }

        var marker = text.IndexOf("bin=", StringComparison.OrdinalIgnoreCase);
        if (marker >= 0)
        {
            var rest = text[(marker + 4)..];
            var end = rest.IndexOfAny(['&', '#', ' ', '\r', '\n', '\t']);
            var token = end < 0 ? rest : rest[..end];
            string decoded;
            try { decoded = Uri.UnescapeDataString(token); }
            catch (UriFormatException) { decoded = token; }
            var fromQuery = CleanBinToken(decoded);
            if (fromQuery is not null)
                return fromQuery;
        }

        var label = text.IndexOf("BIN:", StringComparison.OrdinalIgnoreCase);
        if (label >= 0)
        {
            var fromLabel = CleanBinToken(text[(label + 4)..]);
            if (fromLabel is not null)
                return fromLabel;
        }

        var first = text.Split([' ', '\r', '\n', '\t', '|'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? text;
        return CleanBinToken(first);
    }

    private static string? CleanBinToken(string? value)
    {
        var t = (value ?? "").Trim().Trim('"', '\'', ';', ',');
        if (t.Length < 4)
            return null;
        if (t.Length > 40)
            t = t[..40];
        return t.ToUpperInvariant();
    }

    internal static (int Row, int Col) ParseSlot(string code)
    {
        var m = Regex.Match(code ?? "", @"^R(\d+)-P(\d+)$", RegexOptions.IgnoreCase);
        if (!m.Success) return (0, 0);
        return (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    internal static LogiLocationRow? FindRoot(IReadOnlyList<LogiLocationRow> locations)
    {
        LogiLocationRow? byCode = null;
        foreach (var location in locations)
        {
            if (string.Equals(location.Kind, "Root", StringComparison.OrdinalIgnoreCase))
                return location;
            if (byCode is null
                && string.Equals(location.Code, "DEFAULT", StringComparison.OrdinalIgnoreCase))
                byCode = location;
        }

        return byCode;
    }

    private static string NormalizeModel(string? model)
    {
        var s = (model ?? "").Trim();
        if (s.Length == 0) return "";
        var sb = new StringBuilder();
        foreach (var ch in s)
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.')
                sb.Append(ch);
            if (sb.Length >= 40) break;
        }
        return sb.ToString();
    }

    private static string MakeWarehouseCode(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.ToUpperInvariant())
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            if (sb.Length >= 12) break;
        }

        if (sb.Length < 2)
            sb.Append(Guid.NewGuid().ToString("N")[..6].ToUpperInvariant());
        return sb.ToString();
    }

    private sealed record ParkEvent(
        Guid MovementId,
        Guid MaterialId,
        Guid WarehouseId,
        DateTime PostedUtc,
        ParkReason Payload,
        bool IsUnpark,
        bool IsTransfer);
}

internal sealed class ParkReason
{
    public string? B { get; set; }
    public string? C { get; set; }
    public int R { get; set; }
    public int P { get; set; }
    public string? U { get; set; }
    public string? Ts { get; set; }
    public double? Lat { get; set; }
    public double? Lon { get; set; }
    public string? N { get; set; }

    private static readonly JsonSerializerOptions WriteOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions ReadOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static string Serialize(
        string bin,
        string? color,
        int row,
        int col,
        string? user,
        DateTime utc,
        double? lat,
        double? lon,
        string? notes)
    {
        string Clip(string? value, int max)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            var t = value.Trim();
            return t.Length <= max ? t : t[..max];
        }

        for (var noteMax = 80; noteMax >= 0; noteMax -= 20)
        {
            var payload = new ParkReason
            {
                B = Clip(bin, 40),
                C = string.IsNullOrWhiteSpace(color) ? null : Clip(color, 30),
                R = row,
                P = col,
                U = string.IsNullOrWhiteSpace(user) ? null : Clip(user, 40),
                Ts = utc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                Lat = lat,
                Lon = lon,
                N = string.IsNullOrWhiteSpace(notes) ? null : Clip(notes, noteMax),
            };
            var body = JsonSerializer.Serialize(payload, WriteOpts);
            var full = ParkingMapper.ParkReasonPrefix + body;
            if (full.Length <= 500)
                return full;
        }

        // Never slice mid-JSON — drop fields instead.
        var bare = ParkingMapper.ParkReasonPrefix + JsonSerializer.Serialize(new ParkReason
        {
            B = Clip(bin, 12),
            R = row,
            P = col,
        }, WriteOpts);
        return bare.Length <= 500 ? bare : ParkingMapper.ParkReasonPrefix + "{\"R\":" + row + ",\"P\":" + col + "}";
    }

    public static string SerializeUnpark(
        string bin,
        string? color,
        int row,
        int col,
        string? user,
        DateTime utc)
    {
        string Clip(string? value, int max)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            var t = value.Trim();
            return t.Length <= max ? t : t[..max];
        }

        for (var userMax = 40; userMax >= 0; userMax -= 20)
        {
            var body = JsonSerializer.Serialize(new ParkReason
            {
                B = string.IsNullOrWhiteSpace(bin) ? null : Clip(bin, 40),
                C = string.IsNullOrWhiteSpace(color) ? null : Clip(color, 30),
                R = row,
                P = col,
                U = string.IsNullOrWhiteSpace(user) ? null : Clip(user, userMax),
                Ts = utc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                N = "unpark",
            }, WriteOpts);
            var full = ParkingMapper.UnparkReasonPrefix + body;
            if (full.Length <= 500)
                return full;
        }

        var bare = ParkingMapper.UnparkReasonPrefix + JsonSerializer.Serialize(new ParkReason
        {
            B = Clip(bin, 12),
            R = row,
            P = col,
            N = "unpark",
        }, WriteOpts);
        return bare.Length <= 500
            ? bare
            : ParkingMapper.UnparkReasonPrefix + "{\"R\":" + row + ",\"P\":" + col + ",\"N\":\"unpark\"}";
    }

    public static ParkReason Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new ParkReason();
        try
        {
            return JsonSerializer.Deserialize<ParkReason>(json, ReadOpts) ?? new ParkReason();
        }
        catch
        {
            return new ParkReason();
        }
    }
}

/// <summary>Keys Idempotency-Key únicas por POST dentro de una acción de negocio.</summary>
public sealed class OpIdempotencyKeys
{
    private readonly string _op = Guid.NewGuid().ToString("N");
    private int _seq;

    public string Next() => $"{_op}-{Interlocked.Increment(ref _seq):000}";
}

/// <summary>Caché local opcional del historial de aparcamientos.</summary>
public sealed class LocalParkHistory
{
    private readonly string _path;
    private readonly object _gate = new();

    public LocalParkHistory(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GestionAlmacenVehiculos",
            "park-history.json");
    }

    public void Append(VehicleUpdateDto dto)
    {
        lock (_gate)
        {
            var list = LoadUnlocked();
            list.Insert(0, dto);
            if (list.Count > 2000) list = list.Take(2000).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = false }));
        }
    }

    public List<VehicleUpdateDto> List(string? binFilter, int take)
    {
        lock (_gate)
        {
            IEnumerable<VehicleUpdateDto> q = LoadUnlocked();
            if (!string.IsNullOrWhiteSpace(binFilter))
            {
                var f = binFilter.Trim();
                q = q.Where(v =>
                    v.Bin.Contains(f, StringComparison.OrdinalIgnoreCase)
                    || v.Model.Contains(f, StringComparison.OrdinalIgnoreCase));
            }

            return q.Take(take).ToList();
        }
    }

    private List<VehicleUpdateDto> LoadUnlocked()
    {
        try
        {
            if (!File.Exists(_path)) return [];
            return JsonSerializer.Deserialize<List<VehicleUpdateDto>>(File.ReadAllText(_path)) ?? [];
        }
        catch
        {
            return [];
        }
    }
}
