using ChecadorWeb.Services;

namespace ChecadorWeb.Tests.Unit;

public class HorarioDiarioBuilderTests
{
    private static readonly DateOnly Lunes = new(2026, 10, 5);
    private static readonly EmpleadoActivo Ana = new(1, "Ana");
    private static readonly EmpleadoActivo Beto = new(2, "Beto");

    private static MarcajeBasico M(int id, DateOnly dia, short tipo, int h, int m, string? equipo = "PC1") =>
        new(id, dia.ToDateTime(new TimeOnly(h, m)), tipo, equipo);

    private static List<HorarioDiarioFila> Construir(
        IEnumerable<EmpleadoActivo> empleados, IEnumerable<MarcajeBasico> marcajes,
        IEnumerable<DateOnly>? festivos = null, IEnumerable<PeriodoVacaciones>? vacaciones = null, int dias = 1,
        IEnumerable<PeriodoIncapacidad>? incapacidades = null) =>
        HorarioDiarioBuilder.Construir(empleados, marcajes, (festivos ?? []).ToHashSet(), vacaciones ?? [],
            Lunes, Lunes.AddDays(dias - 1), incapacidades);

    [Fact]
    public void Incapacidad_tiene_prioridad_sobre_festivo_vacaciones_y_registro()
    {
        var inc = new PeriodoIncapacidad(1, Lunes, Lunes.AddDays(1));
        var vac = new PeriodoVacaciones(1, Lunes, Lunes.AddDays(2));
        var filas = Construir([Ana, Beto], [M(1, Lunes.AddDays(1), 1, 8, 0)], festivos: [Lunes], vacaciones: [vac],
            dias: 3, incapacidades: [inc]);

        var deAna = filas.Where(f => f.IdTrabajador == 1).ToList();
        Assert.Equal(new[] { EstadoDia.Incapacidad, EstadoDia.Incapacidad, EstadoDia.Vacaciones }, deAna.Select(f => f.Estado));
        Assert.Equal("INCAPACIDAD", deAna[0].Observacion);
        Assert.Equal("INCAPACIDAD (con marcajes)", deAna[1].Observacion);
        Assert.Equal(EstadoDia.Festivo, filas.Single(f => f.IdTrabajador == 2 && f.Fecha == Lunes).Estado);
    }

    [Fact]
    public void Dias_habiles_traslapados_excluyen_fines_de_semana_y_fuera_de_rango()
    {
        // Lunes 05/10/2026: vacaciones del lunes al lunes siguiente (6 hábiles), incapacidad del viernes al martes siguiente.
        var dias = TraslapeDias.DiasHabiles(Lunes, Lunes.AddDays(7), Lunes.AddDays(4), Lunes.AddDays(8));
        Assert.Equal(2, dias);
        Assert.Equal(0, TraslapeDias.DiasHabiles(Lunes, Lunes.AddDays(1), Lunes.AddDays(2), Lunes.AddDays(3)));
    }

    [Fact]
    public void Genera_una_fila_por_empleado_y_fecha_aunque_no_haya_marcajes()
    {
        var filas = Construir([Ana, Beto], [M(1, Lunes, 1, 8, 0)], dias: 3);
        Assert.Equal(6, filas.Count);
        Assert.Equal(EstadoDia.SinRegistro, filas.Single(f => f.IdTrabajador == 2 && f.Fecha == Lunes).Estado);
        Assert.Equal("SIN REGISTRO", filas.Single(f => f.IdTrabajador == 2 && f.Fecha == Lunes).Observacion);
    }

    [Fact]
    public void Calcula_horas_restando_la_comida_y_ubica_cada_tipo_en_su_columna()
    {
        var fila = Assert.Single(Construir([Ana],
        [
            M(1, Lunes, 1, 8, 0), M(1, Lunes, 2, 14, 0), M(1, Lunes, 3, 15, 0), M(1, Lunes, 4, 17, 0, "PC2"),
        ]));
        Assert.Equal(new TimeOnly(8, 0), fila.Entrada);
        Assert.Equal(new TimeOnly(14, 0), fila.SalidaComer);
        Assert.Equal(new TimeOnly(15, 0), fila.EntradaComer);
        Assert.Equal(new TimeOnly(17, 0), fila.Salida);
        Assert.Equal(new TimeSpan(8, 0, 0), fila.TotalHoras);
        Assert.Equal("PC1, PC2", fila.Equipo);
        Assert.Equal("Lunes", fila.Dia);
    }

    [Fact]
    public void Sin_comida_registrada_solo_resta_salida_menos_entrada()
    {
        var fila = Assert.Single(Construir([Ana], [M(1, Lunes, 1, 8, 0), M(1, Lunes, 4, 16, 30)]));
        Assert.Equal(new TimeSpan(8, 30, 0), fila.TotalHoras);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Sin_entrada_o_sin_salida_no_calcula_horas(short tipo)
    {
        var fila = Assert.Single(Construir([Ana], [M(1, Lunes, tipo, 9, 0)]));
        Assert.Null(fila.TotalHoras);
        Assert.Equal(EstadoDia.Normal, fila.Estado);
        Assert.Equal("Registro incompleto", fila.Observacion);
    }

    [Fact]
    public void Festivo_tiene_prioridad_sobre_vacaciones_y_registro()
    {
        var vac = new PeriodoVacaciones(1, Lunes.AddDays(-1), Lunes.AddDays(1));
        var fila = Assert.Single(Construir([Ana], [], festivos: [Lunes], vacaciones: [vac]));
        Assert.Equal(EstadoDia.Festivo, fila.Estado);
        Assert.Equal("FESTIVO", fila.Observacion);
    }

    [Fact]
    public void Vacaciones_aplican_solo_al_trabajador_y_dentro_del_rango_inclusivo()
    {
        var vac = new PeriodoVacaciones(1, Lunes.AddDays(1), Lunes.AddDays(2));
        var filas = Construir([Ana, Beto], [], vacaciones: [vac], dias: 4);
        Assert.Equal(
            new[] { EstadoDia.SinRegistro, EstadoDia.Vacaciones, EstadoDia.Vacaciones, EstadoDia.SinRegistro },
            filas.Where(f => f.IdTrabajador == 1).Select(f => f.Estado));
        Assert.All(filas.Where(f => f.IdTrabajador == 2), f => Assert.Equal(EstadoDia.SinRegistro, f.Estado));
    }

    [Fact]
    public void Festivo_o_vacaciones_con_marcajes_conserva_los_datos_y_lo_indica()
    {
        var fila = Assert.Single(Construir([Ana], [M(1, Lunes, 1, 8, 0), M(1, Lunes, 4, 16, 0)], festivos: [Lunes]));
        Assert.Equal(EstadoDia.Festivo, fila.Estado);
        Assert.Equal("FESTIVO (con marcajes)", fila.Observacion);
        Assert.Equal(new TimeOnly(8, 0), fila.Entrada);
    }

    [Fact]
    public void Excluye_sabados_y_domingos_aunque_tengan_marcajes_o_sean_festivos()
    {
        var sabado = Lunes.AddDays(5);
        var filas = HorarioDiarioBuilder.Construir([Ana], [M(1, sabado, 1, 8, 0)], new HashSet<DateOnly> { sabado.AddDays(1) },
            [], Lunes, Lunes.AddDays(7));
        Assert.Equal(6, filas.Count);
        Assert.DoesNotContain(filas, f => f.Fecha.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday);
    }
}
