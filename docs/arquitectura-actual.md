# Arquitectura actual de NEXUS

## Alcance

La aplicación principal es `NEXUS_WindowsForms`, un proyecto C# Windows Forms dirigido a `net10.0-windows`. La solución activa `NEXUS.slnx` contiene la aplicación y `tests/NEXUS_WindowsForms.Tests`. El prototipo de consola `nexus1.2mrj.csproj` y las soluciones antiguas se conservan aparte; no son dependencias de la aplicación principal.

## Componentes

| Archivo o tipo | Responsabilidad |
|---|---|
| `NEXUS_WindowsForms/Program.cs` | Inicializa WinForms y ejecuta `NexusApplicationContext`. |
| `NexusApplicationContext` | Conserva una instancia de cada formulario y coordina navegación, retorno al menú, cierre y resultado de misión. |
| `Form1` | Menú principal y eventos de navegación. Los recursos visuales proceden de `Properties.Resources`. |
| `FormMision` | Interfaz de misión, ciclo de actualización del juego, teclado, acciones de misión, guardado y carga SQL. |
| `ExplorationView` | Dibuja y actualiza el mapa 2D; gestiona movimiento, colisiones, habitaciones, puertas, inventario, objetos, enemigos, diálogos, eventos y desafíos. |
| `MissionGame` | Etapas narrativas, decisiones principales, recursos, progreso y desenlaces. |
| `NexusNarrative`, `WorldChallengeCatalog`, `NexusEncyclopedia` | Datos de diálogos/objetivos, eventos/desafíos y enciclopedia. |
| `MissionResult`, `ExplorationSaveState`, `EnemySaveState` | Modelos de resultados y estado serializable de la expedición/exploración. |
| `DatabaseService` | Acceso ADO.NET mediante `Microsoft.Data.SqlClient`; guarda y carga expediciones y consulta resultados SQL. |
| `MissionHistoryStore` | Mantiene la cola JSON durable de resultados `Pending` y el estado de sincronización bajo el perfil del usuario. |
| `MissionResultSyncCoordinator` | Guarda el resultado local antes de SQL, reintenta pendientes y marca `Synchronized` tras confirmar ambas persistencias. |
| `FormRegistros` | Consulta `DatabaseService` y presenta el historial SQL y sus detalles. |
| `FormInformacion`, `NexusTheme` | Enciclopedia navegable y estilo compartido de la interfaz. |

## Navegación

`NexusApplicationContext` crea una instancia de `Form1`, `FormMision`, `FormInformacion` y `FormRegistros`. Los eventos de cada pantalla llevan al menú o a la pantalla solicitada; el contexto oculta las otras instancias para conservar una sola ventana activa. Al abrir los registros, el formulario vuelve a consultar SQL Server.

```mermaid
flowchart LR
    Menu[Form1] --> Mision[FormMision]
    Menu --> Info[FormInformacion]
    Menu --> Registros[FormRegistros]
    Mision -->|BackRequested| Menu
    Info -->|BackRequested| Menu
    Registros -->|BackRequested| Menu
    Mision --> DB[(SQL Server)]
    Registros --> DB
    Mision -->|MissionCompleted| JSON[MissionHistoryStore local]
```

## Exploración y controles

La vista se dibuja mediante GDI+ en un control personalizado, no mediante un motor externo ni controles separados por cada objeto del mapa. La estación tiene seis zonas conectadas, cámara, minimapa, mobiliario con colisiones, puertas con requisitos, coleccionables, documentos, terminales, enemigos, combate, eventos y desafíos.

`FormMision` dirige el teclado: WASD/flechas mueven; `E` interactúa; `I` abre el inventario; `J` muestra objetivos; `1`–`4` responden a desafíos. El disparo se activa con clic izquierdo o con el botón en pantalla. `F11` alterna pantalla completa y `Esc` vuelve al modo ventana.

## Persistencia actual

`DatabaseService` usa `Microsoft.Data.SqlClient` y las tablas `Cadetes`, `Expediciones`, `EstadoNave`, `DecisionesExpedicion` y `BitacoraMisiones` definidas por `database/01_CreateDatabase.sql`. `database/02_AddExplorationSave.sql` añade `EstadoExploracionJson` a `EstadoNave`; el servicio también agrega esa columna si no existe. `database/03_AddMissionResultIdempotency.sql` añade el GUID nullable `IdResultadoCliente` y un índice único filtrado que la aplicación necesita para reconocer reintentos.

El guardado de una partida en curso se realiza con una transacción SQL e incluye etapa, recursos, banderas de ruta y decisiones; el estado de exploración se serializa a JSON en `EstadoExploracionJson`. Este JSON contiene posición del jugador, habitaciones exploradas, objetos, objetivos, puertas, eventos/desafíos, diálogos y estado de enemigos. La actividad programa un guardado automático cuando transcurren 1,2 segundos sin nuevos cambios; también hay guardado manual y una lista de partidas `EnCurso` para cargar.

Al finalizar, `FormMision` emite `MissionCompleted`; `MissionResultSyncCoordinator` encola primero el resultado completo en `%LOCALAPPDATA%\NEXUS\mission-history.json` y después lo envía a `DatabaseService`. Si SQL no confirma, el resultado sigue `Pending`; el reintento se ejecuta al iniciar y al abrir los registros. Una actualización del archivo local fallida tras la confirmación SQL también deja el resultado local pendiente para permitir un reintento idempotente. Los GUID históricos sin estado se consideran `LocalOnly` y no se reenvían automáticamente. `FormRegistros` consulta el historial SQL, no el archivo JSON local.

La transacción SQL guarda el resultado, sincroniza las decisiones por `NumeroPaso`, cierra la expedición y actualiza estadísticas. El índice único y la comparación del contenido evitan duplicados y rechazan conflictos sin sobrescribir el registro. El detalle del historial presenta paso, etapa y opción; si una etapa antigua está vacía, muestra `Etapa no registrada`.

## Recursos y dependencias

Las tres imágenes PNG de `NEXUS_WindowsForms/Resources/` están referenciadas por `Properties/Resources.resx`. `ExplorerSpriteSheet` dibuja sprites provisionales desde código. El paquete NuGet directo es `Microsoft.Data.SqlClient` 7.1.2; sus dependencias transitivas se restauran automáticamente.

## Límites conocidos

- SQL Server debe estar accesible para guardar/cargar partidas y consultar el historial.
- La cadena de conexión predeterminada usa la instancia local `localhost\SQLEXPRESS`; si el servidor o la instancia tienen otro nombre, debe configurarse `NEXUS_SQL_CONNECTION_STRING`.
- Si fallan SQL y el archivo local, el resultado queda en memoria y la UI evita descartarlo con `RESTART`; el usuario puede aceptar explícitamente el cierre con pérdida. La vista de registros no muestra la cola local.
- `NEXUS.slnx` no incluye el prototipo de consola. Las soluciones antiguas tienen referencias a rutas no presentes en la estructura actual.
- La solución incluye pruebas unitarias y pruebas SQL optativas. Las SQL están desactivadas por defecto; la prueba de rollback que requiere un trigger está omitida y necesita autorización aparte.
