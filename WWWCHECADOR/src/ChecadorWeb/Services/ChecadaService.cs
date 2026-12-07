using System.Data;
using System.Globalization;
using System.Xml.Linq;
using ChecadorWeb.Data;
using ChecadorWeb.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace ChecadorWeb.Services;

public sealed class ChecadaOptions
{
    public const string Seccion = "Checada";

    /// <summary>Valor de NBEquipo con el que se graban los marcajes hechos desde el sitio.</summary>
    public string NombreEquipo { get; set; } = "WEB";

    /// <summary>Intentos fallidos de ID/PIN permitidos por trabajador antes de bloquearlo temporalmente.</summary>
    public int MaxIntentosFallidos { get; set; } = 5;

    public int MinutosBloqueo { get; set; } = 15;

    /// <summary>Solicitudes por minuto y por IP al módulo (muchas personas pueden compartir la IP de una oficina).</summary>
    public int SolicitudesPorMinuto { get; set; } = 60;

    public int TamanoMaximoFotoBytes { get; set; } = 1_000_000;
}

public sealed record SolicitudChecada(int IdTrabajador, int Pin, byte[]? Foto, string? Ip);

public sealed record ResultadoChecada(
    bool Exitoso,
    string Mensaje,
    string? Tipo = null,
    string? Hora = null,
    string? Nombre = null);

public static class SecuenciaChecada
{
    public const short Entrada = 1;
    public const short SalidaComer = 2;
    public const short EntradaComer = 3;
    public const short Salida = 4;

    /// <summary>
    /// Siguiente tipo de marcaje según el último del día. Sin horario de comida (se requieren ambas horas)
    /// el segundo marcaje es la salida. Devuelve null cuando la jornada ya está completa.
    /// </summary>
    public static short? Siguiente(short? ultimoTipo, bool tieneComida) => ultimoTipo switch
    {
        null => Entrada,
        Entrada => tieneComida ? SalidaComer : Salida,
        SalidaComer => EntradaComer,
        EntradaComer => Salida,
        _ => null,
    };
}

public interface IChecadaService
{
    Task<ResultadoChecada> RegistrarAsync(SolicitudChecada solicitud, CancellationToken ct = default);
}

