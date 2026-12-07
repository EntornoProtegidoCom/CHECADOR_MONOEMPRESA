using ChecadorWeb.Services;
using ChecadorWeb.Tests.Web;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ChecadorWeb.Tests.Integracion;

/// <summary>Módulo público de marcaje contra DB_CHECADOR_ENT (transacción revertida).</summary>
public class ChecadaIntegracionTests
{
    private const int Pin = 4321;
    private static readonly byte[] FotoJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];

    private static void RequiereBd() => Skip.IfNot(ChecadorWebFactory.HayBaseDatos, "Sin acceso a la base de datos de pruebas.");

    private static async Task<int> NuevoTrabajador(ContextoRevertido c, bool conComida)
    {
        var id = await c.Db.MM_TRABAJADOREs.Select(t => t.IDTrabajador).DefaultIfEmpty().MaxAsync() + 1;
        await c.EjecutarAsync(@"
INSERT INTO dbo.MM_TRABAJADORES (IDTrabajador, Nombre, ApellidoP, ApellidoM, PIN, Contrasena, status, HoraEntrada, HoraSalidaComida, HoraEntradaComida, HoraSalida)
VALUES (@id, 'QA', 'PRUEBA', 'CHECADA', @pin, 'URGL4321', 1, '08:00', @sc, @ec, '17:00')",
            new SqlParameter("@id", id), new SqlParameter("@pin", Pin),
            new SqlParameter("@sc", conComida ? "13:00" : DBNull.Value), new SqlParameter("@ec", conComida ? "14:00" : DBNull.Value));
        return id;
    }

    /// <summary>Marcaje previo con antigüedad suficiente para no activar la espera mínima del procedimiento.</summary>
    private static async Task MarcajePrevio(ContextoRevertido c, int id, short tipo, int minutosAtras)
    {
        var ahora = await c.EscalarAsync<DateTime>("SELECT GETDATE()");
        Skip.If(ahora.AddMinutes(-minutosAtras).Date != ahora.Date, "Muy cerca de la medianoche para esta prueba.");
        await c.EjecutarAsync("INSERT INTO dbo.MM_HORARIO (IDTrabajador, Horaregistro, TipoRegistro, NBEquipo) VALUES (@id, DATEADD(MINUTE, -@m, GETDATE()), @t, 'QA')",
            new SqlParameter("@id", id), new SqlParameter("@m", minutosAtras), new SqlParameter("@t", tipo));
    }

    private static SolicitudChecada Solicitud(int id, int pin = Pin) => new(id, pin, FotoJpeg, "10.0.0.5");

    [SkippableFact]
    public async Task Primer_marcaje_del_dia_es_entrada_y_guarda_foto_e_ip()
    {
        RequiereBd();
        await using var c = await ContextoRevertido.CrearAsync();
        var id = await NuevoTrabajador(c, conComida: true);

        var r = await c.CrearChecadas().RegistrarAsync(Solicitud(id));

        Assert.True(r.Exitoso, r.Mensaje);
        Assert.Equal("ENTRADA", r.Tipo);
        var h = await c.Db.MM_HORARIOs.SingleAsync(x => x.IDTrabajador == id);
        Assert.Equal(1, h.TipoRegistro);
        Assert.Equal("WEB", h.NBEquipo);
        Assert.Equal("10.0.0.5", h.IPRegistro);
        Assert.Equal(FotoJpeg, h.Foto);
        Assert.DoesNotContain(c.Auditoria.Eventos, e => (e.Detalle ?? "").Contains(Pin.ToString()));
    }

    [SkippableTheory]
    [InlineData(true, "SALIDA A COMER")]
    [InlineData(false, "SALIDA")]
    public async Task Segundo_marcaje_depende_de_si_el_trabajador_tiene_horario_de_comida(bool conComida, string esperado)
    {
        RequiereBd();
        await using var c = await ContextoRevertido.CrearAsync();
        var id = await NuevoTrabajador(c, conComida);
        await MarcajePrevio(c, id, 1, minutosAtras: 6);

        var r = await c.CrearChecadas().RegistrarAsync(Solicitud(id));

        Assert.True(r.Exitoso, r.Mensaje);
        Assert.Equal(esperado, r.Tipo);
    }

    [SkippableFact]
    public async Task Despues_de_la_salida_no_registra_mas_marcajes()
    {
        RequiereBd();
        await using var c = await ContextoRevertido.CrearAsync();
        var id = await NuevoTrabajador(c, conComida: false);
        await MarcajePrevio(c, id, 1, minutosAtras: 12);
        await MarcajePrevio(c, id, 4, minutosAtras: 6);

        var r = await c.CrearChecadas().RegistrarAsync(Solicitud(id));

        Assert.False(r.Exitoso);
        Assert.Equal(2, await c.Db.MM_HORARIOs.CountAsync(x => x.IDTrabajador == id));
    }

    [SkippableFact]
    public async Task Pin_incorrecto_se_rechaza_y_tras_los_intentos_permitidos_bloquea_incluso_el_pin_correcto()
    {
        RequiereBd();
        await using var c = await ContextoRevertido.CrearAsync();
        var id = await NuevoTrabajador(c, conComida: true);
        var servicio = c.CrearChecadas(new ChecadaOptions { MaxIntentosFallidos = 3 });

        for (var i = 0; i < 3; i++)
            Assert.False((await servicio.RegistrarAsync(Solicitud(id, pin: 1111))).Exitoso);

        var r = await servicio.RegistrarAsync(Solicitud(id));

        Assert.False(r.Exitoso);
        Assert.Contains("intentos", r.Mensaje);
        Assert.Empty(await c.Db.MM_HORARIOs.Where(x => x.IDTrabajador == id).ToListAsync());
    }

    [SkippableFact]
    public async Task Trabajador_inactivo_no_puede_marcar()
    {
        RequiereBd();
        await using var c = await ContextoRevertido.CrearAsync();
        var id = await NuevoTrabajador(c, conComida: true);
        await c.EjecutarAsync("UPDATE dbo.MM_TRABAJADORES SET status = 0 WHERE IDTrabajador = @id", new SqlParameter("@id", id));

        var r = await c.CrearChecadas().RegistrarAsync(Solicitud(id));

        Assert.False(r.Exitoso);
        Assert.Empty(await c.Db.MM_HORARIOs.Where(x => x.IDTrabajador == id).ToListAsync());
    }
}
