# NEXUS — Engineering Review

**Actividad:** ABC: Software Engineering Bootcamp 2026 — Jornada 01: Engineering Review  
**Alcance:** únicamente el proyecto NEXUS presente en este repositorio.  
**Fecha de revisión:** 30 de noviembre de 2026.

## Criterio de evidencia

Este informe se basa en la inspección estática del código fuente, los scripts SQL y la configuración versionada. Además, se realizaron pruebas manuales de ejecución de NEXUS, guardado y recuperación de partidas, consulta del historial y verificación de la base de datos mediante SQL Server Management Studio (SSMS). La conexión de SSMS y la existencia de las tablas fueron comprobadas en el equipo local. No se verificó directamente desde la aplicación una conexión SQL exitosa ni se inspeccionó un host Proxmox. Los fragmentos de código corresponden a ubicaciones reales del proyecto.

# MISIÓN 01 — TECHNICAL ASSESSMENT

## 1. Lógica de programación — decisiones de la misión

**Ubicación:** `NEXUS_WindowsForms/Services/MissionGame.cs`, método `SelectOption`, bloque `MissionStage.Approach` (aprox. líneas 140–190).

```csharp
if (optionId == "SCAN_ORBIT")
{
    _scannedFromOrbit = true;
    DataRecovered += 15;
}
else
{
    _descendedEarly = true;
    Oxygen -= 10;
    HullIntegrity -= 10;
    DataRecovered += 8;
}
_stage = MissionStage.Signal;
```

**Qué hace:** selecciona una rama según la opción recibida, actualiza banderas y recursos y avanza la etapa de la misión.  
**Importancia:** demuestra flujo de control y estado de dominio que hace que las decisiones tengan efectos persistentes en la partida. El código también limita recursos después de las opciones mediante `ClampResources()`.

## 2. Arrays o colecciones — datos serializables de exploración

**Ubicación:** `NEXUS_WindowsForms/Models/ExplorationSaveState.cs`, propiedades de `ExplorationSaveState`.

```csharp
public List<string> CollectedItems { get; set; } = new();
public List<string> ExploredRooms { get; set; } = new();
public List<string> CompletedObjectives { get; set; } = new();
public List<EnemySaveState> Enemies { get; set; } = new();
public Dictionary<string, float> WorldEventClocks { get; set; } = new();
```

**Qué hace:** conserva colecciones de objetos, zonas, objetivos y enemigos, además de un diccionario de relojes de eventos.  
**Importancia:** representa el estado variable del mapa y permite serializarlo y reconstruirlo al continuar. También se usan listas en `MissionGame` (`_decisions`) y `DatabaseService` (resultados/partidas). No se identificó una necesidad no cubierta que requiera marcar el uso de arrays como pendiente: el requisito de arrays **o** colecciones se cumple con colecciones genéricas.

## 3. Programación orientada a objetos — modelo de partida

**Ubicación:** `NEXUS_WindowsForms/Services/MissionGame.cs`, clases `MissionGame` y `MissionOption`; también `NEXUS_WindowsForms/Models/MissionResult.cs`.

```csharp
internal sealed class MissionOption
{
    public string Id { get; }
    public string Title { get; }
    public string Description { get; }

    public MissionOption(string id, string title, string description)
    {
        Id = id;
        Title = title;
        Description = description;
    }
}
```

**Qué hace:** define una opción de misión como objeto con datos encapsulados y un constructor; `MissionGame` administra etapa, decisiones, recursos y resultado.  
**Importancia:** muestra clases con responsabilidades de dominio y encapsulación. `MissionResult` y `ExplorationSaveState` son modelos que conectan estado de juego, interfaz y persistencia.

## 4. Formularios WinForms y eventos — menú de navegación

**Ubicación:** `NEXUS_WindowsForms/Form1.cs`, métodos de clic; suscripciones en `NEXUS_WindowsForms/Form1.Designer.cs`, `InitializeComponent`.

```csharp
private void btnIniciar_Click(object sender, EventArgs e)
{
    MissionRequested?.Invoke(this, EventArgs.Empty);
}
```

El diseñador vincula el control al manejador con `btnIniciar.Click += btnIniciar_Click;`. Otros botones hacen lo mismo para registros, información y salida.

**Qué hace:** el evento `Click` de un botón WinForms invoca un evento de navegación que consume el contexto de aplicación.  
**Importancia:** muestra el patrón de eventos de Windows Forms y la separación entre el formulario de menú y quien coordina las pantallas. El formulario de misión también registra eventos para guardar/cargar y opciones de diálogo.

