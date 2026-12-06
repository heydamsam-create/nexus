-- NEXUS: clave de idempotencia para resultados finales.
-- Migración aditiva: conserva las filas existentes y no actualiza registros históricos.
-- Aplicar una sola vez o volver a ejecutar de forma segura en NexusDB_Prueba.

USE [NexusDB_Prueba];
GO

IF OBJECT_ID(N'dbo.BitacoraMisiones', N'U') IS NULL
BEGIN
    THROW 51000, 'No existe dbo.BitacoraMisiones. Aplique primero el esquema actual de NexusDB_Prueba.', 1;
END;
GO

IF COL_LENGTH(N'dbo.BitacoraMisiones', N'IdResultadoCliente') IS NULL
BEGIN
    ALTER TABLE dbo.BitacoraMisiones
        ADD IdResultadoCliente UNIQUEIDENTIFIER NULL;
END;
GO

SET QUOTED_IDENTIFIER ON;
GO

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.BitacoraMisiones')
      AND name = N'UX_BitacoraMisiones_IdResultadoCliente'
)
BEGIN
    CREATE UNIQUE NONCLUSTERED INDEX UX_BitacoraMisiones_IdResultadoCliente
        ON dbo.BitacoraMisiones (IdResultadoCliente)
        WHERE IdResultadoCliente IS NOT NULL;
END;
GO

IF NOT EXISTS
(
    SELECT 1
    FROM sys.columns c
    INNER JOIN sys.types t ON c.user_type_id = t.user_type_id
    WHERE c.object_id = OBJECT_ID(N'dbo.BitacoraMisiones')
      AND c.name = N'IdResultadoCliente'
      AND t.name = N'uniqueidentifier'
      AND c.is_nullable = 1
)
BEGIN
    THROW 51001, 'IdResultadoCliente existe con una definición incompatible.', 1;
END;
GO

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes i
    WHERE i.object_id = OBJECT_ID(N'dbo.BitacoraMisiones')
      AND i.name = N'UX_BitacoraMisiones_IdResultadoCliente'
      AND i.type = 2
      AND i.is_unique = 1
      AND i.is_disabled = 0
      AND i.has_filter = 1
      AND REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
              UPPER(i.filter_definition), N'[', N''), N']', N''),
              N'(', N''), N')', N''), N' ', N''), NCHAR(9), N'')
          = N'IDRESULTADOCLIENTEISNOTNULL'
      AND
      (
          SELECT COUNT(*)
          FROM sys.index_columns ic
          WHERE ic.object_id = i.object_id
            AND ic.index_id = i.index_id
            AND ic.key_ordinal > 0
      ) = 1
      AND EXISTS
      (
          SELECT 1
          FROM sys.index_columns ic
          INNER JOIN sys.columns c
              ON c.object_id = ic.object_id
             AND c.column_id = ic.column_id
          WHERE ic.object_id = i.object_id
            AND ic.index_id = i.index_id
            AND ic.key_ordinal = 1
            AND c.name = N'IdResultadoCliente'
      )
)
BEGIN
    THROW 51002, 'UX_BitacoraMisiones_IdResultadoCliente debe ser un índice UNIQUE NONCLUSTERED habilitado con una única clave IdResultadoCliente y filtro IdResultadoCliente IS NOT NULL.', 1;
END;
GO
