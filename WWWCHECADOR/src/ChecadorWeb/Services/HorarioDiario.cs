namespace ChecadorWeb.Services;

public enum EstadoDia { Normal, SinRegistro, Festivo, Vacaciones, Incapacidad }

public sealed record EmpleadoActivo(int Id, string Nombre);

public sealed record MarcajeBasico(int IdTrabajador, DateTime Hora, short Tipo, string? Equipo);

public sealed record PeriodoVacaciones(int IdTrabajador, DateOnly Inicio, DateOnly Fin);

public sealed record PeriodoIncapacidad(int IdTrabajador, DateOnly Inicio, DateOnly Fin);

/// <summary>Una fila del reporte horizontal: un empleado en una fecha.</summary>
public sealed record HorarioDiarioFila(
    int IdTrabajador,
    string Empleado,
    DateOnly Fecha,
    TimeOnly? Entrada,
    TimeOnly? SalidaComer,
    TimeOnly? EntradaComer,
    TimeOnly? Salida,
    string? Equipo,
    TimeSpan? TotalHoras,
    EstadoDia Estado,
    string Observacion)
{
    private static readonly string[] NombresDia =
        ["Domingo", "Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado"];

    public string Dia => NombresDia[(int)Fecha.DayOfWeek];
    public bool TieneMarcajes => Entrada is not null || SalidaComer is not null || EntradaComer is not null || Salida is not null;
}

/// <summary>
/// Combina empleado × fecha (LEFT JOIN desde los empleados hacia los marcajes del día) y clasifica cada día:
/// incapacidad, festivo, vacaciones, registro normal o sin registro. Incapacidades, festivos y vacaciones nunca cuentan como falta.
/// Sábados y domingos no se incluyen en el reporte.
/// </summary>
public static class HorarioDiarioBuilder
{
    public const string TextoFestivo = "FESTIVO";
    public const string TextoVacaciones = "VACACIONES";
    public const string TextoIncapacidad = "INCAPACIDAD";
    public const string TextoSinRegistro = "SIN REGISTRO";

    public static List<HorarioDiarioFila> Construir(
        IEnumerable<EmpleadoActivo> empleados,
        IEnumerable<MarcajeBasico> marcajes,
        IReadOnlySet<DateOnly> festivos,
        IEnumerable<PeriodoVacaciones> vacaciones,
        DateOnly desde,
        DateOnly hasta,
        IEnumerable<PeriodoIncapacidad>? incapacidades = null)
    {
        var marcajesPorDia = marcajes
            .GroupBy(m => (m.IdTrabajador, Fecha: DateOnly.FromDateTime(m.Hora)))
            .ToDictionary(g => g.Key, g => g.ToList());
        var vacacionesPorEmpleado = vacaciones
            .GroupBy(v => v.IdTrabajador)
            .ToDictionary(g => g.Key, g => g.ToList());
        var incapacidadesPorEmpleado = (incapacidades ?? [])
            .GroupBy(i => i.IdTrabajador)
            .ToDictionary(g => g.Key, g => g.ToList());

        var filas = new List<HorarioDiarioFila>();
        foreach (var empleado in empleados.OrderBy(e => e.Id))
        {
            vacacionesPorEmpleado.TryGetValue(empleado.Id, out var periodos);
            incapacidadesPorEmpleado.TryGetValue(empleado.Id, out var periodosMedicos);
            for (var fecha = desde; fecha <= hasta; fecha = fecha.AddDays(1))
            {
                if (fecha.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;

                marcajesPorDia.TryGetValue((empleado.Id, fecha), out var delDia);
                var enVacaciones = periodos?.Any(p => fecha >= p.Inicio && fecha <= p.Fin) == true;
                var enIncapacidad = periodosMedicos?.Any(p => fecha >= p.Inicio && fecha <= p.Fin) == true;
                filas.Add(CrearFila(empleado, fecha, delDia, festivos.Contains(fecha), enVacaciones, enIncapacidad));
            }
        }

        return filas;
    }

    private static HorarioDiarioFila CrearFila(
        EmpleadoActivo empleado, DateOnly fecha, List<MarcajeBasico>? marcajes, bool festivo, bool vacaciones, bool incapacidad)
    {
        var entrada = Hora(marcajes, 1, mayor: false);
        var salidaComer = Hora(marcajes, 2, mayor: false);
        var entradaComer = Hora(marcajes, 3, mayor: false);
        var salida = Hora(marcajes, 4, mayor: true);
        var equipo = marcajes is null
            ? null
            : string.Join(", ", marcajes.OrderBy(m => m.Hora).Select(m => m.Equipo)
                .Where(e => !string.IsNullOrWhiteSpace(e)).Distinct(StringComparer.OrdinalIgnoreCase));
        var total = CalcularHoras(entrada, salidaComer, entradaComer, salida);
        var hayMarcajes = marcajes is { Count: > 0 };

        // Prioridad: incapacidad > festivo > vacaciones > registro normal > sin registro.
        var (estado, observacion) = (incapacidad, festivo, vacaciones, hayMarcajes) switch
        {
            (true, _, _, _) => (EstadoDia.Incapacidad, TextoIncapacidad),
            (_, true, _, _) => (EstadoDia.Festivo, TextoFestivo),
            (_, _, true, _) => (EstadoDia.Vacaciones, TextoVacaciones),
            (_, _, _, true) => (EstadoDia.Normal, ObservarRegistro(entrada, salida, total)),
            _ => (EstadoDia.SinRegistro, TextoSinRegistro),
        };
        if (estado is EstadoDia.Incapacidad or EstadoDia.Festivo or EstadoDia.Vacaciones && hayMarcajes)
            observacion += " (con marcajes)";

        return new HorarioDiarioFila(empleado.Id, empleado.Nombre, fecha, entrada, salidaComer, entradaComer,
            salida, string.IsNullOrEmpty(equipo) ? null : equipo, total, estado, observacion);
    }

    private static TimeOnly? Hora(List<MarcajeBasico>? marcajes, short tipo, bool mayor)
    {
        var horas = marcajes?.Where(m => m.Tipo == tipo).Select(m => m.Hora).ToList();
        if (horas is not { Count: > 0 }) return null;
        return TimeOnly.FromDateTime(mayor ? horas.Max() : horas.Min());
    }

    /// <summary>(Salida - Entrada) - (Entrada de comer - Salida a comer). Requiere Entrada y Salida válidas.</summary>
    public static TimeSpan? CalcularHoras(TimeOnly? entrada, TimeOnly? salidaComer, TimeOnly? entradaComer, TimeOnly? salida)
    {
        if (entrada is null || salida is null || salida < entrada) return null;
        var total = salida.Value - entrada.Value;
        if (salidaComer is not null && entradaComer is not null && entradaComer >= salidaComer)
            total -= entradaComer.Value - salidaComer.Value;
        return total < TimeSpan.Zero ? null : total;
    }

    private static string ObservarRegistro(TimeOnly? entrada, TimeOnly? salida, TimeSpan? total) =>
        total is not null ? "Registro completo"
        : entrada is not null && salida is not null ? "Marcajes inconsistentes"
        : "Registro incompleto";
}