## 5. Integración C# con SQL Server — guardado transaccional

**Ubicación:** `NEXUS_WindowsForms/Services/DatabaseService.cs`, método `GuardarExpedicionEnCurso`.

```csharp
using SqlTransaction tx = conn.BeginTransaction();
// INSERT/UPDATE de Expediciones y EstadoNave
// Sincroniza DecisionesExpedicion
...
tx.Commit();
```

El método abre `SqlConnection`, crea consultas parametrizadas con `SqlCommand`, inserta o actualiza la expedición y su estado, reemplaza las filas de decisiones y confirma; ante excepción ejecuta `tx.Rollback()` y vuelve a lanzar el error. La conexión usa `Microsoft.Data.SqlClient` y lee `NEXUS_SQL_CONNECTION_STRING`; su valor predeterminado apunta a `localhost\\SQLEXPRESS`, base `NexusDB`, autenticación integrada.

**Qué hace:** coordina persistencia SQL de una partida en una transacción para evitar dejar parcialmente actualizados esos datos en caso de error.  
**Importancia:** es la integración principal de la aplicación con SQL Server. El código fuente acredita la implementación, pero no acredita una conexión o transacción exitosa en un servidor ejecutándose.

# MISIÓN 02 — DATABASE ASSESSMENT

## Tablas definidas en los scripts

`database/01_CreateDatabase.sql` declara cinco tablas en `NexusDB`; `database/02_AddExplorationSave.sql` añade la columna nullable `EstadoExploracionJson NVARCHAR(MAX)` a `dbo.EstadoNave`. `DatabaseService` también tiene una comprobación aditiva de esa columna.

| Tabla | Función observada en el esquema |
|---|---|
| `dbo.Cadetes` | Perfil del jugador, rango, número de expediciones y mejor puntuación. El nombre es único. |
| `dbo.Expediciones` | Ranura, cadete, sector, etapa, estado y marcas de tiempo de la partida. |
| `dbo.EstadoNave` | Recursos y banderas de ruta; además guarda el estado detallado de exploración JSON. Hay relación uno a uno con expedición mediante `IdExpedicion UNIQUE`. |
| `dbo.DecisionesExpedicion` | Opciones tomadas, etapa y orden de paso de una expedición. |
| `dbo.BitacoraMisiones` | Resultado final y métricas; la referencia a expedición permite `NULL`. |

Las claves foráneas desde `Expediciones`, `EstadoNave` y `DecisionesExpedicion` usan `ON DELETE CASCADE` donde se declara la relación; `BitacoraMisiones` usa `ON DELETE SET NULL`. Son reglas del esquema, no evidencia de que la aplicación exponga borrado.

## Matriz CRUD observable en el código

C = crear, R = leer, U = actualizar, D = borrar. “Indirecto” identifica cambios SQL que solo ocurren como parte de otra operación; no equivale a una pantalla CRUD administrativa.

| Tabla | C | R | U | D |
|---|---|---|---|---|
| `Cadetes` | Sí: `ObtenerOCrearCadete` inserta si no encuentra el nombre. | Sí: busca el ID por nombre. | Sí: al completar misión incrementa `ExpedicionesTotales` y actualiza `MejorPuntuacion`. | No hay borrado explícito en C#. La cascada desde expediciones no es un borrado de cadete. |
| `Expediciones` | Sí: `GuardarExpedicionEnCurso` inserta una partida nueva. | Sí: `ObtenerExpedicionesEnCurso` lista las que están `EnCurso`. | Sí: guarda etapa/nombre/fecha; al terminar marca `Completada`. | No hay borrado explícito en C#. El `ON DELETE CASCADE` del esquema solo se aplicaría si otra operación borra la fila padre. |
| `EstadoNave` | Sí: se inserta al crear una expedición. | Sí: lectura con join al listar las partidas. | Sí: actualiza los recursos, banderas y JSON al guardar una partida existente. | No hay borrado explícito directo; está sujeto a cascada por `Expediciones`. |
| `DecisionesExpedicion` | Sí: inserta cada decisión durante el guardado. | Sí: lee decisiones al cargar partidas e historial. | Sí, como sincronización: borra y vuelve a insertar el conjunto durante el guardado; no actualiza filas individualmente. | Sí, como parte del guardado, antes de reinsertar; también tiene cascada por expediente. |
| `BitacoraMisiones` | Sí: `GuardarResultadoMision` inserta el resultado. | Sí: `ObtenerHistorialMisiones` consulta resultados. | No se observa actualización de un registro de bitácora. | No se observa borrado explícito; el esquema pone `IdExpedicion` a `NULL` si se borra la expedición referenciada. |

