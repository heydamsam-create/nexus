# Modelo de datos actual: expediciones y resultados

> El nombre histórico del archivo contiene “propuesto”, pero la aplicación actual sí implementa persistencia SQL Server. Esta página describe el código y los scripts presentes; no es un diseño futuro.

## SQL Server

`DatabaseService` usa ADO.NET con `Microsoft.Data.SqlClient`. El esquema definido en `database/01_CreateDatabase.sql` contiene:

| Tabla | Datos que almacena |
|---|---|
| `Cadetes` | Nombre, rango, expediciones completadas y mejor puntuación. |
| `Expediciones` | Ranura, sector, etapa, estado (`EnCurso`/`Completada`/`Abandonada`) y fechas. |
| `EstadoNave` | Oxígeno, integridad del casco, datos, banderas de ruta y `EstadoExploracionJson`. |
| `DecisionesExpedicion` | Decisiones de una expedición, ordenadas por número de paso. |
| `BitacoraMisiones` | Resultado final: misión, desenlace, resumen, puntuación, recursos y fecha. Puede vincularse a una expedición y usa `IdResultadoCliente UNIQUEIDENTIFIER NULL` para idempotencia. |

`database/02_AddExplorationSave.sql` agrega la columna nullable `EstadoExploracionJson NVARCHAR(MAX)` si no existe. `DatabaseService` también comprueba esa columna y la agrega durante operaciones de guardado/carga si falta. `database/03_AddMissionResultIdempotency.sql` agrega la columna nullable de GUID y el índice único filtrado; la aplicación requiere esa migración para guardar resultados finales de forma idempotente.

## `MissionResult`

`NEXUS_WindowsForms/Models/MissionResult.cs` representa el resultado en memoria:

| Propiedad | Tipo | Uso actual |
|---|---|---|
| `Id` | `Guid` | Identificador estable del resultado local y del reintento. SQL lo guarda en `BitacoraMisiones.IdResultadoCliente`; la clave primaria de la tabla sigue siendo `IdBitacora INT IDENTITY`. |
| `IdExpedicion` | `int?` | Conserva la expedición asociada al resultado cuando existe. |
| `NombreCadete` | `string` | Identifica el cadete que completó la misión. |
| `EstadoSincronizacion` | `MissionSyncStatus` | Estado local: `LocalOnly`, `Pending` o `Synchronized`. |
| `DecisionHistory` | `List<MissionDecision>` | Opciones y etapas de las decisiones. El orden de la lista se usa al escribir `NumeroPaso` en SQL. |
| `MissionName` | `string` | Nombre de la misión. |
| `CompletedAt` | `DateTime` | Fecha y hora de finalización. |
| `Outcome` | `string` | Desenlace calculado por `MissionGame`. |
| `Summary` | `string` | Descripción textual del desenlace. |
| `Score` | `int` | Puntuación total calculada al finalizar. |
| `OxygenRemaining` | `int` | Oxígeno final. |
| `HullIntegrity` | `int` | Integridad final del casco. |
| `DataRecovered` | `int` | Datos finales recuperados. |
| `Decisions` | `List<string>` | Opciones elegidas durante la misión. |

En SQL, `BitacoraMisiones.IdBitacora` continúa como clave `INT IDENTITY`; el GUID de cliente se almacena por separado en `IdResultadoCliente`, protegido por un índice único filtrado para permitir que las filas históricas con GUID `NULL` sigan siendo válidas. Las decisiones guardadas se asocian al ID de expedición y conservan `NumeroPaso`, `Etapa` y `OpcionElegida`.

## Estado serializado de exploración

`ExplorationSaveState` se serializa con `System.Text.Json` y se almacena en `EstadoNave.EstadoExploracionJson`. Sus campos incluyen:

- Posición del jugador (`PlayerX`, `PlayerY`).
- Objetos recogidos/usados, documentos leídos y secretos encontrados.
- Habitaciones exploradas, puertas desbloqueadas y objetivos completados.
- Diálogos vistos/en curso y decisiones narrativas.
- Eventos disparados/activos/completados, relojes de eventos y desafíos completados/en curso.
- Posición, salud, alerta y estado de eliminación de enemigos.

