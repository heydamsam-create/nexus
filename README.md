# NEXUS — Exploración de Eridani-9

NEXUS es un videojuego académico de exploración espacial desarrollado en C# con Windows Forms y .NET 10. El proyecto principal es `NEXUS_WindowsForms` y se abre desde `NEXUS.slnx`. El jugador explora una estación abandonada en Eridani-9, investiga una anomalía y toma decisiones que influyen en el desenlace de la expedición.

## Funcionalidades actuales

- Menú principal y navegación entre misión, enciclopedia e historial.
- Exploración 2D desde arriba de seis zonas conectadas, con movimiento por teclado, cámara y minimapa.
- Puertas con requisitos, objetos coleccionables e inventario.
- Interacciones con terminales, documentos, diálogos y decisiones narrativas.
- Eventos y desafíos de secuencia, con efectos sobre oxígeno, integridad del casco y datos.
- Enemigos que detectan y persiguen al jugador, ataques, disparo con mouse o botón y daño a la integridad del casco.
- Guardado y carga de expediciones en curso en SQL Server, además de consulta de resultados completados.
- Cambio entre ventana y pantalla completa con F11; Esc vuelve al modo ventana.

## Tecnologías y dependencias

- C# y .NET 10 (`net10.0-windows`).
- Windows Forms.
- Paquete NuGet directo: `Microsoft.Data.SqlClient` 7.1.2. Las dependencias transitivas se restauran automáticamente desde NuGet.
- SQL Server para guardar y cargar partidas, y consultar los resultados completados.

No se utiliza un motor de videojuegos externo. Los gráficos del escenario se dibujan con Windows Forms/GDI+ y los recursos del proyecto.

## Requisitos para otra computadora

- Windows compatible con Windows Forms.
- Visual Studio con soporte para .NET 10 y la carga de trabajo **Desarrollo de escritorio de .NET**, o el SDK de .NET 10 para compilar por línea de comandos.
- SQL Server (por ejemplo, SQL Server Express o Developer) accesible desde la computadora. La persistencia y el historial requieren una base de datos configurada.
- SQL Server Management Studio (SSMS) es opcional; puede utilizarse para ejecutar los scripts y revisar la base de datos.
- Acceso a NuGet durante la primera restauración del paquete, salvo que este ya esté en caché.

Sin SQL Server accesible, el inicio del juego puede mostrar un error de lectura del historial y las funciones de guardar, cargar y consultar registros no estarán disponibles correctamente.

## Obtener, abrir y ejecutar

Desde PowerShell:

```powershell
git clone <URL-del-repositorio>
cd <carpeta-del-repositorio>
dotnet restore NEXUS.slnx
dotnet build NEXUS.slnx
dotnet run --project NEXUS_WindowsForms/NEXUS_WindowsForms.csproj
```

En Visual Studio:

1. Clona o descarga el repositorio.
2. Abre `NEXUS.slnx` desde la carpeta raíz.
3. Si Visual Studio lo solicita, restaura los paquetes NuGet.
4. Confirma que `NEXUS_WindowsForms` sea el proyecto de inicio.
5. Ejecuta con **F5**.

`NEXUS.slnx` contiene la aplicación Windows Forms y el proyecto `tests/NEXUS_WindowsForms.Tests`. El prototipo de consola `nexus1.2mrj.csproj` se conserva aparte y no forma parte de esa solución. Las soluciones antiguas también se conservan, pero sus referencias no corresponden a las rutas actuales; utiliza `NEXUS.slnx`.

## Configurar SQL Server

El proyecto utiliza `Microsoft.Data.SqlClient` y una cadena de conexión configurada en `NEXUS_WindowsForms/Services/DatabaseService.cs`. Primero lee la variable de entorno `NEXUS_SQL_CONNECTION_STRING`. Si no existe, usa `localhost\SQLEXPRESS` como instancia local predeterminada:

```text
Server=localhost\SQLEXPRESS;Database=NexusDB;Trusted_Connection=True;TrustServerCertificate=True;
```

Ese servidor predeterminado es específico de la computadora de desarrollo y puede no existir en otro equipo. Define la variable antes de iniciar NEXUS, ajustando servidor, instancia y autenticación. Ejemplo temporal para la sesión actual de PowerShell con autenticación integrada de Windows:

```powershell
$env:NEXUS_SQL_CONNECTION_STRING = 'Server=SERVIDOR\INSTANCIA;Database=NexusDB;Trusted_Connection=True;TrustServerCertificate=True;'
```

El ejemplo usa un nombre de servidor ficticio; sustitúyelo por el servidor autorizado para el entorno. La cuenta de Windows que ejecuta NEXUS debe tener permisos sobre `NexusDB`. Si se utiliza autenticación SQL, configura la cadena fuera del repositorio y no guardes credenciales en el código ni en Git.

Los scripts están en `database/` y deben aplicarse en este orden al preparar una base nueva y vacía:

1. `database/01_CreateDatabase.sql` crea la base y el esquema inicial.
2. `database/02_AddExplorationSave.sql` agrega la columna del estado serializado de exploración, si falta.
3. `database/03_AddMissionResultIdempotency.sql` agrega `BitacoraMisiones.IdResultadoCliente` y el índice único filtrado que permite reintentar resultados sin duplicar filas ni estadísticas.

