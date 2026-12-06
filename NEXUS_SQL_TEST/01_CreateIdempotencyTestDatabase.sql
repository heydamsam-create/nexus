-- NEXUS SQL isolated test baseline.
-- Creates only NexusDB_IdempotencyTest. Contains no DROP or DELETE statements.

IF DB_ID(N'NexusDB_IdempotencyTest') IS NULL
BEGIN
    CREATE DATABASE [NexusDB_IdempotencyTest];
END;
GO

USE [NexusDB_IdempotencyTest];
GO

IF OBJECT_ID(N'dbo.Cadetes', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Cadetes (
        IdCadete INT IDENTITY(1,1) PRIMARY KEY,
        NombreCadete NVARCHAR(60) NOT NULL UNIQUE,
        Rango NVARCHAR(40) NOT NULL DEFAULT 'Cadete de Exploración',
        ExpedicionesTotales INT NOT NULL DEFAULT 0,
        MejorPuntuacion INT NOT NULL DEFAULT 0,
        FechaRegistro DATETIME2 NOT NULL DEFAULT SYSDATETIME()
    );
END;
GO

IF OBJECT_ID(N'dbo.Expediciones', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Expediciones (
        IdExpedicion INT IDENTITY(1,1) PRIMARY KEY,
        IdCadete INT NOT NULL,
        NombreRanura NVARCHAR(80) NOT NULL,
        SectorObjetivo NVARCHAR(60) NOT NULL DEFAULT 'Eridani-9 // Cráter de Eos',
        EtapaActual NVARCHAR(30) NOT NULL DEFAULT 'Briefing',
        EstadoExpedicion NVARCHAR(25) NOT NULL DEFAULT 'EnCurso',
        FechaCreacion DATETIME2 NOT NULL DEFAULT SYSDATETIME(),
        FechaUltimoGuardado DATETIME2 NOT NULL DEFAULT SYSDATETIME(),
        CONSTRAINT FK_Expediciones_Cadetes FOREIGN KEY (IdCadete)
            REFERENCES dbo.Cadetes(IdCadete) ON DELETE CASCADE,
        CONSTRAINT CK_Expediciones_Estado CHECK (EstadoExpedicion IN ('EnCurso', 'Completada', 'Abandonada'))
    );
END;
GO

IF OBJECT_ID(N'dbo.EstadoNave', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EstadoNave (
        IdEstadoNave INT IDENTITY(1,1) PRIMARY KEY,
        IdExpedicion INT NOT NULL UNIQUE,
        Oxigeno INT NOT NULL DEFAULT 100,
        IntegridadCasco INT NOT NULL DEFAULT 100,
        DatosRecuperados INT NOT NULL DEFAULT 0,
        EscaneoOrbital BIT NOT NULL DEFAULT 0,
        DescensoDirecto BIT NOT NULL DEFAULT 0,
        SenalConfiable BIT NOT NULL DEFAULT 0,
        SondaEnviada BIT NOT NULL DEFAULT 0,
        EstadoExploracionJson NVARCHAR(MAX) NULL,
        CONSTRAINT FK_EstadoNave_Expediciones FOREIGN KEY (IdExpedicion)
            REFERENCES dbo.Expediciones(IdExpedicion) ON DELETE CASCADE,
        CONSTRAINT CK_EstadoNave_Oxigeno CHECK (Oxigeno BETWEEN 0 AND 100),
        CONSTRAINT CK_EstadoNave_Casco CHECK (IntegridadCasco BETWEEN 0 AND 100),
        CONSTRAINT CK_EstadoNave_Datos CHECK (DatosRecuperados BETWEEN 0 AND 100)
    );
END;
GO

IF OBJECT_ID(N'dbo.DecisionesExpedicion', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DecisionesExpedicion (
        IdDecision INT IDENTITY(1,1) PRIMARY KEY,
        IdExpedicion INT NOT NULL,
        NumeroPaso INT NOT NULL,
        Etapa NVARCHAR(30) NOT NULL,
        OpcionElegida NVARCHAR(120) NOT NULL,
        FechaDecision DATETIME2 NOT NULL DEFAULT SYSDATETIME(),
        CONSTRAINT FK_Decisiones_Expediciones FOREIGN KEY (IdExpedicion)
            REFERENCES dbo.Expediciones(IdExpedicion) ON DELETE CASCADE
    );
END;
GO

IF OBJECT_ID(N'dbo.BitacoraMisiones', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.BitacoraMisiones (
        IdBitacora INT IDENTITY(1,1) PRIMARY KEY,
        IdExpedicion INT NULL,
        NombreMision NVARCHAR(80) NOT NULL DEFAULT 'Operación Umbral de Eos',
        Desenlace NVARCHAR(60) NOT NULL,
        Resumen NVARCHAR(500) NOT NULL,
        PuntuacionTotal INT NOT NULL,
        OxigenoFinal INT NOT NULL,
        CascoFinal INT NOT NULL,
        DatosFinales INT NOT NULL,
        FechaFinalizacion DATETIME2 NOT NULL DEFAULT SYSDATETIME(),
        CONSTRAINT FK_Bitacora_Expediciones FOREIGN KEY (IdExpedicion)
            REFERENCES dbo.Expediciones(IdExpedicion) ON DELETE SET NULL
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.Cadetes WHERE NombreCadete = N'Cadete Vance')
BEGIN
    INSERT INTO dbo.Cadetes (NombreCadete, Rango)
    VALUES (N'Cadete Vance', N'Cadete de Exploración');
END;
GO
