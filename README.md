# Fichappjes

Aplicación web para registrar entradas y salidas de empleados. El MVP usa Angular y una API ASP.NET Core con datos en memoria.

## Requisitos

- Node.js compatible con Angular (la instalación actual, Node 26, funciona con Angular 22).
- .NET SDK 10.

## Arranque local

Abre dos terminales en la raíz del repositorio.

Terminal 1 — API:

```powershell
dotnet run --project backend
```

La API escucha en `http://localhost:5254`.

Terminal 2 — frontend:

```powershell
cd frontend
npm.cmd start
```

Abre `http://localhost:4200`. El servidor Angular reenvía `/api` a la API local. En PowerShell se usa `npm.cmd` para evitar el bloqueo local de scripts `npm.ps1`.

Escribe el nombre del empleado y, opcionalmente, el nombre de la obra o centro de trabajo. Registra la entrada y usa los controles para iniciar o terminar una pausa. El contador muestra el tiempo efectivo trabajado y el resumen acumula el tiempo de trabajo y descanso del día. La salida cierra automáticamente una pausa que siga abierta. El historial se carga desde la API.

El botón **Descargar CSV** exporta todo el historial cargado del empleado con obra, entradas, salidas, descansos y tiempo efectivo, listo para abrir en una hoja de cálculo.

Los registros se conservan en memoria y se pierden al reiniciar el backend; aún no hay autenticación ni base de datos.

## API de asistencia

- `GET /api/attendance?employeeName=...`: historial del empleado.
- `POST /api/attendance/clock-in`: iniciar jornada; acepta `employeeName` y `siteName` opcional.
- `POST /api/attendance/break-start`: iniciar pausa.
- `POST /api/attendance/break-end`: reanudar jornada.
- `POST /api/attendance/clock-out`: terminar jornada.

## Comprobaciones

Frontend, desde `frontend/`:

```powershell
npm.cmd run build
npm.cmd test -- --watch=false
```

Backend, desde la raíz:

```powershell
dotnet restore backend
dotnet build backend
```

La variable `CORS_ORIGINS` permite configurar los orígenes permitidos en despliegues, separados por comas. En desarrollo local se permite `http://localhost:4200`.