**Advertencia:** `01_CreateDatabase.sql` elimina y vuelve a crear tablas; úsalo únicamente para preparar una base nueva y vacía. En una base existente, no ejecutes ese script: verifica el servidor, catálogo y esquema, haz una copia de seguridad y aplica solo las migraciones aditivas que falten. La migración 03 debe estar aplicada antes de usar el guardado final idempotente. El archivo no demuestra que se haya aplicado en una instalación concreta. El despliegue debe comprobar `IdResultadoCliente` como `uniqueidentifier NULL` y `UX_BitacoraMisiones_IdResultadoCliente` como índice único, habilitado, no agrupado, con una sola clave y filtro `IdResultadoCliente IS NOT NULL`. No se ejecutó ni se verificó aquí contra una base de producción. La cuenta de instalación necesita permisos para crear/alterar objetos; la cuenta de ejecución necesita permisos de lectura y escritura.

## Guardado y carga

- El botón **GUARDAR PARTIDA** guarda la etapa, decisiones, recursos de la nave y el estado detallado de exploración en SQL Server. La actividad del juego programa un guardado automático después de 1,2 segundos sin nuevos cambios; al volver desde la misión también intenta guardar el progreso.
- El botón **CARGAR PARTIDA** muestra las expediciones que siguen en estado `EnCurso` y restaura la etapa, oxígeno, integridad del casco, datos, decisiones y estado del mapa.
- El estado del mapa se serializa como JSON en `dbo.EstadoNave.EstadoExploracionJson`. Incluye posición, objetos, zonas descubiertas, puertas, objetivos, eventos, desafíos, diálogos y estado de los enemigos.
- Al completar la misión, se escribe un resultado en `dbo.BitacoraMisiones`; el formulario **REGISTROS** consulta ese historial de SQL Server.
- Antes de intentar SQL, `MissionHistoryStore` guarda el resultado final, el GUID, el ID de expedición, el cadete y las decisiones en `%LOCALAPPDATA%\NEXUS\mission-history.json` con estado `Pending`. Al iniciar NEXUS y al abrir **REGISTROS**, se reintentan los `Pending`; el estado local cambia a `Synchronized` después de que SQL confirme y el archivo local se actualice.
- Los registros JSON antiguos sin estado se interpretan como `LocalOnly` y no entran automáticamente en la cola de reintentos. **REGISTROS** sigue mostrando el historial SQL, no los resultados JSON locales pendientes.
- SQL compara el contenido asociado a un GUID repetido. Si coincide, el reintento no vuelve a insertar el resultado ni sus decisiones y no incrementa de nuevo las estadísticas; si difiere, devuelve un conflicto y conserva el registro SQL existente.
- Si fallan tanto SQL como el archivo local, el resultado queda en memoria junto con el ID de expedición. NEXUS bloquea **RESTART** y ofrece reintentar al cerrar; el usuario puede cancelar el cierre o aceptar explícitamente la pérdida de ese resultado en memoria.

## Estructura principal

```text
NEXUS.slnx
NEXUS_WindowsForms/
  Content/       Narrativa y catálogo de desafíos/eventos
  Controls/      Vista y lógica de exploración 2D
  Models/        Estado de exploración y resultados
  Properties/    Recursos integrados
  Rendering/     Sprite del explorador
  Resources/     Imágenes de interfaz
  Services/      Misión y persistencia SQL/JSON
database/        Creación y actualización del esquema SQL
tests/           Pruebas unitarias y pruebas SQL optativas
NEXUS_SQL_TEST/  Scripts y lanzador para la base SQL aislada de pruebas
docs/            Documentación técnica y de diseño
evidencias/      Capturas y material del proyecto
```

El repositorio mantiene además el prototipo de consola y soluciones antiguas. Estos no son necesarios para abrir la aplicación principal.

## Controles de exploración

- `W`, `A`, `S`, `D` o flechas: moverse.
- `E`: interactuar con objetos y terminales.
- `I`: abrir/cerrar inventario; dentro del inventario, flechas o `W`/`S` seleccionan y `E`/Enter usa el elemento seleccionado.
- `J`: abrir/cerrar el registro de objetivos.
- `1`–`4`: responder a desafíos; durante diálogos, `1`/`2` seleccionan opciones.
- Clic izquierdo o botón **DISPARAR**: disparar.
- `F11`: alternar pantalla completa; `Esc`: volver al modo ventana.

## Documentación

- [Arquitectura actual](docs/arquitectura-actual.md)
- [Diseño del juego](docs/diseno-del-juego.md)
- [Modelo de datos actual](docs/modelo-de-datos-propuesto.md)
- [Análisis técnico](docs/analisis-tecnico.md)
- [Índice de documentos](docs/README.md)

`docs/arquitectura-propuesta.md` conserva una propuesta de arquitectura y no describe la organización implementada.

Las pruebas unitarias se ejecutan con `dotnet test tests/NEXUS_WindowsForms.Tests/NEXUS_WindowsForms.Tests.csproj`. Las pruebas SQL de `DatabaseServiceSqlIntegrationTests` están desactivadas por defecto y requieren habilitar explícitamente `NEXUS_RUN_SQL_INTEGRATION_TESTS=1` y configurar una conexión a la base aislada autorizada. No uses el opt-in durante la ejecución normal. La prueba de reversión transaccional está omitida y requiere autorización específica para crear un trigger temporal.

## Autoría

Proyecto académico NEXUS — Exploración de Eridani-9, desarrollado como práctica de programación con C#, Windows Forms y SQL Server.
