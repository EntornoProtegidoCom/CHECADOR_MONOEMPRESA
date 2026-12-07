using ChecadorWeb.Infrastructure;
using ClosedXML.Excel;

namespace ChecadorWeb.Services;

public static class HorarioDiarioExcel
{
    public static readonly string[] Encabezados =
    [
        "IdTrabajador", "Empleado", "Fecha", "Dia", "Entrada", "Salida a comer", "Entrada de comer",
        "Salida", "Equipo", "Total de horas trabajadas", "Estatus / Observación del Día",
    ];

    public static readonly TimeSpan JornadaMinima = new(7, 50, 0);
    public static readonly TimeSpan JornadaMaxima = new(8, 10, 0);

    private const int ColHoraInicial = 5;
    private const int ColTotal = 10;
    private static readonly XLColor Festivo = XLColor.FromHtml("#D9D9D9");
    private static readonly XLColor Vacaciones = XLColor.FromHtml("#DDEBF7");
    private static readonly XLColor Incapacidad = XLColor.FromHtml("#FCE4D6");
    private static readonly XLColor Rojo = XLColor.FromHtml("#FF0000");

    public static byte[] Generar(IReadOnlyList<HorarioDiarioFila> filas, CancellationToken ct = default)
    {
        using var libro = new XLWorkbook();
        var hoja = libro.Worksheets.Add("Marcajes");

        for (var c = 0; c < Encabezados.Length; c++)
            hoja.Cell(1, c + 1).Value = Encabezados[c];
        var encabezado = hoja.Range(1, 1, 1, Encabezados.Length);
        encabezado.Style.Font.Bold = true;
        encabezado.Style.Font.FontColor = XLColor.White;
        encabezado.Style.Fill.BackgroundColor = XLColor.FromHtml("#1F4E78");

        var fila = 2;
        foreach (var f in filas)
        {
            ct.ThrowIfCancellationRequested();
            hoja.Cell(fila, 1).Value = f.IdTrabajador;
            hoja.Cell(fila, 2).Value = f.Empleado;
            hoja.Cell(fila, 3).Value = f.Fecha.ToDateTime(TimeOnly.MinValue);
            hoja.Cell(fila, 4).Value = f.Dia;
            Hora(hoja.Cell(fila, 5), f.Entrada, f);
            Hora(hoja.Cell(fila, 6), f.SalidaComer, f);
            Hora(hoja.Cell(fila, 7), f.EntradaComer, f);
            Hora(hoja.Cell(fila, 8), f.Salida, f);
            hoja.Cell(fila, 9).Value = f.Equipo ?? "";
            if (f.TotalHoras is { } total)
            {
                var celda = hoja.Cell(fila, ColTotal);
                celda.Value = total;
                celda.Style.NumberFormat.Format = FormatoDuracion.Excel;
                if (f.Estado == EstadoDia.Normal && (total > JornadaMaxima || total < JornadaMinima))
                {
                    celda.Style.Fill.BackgroundColor = Rojo;
                    celda.Style.Font.FontColor = XLColor.White;
                }
            }
            hoja.Cell(fila, 11).Value = f.Observacion;
            Estilizar(hoja, fila, f.Estado);
            fila++;
        }

        hoja.Range(2, 3, Math.Max(fila - 1, 2), 3).Style.NumberFormat.Format = "dd/MM/yyyy";
        hoja.Range(1, 1, Math.Max(fila - 1, 1), Encabezados.Length).SetAutoFilter();
        hoja.SheetView.FreezeRows(1);
        hoja.Columns().AdjustToContents();

        using var archivo = new MemoryStream();
        libro.SaveAs(archivo);
        return archivo.ToArray();
    }

    private static void Hora(IXLCell celda, TimeOnly? hora, HorarioDiarioFila f)
    {
        if (hora is { } h)
        {
            celda.Value = h.ToTimeSpan();
            celda.Style.NumberFormat.Format = "HH:mm:ss";
        }
        else if (f.Estado is EstadoDia.Festivo or EstadoDia.Vacaciones or EstadoDia.Incapacidad)
        {
            celda.Value = Leyenda(f.Estado);
        }
    }

    private static string Leyenda(EstadoDia estado) => estado switch
    {
        EstadoDia.Festivo => HorarioDiarioBuilder.TextoFestivo,
        EstadoDia.Incapacidad => HorarioDiarioBuilder.TextoIncapacidad,
        _ => HorarioDiarioBuilder.TextoVacaciones,
    };

    private static void Estilizar(IXLWorksheet hoja, int fila, EstadoDia estado)
    {
        if (estado is not (EstadoDia.Festivo or EstadoDia.Vacaciones or EstadoDia.Incapacidad)) return;

        var rango = hoja.Range(fila, 1, fila, Encabezados.Length);
        rango.Style.Fill.BackgroundColor = estado switch
        {
            EstadoDia.Festivo => Festivo,
            EstadoDia.Incapacidad => Incapacidad,
            _ => Vacaciones,
        };
        rango.Style.Font.Italic = true;
        hoja.Range(fila, ColHoraInicial, fila, 8).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
    }
}
