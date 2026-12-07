using System.ComponentModel.DataAnnotations;
using ChecadorWeb.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace ChecadorWeb.Pages.Checar;

/// <summary>Módulo público de marcaje: solo requiere ID de trabajador, PIN y la fotografía de la cámara.</summary>
[EnableRateLimiting("checada")]
[RequestSizeLimit(2_000_000)]
public class IndexModel(IChecadaService checada, ILogger<IndexModel> logger) : PageModel
{
    public sealed class Solicitud
    {
        [Range(1, int.MaxValue, ErrorMessage = "Capture un ID de trabajador válido.")]
        public int IdTrabajador { get; set; }

        [Required(ErrorMessage = "Capture su PIN.")]
        [RegularExpression(@"^\d{1,9}$", ErrorMessage = "El PIN solo contiene números.")]
        public string Pin { get; set; } = string.Empty;

        [Required(ErrorMessage = "Es necesario tomar la fotografía.")]
        public string FotoBase64 { get; set; } = string.Empty;
    }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostMarcarAsync([FromBody] Solicitud? datos, CancellationToken ct)
    {
        if (datos is null || !ModelState.IsValid)
        {
            var mensaje = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrEmpty(m))
                ?? "Datos no válidos.";
            return Respuesta(new ResultadoChecada(false, mensaje), StatusCodes.Status400BadRequest);
        }

        byte[] foto;
        try
        {
            foto = Convert.FromBase64String(datos.FotoBase64);
        }
        catch (FormatException)
        {
            return Respuesta(new ResultadoChecada(false, "La fotografía no tiene un formato válido."), StatusCodes.Status400BadRequest);
        }

        try
        {
            var remota = HttpContext.Connection.RemoteIpAddress;
            var ip = (remota is { IsIPv4MappedToIPv6: true } ? remota.MapToIPv4() : remota)?.ToString();
            var r = await checada.RegistrarAsync(new SolicitudChecada(datos.IdTrabajador, int.Parse(datos.Pin), foto, ip), ct);
            return Respuesta(r);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Error inesperado al registrar la checada.");
            return Respuesta(new ResultadoChecada(false, "No fue posible registrar el marcaje en este momento. Intente de nuevo."),
                StatusCodes.Status500InternalServerError);
        }
    }

    private static JsonResult Respuesta(ResultadoChecada r, int estado = StatusCodes.Status200OK) =>
        new(r) { StatusCode = estado };
}
