using System.Net;
using System.Text.RegularExpressions;
using ChecadorWeb.Models;
using ChecadorWeb.Services;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ChecadorWeb.Tests.Web;

public class MarcajesExcelTests(ChecadorWebFactory factory) : IClassFixture<ChecadorWebFactory>
{
    private static readonly DateOnly Lunes = new(2026, 10, 5);

    private static HorarioDiarioFila Fila(int id, string nombre, DateOnly fecha, EstadoDia estado = EstadoDia.Normal,
        TimeOnly? entrada = null, TimeOnly? salida = null, TimeSpan? total = null, string observacion = "Registro completo") =>
        new(id, nombre, fecha, entrada, null, null, salida, "PC&Uno", total, estado, observacion);

    [Fact]
    public async Task Descarga_conserva_los_filtros_y_genera_una_fila_por_empleado_y_fecha()
    {
        var servicio = new MarcajesPrueba();
        using var app = ConServicio(servicio);
        using var cliente = Cliente(app);
        var html = await cliente.GetStringAsync(
            "/Marcajes?Desde=2026-10-01&Hasta=2026-10-31&Trabajador=Jos%C3%A9&Tipo=1&Equipo=PC%26Uno&Pagina=2&Tamano=10");
        var enlace = Regex.Matches(html, "<a\\b[^>]*href=\"([^\"]+)\"[^>]*>")
            .Select(m => WebUtility.HtmlDecode(m.Groups[1].Value))
            .Single(url => url.Contains("handler=Excel"));
        var parametros = QueryHelpers.ParseQuery(new Uri(cliente.BaseAddress!, enlace).Query);
        Assert.Equal("2026-10-01", parametros["Desde"].ToString());
        Assert.Equal("2026-10-31", parametros["Hasta"].ToString());
        Assert.Equal("José", parametros["Trabajador"].ToString());
        Assert.Equal("PC&Uno", parametros["Equipo"].ToString());
        Assert.False(parametros.ContainsKey("Pagina"));
        Assert.False(parametros.ContainsKey("Tamano"));

        var respuesta = await cliente.GetAsync(enlace);
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            respuesta.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", respuesta.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Contains("marcajes_2026-10-01_2026-10-31.xlsx", respuesta.Content.Headers.ContentDisposition.ToString());
        Assert.True(respuesta.Headers.CacheControl!.NoStore);

        using var libro = Abrir(await respuesta.Content.ReadAsByteArrayAsync());
        var hoja = libro.Worksheet("Marcajes");
        Assert.Equal(HorarioDiarioExcel.Encabezados.Length, hoja.LastColumnUsed()!.ColumnNumber());
        Assert.Equal(26, hoja.LastRowUsed()!.RowNumber());
        Assert.Equal(new DateOnly(2026, 10, 1), servicio.FiltroExportado!.Desde);
        Assert.Equal(new DateOnly(2026, 10, 31), servicio.FiltroExportado.Hasta);
        Assert.Equal("José", servicio.FiltroExportado.Trabajador);
        Assert.Equal("PC&Uno", servicio.FiltroExportado.Equipo);
    }

    [Fact]
    public async Task Excel_tiene_encabezados_horizontales_sin_correo_ni_foto_y_columnas_autoajustadas()
    {
        var bytes = await DescargarAsync(
        [
            Fila(7, "Pérez López José", Lunes, entrada: new(8, 0), salida: new(16, 0), total: new(8, 0, 0)) with
            {
                SalidaComer = new TimeOnly(13, 0), EntradaComer = new TimeOnly(13, 0),
            },
        ]);
        using var libro = Abrir(bytes);
        var hoja = libro.Worksheet("Marcajes");
        var encabezados = Enumerable.Range(1, 11).Select(c => hoja.Cell(1, c).GetString()).ToArray();
        Assert.Equal(new[]
        {
            "IdTrabajador", "Empleado", "Fecha", "Dia", "Entrada", "Salida a comer", "Entrada de comer",
            "Salida", "Equipo", "Total de horas trabajadas", "Estatus / Observación del Día",
        }, encabezados);
        Assert.DoesNotContain("Correo", encabezados);
        Assert.DoesNotContain("Foto", encabezados);

        Assert.Equal("7", hoja.Cell(2, 1).GetString());
        Assert.Equal("Pérez López José", hoja.Cell(2, 2).GetString());
        Assert.Equal("05/10/2026", hoja.Cell(2, 3).GetFormattedString());
        Assert.Equal("Lunes", hoja.Cell(2, 4).GetString());
        Assert.Equal(8 * 3600, Segundos(hoja.Cell(2, 5)));
        Assert.Equal(13 * 3600, Segundos(hoja.Cell(2, 6)));
        Assert.Equal(16 * 3600, Segundos(hoja.Cell(2, 8)));
        Assert.Equal("PC&Uno", hoja.Cell(2, 9).GetString());
        Assert.Equal(8 * 3600, Segundos(hoja.Cell(2, 10)));
        Assert.Equal("HH:mm:ss", hoja.Cell(2, 5).Style.NumberFormat.Format);
        Assert.Equal("[hh]:mm:ss", hoja.Cell(2, 10).Style.NumberFormat.Format);
        Assert.Equal("Registro completo", hoja.Cell(2, 11).GetString());
        Assert.All(new[] { 2, 7, 10, 11 }, c => Assert.True(hoja.Column(c).Width > 8.43, $"columna {c} sin autoajuste"));
        Assert.True(hoja.Column(11).Width > hoja.Column(4).Width);
    }

