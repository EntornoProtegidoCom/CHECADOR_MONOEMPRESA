using System.Text.RegularExpressions;

namespace ChecadorWeb.Tests.Web;

/// <summary>
/// Los tres formularios de Horarios/Editar comparten página. Se envía contra un empleado inexistente para llegar al
/// servicio sin escribir en la BD: el mensaje del servicio prueba que el formulario no fue bloqueado por la
/// validación de los modelos de los otros formularios.
/// </summary>
public partial class HorariosEditarPostTests(ChecadorWebFactory factory) : IClassFixture<ChecadorWebFactory>
{
    [SkippableTheory]
    [InlineData("GuardarIncapacidad", "NuevaIncapacidad")]
    [InlineData("GuardarVacaciones", "NuevaVacacion")]
    public async Task Cada_formulario_llega_al_servicio_sin_ser_bloqueado_por_los_demas(string handler, string modelo)
    {
        Skip.IfNot(ChecadorWebFactory.HayBaseDatos, "Sin acceso a la base de datos de pruebas.");
        var cliente = factory.Cliente(perfil: 1);
        var html = await (await cliente.GetAsync("/Horarios/Editar/2")).Content.ReadAsStringAsync();
        var token = TokenRegex().Match(html).Groups[1].Value;

        var r = await cliente.PostAsync($"/Horarios/Editar/999999?handler={handler}",
            new FormUrlEncodedContent([
                new("__RequestVerificationToken", token),
                new($"{modelo}.FechaInicio", "2031-01-06"),
                new($"{modelo}.FechaFin", "2031-01-08"),
                new($"{modelo}.RamoIncapacidad", "1"),
            ]));

        var cuerpo = await r.Content.ReadAsStringAsync();
        Assert.Contains("El empleado especificado no existe.", cuerpo);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();
}
