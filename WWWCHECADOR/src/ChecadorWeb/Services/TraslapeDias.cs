namespace ChecadorWeb.Services;

public static class TraslapeDias
{
    /// <summary>
    /// Días hábiles (lunes a viernes, mismo criterio del reporte) en que dos rangos inclusivos coinciden.
    /// </summary>
    public static int DiasHabiles(DateOnly inicioA, DateOnly finA, DateOnly inicioB, DateOnly finB)
    {
        var desde = inicioA > inicioB ? inicioA : inicioB;
        var hasta = finA < finB ? finA : finB;
        var dias = 0;
        for (var d = desde; d <= hasta; d = d.AddDays(1))
        {
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) dias++;
        }
        return dias;
    }
}
