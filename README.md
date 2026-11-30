# Fichappjes

Aplicación de fichajes de Reco Duero. El frontend es Angular y la API es ASP.NET Core 10. Los usuarios y fichajes se guardan en una base de datos; Identity almacena contraseñas con hash y JWT protege la API por roles.

## Coste y servicios

El código y las dependencias usados son gratuitos. Para desarrollo local se usa SQLite, sin crear cuentas ni contratar servicios. Para publicar se puede usar Supabase Free con PostgreSQL y Cloudflare Pages para Angular. No se necesita un servicio de correo para la primera versión: el administrador crea las cuentas de los trabajadores.

Supabase Free tiene límites y puede pausar proyectos con poca actividad; no ofrece copias de seguridad automáticas en ese nivel. El modo gratuito no garantiza disponibilidad permanente. Consulta las condiciones vigentes antes de almacenar datos de producción.

## Requisitos

- Node.js compatible con Angular.
- .NET SDK 10.

## Arranque local

En la raíz del repositorio, inicia la API:

```powershell
dotnet run --project backend
```

La primera ejecución crea `backend/data/fichappjes.db` y los roles. Para crear el primer administrador, define las variables antes de arrancar la API:

```powershell
$env:INITIAL_ADMIN_EMAIL = "admin@tuempresa.es"
$env:INITIAL_ADMIN_PASSWORD = "UnaClaveSegura!2026"
$env:INITIAL_ADMIN_NAME = "Administrador"
dotnet run --project backend
```

Usa una contraseña privada y no la subas al repositorio. La cuenta inicial solo se crea si el correo todavía no existe. Sin estas variables, el API arranca, pero no habrá cuenta administradora.

En otra terminal:

```powershell
cd frontend
npm.cmd install
npm.cmd start
```

Abre `http://localhost:4200`. Inicia sesión con la cuenta administradora y entra en `/admin` para dar de alta obras y trabajadores. El administrador entrega a cada trabajador el correo y la contraseña inicial por un canal privado. El trabajador inicia sesión y ficha desde la página principal; la obra se elige de una lista de obras activas.

## Configuración de Supabase Free

Crea un proyecto en Supabase y copia su cadena de conexión PostgreSQL desde el panel. No guardes credenciales en el código ni en Git. En el entorno donde se ejecute la API define:

- `DATABASE_PROVIDER=postgres`
- `ConnectionStrings__DefaultConnection`: cadena PostgreSQL del proyecto Supabase.
- `AUTH_SIGNING_KEY`: secreto aleatorio de al menos 32 bytes, exclusivo para JWT.
- `INITIAL_ADMIN_EMAIL` y `INITIAL_ADMIN_PASSWORD`: cuenta administradora inicial.
- `INITIAL_ADMIN_NAME`: nombre mostrado (opcional).
- `CORS_ORIGINS`: origen del frontend publicado; por ejemplo, el dominio de Cloudflare Pages.

En PowerShell, la cadena de conexión se configura con `$env:ConnectionStrings__DefaultConnection = "..."`. En Cloudflare Pages se configura el origen público del frontend en `CORS_ORIGINS` en Render. Configura las variables en el panel del servicio de backend, nunca en Angular. El esquema y los roles se crean al iniciar la API. Cambiar de SQLite a Supabase no copia automáticamente los registros locales: habría que exportarlos e importarlos aparte.

En despliegue, usa HTTPS y variables del entorno de producción. No publiques los valores de la cadena PostgreSQL ni de `AUTH_SIGNING_KEY`.

## Roles y API

- `Admin`: gestiona obras y trabajadores en `/admin` y consulta todos los fichajes.
- `Trabajador`: puede consultar sus propios fichajes y solo puede fichar con su propia cuenta.
- `GET /api/worksites`: lista de obras activas para usuarios autenticados.
- `/api/admin/worksites` y `/api/admin/workers`: gestión exclusiva del administrador.
- `/api/attendance`: los trabajadores reciben únicamente sus registros; el administrador recibe todos.
- `POST /api/attendance/clock-in`, `clock-out`, `break-start` y `break-end`: operaciones de fichaje asociadas a la identidad del token.
- `GET /api/health`: estado de la API.

El token de acceso dura ocho horas. No hay recuperación de contraseña por correo todavía; el administrador puede crear otra cuenta para el trabajador si pierde el acceso.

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
dotnet test backend
```
