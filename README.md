# Fichajes

Aplicación web para el registro de entrada y salida de empleados. Proyecto de aprendizaje para portfolio.

## Stack previsto

- Frontend: Angular, componentes standalone y TypeScript estricto.
- Backend: ASP.NET Core Web API con minimal APIs.
- Datos del MVP: almacenamiento en memoria.

## Estructura

```text
frontend/   Aplicación Angular
backend/    API ASP.NET Core y tests xUnit
```

## Requisitos de desarrollo

- Node.js LTS y npm.
- .NET SDK LTS.
- Angular CLI (`npm install -g @angular/cli`).

## Comandos previstos

Desde `frontend/`:

```powershell
npm install
npm start
npm run build
npm test -- --watch=false
```

Desde `backend/`:

```powershell
dotnet restore
dotnet build
dotnet test
```

Los comandos se ajustarán a los scripts generados para cada proyecto.

## Configuración

La URL base de la API se configura en los entornos de Angular. El backend lee el puerto y los orígenes CORS desde variables de entorno. No guardar secretos en el repositorio.
