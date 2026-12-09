namespace GestionAlmacenVehiculos.PC.Localization;

/// <summary>Textos de ayuda (i) para novatos. Vocabulario Campa / BIN (sin EAN).</summary>
internal static class HelpTexts
{
    public static class Keys
    {
        public const string Connection = "page.connection";
        public const string Warehouses = "page.warehouses";
        public const string Current = "page.current";
        public const string Map = "page.map";
        public const string History = "page.history";
        public const string Registros = "page.registros";
        public const string Users = "page.users";
        public const string Brand = "page.brand";
        public const string Labels = "page.labels";

        public const string ServerUrl = "field.serverUrl";
        public const string WarehouseCreate = "field.warehouseCreate";
        public const string Bin = "field.bin";
        public const string Color = "field.color";
        public const string Model = "field.model";
        public const string Slot = "field.slot";
        public const string Notes = "field.notes";
        public const string Park = "field.park";
        public const string LabelBin = "field.labelBin";
        public const string LabelFormat = "field.labelFormat";
        public const string LabelMedia = "field.labelMedia";
        public const string LabelMode = "field.labelMode";
    }

    private static readonly Dictionary<string, (string Title, string Body)> Es = new(StringComparer.Ordinal)
    {
        [Keys.Connection] = (
            "Conexión a Logi Compass",
            "Esta app no guarda el stock sola: se conecta al servidor Logi Compass (API). " +
            "Indique la URL (p. ej. http://127.0.0.1:5088), usuario y contraseña de Logi. " +
            "Sin sesión no podrá aparcar ni liberar. " +
            "Error típico: URL mal escrita o servidor apagado."),

        [Keys.Warehouses] = (
            "Campas de vehículos",
            "Aquí solo aparecen sitios con tipo Campa (no naves Almacén de productos). " +
            "Al crear, se generan filas y puestos (ubicaciones) en Logi. " +
            "Error típico: buscar aquí un almacén de productos."),

        [Keys.Current] = (
            "Estado y aparcar",
            "Ve qué hay en cada plaza y aparca o libera vehículos por modelo + BIN. " +
            "Error típico: aparcar sin BIN de al menos 4 caracteres o sin plaza libre."),

        [Keys.Map] = (
            "Mapa de la campa",
            "Vista en rejilla de filas y puestos: libres u ocupados. " +
            "Puede colorear zonas locales (Excel de layout). Pintar el mapa no mueve stock."),

        [Keys.History] = (
            "Historial",
            "Movimientos de aparcar/liberar hechos desde esta app. " +
            "Error típico: esperar aquí compras o ventas de Logi."),

        [Keys.Registros] = (
            "Registros y auditoría",
            "Combina aparcamientos y, con Audit.Verify, eventos de Logi. Puede exportar CSV/JSON."),

        [Keys.Users] = (
            "Usuarios",
            "Lista de usuarios de Logi (solo lectura). Alta y permisos se gestionan en Logi Compass."),

        [Keys.Brand] = (
            "Marca / empresa",
            "Nombre, colores y logo de su empresa en esta consola (white-label). " +
            "No cambia Logi ni el stock. Solo Admin/Gerente."),

        [Keys.Labels] = (
            "Etiquetas de vehículo",
            "Modo BIN (Code128/QR) o pasaporte del modelo (PNG desde Logi). Sin EAN/ITF-14."),

        [Keys.ServerUrl] = (
            "URL del servidor",
            "Dirección HTTP del Host de Logi Compass (API interna). " +
            "En el mismo PC suele ser http://127.0.0.1:5088."),

        [Keys.WarehouseCreate] = (
            "Crear campa (filas × columnas)",
            "Nombre + filas y puestos. Se crea en Logi con tipo Campa y ubicaciones Row/Position."),

        [Keys.Bin] = (
            "BIN",
            "Identificador del vehículo (mín. 4 caracteres). Va a la etiqueta y a la traza en Logi."),

        [Keys.Color] = (
            "Color (opcional)",
            "Color visible del vehículo; se muestra en el mapa y el historial."),

        [Keys.Model] = (
            "Modelo",
            "Nombre del modelo. Si es nuevo, se da de alta como material en Logi al aparcar."),

        [Keys.Slot] = (
            "Fila y puesto",
            "Plaza física en la rejilla de la campa. Debe existir dentro de filas/columnas."),

        [Keys.Notes] = (
            "Notas",
            "Texto libre; queda en la traza del movimiento."),

        [Keys.Park] = (
            "Aparcar / Corregir",
            "Deja o corrige el vehículo en la plaza. Crea movimientos en Logi con prefijo vehículos:."),

        [Keys.LabelBin] = (
            "Código BIN en etiqueta",
            "BIN a imprimir en Code128 o QR."),

        [Keys.LabelFormat] = (
            "Simbología",
            "Auto elige Code128 o QR según longitud del BIN."),

        [Keys.LabelMedia] = (
            "Tamaño del medio",
            "Pegatina, térmica o personalizado en mm."),

        [Keys.LabelMode] = (
            "Modo de etiqueta",
            "BIN suelto o pasaporte del modelo (material Logi)."),
    };

    public static (string Title, string Body) Get(string key) =>
        Es.TryGetValue(key, out var t)
            ? t
            : ("Ayuda", "No hay texto de ayuda para esta clave.");
}