No se observa interfaz de mantenimiento para crear/editar/borrar perfiles, expediciones o resultados. La escritura CRUD descrita arriba ocurre en los flujos de partida e historial.

## Guardar y continuar una partida

**Según el código:**

1. `FormMision` ofrece el botón Guardar y programa un temporizador de autoguardado de 1.200 ms cuando cambia el estado. También intenta guardar al volver/salir de la misión si no está completada.
2. `SaveCurrentExpedition` pasa el ID existente (o `null` para una nueva), nombre de cadete, ranura, etapa, recursos, banderas, decisiones y `JsonSerializer.Serialize(_explorationView.State)` a `GuardarExpedicionEnCurso`.
3. `DatabaseService` obtiene o crea el cadete; inserta o actualiza `Expediciones` y `EstadoNave`; sincroniza decisiones y confirma los cambios en una transacción SQL. Los errores se muestran en la interfaz.
4. Cargar consulta solo expediciones `EnCurso`, ordenadas por último guardado. El usuario selecciona una y el formulario restaura etapa, recursos, decisiones y estado de mapa deserializado desde `EstadoExploracionJson`.
5. Si el JSON del mapa es ilegible, el código muestra aviso e inicializa esa parte con un estado nuevo. Este fallback puede perder el progreso detallado del mapa aunque otros campos SQL sí se hayan leído.
6. Al finalizar, el resultado se inserta en `BitacoraMisiones` y la expedición relacionada se marca `Completada`; por eso deja de aparecer en la lista de partidas en curso.

**Necesita prueba manual / no confirmado por inspección:**

- La disponibilidad del servidor SQL Server desde la aplicación NEXUS y los permisos efectivos de la cuenta utilizada por la aplicación.

- La restauración de todos los elementos del mapa en distintos escenarios, incluidos puertas, eventos y enemigos.

- El comportamiento ante errores de conexión y JSON inválido.

- El comportamiento al completar una misión y al utilizar múltiples ranuras o cadetes.

Las pruebas manuales de guardado, recuperación, historial y consultas de Cadetes y Expediciones se describen en la sección 8. No se probaron todos los escenarios posibles.

## Mejoras propuestas para la base de datos

1. Añadir índices para patrones de consulta: `Expediciones(EstadoExpedicion, FechaUltimoGuardado DESC)` y `DecisionesExpedicion(IdExpedicion, NumeroPaso)`. Revisar el plan y volumen antes de adoptar índices.
2. Añadir unicidad de `(IdExpedicion, NumeroPaso)` en decisiones para impedir pasos duplicados; considerar una regla para `NombreRanura` por cadete si el producto pretende que cada ranura tenga nombre único.
3. Validar rangos de recursos en `EstadoNave` y también en columnas finales de `BitacoraMisiones` (`OxigenoFinal`, `CascoFinal`, `DatosFinales`); evaluar restricciones de longitud/valores para etapa y estados.
4. La sincronización actual elimina y reinserta todas las decisiones cada guardado. Evaluar estrategia incremental o reemplazo explícitamente transaccional si el historial debe conservar fecha original de cada decisión; ahora el timestamp se recrea.
5. Evaluar normalizar el JSON de exploración si se requieren consultas/reportes sobre inventario, eventos o enemigos. Si se mantiene JSON, documentar versión/esquema y estrategia de migración del formato.
6. Para varias computadoras, planificar copias de seguridad, retención, monitoreo y permisos mínimos; sacar DDL/migraciones del arranque normal y desplegarlos mediante un proceso controlado.
7. **Riesgo detectado:** `01_CreateDatabase.sql` elimina las cinco tablas si existen antes de recrearlas. Mantener advertencia clara y separar inicialización de migraciones no destructivas antes de usarlo en una base con datos que se deban conservar.

# MISIÓN 03 — INFRASTRUCTURE REQUEST

## Solicitud preliminar de VM Proxmox

**Propósito:** alojar la instancia SQL Server que utiliza NEXUS y centralizar la base `NexusDB` para clientes Windows en la red del laboratorio/aula.

