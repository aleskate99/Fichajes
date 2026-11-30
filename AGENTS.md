# AGENTS.md

## Proyecto

Monorepo de una aplicación de fichajes para empresas, con `frontend/` (Angular) y `backend/` (ASP.NET Core Web API).

## Stack y convenciones

- Angular estable, standalone components y TypeScript estricto.
- ASP.NET Core en la versión LTS vigente, minimal APIs.
- Tests de frontend para componentes y servicios; tests xUnit para la lógica del backend.
- MVP con almacenamiento en memoria, sin autenticación ni base de datos.
- Mantener dependencias al mínimo y no introducir cambios de arquitectura/stack sin permiso explícito.

## Comandos

Frontend (desde `frontend/`): `npm install`, `npm start`, `npm run build`, `npm test -- --watch=false`.
Backend (desde `backend/`): `dotnet restore`, `dotnet build`, `dotnet test`.

## Reglas de trabajo

- Trabajar en pasos pequeños y verificar con build y tests lo que se haya tocado antes de cerrar cada paso.
- No dar trabajo por terminado sin verificación; informar claramente de resultados y limitaciones.
- No incluir secretos, claves ni URLs privadas en el código; usar variables de entorno.
- Usar mensajes Conventional Commits y mantener commits pequeños.
- Pedir permiso antes de cambiar arquitectura/stack, añadir dependencias importantes, borrar/sobrescribir archivos o tocar fuera del proyecto, usar privilegios de administrador, cambiar configuración global, usar servicios externos con posible coste, hacer push, fusionar a `main` o desplegar.
- No instalar herramientas sin informar al usuario de qué se instala y para qué.
- El hosting previsto es Cloudflare Pages para el frontend y Render (Docker) para el backend, ambos sin coste en el MVP.
