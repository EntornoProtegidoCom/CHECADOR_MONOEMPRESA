using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace ChecadorWeb.Tests.Web;

public partial class ChecarWebTests(ChecadorWebFactory factory) : IClassFixture<ChecadorWebFactory>
{
    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    [Fact]
    public async Task Modulo_de_marcaje_es_publico_y_habilita_solo_la_camara_propia()
    {
        var r = await factory.Cliente().GetAsync("/Checar");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("camera=(self)", r.Headers.GetValues("Permissions-Policy").Single());

        var login = await factory.Cliente().GetAsync("/Account/Login");
        Assert.Contains("camera=()", login.Headers.GetValues("Permissions-Policy").Single());
    }

    [Fact]
    public async Task Marcaje_sin_token_antifalsificacion_es_rechazado()
    {
        var r = await factory.Cliente().PostAsJsonAsync("/Checar?handler=Marcar", new { idTrabajador = 1, pin = "1234", fotoBase64 = "AAAA" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Theory]
    [InlineData(0, "1234", "AAAA")]
    [InlineData(1, "12ab", "AAAA")]
    [InlineData(1, "1234", "")]
    public async Task Marcaje_con_datos_invalidos_responde_400_sin_consultar_la_base(int id, string pin, string foto)
    {
        var cliente = factory.Cliente();
        var html = await cliente.GetStringAsync("/Checar");
        var token = TokenRegex().Match(html).Groups[1].Value;
        Assert.NotEmpty(token);

        using var peticion = new HttpRequestMessage(HttpMethod.Post, "/Checar?handler=Marcar")
        {
            Content = JsonContent.Create(new { idTrabajador = id, pin, fotoBase64 = foto }),
        };
        peticion.Headers.Add("RequestVerificationToken", token);
        var r = await cliente.SendAsync(peticion);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
