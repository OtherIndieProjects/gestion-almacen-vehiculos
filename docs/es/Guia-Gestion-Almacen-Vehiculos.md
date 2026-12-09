# Guía · Gestión almacén de vehículos

**Fecha:** 2026-12-08 (Europe/Madrid) · Release **1.1.0**  
**PDF:** `docs/Guia-Gestion-Almacen-Vehiculos.pdf`

Cliente PC y Android para aparcamiento en **campa** contra [Logi Compass](https://github.com/OtherIndieProjects/logi-compass).

App hermana de productos: [GestionAlmacenProductos](https://github.com/OtherIndieProjects/gestion-almacen-productos). Para crear otra app (p. ej. Ventas), ver en Logi Compass `docs/es/crear-app-logi-compass.md`.

## Qué hace

- Lista solo almacenes con `SiteKind=Campa` (sin mezclar naves de producto).
- Aparca / corrige / libera por modelo + BIN + fila/puesto.
- Mapa de plazas, historial, registros y usuarios (según permisos).
- Etiquetas de vehículo: BIN en Code128/QR o pasaporte del modelo (material Logi). Sin EAN/ITF-14.
- Marca de empresa (nombre/logo): solo **Admin** o **Gerente**.
- Chat interno vía Logi (canales global / departamento / DM).

## Permisos Logi útiles

| Permiso | Uso en esta app |
| --- | --- |
| `Stock.Read` | Ver stock, actualizar listas, etiquetas |
| `Stock.Adjust` / `Stock.Transfer` | Aparcar y liberar |
| `Warehouse.Manage` / `Location.Manage` | Crear campa y rejilla |
| `Material.Manage` | Alta de modelos al aparcar uno nuevo |
| `Audit.Verify` | Exportar auditoría completa |
| `User.Read` | Listar usuarios |
| `Chat.Read` / `Chat.Post` | Ver chat / enviar mensajes y DM |
| Rol Admin / Gerente | Menú Empresa (PC) y marca (móvil); catálogo de app |

## Catálogo PC → móvil

El catálogo (`catalog.json`) es **local por dispositivo y por app**. Los operarios solo ven campas/modelos incluidos.

**No comparta** el JSON exportado de GestionAlmacenProductos con esta app (ni al revés): son maestros y `siteKind` distintos (Campa vs Almacén).

1. En PC (Admin/Gerente): **Catálogo** → marcar campas/materiales → **Guardar**.
2. **Exportar…** → guarda `catalog.json` y lo copia al portapapeles.
3. En Android: **Catálogo** → pegar JSON o abrir el archivo → **Importar**.
4. Sin importar, un operario en el móvil verá **cero campas**.

## BIN entre campas

Si el mismo BIN está en otra campa, al aparcarlo en el destino sale de la campa anterior. Si el aparcamiento falla, el vehículo vuelve a su plaza de origen. No queda duplicado.

## Liberar

El operario solo libera un modelo que esté en su catálogo y activo. Con un código escrito se libera ese vehículo. Sin código, y tras confirmar, se vacía la plaza. Una plaza con nombre y sin salida registrada no se da por libre.

## Confirmación e idempotencia

Las mutaciones (aparcar, liberar, crear campa, importar catálogo, reset de marca, logout) piden **confirmación Sí/No**, bloquean el botón mientras corre la petición y muestran un estado OK al terminar. Cada aparcamiento/liberación usa keys `Idempotency-Key` de operación hacia Logi (anti doble post en retry 401).

## Chat entre apps

El **Chat** usa la API/hub de Logi (`/api/v1/internal/chat/*`, `/hubs/chat`). Vehículos y Productos (y otras apps) hablan entre sí vía el servidor; no hay P2P. Permisos: `Chat.Read` (ver) y `Chat.Post` (enviar/DM). Detalle de contrato: Logi Compass `docs/es/api-guia.md` §4.9.

Tras el login, la app se suscribe a **todos** los canales visibles del hub para toasts/badges; cambiar o cerrar la ventana de chat solo cambia el historial REST del canal activo (no corta las notificaciones en vivo). El hub vive en el puerto interno (`5088`), no en el portal.

## Etiquetas (PC)

Menú **Etiquetas**:

1. Modo **BIN**: genera Code128 o QR del BIN (auto elige por longitud).
2. Modo **Pasaporte modelo**: usa `GET /materials/{id}/label.png` si el modelo existe en Logi.
3. **Buscar en campa** rellena título/modelo desde el vehículo aparcado.

Tamaños típicos: 50×30, 58×40, 70×40, 100×70, 100×150 mm o personalizado.

## Arranque

1. Servidor Logi en `http://127.0.0.1:5088` (o IP de red).
2. Abrir `dist/pc/GestionAlmacenVehiculos.PC.exe` o la APK en `dist/android/`.
3. Iniciar sesión con usuario Logi.

## Compilar y tests

```powershell
.\build-pc.ps1
dotnet test GestionAlmacenVehiculos.sln -c Release
```
