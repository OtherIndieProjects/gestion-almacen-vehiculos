# Gestión almacén de vehículos

Cliente de escritorio y Android para gestionar el aparcamiento de vehículos en campa o almacén.

Trabaja contra [Logi Compass](https://github.com/OtherIndieProjects/logi-compass): el servidor, las cuentas y el stock viven ahí. Esta aplicación es la interfaz del departamento de vehículos (mapa de plazas, aparcar, corregir y sacar).

## Requisitos

- Servidor **Logi Compass** en marcha (API en `http://127.0.0.1:5088` por defecto).
- Usuario con permisos de stock / almacén (`Stock.Read`; para aparcar: `Stock.Adjust` + `Stock.Transfer` + `Location.Manage`).
- Solo se usan almacenes **Campa** (no naves de producto).

## Descargas

| | Archivo |
| --- | --- |
| Windows (oficina) | [`dist/pc/GestionAlmacenVehiculos.PC.exe`](dist/pc/GestionAlmacenVehiculos.PC.exe) |
| Android (campo) | [`dist/android/com.gestionalmacenvehiculos-Signed.apk`](dist/android/com.gestionalmacenvehiculos-Signed.apk) |

## Uso

1. Arranca el servidor de Logi Compass.
2. Abre el `.exe` o instala la APK.
3. Inicia sesión con tu usuario de Logi.

En el PC: **Ubicaciones** (mapa de plazas, Excel Layout/Ocupación/Plano), aparcar/corregir/liberar, historial, **Etiquetas** (BIN Code128/QR o pasaporte de modelo), **Chat** y **Empresa** (nombre/logo; solo Admin o Gerente). El Excel importa solo diseño de zonas (nunca stock). **Inventario** abre el mismo panel de la campa con código y cantidad, o «Sin stock.» si no hay existencias.

El catálogo (`catalog.json`) es **local por dispositivo y por app** (no mezclar con el de Productos). Admin/Gerente en PC marca campas/modelos y **Exportar…**; en Android, **Catálogo** → importar ese JSON. Sin importar, el operario móvil ve cero campas.

App hermana: [GestionAlmacenProductos](https://github.com/OtherIndieProjects/gestion-almacen-productos). Otras apps (p. ej. Ventas): ver en Logi Compass `docs/es/crear-app-logi-compass.md`.

Guía detallada: [docs/es/Guia-Gestion-Almacen-Vehiculos.md](docs/es/Guia-Gestion-Almacen-Vehiculos.md) · [PDF](docs/Guia-Gestion-Almacen-Vehiculos.pdf).

## Personalizar nombre y logo

Por defecto la interfaz muestra **Vehicle**. Para otra empresa, deja junto al `.exe` una carpeta `branding/`:

```
branding/
  branding.json
  logo.png
```

Ejemplo de `branding.json`:

```json
{
  "productName": "MiEmpresa",
  "brandDisplay": "MI EMPRESA",
  "appTitle": "MiEmpresa · Almacén",
  "tagline": "PC · Logi Compass",
  "accent": "#1C69D4",
  "accentDeep": "#0653B6",
  "logoFileName": "logo.png"
}
```

Si no hay carpeta junto al ejecutable, se usa lo guardado en `%LocalAppData%\GestionAlmacenVehiculos\branding\` (editor de la propia app).

## Compilar y tests

```powershell
.\build-pc.ps1
dotnet test GestionAlmacenVehiculos.sln -c Release
dotnet publish src\GestionAlmacenVehiculos.Mobile\GestionAlmacenVehiculos.Mobile.csproj `
  -c Release -f net9.0-android -p:AndroidPackageFormat=apk -o dist\android
```

Solución: `GestionAlmacenVehiculos.sln` (.NET 8 PC / .NET 9 Android).
