using ChecadorWeb.Data;
using ChecadorWeb.Data.Entities;
using ChecadorWeb.Models;
using Microsoft.EntityFrameworkCore;

namespace ChecadorWeb.Services;

public interface IIncapacidadService
{
    Task<IReadOnlyList<IncapacidadFila>> ListarPorTrabajadorAsync(int idTrabajador, CancellationToken ct = default);
    Task<ResultadoOperacion> RegistrarAsync(int idTrabajador, IncapacidadAlta alta, string usuario, CancellationToken ct = default);
    Task<ResultadoOperacion> CancelarAsync(int idIncapacidad, int idTrabajador, string usuario, CancellationToken ct = default);
}

public sealed class IncapacidadService(ChecadorDbContext db, IAuditoria auditoria) : IIncapacidadService
{
    public const int DiasMaximosPorRegistro = 365;

    public async Task<IReadOnlyList<IncapacidadFila>> ListarPorTrabajadorAsync(int idTrabajador, CancellationToken ct = default)
    {
        return await db.MM_TRABAJADOR_INCAPACIDADEs.AsNoTracking()
            .Where(i => i.IDTrabajador == idTrabajador)
            .OrderByDescending(i => i.FechaInicio)
            .Select(i => new IncapacidadFila(
                i.ID,
                i.IDTrabajador,
                i.FolioIncapacidad,
                i.RamoIncapacidad,
                i.TipoCertificado,
                DateOnly.FromDateTime(i.FechaInicio),
                DateOnly.FromDateTime(i.FechaFin),
                i.DiasIncapacidad ?? 0,
                i.Diagnostico,
                i.Estatus,
                i.create_time,
                i.Create_ID_USUARIO,
                i.update_time,
                i.Update_ID_USUARIO))
            .ToListAsync(ct);
    }