| Componente | Solicitud preliminar |
|---|---|
| Hipervisor | Proxmox VE administrado por la institución; versión y capacidad disponibles por confirmar con el docente/administrador. |
| VM | Una VM dedicada a SQL Server para el entorno académico. |
| Sistema operativo | Windows Server 2022 o versión soportada por la edición de SQL Server finalmente aprobada; confirmar licenciamiento, ciclo de soporte e imagen disponible con el docente. |
| Motor/versión detectada en el proyecto | SQL Server, base `NexusDB`; el valor por defecto del cliente señala `localhost\\SQLEXPRESS`. Esto **no permite confirmar** la edición ni versión del motor instalado. No se detecta una versión concreta de SQL Server en el repositorio. |
| vCPU | 2 vCPU (estimación inicial para pocos usuarios simultáneos y carga académica). |
| RAM | 8 GB (estimación inicial; confirmar requisitos de SO/edición y concurrencia). |
| Almacenamiento | 100 GB SSD virtual como punto de partida: sistema, datos, log y espacio operativo/backups locales. Dimensionar con crecimiento medido y política de copias. Si los backups deben sobrevivir a la VM, alojarlos en destino separado administrado. |
| Red | NIC virtual conectada a una red del laboratorio con IP estable/reserva DNS. Habilitar acceso entrante solo desde los equipos autorizados y puerto TCP configurado para la instancia (1433 si se configura puerto fijo). |
| Clientes | Aplicación WinForms Windows con `Microsoft.Data.SqlClient` 7.1.2. Cada cliente debe configurar `NEXUS_SQL_CONNECTION_STRING` con nombre DNS/IP, puerto, `NexusDB` y autenticación aprobada. |
| Autenticación | El valor predeterminado del código usa autenticación integrada de Windows, apropiada si clientes y VM pueden autenticarse en un dominio/entorno compatible. Si no, el docente/administrador debe aprobar otro método y gestionar secretos fuera del repositorio. |

**Estimación sujeta a aprobación del docente:** 2 vCPU, 8 GB RAM y 100 GB SSD son una propuesta preliminar, no un dimensionamiento medido ni una asignación aprobada. Ajustar con número de clientes, pruebas de carga, edición/licencia SQL, política institucional de backup y recursos de Proxmox disponibles.

**Pendiente de confirmar antes de aprovisionar:** edición y versión de SQL Server compatibles y licenciadas; versión/licencia de Windows Server; si se instalará SQL Server Express u otra edición; puerto e instancia; DNS/IP; firewall y segmentación; método de autenticación y permisos; responsables y destino de copias de seguridad; capacidad real de almacenamiento y retención. No se inspeccionó un host Proxmox ni se verificaron la versión, edición o configuración de una instalación SQL Server destinada a ese entorno.

## Referencias locales revisadas

- `NEXUS_WindowsForms/Services/DatabaseService.cs`
- `NEXUS_WindowsForms/Models/ExplorationSaveState.cs` y `MissionResult.cs`
- `NEXUS_WindowsForms/Form1.cs` y `Form1.Designer.cs`
- `NEXUS_WindowsForms/FormMision.cs`
- `NEXUS_WindowsForms/Controls/ExplorationView.cs`
- `NEXUS_WindowsForms/Services/MissionGame.cs`
- `NEXUS_WindowsForms/NEXUS_WindowsForms.csproj`
- `database/01_CreateDatabase.sql` y `database/02_AddExplorationSave.sql`
- `README.md`, `docs/arquitectura-actual.md`, `docs/modelo-de-datos-propuesto.md`

## 8. Resultados de las pruebas manuales

Durante la revisión se realizaron las siguientes comprobaciones:

| Prueba | Resultado |
|---|---|
| Ejecución de NEXUS | Correcta |
| Guardado de expedición | Correcto |
| Recuperación de partida guardada | Correcta |
| Conservación de posición, recursos e inventario | Correcta |
| Visualización del historial de misiones | Correcta |
| Conexión con SQL Server Management Studio | Correcta |
| Existencia de la base de datos NexusDB | Comprobada |
| Existencia de las cinco tablas | Comprobada |
| Consulta de registros de Cadetes | Correcta |
| Consulta de registros de Expediciones | Correcta |

**Observación:** Las pruebas se realizaron manualmente. Los resultados corresponden a las comprobaciones efectuadas durante la revisión.
