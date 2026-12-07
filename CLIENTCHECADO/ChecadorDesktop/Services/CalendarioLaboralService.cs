using ChecadorDesktop.Data;

namespace ChecadorDesktop.Services;

public enum MotivoDiaNoLaborable
{
    Ninguno,
    FinDeSemana,
    Festivo,
    Vacaciones,
    Incapacidad
}

public sealed record EvaluacionDiaLaboral(
    bool EsLaborable,
    MotivoDiaNoLaborable Motivo,
    string? Detalle)
{
    /// <summary>Texto para mostrar al usuario cuando el marcaje no está permitido.</summary>
    public string MensajeMarcaje => Motivo switch
    {
        MotivoDiaNoLaborable.FinDeSemana => "No se permiten marcajes los sábados ni domingos.",
        MotivoDiaNoLaborable.Festivo => $"No se permiten marcajes en día festivo{(string.IsNullOrWhiteSpace(Detalle) ? "." : $": {Detalle}.")}",
        MotivoDiaNoLaborable.Vacaciones => $"No se permiten marcajes durante su periodo de vacaciones{(string.IsNullOrWhiteSpace(Detalle) ? "." : $" ({Detalle}).")}",
        MotivoDiaNoLaborable.Incapacidad => $"No se permiten marcajes durante su periodo de incapacidad{(string.IsNullOrWhiteSpace(Detalle) ? "." : $" ({Detalle}).")}",
        _ => string.Empty
    };

    /// <summary>Descripción breve para bitácora.</summary>
    public string MotivoLog => Motivo switch
    {
        MotivoDiaNoLaborable.FinDeSemana => "fin de semana",
        MotivoDiaNoLaborable.Festivo => $"día festivo ({Detalle})",
        MotivoDiaNoLaborable.Vacaciones => $"vacaciones ({Detalle})",
        MotivoDiaNoLaborable.Incapacidad => $"incapacidad ({Detalle})",
        _ => "laborable"
    };
}

/// <summary>
/// Punto único para decidir si una fecha es laborable para un trabajador:
/// fin de semana, día festivo (oficial o no), periodo de vacaciones o incapacidad.
/// Usa el calendario almacenado en el caché local, por lo que funciona sin conexión.
/// Si el calendario aún no se ha sincronizado, solo se excluyen los fines de semana.
/// </summary>
public class CalendarioLaboralService
{
    private readonly SQLiteRepository _repository;

    public CalendarioLaboralService(SQLiteRepository repository)
    {
        _repository = repository;
    }

    public EvaluacionDiaLaboral Evaluar(DateTime fecha, int idTrabajador)
    {
        if (fecha.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            return new EvaluacionDiaLaboral(false, MotivoDiaNoLaborable.FinDeSemana, null);
        }

        var festivo = _repository.ObtenerDiaFestivo(fecha);
        if (festivo != null)
        {
            return new EvaluacionDiaLaboral(false, MotivoDiaNoLaborable.Festivo, festivo.Descripcion);
        }

        var vacacion = _repository.ObtenerVacacionVigente(idTrabajador, fecha);
        if (vacacion != null)
        {
            string rango = $"del {vacacion.FechaInicio:dd/MM/yyyy} al {vacacion.FechaFin:dd/MM/yyyy}";
            return new EvaluacionDiaLaboral(false, MotivoDiaNoLaborable.Vacaciones,             rango);
        }

                    var incapacidad = _repository.ObtenerIncapacidadVigente(idTrabajador, fecha);
        if (incapacidad != null)
        {
            string rango = $"del {incapacidad.FechaInicio:dd/MM/yyyy} al {incapacidad.FechaFin:dd/MM/yyyy}";
            return new EvaluacionDiaLaboral(false, MotivoDiaNoLaborable.Incapacidad, rango);
        }

        return new EvaluacionDiaLaboral(true, MotivoDiaNoLaborable.Ninguno, null);
    }
}
