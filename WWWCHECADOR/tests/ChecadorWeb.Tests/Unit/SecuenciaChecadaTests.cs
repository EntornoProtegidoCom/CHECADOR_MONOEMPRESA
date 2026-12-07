using ChecadorWeb.Services;

namespace ChecadorWeb.Tests.Unit;

public class SecuenciaChecadaTests
{
    [Theory]
    [InlineData(null, true, 1)]
    [InlineData(null, false, 1)]
    [InlineData(1, true, 2)]
    [InlineData(2, true, 3)]
    [InlineData(3, true, 4)]
    [InlineData(1, false, 4)]
    public void Asigna_el_tipo_segun_el_ultimo_marcaje_del_dia(int? ultimo, bool tieneComida, int esperado)
    {
        Assert.Equal((short)esperado, SecuenciaChecada.Siguiente((short?)ultimo, tieneComida));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Tras_la_salida_no_hay_mas_marcajes(bool tieneComida)
    {
        Assert.Null(SecuenciaChecada.Siguiente(4, tieneComida));
    }

    [Fact]
    public void Foto_debe_ser_jpeg_y_no_exceder_el_maximo()
    {
        Assert.NotNull(ChecadaService.ValidarFoto(null, 100));
        Assert.NotNull(ChecadaService.ValidarFoto([], 100));
        Assert.NotNull(ChecadaService.ValidarFoto([0x89, 0x50, 0x4E, 0x47], 100));
        Assert.NotNull(ChecadaService.ValidarFoto(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, 3));
        Assert.Null(ChecadaService.ValidarFoto([0xFF, 0xD8, 0xFF, 0xE0], 100));
    }
}
