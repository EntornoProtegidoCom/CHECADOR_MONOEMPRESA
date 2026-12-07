-- ============================================================
-- Script: MM_TRABAJADOR_VACACIONES.DiasTomados pasa a columna calculada
-- Criterio: días naturales inclusive (igual que MM_TRABAJADOR_INCAPACIDADES.DiasIncapacidad).
-- El valor capturado manualmente se conserva en DiasTomadosLegacy (sin uso en la aplicación).
-- Idempotente: si DiasTomados ya es calculada no hace nada.
-- Ejecutar ANTES de desplegar la versión de ChecadorWeb que lo trata como derivado.
-- ============================================================
USE [DB_CHECADOR_ENT]
GO

SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF EXISTS (SELECT 1 FROM sys.columns
           WHERE object_id = OBJECT_ID(N'dbo.MM_TRABAJADOR_VACACIONES') AND name = N'DiasTomados' AND is_computed = 0)
BEGIN
    BEGIN TRANSACTION;

    DECLARE @sql nvarchar(max) = N'';

    -- Defaults y checks que dependan de la columna manual
    SELECT @sql += N'ALTER TABLE dbo.MM_TRABAJADOR_VACACIONES DROP CONSTRAINT ' + QUOTENAME(dc.name) + N';' + CHAR(10)
    FROM sys.default_constraints dc
    JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
    WHERE dc.parent_object_id = OBJECT_ID(N'dbo.MM_TRABAJADOR_VACACIONES') AND c.name = N'DiasTomados';

    SELECT @sql += N'ALTER TABLE dbo.MM_TRABAJADOR_VACACIONES DROP CONSTRAINT ' + QUOTENAME(cc.name) + N';' + CHAR(10)
    FROM sys.check_constraints cc
    WHERE cc.parent_object_id = OBJECT_ID(N'dbo.MM_TRABAJADOR_VACACIONES') AND cc.definition LIKE N'%DiasTomados%';

    IF @sql <> N'' EXEC sys.sp_executesql @sql;

    EXEC sys.sp_rename N'dbo.MM_TRABAJADOR_VACACIONES.DiasTomados', N'DiasTomadosLegacy', N'COLUMN';

    EXEC sys.sp_executesql N'ALTER TABLE dbo.MM_TRABAJADOR_VACACIONES ALTER COLUMN DiasTomadosLegacy int NULL;';
    EXEC sys.sp_executesql N'ALTER TABLE dbo.MM_TRABAJADOR_VACACIONES ADD DiasTomados AS (DATEDIFF(day, FechaInicio, FechaFin) + 1);';

    COMMIT TRANSACTION;
    PRINT 'DiasTomados ahora es columna calculada; el valor manual quedó en DiasTomadosLegacy.';
END
ELSE
BEGIN
    PRINT 'DiasTomados ya es columna calculada o la tabla no existe; sin cambios.';
END
GO

-- Verificación: filas históricas cuyo valor manual difiere del calculado (informativo)
IF COL_LENGTH(N'dbo.MM_TRABAJADOR_VACACIONES', N'DiasTomadosLegacy') IS NOT NULL
    EXEC sys.sp_executesql N'SELECT ID, IDTrabajador, FechaInicio, FechaFin, DiasTomadosLegacy, DiasTomados
        FROM dbo.MM_TRABAJADOR_VACACIONES WHERE DiasTomadosLegacy <> DiasTomados;';
GO
