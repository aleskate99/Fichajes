# Fichappjes

Aplicación de fichajes de Reco Duero. El frontend es Angular y la API es ASP.NET Core 10. Los usuarios y fichajes se guardan en una base de datos; Identity almacena contraseñas con hash y JWT protege la API por roles.

## Coste y servicios

El código y las dependencias usados son gratuitos. Para desarrollo local se usa SQLite. Para compartir la aplicación por internet, la configuración de despliegue usa un servicio Docker gratuito de Render para servir la web y la API desde el mismo dominio, y PostgreSQL Free de Supabase para guardar los datos.

Los niveles gratuitos tienen límites: Render duerme el servicio después de 15 minutos sin tráfico y su disco es temporal; Supabase Free incluye 500 MB, puede pausar proyectos con poca actividad durante una semana y no incluye copias de seguridad automáticas. Están pensados para pruebas y no garantizan disponibilidad permanente. Si Render duerme, la primera visita puede tardar aproximadamente un minuto. Consulta las condiciones vigentes de [Render Free](https://render.com/docs/free) y [Supabase Free](https://supabase.com/pricing).

## Requisitos para publicar

- Cuenta gratuita de GitHub con acceso a este repositorio.
- Proyecto PostgreSQL gratuito en Supabase.
- Cuenta gratuita de Render.

El archivo `Dockerfile` compila Angular y ASP.NET Core en un contenedor. `render.yaml` configura un servicio web gratuito y solicita los secretos en el asistente de Render; no guardes contraseñas en Git. La aplicación inicializa el esquema y crea los roles al conectar por primera vez con una base de datos Supabase vacía.

## Publicar y compartir

1. En Supabase, crea un proyecto nuevo y abre **Connect**. Elige la conexión **Session pooler** (puerto `5432`), adecuada para un backend persistente en una red IPv4 como Render. Copia los valores de host y usuario desde el panel; no publiques la contraseña de la base de datos.
2. En Render, crea un **Blueprint** y conecta el repositorio `aleskate99/Fichajes`, rama `master`. Render detectará `render.yaml` y creará el servicio web gratuito.
3. En el asistente de Render introduce la cadena PostgreSQL de Supabase en `ConnectionStrings__DefaultConnection`, además del correo administrador inicial y una contraseña nueva y segura. Render genera `AUTH_SIGNING_KEY` automáticamente.
4. Cuando termine la publicación, Render mostrará una URL HTTPS pública. Comparte esa URL con las personas que vayan a probar la aplicación. En `/admin`, crea para cada una una cuenta con rol de trabajador y comparte sus credenciales por un canal privado.

Ejemplo de formato para la conexión Npgsql (sustituye los valores por los que muestra Supabase):

```text
Host=<host-del-session-pooler>;Port=5432;Database=postgres;Username=<usuario-del-pooler>;Password=<contraseña-de-supabase>;SSL Mode=Require;Trust Server Certificate=true
```

La base publicada empieza vacía; los registros del SQLite local no se copian. Así se evita exponer los datos locales al crear una demo pública. Para usar la demo con empleados reales, crea las obras y cuentas desde el panel publicado.

## Desarrollo local

En la raíz del repositorio, inicia la API:

```powershell
dotnet run --project backend
```

La primera ejecución crea `backend/data/fichappjes.db` y los roles. Para crear el primer administrador en una base local vacía, define las variables antes de arrancar la API:

```powershell
$env:INITIAL_ADMIN_EMAIL = "admin@tuempresa.es"
$env:INITIAL_ADMIN_PASSWORD = "UnaClaveSegura!2026"
$env:INITIAL_ADMIN_NAME = "Administrador"
dotnet run --project backend
```

Usa una contraseña privada y no la subas al repositorio. La cuenta inicial solo se crea si el correo todavía no existe. Sin estas variables, el API arranca, pero no habrá cuenta administradora.

En otra terminal, para servir el frontend con recarga durante el desarrollo:

```powershell
cd frontend
npm.cmd install
npm.cmd start
```

Abre `http://localhost:4200`. También puedes usar el build ya compilado desde `http://localhost:5254` mientras la API esté iniciada. Entra en `/admin` para dar de alta obras y trabajadores. El trabajador inicia sesión y ficha desde la página principal; la obra se elige de una lista de obras activas.

## Roles y API

- `Admin`: gestiona obras y trabajadores en `/admin` y consulta todos los fichajes.
- `Trabajador`: puede consultar sus propios fichajes y solo puede fichar con su propia cuenta.
- `GET /api/worksites`: lista de obras activas para usuarios autenticados.
- `/api/admin/worksites` y `/api/admin/workers`: gestión exclusiva del administrador.
- `/api/attendance`: los trabajadores reciben únicamente sus registros; el administrador recibe todos.
- `POST /api/attendance/clock-in`, `clock-out`, `break-start` y `break-end`: operaciones de fichaje asociadas a la identidad del token.
- `GET /api/health`: estado de la API.

El token de acceso dura ocho horas. Antes de iniciar sesión se puede solicitar un enlace de restablecimiento de un solo uso, válido durante una hora. En producción, configura `SMTP__Host=smtp.gmail.com`, `SMTP__Port=587`, `SMTP__Username` con la cuenta de Gmail, `SMTP__Password` con una contraseña de aplicación de Google y `APP_PUBLIC_URL` con la URL pública de la aplicación. `SMTP__FromAddress` es opcional; si se omite, se usa la cuenta SMTP. No guardes estas credenciales en Git.

Para probar la recuperación localmente, configura esas mismas variables SMTP en el entorno de la terminal donde arrancas la API y establece `APP_PUBLIC_URL` como `http://127.0.0.1:4200`. Sin la configuración SMTP, la pantalla informa que el envío de correo no está disponible; no muestra ni devuelve tokens de recuperación en la respuesta.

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
