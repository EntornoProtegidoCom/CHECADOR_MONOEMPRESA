using System.ComponentModel.DataAnnotations;

namespace ChecadorWeb.Models;

public enum RamoIncapacidad : byte
{
    EnfermedadGeneral = 1,
    RiesgoTrabajo = 2,
    Maternidad = 3,
}

public enum TipoCertificado : byte
{
    Inicial = 1,
    Subsecuente = 2,
    Unica = 3,
    Recaida = 4,
}

public static class EtiquetasIncapacidad
{
    public static string Ramo(byte ramo) => (RamoIncapacidad)ramo switch
    {
        RamoIncapacidad.EnfermedadGeneral => "Enfermedad General",
        RamoIncapacidad.RiesgoTrabajo => "Riesgo de Trabajo",
        RamoIncapacidad.Maternidad => "Maternidad",
        _ => "—",
    };

    public static string Certificado(byte? tipo) => tipo is null ? "—" : (TipoCertificado)tipo switch
    {
        TipoCertificado.Inicial => "Inicial",
        TipoCertificado.Subsecuente => "Subsecuente",
        TipoCertificado.Unica => "Única",
        TipoCertificado.Recaida => "Recaída",
        _ => "—",
    };
}

public sealed record IncapacidadFila(
    int Id,
    int IdTrabajador,
    string? FolioIncapacidad,
    byte RamoIncapacidad,
    byte? TipoCertificado,
    DateOnly FechaInicio,
    DateOnly FechaFin,
    int DiasIncapacidad,
    string? Diagnostico,
    bool Estatus,
    DateTime CreateTime,
    string? CreateUsuario,
    DateTime UpdateTime,
    string? UpdateUsuario);

public sealed class IncapacidadAlta
{
    [Required(ErrorMessage = "La fecha de inicio es obligatoria.")]
    [Display(Name = "Fecha de inicio")]
    public DateOnly? FechaInicio { get; set; }

    [Required(ErrorMessage = "La fecha de fin es obligatoria.")]
    [Display(Name = "Fecha de fin")]
    public DateOnly? FechaFin { get; set; }

    [Required(ErrorMessage = "El ramo de la incapacidad es obligatorio.")]
    [Range(1, 3, ErrorMessage = "Ramo de incapacidad no válido.")]
    [Display(Name = "Ramo")]
    public byte? RamoIncapacidad { get; set; } = 1;

    [Range(1, 4, ErrorMessage = "Tipo de certificado no válido.")]
    [Display(Name = "Tipo de certificado")]
    public byte? TipoCertificado { get; set; } = 1;

    [StringLength(50, ErrorMessage = "Máximo {1} caracteres.")]
    [Display(Name = "Folio")]
    public string? FolioIncapacidad { get; set; }

    [StringLength(250, ErrorMessage = "Máximo {1} caracteres.")]
    [Display(Name = "Diagnóstico / Observaciones")]
    public string? Diagnostico { get; set; }
}