    [Fact]
    public async Task Festivos_y_vacaciones_muestran_leyenda_y_fondo_distinto_sin_contar_como_falta()
    {
        var bytes = await DescargarAsync(
        [
            Fila(1, "Ana", Lunes, EstadoDia.Festivo, observacion: "FESTIVO"),
            Fila(1, "Ana", Lunes.AddDays(1), EstadoDia.Vacaciones, observacion: "VACACIONES"),
            Fila(1, "Ana", Lunes.AddDays(2), EstadoDia.SinRegistro, observacion: "SIN REGISTRO"),
        ]);
        using var libro = Abrir(bytes);
        var hoja = libro.Worksheet("Marcajes");
        foreach (var (fila, leyenda) in new[] { (2, "FESTIVO"), (3, "VACACIONES") })
        {
            Assert.Equal(leyenda, hoja.Cell(fila, 5).GetString());
            Assert.Equal(leyenda, hoja.Cell(fila, 8).GetString());
            Assert.Equal(leyenda, hoja.Cell(fila, 11).GetString());
            Assert.True(ConFondo(hoja.Cell(fila, 1)));
            Assert.NotEqual(XLColor.Red, hoja.Cell(fila, 10).Style.Fill.BackgroundColor);
        }
        Assert.NotEqual(hoja.Cell(2, 1).Style.Fill.BackgroundColor, hoja.Cell(3, 1).Style.Fill.BackgroundColor);
        Assert.Equal("", hoja.Cell(4, 5).GetString());
        Assert.Equal("SIN REGISTRO", hoja.Cell(4, 11).GetString());
        Assert.False(ConFondo(hoja.Cell(4, 1)));
    }

    [Fact]
    public async Task Incapacidad_muestra_leyenda_y_fondo_naranja_sin_semaforo_rojo()
    {
        var bytes = await DescargarAsync(
        [
            Fila(1, "Ana", Lunes, EstadoDia.Incapacidad, observacion: "INCAPACIDAD", total: new TimeSpan(2, 0, 0)),
            Fila(1, "Ana", Lunes.AddDays(1), EstadoDia.Vacaciones, observacion: "VACACIONES"),
        ]);
        using var libro = Abrir(bytes);
        var hoja = libro.Worksheet("Marcajes");
        Assert.Equal("INCAPACIDAD", hoja.Cell(2, 5).GetString());
        Assert.Equal("INCAPACIDAD", hoja.Cell(2, 8).GetString());
        Assert.Equal("INCAPACIDAD", hoja.Cell(2, 11).GetString());
        Assert.Equal(XLColor.FromHtml("#FCE4D6").Color.ToArgb(), hoja.Cell(2, 1).Style.Fill.BackgroundColor.Color.ToArgb());
        Assert.NotEqual(XLColor.FromHtml("#FF0000").Color.ToArgb(), hoja.Cell(2, 10).Style.Fill.BackgroundColor.Color.ToArgb());
        Assert.NotEqual(hoja.Cell(2, 1).Style.Fill.BackgroundColor, hoja.Cell(3, 1).Style.Fill.BackgroundColor);
    }

    [Theory]
    [InlineData(7, 49, 59, true)]
    [InlineData(7, 50, 0, false)]
    [InlineData(8, 0, 0, false)]
    [InlineData(8, 10, 0, false)]
    [InlineData(8, 10, 1, true)]
    public async Task Total_de_horas_se_pinta_de_rojo_fuera_de_0750_a_0810(int h, int m, int s, bool rojo)
    {
        var bytes = await DescargarAsync([Fila(1, "Ana", Lunes, total: new TimeSpan(h, m, s))]);
        using var libro = Abrir(bytes);
        var fondo = libro.Worksheet("Marcajes").Cell(2, 10).Style.Fill.BackgroundColor;
        Assert.Equal(rojo, fondo.Color.ToArgb() == XLColor.FromHtml("#FF0000").Color.ToArgb());
    }

    [Theory]
    [InlineData("=SUM(1,2)")]
    [InlineData("+123")]
    [InlineData("@SUM(1,2)")]
    [InlineData("<equipo>&\"uno\"")]
    public async Task Excel_no_interpreta_el_contenido_de_las_celdas_como_formulas(string texto)
    {
        var bytes = await DescargarAsync([Fila(1, texto, Lunes) with { Equipo = texto }]);
        using var libro = Abrir(bytes);
        var hoja = libro.Worksheet("Marcajes");
        Assert.False(hoja.Cell(2, 2).HasFormula);
        Assert.False(hoja.Cell(2, 9).HasFormula);
        Assert.Equal(texto, hoja.Cell(2, 2).GetString());
        Assert.Equal(texto, hoja.Cell(2, 9).GetString());
    }

