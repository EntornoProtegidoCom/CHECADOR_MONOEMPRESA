-- ============================================================
-- Script: Creación de la tabla MM_TRABAJADOR_INCAPACIDADES
-- Módulo: Incapacidades / bajas médicas por colaborador
-- Contrato compartido con ChecadorWeb, ChecadorAPI y ChecadorDesktop.
--   RamoIncapacidad : 1 = Enfermedad General | 2 = Riesgo de Trabajo | 3 = Maternidad
--   TipoCertificado : 1 = Inicial | 2 = Subsecuente | 3 = Única | 4 = Recaída
--   Estatus         : 1 = Activa | 0 = Cancelada (baja lógica)
--   DiasIncapacidad : columna calculada (días naturales, inclusive)
--   RutaArchivo     : reservada; sin uso en esta fase
-- ============================================================
USE [DB_CHECADOR_ENT]
GO

SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF OBJECT_ID(N'dbo.MM_TRABAJADOR_INCAPACIDADES', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MM_TRABAJADOR_INCAPACIDADES
    (
        ID                int          IDENTITY(1,1) NOT NULL,
        IDTrabajador      int          NOT NULL,
        FolioIncapacidad  varchar(50)  NULL,
        RamoIncapacidad   tinyint      NOT NULL CONSTRAINT DF_MM_INCAPACIDADES_Ramo DEFAULT (1),
        TipoCertificado   tinyint      NULL     CONSTRAINT DF_MM_INCAPACIDADES_Tipo DEFAULT (1),
        FechaInicio       date         NOT NULL,
        FechaFin          date         NOT NULL,
        DiasIncapacidad   AS (DATEDIFF(day, FechaInicio, FechaFin) + 1),
        Diagnostico       varchar(250) NULL,
        RutaArchivo       varchar(500) NULL,
        Estatus           bit          NOT NULL CONSTRAINT DF_MM_INCAPACIDADES_Estatus DEFAULT (1),
        create_time       datetime     NOT NULL CONSTRAINT DF_MM_INCAPACIDADES_create DEFAULT (getdate()),
        Create_ID_USUARIO varchar(25)  NULL,
        update_time       datetime     NOT NULL CONSTRAINT DF_MM_INCAPACIDADES_update DEFAULT (getdate()),
        Update_ID_USUARIO varchar(25)  NULL,

        CONSTRAINT PK_MM_TRABAJADOR_INCAPACIDADES PRIMARY KEY CLUSTERED (ID ASC),
        CONSTRAINT FK_MM_INCAPACIDADES_TRABAJADOR FOREIGN KEY (IDTrabajador)
            REFERENCES dbo.MM_TRABAJADORES (IDTrabajador),
        CONSTRAINT CK_MM_INCAPACIDADES_Fechas CHECK (FechaFin >= FechaInicio),
        CONSTRAINT CK_MM_INCAPACIDADES_Ramo CHECK (RamoIncapacidad IN (1, 2, 3)),
        CONSTRAINT CK_MM_INCAPACIDADES_Tipo CHECK (TipoCertificado IS NULL OR TipoCertificado IN (1, 2, 3, 4))
    ) ON [PRIMARY];

    CREATE NONCLUSTERED INDEX IX_MM_TRABAJADOR_INCAPACIDADES_Consulta
        ON dbo.MM_TRABAJADOR_INCAPACIDADES (IDTrabajador, FechaInicio, FechaFin, Estatus);

    PRINT 'Tabla dbo.MM_TRABAJADOR_INCAPACIDADES creada exitosamente.';
END
ELSE
BEGIN
    PRINT 'La tabla dbo.MM_TRABAJADOR_INCAPACIDADES ya existe en la base de datos.';
END
GO
