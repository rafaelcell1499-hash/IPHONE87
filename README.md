# iPhone Photo Transfer

Programa para **Windows 11** que descarga o copia en el PC las fotos y videos de tu iPhone
mediante **conexión USB**, con galería en miniaturas, álbumes, ocultas, eliminadas recientemente,
espacio disponible del iPhone y del PC, y soporte para fotos que están en iCloud.

![Wireframes](docs/wireframes.png)

## Qué hace

| Función | Cómo funciona |
|---|---|
| Detección por USB | Detecta el iPhone con la API de Windows Portable Devices (la misma que usa el Explorador) y avisa si está bloqueado o no confía en el PC |
| Galería completa | Todas las fotos y videos del carrete (DCIM) en miniaturas virtualizadas (soporta miles de elementos), con filtros, búsqueda, orden y tamaño de miniatura |
| Álbumes, Ocultas, Eliminadas | Se leen de la base de datos de Fotos del iPhone a partir de una copia de seguridad **sin cifrar** (ver "Índice de fotos") |
| Fotos solo en iCloud | Se marcan con icono de nube; se descargan a través de la carpeta de **iCloud para Windows** (descarga bajo demanda) |
| Espacio disponible | Panel lateral y pantalla "Storage": capacidad/libre del iPhone, fotos, videos, otros, y disco de Windows |
| Transferencia | Descargar, Copiar a..., Exportar JPG, "Importar solo nuevas" (recuerda lo ya importado), pausa/cancelar, velocidad MB/s, verificación de espacio en disco |
| HEIC a JPG | Conversión con WIC (requiere "HEIF Image Extensions" de Microsoft Store) conservando fecha y metadatos |
| Borrar del iPhone | Opcional tras copiar, siempre con confirmación |
| Vista previa | Doble clic: fecha, ubicación (GPS), dimensiones, tamaño, formato, si es de iCloud |
| Importación automática | Opcional al conectar el iPhone |

Pantallas (ver `docs/wireframes.png`): conexión, biblioteca, detalle de álbum, vista previa, progreso,
ajustes, estados vacíos/error, almacenamiento y notificaciones. La interfaz está en inglés, igual que los wireframes.

## Requisitos

* Windows 11 (10 build 19041+ también funciona)
* **Apple Devices** (Microsoft Store) o iTunes: instala el controlador USB de Apple
* Opcional: *HEIF Image Extensions* (vista previa/conversión HEIC) e *iCloud para Windows* (fotos solo en iCloud)

## Compilar con GitHub Actions

1. Crea un repositorio en GitHub y sube el contenido de esta carpeta (`git init`, `git add .`, `git commit`, `git push`).
2. El workflow `.github/workflows/build.yml` se ejecuta solo en cada push (o manualmente en **Actions > Build Windows > Run workflow**).
3. Descarga el resultado en **Actions > (ejecución) > Artifacts**:
   * `iPhonePhotoTransfer-X.Y.Z-Setup.exe` instalador (Inno Setup)
   * `iPhonePhotoTransfer-X.Y.Z-win-x64-portable.zip` versión portable (un solo .exe autocontenido, no requiere instalar .NET)
4. Para publicar un Release: `git tag v1.0.0 && git push origin v1.0.0`; el workflow adjunta los archivos al Release.

Compilar en local (Windows con .NET 8 SDK):

```powershell
dotnet run --project src/iPhonePhotoTransfer
```

## Índice de fotos (álbumes, ocultas, eliminadas)

Por USB, iOS solo expone la carpeta DCIM; no existen álbumes, ocultas ni papelera en ese canal.
La app los obtiene así:

1. En *Apple Devices* o iTunes: **Back Up Now** con el cifrado **desactivado**.
2. En la app: **Settings > Advanced**, elige la copia y pulsa **Load index**.
3. La app solo **lee** `Photos.sqlite` de la copia (no modifica nada) y cruza los datos con los archivos del iPhone.

## Estructura

```
src/iPhonePhotoTransfer/
  Models/       MediaItem
  Services/     IPhoneService (WPD/USB), BackupLibraryReader (Photos.sqlite), ICloudFolderService,
                TransferService, ThumbnailService, ImageTools, AppSettings
  ViewModels/   MainViewModel (MVVM, CommunityToolkit.Mvvm)
  Views/        MainWindow, PreviewWindow
installer/      setup.iss (Inno Setup)
docs/           wireframes.png, FUNCIONES.md, ARQUITECTURA.md
```

Datos de la app: `%LOCALAPPDATA%\iPhonePhotoTransfer` (ajustes, historial, caché de miniaturas, logs).

## Aviso

iPhone, iCloud y Face ID son marcas de Apple Inc. Proyecto independiente, sin relación con Apple. Licencia MIT.