public sealed class ChecadaService(
    ChecadorDbContext db,
    IMemoryCache cache,
    IAuditoria auditoria,
    IOptionsMonitor<ChecadaOptions> opciones,
    ILogger<ChecadaService> logger) : IChecadaService
{
    private const string CredencialesInvalidas = "El ID de trabajador y/o el PIN no son correctos.";

    /// <summary>La columna MM_HORARIO.IPRegistro es varchar(20).</summary>
    private const int LongitudIp = 20;

    private static readonly object CandadoFallos = new();

    public async Task<ResultadoChecada> RegistrarAsync(SolicitudChecada solicitud, CancellationToken ct = default)
    {
        var cfg = opciones.CurrentValue;
        var id = solicitud.IdTrabajador;

        if (id <= 0 || solicitud.Pin <= 0)
            return new ResultadoChecada(false, CredencialesInvalidas);

        var errorFoto = ValidarFoto(solicitud.Foto, cfg.TamanoMaximoFotoBytes);
        if (errorFoto is not null) return new ResultadoChecada(false, errorFoto);

        if (EstaBloqueado(id, cfg, out var minutos))
        {
            await auditoria.RegistrarAsync(new EventoAuditoria("CHECADA", "MM_HORARIO", id.ToString(CultureInfo.InvariantCulture), false, "Bloqueado por intentos fallidos"), ct);
            return new ResultadoChecada(false, $"Demasiados intentos fallidos. Intente de nuevo en {minutos} minuto(s).");
        }

        // El tipo solo se determina después de validar el PIN para no exponer datos a quien no se identifica.
        var trabajador = await db.MM_TRABAJADOREs
            .Where(t => t.IDTrabajador == id && t.PIN == solicitud.Pin && t.status == true)
            .Select(t => new { t.HoraSalidaComida, t.HoraEntradaComida })
            .SingleOrDefaultAsync(ct);

        if (trabajador is null)
        {
            RegistrarFallo(id, cfg);
            await auditoria.RegistrarAsync(new EventoAuditoria("CHECADA", "MM_HORARIO", id.ToString(CultureInfo.InvariantCulture), false, "Credenciales inválidas"), ct);
            return new ResultadoChecada(false, CredencialesInvalidas);
        }
        cache.Remove(ClaveFallos(id));

        var ahora = await db.Database.SqlQueryRaw<DateTime>("SELECT GETDATE() AS [Value]").SingleAsync(ct);
        var inicioDia = ahora.Date;
        var ultimoTipo = await db.MM_HORARIOs
            .Where(h => h.IDTrabajador == id && h.Horaregistro >= inicioDia && h.Horaregistro < inicioDia.AddDays(1))
            .OrderByDescending(h => h.Horaregistro).ThenByDescending(h => h.ID)
            .Select(h => (short?)h.TipoRegistro)
            .FirstOrDefaultAsync(ct);

        var tieneComida = trabajador.HoraSalidaComida is not null && trabajador.HoraEntradaComida is not null;
        if (SecuenciaChecada.Siguiente(ultimoTipo, tieneComida) is not { } tipo)
            return new ResultadoChecada(false, "Ya registró su salida el día de hoy. No hay más marcajes por registrar.");

        var resultado = await EjecutarRegistroAsync(solicitud, tipo, cfg, ct);
        await auditoria.RegistrarAsync(new EventoAuditoria("CHECADA", "MM_HORARIO", id.ToString(CultureInfo.InvariantCulture),
            resultado.Exitoso, resultado.Exitoso ? resultado.Tipo : resultado.Mensaje), ct);
        return resultado;
    }

    public static string? ValidarFoto(byte[]? foto, int maximo)
    {
        if (foto is not { Length: > 0 }) return "Es necesario tomar la fotografía para registrar el marcaje.";
        if (foto.Length > maximo) return "La fotografía es demasiado grande.";
        if (foto.Length < 3 || foto[0] != 0xFF || foto[1] != 0xD8 || foto[2] != 0xFF) return "La fotografía no tiene un formato válido (JPEG).";
        return null;
    }

    private async Task<ResultadoChecada> EjecutarRegistroAsync(SolicitudChecada s, short tipo, ChecadaOptions cfg, CancellationToken ct)
    {
        var ip = s.Ip is { Length: > LongitudIp } ? s.Ip[..LongitudIp] : s.Ip;
        var xml = new XElement("root",
            new XElement("accion", "I"),
            new XElement("IDTrabajador", s.IdTrabajador),
            new XElement("PIN", s.Pin),
            new XElement("TipoRegistro", tipo),
            new XElement("IPRegistro", ip ?? string.Empty),
            new XElement("NBEquipo", cfg.NombreEquipo));

        try
        {
            await db.Database.OpenConnectionAsync(ct);
            try
            {
                var conexion = (SqlConnection)db.Database.GetDbConnection();
                await using var cmd = new SqlCommand("sp_registro_checador", conexion)
                {
                    CommandType = CommandType.StoredProcedure,
                    Transaction = (SqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction(),
                };
                cmd.Parameters.Add(new SqlParameter("@param", SqlDbType.NText) { Value = xml.ToString(SaveOptions.DisableFormatting) });
                cmd.Parameters.Add(new SqlParameter("@img_data", SqlDbType.Image) { Value = s.Foto });

                var ds = new DataSet();
                using var adaptador = new SqlDataAdapter(cmd);
                adaptador.Fill(ds);
                return InterpretarRespuesta(ds);
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Error al ejecutar sp_registro_checador para el trabajador {Id}.", s.IdTrabajador);
            return new ResultadoChecada(false, "No fue posible registrar el marcaje en este momento. Intente de nuevo.");
        }
    }

    public static ResultadoChecada InterpretarRespuesta(DataSet ds)
    {
        if (ds.Tables.Count == 0 || ds.Tables[0].Rows.Count == 0)
            return new ResultadoChecada(false, "No se recibió respuesta del registro. Intente de nuevo.");

        var fila = ds.Tables[0].Rows[0];
        var exito = Convert.ToInt32(fila["EXITO"], CultureInfo.InvariantCulture);
        var mensaje = ds.Tables[0].Columns.Contains("MENSAJE") ? fila["MENSAJE"]?.ToString() ?? string.Empty : string.Empty;

        if (exito != 1)
            return new ResultadoChecada(false, exito == 2 ? mensaje : "No fue posible registrar el marcaje. Intente de nuevo.");

        if (ds.Tables.Count < 2 || ds.Tables[1].Rows.Count == 0)
            return new ResultadoChecada(true, mensaje);

        var datos = ds.Tables[1].Rows[0];
        return new ResultadoChecada(true, mensaje,
            Tipo: datos["TipoRegistro"]?.ToString(),
            Hora: datos["Horaregistro"]?.ToString(),
            Nombre: datos["NombreCompleto"]?.ToString()?.Trim());
    }

    private static string ClaveFallos(int id) => $"checada:fallos:{id}";

    private bool EstaBloqueado(int id, ChecadaOptions cfg, out int minutosRestantes)
    {
        minutosRestantes = 0;
        if (!cache.TryGetValue(ClaveFallos(id), out Intentos? intentos) || intentos is null) return false;
        if (intentos.Fallos < Math.Max(1, cfg.MaxIntentosFallidos)) return false;
        minutosRestantes = Math.Max(1, (int)Math.Ceiling((intentos.Expira - DateTimeOffset.UtcNow).TotalMinutes));
        return true;
    }

    private void RegistrarFallo(int id, ChecadaOptions cfg)
    {
        var clave = ClaveFallos(id);
        lock (CandadoFallos)
        {
            var actual = cache.TryGetValue(clave, out Intentos? previo) && previo is not null ? previo : null;
            var expira = actual?.Expira ?? DateTimeOffset.UtcNow.AddMinutes(Math.Max(1, cfg.MinutosBloqueo));
            cache.Set(clave, new Intentos((actual?.Fallos ?? 0) + 1, expira), expira);
        }
    }

    private sealed record Intentos(int Fallos, DateTimeOffset Expira);
}