    public async Task<ResultadoOperacion> RegistrarAsync(int idTrabajador, IncapacidadAlta alta, string usuario, CancellationToken ct = default)
    {
        if (alta.FechaInicio is not { } inicio || alta.FechaFin is not { } fin)
            return ResultadoOperacion.Fallo("Las fechas de inicio y fin son obligatorias.");

        if (fin < inicio)
            return ResultadoOperacion.Fallo("La fecha de fin no puede ser anterior a la fecha de inicio.");

        var dias = fin.DayNumber - inicio.DayNumber + 1;
        if (dias > DiasMaximosPorRegistro)
            return ResultadoOperacion.Fallo($"La incapacidad no puede exceder {DiasMaximosPorRegistro} días por registro.");

        var ramo = alta.RamoIncapacidad ?? (byte)RamoIncapacidad.EnfermedadGeneral;
        if (!Enum.IsDefined((RamoIncapacidad)ramo))
            return ResultadoOperacion.Fallo("El ramo de la incapacidad no es válido.");

        if (alta.TipoCertificado is { } tipo && !Enum.IsDefined((TipoCertificado)tipo))
            return ResultadoOperacion.Fallo("El tipo de certificado no es válido.");

        var existeTrabajador = await db.MM_TRABAJADOREs.AnyAsync(t => t.IDTrabajador == idTrabajador, ct);
        if (!existeTrabajador)
            return ResultadoOperacion.Fallo("El empleado especificado no existe.");

        var inicioDt = inicio.ToDateTime(TimeOnly.MinValue);
        var finDt = fin.ToDateTime(TimeOnly.MinValue);

        var solapada = await db.MM_TRABAJADOR_INCAPACIDADEs.AnyAsync(i =>
            i.IDTrabajador == idTrabajador &&
            i.Estatus &&
            i.FechaInicio <= finDt &&
            i.FechaFin >= inicioDt, ct);

        if (solapada)
            return ResultadoOperacion.Advertencia("Existe una incapacidad activa que se cruza o solapa con las fechas indicadas.");

        // Las vacaciones traslapadas se permiten: la incapacidad prevalece y esos días se descuentan de las vacaciones.
        var vacaciones = await db.MM_TRABAJADOR_VACACIONEs.AsNoTracking()
            .Where(v => v.IDTrabajador == idTrabajador && v.Estatus && v.FechaInicio <= finDt && v.FechaFin >= inicioDt)
            .Select(v => new { v.FechaInicio, v.FechaFin })
            .ToListAsync(ct);
        var diasDescontados = vacaciones.Sum(v => TraslapeDias.DiasHabiles(
            inicio, fin, DateOnly.FromDateTime(v.FechaInicio), DateOnly.FromDateTime(v.FechaFin)));

        var ahora = DateTime.Now;
        var entidad = new MM_TRABAJADOR_INCAPACIDADE
        {
            IDTrabajador = idTrabajador,
            FolioIncapacidad = string.IsNullOrWhiteSpace(alta.FolioIncapacidad) ? null : alta.FolioIncapacidad.Trim(),
            RamoIncapacidad = ramo,
            TipoCertificado = alta.TipoCertificado,
            FechaInicio = inicioDt,
            FechaFin = finDt,
            Diagnostico = string.IsNullOrWhiteSpace(alta.Diagnostico) ? null : alta.Diagnostico.Trim(),
            Estatus = true,
            create_time = ahora,
            Create_ID_USUARIO = usuario,
            update_time = ahora,
            Update_ID_USUARIO = usuario
        };

        db.MM_TRABAJADOR_INCAPACIDADEs.Add(entidad);
        await db.SaveChangesAsync(ct);

        // El diagnóstico es información médica: no se incluye en la bitácora.
        await auditoria.RegistrarAsync(new EventoAuditoria(
            "ALTA_INCAPACIDAD",
            "MM_TRABAJADOR_INCAPACIDADES",
            entidad.ID.ToString(),
            true,
            $"Trabajador={idTrabajador}; Rango={inicio:yyyy-MM-dd} al {fin:yyyy-MM-dd}; Dias={dias}; Ramo={ramo}; Folio={entidad.FolioIncapacidad}; VacacionesDescontadas={diasDescontados}"), ct);

        var mensaje = $"Incapacidad registrada exitosamente ({inicio:dd/MM/yyyy} al {fin:dd/MM/yyyy}).";
        if (diasDescontados > 0)
            mensaje += $" Se descontaron {diasDescontados} día(s) hábil(es) de vacaciones traslapadas.";
        return ResultadoOperacion.Ok(mensaje);
    }

    public async Task<ResultadoOperacion> CancelarAsync(int idIncapacidad, int idTrabajador, string usuario, CancellationToken ct = default)
    {
        // El contexto usa NoTracking por defecto; sin AsTracking SaveChanges no persistiría el cambio.
        var incapacidad = await db.MM_TRABAJADOR_INCAPACIDADEs.AsTracking()
            .SingleOrDefaultAsync(i => i.ID == idIncapacidad && i.IDTrabajador == idTrabajador, ct);

        if (incapacidad is null)
            return ResultadoOperacion.Fallo("La incapacidad no existe o no pertenece al empleado.");

        if (!incapacidad.Estatus)
            return ResultadoOperacion.Advertencia("La incapacidad ya se encontraba cancelada.");

        incapacidad.Estatus = false;
        incapacidad.update_time = DateTime.Now;
        incapacidad.Update_ID_USUARIO = usuario;

        await db.SaveChangesAsync(ct);

        await auditoria.RegistrarAsync(new EventoAuditoria(
            "CANCELAR_INCAPACIDAD",
            "MM_TRABAJADOR_INCAPACIDADES",
            idIncapacidad.ToString(),
            true,
            $"Trabajador={idTrabajador}; CanceladaPor={usuario}"), ct);

        return ResultadoOperacion.Ok("Incapacidad cancelada correctamente.");
    }
}
