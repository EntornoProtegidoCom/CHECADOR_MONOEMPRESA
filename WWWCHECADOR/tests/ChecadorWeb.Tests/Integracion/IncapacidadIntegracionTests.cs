using ChecadorWeb.Models;
using ChecadorWeb.Services;
using ChecadorWeb.Tests.Web;
using Microsoft.EntityFrameworkCore;

namespace ChecadorWeb.Tests.Integracion;

/// <summary>Pruebas contra DB_CHECADOR_ENT en transacción revertida: ningún cambio persiste.</summary>
public class IncapacidadIntegracionTests
{
    private static readonly DateOnly Lunes = new(2030, 10, 7);

    private static void RequiereBd() => Skip.IfNot(ChecadorWebFactory.HayBaseDatos, "Sin acceso a la base de datos de pruebas.");

    [SkippableFact]
    public async Task Registrar_incapacidad_persiste_calcula_dias_y_descuenta_vacaciones_traslapadas()
    {
        RequiereBd();
        await using var c = await ContextoRevertido.CrearAsync();
        var idTrabajador = await c.Db.MM_TRABAJADOREs.Select(t => t.IDTrabajador).FirstAsync();
        var vacaciones = new VacacionService(c.Db, c.Auditoria);
        var incapacidades = new IncapacidadService(c.Db, c.Auditoria);

        var rv = await vacaciones.RegistrarAsync(idTrabajador,
            new VacacionAlta { FechaInicio = Lunes, FechaFin = Lunes.AddDays(6) }, ContextoRevertido.Actor);
        Assert.True(rv.Exitoso, rv.Mensaje);

        var ri = await incapacidades.RegistrarAsync(idTrabajador, new IncapacidadAlta
        {
            FechaInicio = Lunes.AddDays(2),
            FechaFin = Lunes.AddDays(9),
            RamoIncapacidad = 1,
            TipoCertificado = 1,
            FolioIncapacidad = "QA-001",
            Diagnostico = "Prueba",
        }, ContextoRevertido.Actor);
        Assert.True(ri.Exitoso, ri.Mensaje);
        Assert.Contains("3 día(s) hábil(es)", ri.Mensaje);

        var fila = Assert.Single(await incapacidades.ListarPorTrabajadorAsync(idTrabajador), i => i.FolioIncapacidad == "QA-001");
        Assert.Equal(8, fila.DiasIncapacidad);
        Assert.True(fila.Estatus);

        var vac = Assert.Single(await vacaciones.ListarPorTrabajadorAsync(idTrabajador), v => v.FechaInicio == Lunes);
        Assert.Equal(7, vac.DiasTomados);
        Assert.Equal(3, vac.DiasDescontados);
    }
}
