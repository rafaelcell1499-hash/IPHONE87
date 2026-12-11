# Arquitectura

* **.NET 8 + WPF**, patrón MVVM con CommunityToolkit.Mvvm.
* **USB**: `MediaDevices` (envoltorio de Windows Portable Devices). Llamadas COM serializadas con un semáforo.
* **Índice**: `Microsoft.Data.Sqlite` lee `Manifest.db` -> localiza `Photos.sqlite` en `CameraRollDomain` y consulta
  `ZASSET`/`ZGENERICASSET`, `ZGENERICALBUM` y la tabla de unión `Z_nnASSETS` (detectada dinámicamente por versión de iOS).
* **iCloud**: escaneo de la carpeta "iCloud Photos"; los archivos marcador (Offline/RecallOnDataAccess) se hidratan al copiarlos.
* **Galería**: `VirtualizingWrapPanel`; las miniaturas se cargan de forma perezosa al aparecer cada mosaico (2 en paralelo) y se cachean.
* **CI/CD**: GitHub Actions en `windows-latest`: `dotnet publish` (win-x64, autocontenido, un archivo) + ZIP portable + instalador Inno Setup + Release en tags `v*`.