Los recursos principales (oxígeno, integridad y datos), la etapa de la expedición y algunas banderas narrativas se guardan en columnas SQL aparte. Al cargar, `FormMision` restaura los campos de SQL y deserializa el estado JSON. Si el JSON de exploración no se puede leer, el formulario avisa e inicia esa parte del mapa con un estado nuevo.

## Flujo de guardado y carga de partida

1. El jugador puede guardar con **GUARDAR PARTIDA**; la actividad programa un guardado automático cuando transcurren 1,2 segundos sin nuevos cambios.
2. `FormMision` llama `DatabaseService.GuardarExpedicionEnCurso` con la etapa, recursos, decisiones y JSON del mapa.
3. `DatabaseService` crea o actualiza `Expediciones` y `EstadoNave`, sincroniza `DecisionesExpedicion` y confirma la operación con una transacción.
4. **CARGAR PARTIDA** lista expediciones `EnCurso` de SQL Server.
5. La selección restaura recursos, decisiones, etapa y estado de exploración.

## Historial de misiones completadas

Al terminar, `DatabaseService.GuardarResultadoMision` inserta el resultado en `BitacoraMisiones` y, si hay ID de expedición, marca esa expedición como completada. `FormRegistros` obtiene el historial mediante `DatabaseService.ObtenerHistorialMisiones`; por ello, necesita conexión SQL para mostrar registros.

El evento `MissionCompleted` también entrega el `MissionResult` a `MissionHistoryStore`, que escribe primero la cola local JSON en:

```text
%LOCALAPPDATA%\NEXUS\mission-history.json
```

Los resultados nuevos se guardan como `Pending` antes del intento SQL; al iniciar la aplicación y al abrir `FormRegistros`, el coordinador reintenta solo ese estado. El archivo conserva GUID, expedición, cadete y decisiones; su estado cambia a `Synchronized` solo después de la confirmación SQL y actualización JSON. Si SQL y el archivo fallan, el resultado queda en memoria y la UI bloquea `RESTART` de la misión hasta que se reintente el guardado. Al cerrar la aplicación, el usuario puede cancelar el cierre o aceptar explícitamente que ese resultado en memoria se pierda.

`FormRegistros` sigue consultando SQL y no usa el JSON local como fuente de historial. En SQL muestra el número de paso, la etapa y la opción. Si una fila histórica carece de etapa utilizable, muestra `Etapa no registrada`; si no tiene filas de decisiones, conserva el mensaje de que no hay decisiones registradas.

Los registros JSON antiguos que no contienen `EstadoSincronizacion` reciben el valor enum `LocalOnly` (valor predeterminado cero). El coordinador filtra únicamente `Pending`, por lo que el historial antiguo no se sincroniza automáticamente.

## Configuración y preparación de base

La conexión se obtiene primero de la variable de entorno `NEXUS_SQL_CONNECTION_STRING`. Si no está definida, el código usa `localhost\SQLEXPRESS` con la base `NexusDB` y autenticación integrada de Windows. Si el servidor o la instancia tienen otro nombre, configura la variable con el destino correcto y concede permisos a la cuenta que ejecutará la aplicación.

Para una base nueva y vacía, el orden es `database/01_CreateDatabase.sql`, `database/02_AddExplorationSave.sql` y `database/03_AddMissionResultIdempotency.sql`. **El primer script elimina y recrea tablas si ya existen; no debe ejecutarse sobre una base con datos que se quieran conservar.** En una base existente, no ejecutes el script 01: confirma el destino, respalda los datos y aplica solo migraciones aditivas pendientes. Antes del uso, el responsable del despliegue debe verificar que `IdResultadoCliente` sea `uniqueidentifier NULL` y que el índice tenga exactamente la definición documentada por la migración. La migración no se ejecuta automáticamente ni se ha comprobado aquí contra la base de producción.

## Límites y compatibilidad

- Las partidas se guardan en SQL Server; no se guardan dentro del repositorio.
- La cola local JSON y el historial SQL son dos persistencias distintas; `FormRegistros` consulta únicamente SQL. Los resultados `Pending` se reintentan; los históricos `LocalOnly` no se sincronizan automáticamente.
- Partidas antiguas sin `EstadoExploracionJson` reciben la columna nullable, y al cargarse pueden inicializar el estado de mapa con valores predeterminados.
- La migración 03 añade la columna y el índice sin recrear tablas ni borrar filas; su filtro deja compatibles las filas históricas con GUID `NULL`.
