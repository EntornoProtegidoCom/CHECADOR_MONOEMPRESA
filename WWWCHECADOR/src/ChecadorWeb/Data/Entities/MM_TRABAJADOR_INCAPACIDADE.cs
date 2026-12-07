using System;
using System.Collections.Generic;

namespace ChecadorWeb.Data.Entities;

public partial class MM_TRABAJADOR_INCAPACIDADE
{
    public int ID { get; set; }

    public int IDTrabajador { get; set; }

    public string? FolioIncapacidad { get; set; }

    public byte RamoIncapacidad { get; set; } = 1;

    public byte? TipoCertificado { get; set; } = 1;

    public DateTime FechaInicio { get; set; }

    public DateTime FechaFin { get; set; }

    /// <summary>Columna calculada por SQL Server (días naturales, inclusive).</summary>
    public int? DiasIncapacidad { get; set; }

    public string? Diagnostico { get; set; }

    /// <summary>Reservada; sin uso en esta fase.</summary>
    public string? RutaArchivo { get; set; }

    public bool Estatus { get; set; } = true;

    public DateTime create_time { get; set; } = DateTime.Now;

    public string? Create_ID_USUARIO { get; set; }

    public DateTime update_time { get; set; } = DateTime.Now;

    public string? Update_ID_USUARIO { get; set; }

    public virtual MM_TRABAJADORE IDTrabajadorNavigation { get; set; } = null!;
}
