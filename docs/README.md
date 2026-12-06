# Documentación de NEXUS

La aplicación principal documentada aquí es `NEXUS_WindowsForms`, C# con Windows Forms y .NET 10, abierta desde `NEXUS.slnx`.

## Guías actuales

- [README principal](../README.md): requisitos, SQL Server, configuración de conexión, compilación y ejecución.
- [Arquitectura actual](arquitectura-actual.md): formularios, navegación, exploración y persistencia implementada.
- [Análisis técnico](analisis-tecnico.md): paquetes, requisitos, capacidades y límites actuales.
- [Diseño del juego](diseno-del-juego.md): controles, mapa, narrativa y sistemas jugables.
- [Modelo de datos](modelo-de-datos-propuesto.md): esquema SQL, partidas guardadas y resultados.

La solución activa también contiene `tests/NEXUS_WindowsForms.Tests`. Las pruebas unitarias se ejecutan con `dotnet test` sobre ese proyecto. Las pruebas SQL de integración son optativas y requieren habilitar explícitamente `NEXUS_RUN_SQL_INTEGRATION_TESTS`; no forman parte de la ejecución normal.

## Documentos de propuesta y material académico

- [Arquitectura propuesta](arquitectura-propuesta.md) conserva una propuesta previa y no describe la estructura actual del proyecto.
- Los manuales, diagramas, presentaciones y capturas de esta carpeta son material académico/histórico complementario. Para instalar y ejecutar la versión actual, sigue el README principal.

Los scripts SQL de la aplicación se encuentran en `../database/`: para una base nueva y vacía, `01_CreateDatabase.sql`, `02_AddExplorationSave.sql` y `03_AddMissionResultIdempotency.sql`. Antes de preparar una base, consulta la advertencia del README: el script 01 elimina y vuelve a crear tablas; nunca lo ejecutes sobre una base con datos que quieras conservar. No se afirma aquí que las migraciones estén aplicadas en una instancia concreta.

`ENGINEERING_REVIEW.md` es una evaluación académica histórica fechada el 30 de noviembre de 2026; sus observaciones describen el código inspeccionado en esa fecha y no sustituyen esta documentación técnica actual.