    [Fact]
    public async Task Sin_resultados_descarga_solo_encabezados()
    {
        using var libro = Abrir(await DescargarAsync([]));
        var hoja = libro.Worksheet("Marcajes");
        Assert.Equal(1, hoja.LastRowUsed()!.RowNumber());
        Assert.Equal("IdTrabajador", hoja.Cell(1, 1).GetString());
    }

    [Fact]
    public async Task Vista_separa_fecha_hora_e_identificador_y_no_muestra_ip()
    {
        using var app = ConServicio(new MarcajesPrueba
        {
            Marcajes =
            [
                new(1, new DateTime(2026, 10, 1, 8, 5, 6), 1, 7, "Nombre Completo",
                    "PC", "192.0.2.123", false, true, null),
            ],
        });
        using var cliente = Cliente(app);
        var html = await cliente.GetStringAsync("/Marcajes");
        var encabezados = Regex.Matches(html, "<th scope=\"col\">([^<]+)</th>")
            .Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(new[] { "IdTrabajador", "Empleado", "Fecha", "Hora", "Tipo", "Equipo", "Correo", "Foto" },
            encabezados);
        Assert.Contains("<td data-label=\"Fecha\">01/10/2026</td>", html);
        Assert.Contains("<td data-label=\"Hora\">08:05:06</td>", html);
        Assert.DoesNotContain("data-label=\"IP\"", html);
        Assert.DoesNotContain("192.0.2.123", html);
    }

    [Fact]
    public async Task Error_de_consulta_muestra_mensaje_y_no_descarga_un_excel_incompleto()
    {
        using var app = ConServicio(new MarcajesPrueba { Fallar = true });
        using var cliente = Cliente(app);
        var respuesta = await cliente.GetAsync("/Marcajes?handler=Excel");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, respuesta.StatusCode);
        Assert.Null(respuesta.Content.Headers.ContentDisposition);
        Assert.Contains("No fue posible consultar", await respuesta.Content.ReadAsStringAsync());
    }

    private async Task<byte[]> DescargarAsync(List<HorarioDiarioFila> filas)
    {
        using var app = ConServicio(new MarcajesPrueba { Filas = filas });
        using var cliente = Cliente(app);
        var respuesta = await cliente.GetAsync("/Marcajes?handler=Excel");
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        return await respuesta.Content.ReadAsByteArrayAsync();
    }

    private static XLWorkbook Abrir(byte[] bytes) => new(new MemoryStream(bytes));

    private static long Segundos(IXLCell celda) => (long)Math.Round(celda.GetTimeSpan().TotalSeconds);

    private static bool ConFondo(IXLCell celda) => celda.Style.Fill.PatternType != XLFillPatternValues.None;

    private WebApplicationFactory<Program> ConServicio(MarcajesPrueba servicio) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMarcajeService>();
            services.AddSingleton<IMarcajeService>(servicio);
        }));

    private static HttpClient Cliente(WebApplicationFactory<Program> app)
    {
        var cliente = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false,
        });
        cliente.DefaultRequestHeaders.Add(ChecadorWebFactory.HeaderPerfil, "4");
        cliente.DefaultRequestHeaders.Add(ChecadorWebFactory.HeaderUsuario, "prueba.excel");
        return cliente;
    }

    private sealed class MarcajesPrueba : IMarcajeService
    {
        public List<HorarioDiarioFila> Filas { get; init; } = Enumerable.Range(1, 25)
            .Select(i => Fila(i, "José", new DateOnly(2026, 10, 1))).ToList();
        public List<MarcajeFila> Marcajes { get; init; } = [];
        public bool Fallar { get; init; }
        public MarcajeFiltro? FiltroExportado { get; private set; }

        public Task<PaginaResultado<MarcajeFila>> BuscarAsync(MarcajeFiltro filtro, CancellationToken ct = default)
        {
            var pagina = Paginacion.NormalizarPagina(filtro.Pagina);
            var tamano = Paginacion.NormalizarTamano(filtro.Tamano);
            return Task.FromResult(new PaginaResultado<MarcajeFila>
            {
                Elementos = Marcajes.Skip((pagina - 1) * tamano).Take(tamano).ToList(),
                Pagina = pagina, TamanoPagina = tamano, Total = Marcajes.Count,
            });
        }

        public Task<List<MarcajeFila>> ExportarAsync(MarcajeFiltro filtro, CancellationToken ct = default) =>
            Task.FromResult(Marcajes);

        public Task<List<HorarioDiarioFila>> ExportarHorarioDiarioAsync(MarcajeFiltro filtro, CancellationToken ct = default)
        {
            if (Fallar) throw new InvalidOperationException("Fallo de prueba");
            FiltroExportado = filtro;
            return Task.FromResult(Filas);
        }

        public Task<byte[]?> ObtenerFotoAsync(int id, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
