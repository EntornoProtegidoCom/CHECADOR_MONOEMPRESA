using System.Data;
using System.Data.Common;
using System.Globalization;
using ChecadorAPI.Data;
using ChecadorAPI.Models.DTOs;

namespace ChecadorAPI.Services;

public sealed class NonWorkingDaysService(ISqlConnectionFactory dbFactory) : INonWorkingDaysService
{
    public async Task<ApiResponseDto<NonWorkingDaysResponseDto>> GetNonWorkingDaysAsync(
        int idTrabajador,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        await using var connection = (DbConnection)dbFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        await using (var workerCommand = connection.CreateCommand())
        {
            workerCommand.CommandText = """
                SELECT status
                FROM dbo.MM_TRABAJADORES
                WHERE IDTrabajador = @idTrabajador
                """;
            AddParameter(workerCommand, "@idTrabajador", DbType.Int32, idTrabajador);

            await using var workerReader = await workerCommand.ExecuteReaderAsync(cancellationToken);
            if (!await workerReader.ReadAsync(cancellationToken) ||
                workerReader["status"] is DBNull ||
                !Convert.ToBoolean(workerReader["status"], CultureInfo.InvariantCulture))
            {
                return ApiResponseDto<NonWorkingDaysResponseDto>.Warning("El trabajador no existe o esta inactivo.");
            }
        }

        var holidays = await GetHolidaysAsync(connection, from, to, cancellationToken);
        var vacations = await GetVacationsAsync(connection, idTrabajador, from, to, cancellationToken);
        var disabilities = await GetDisabilitiesAsync(connection, idTrabajador, from, to, cancellationToken);
        var data = new NonWorkingDaysResponseDto(from, to, holidays, vacations, disabilities);
        return ApiResponseDto<NonWorkingDaysResponseDto>.Ok(data, "Dias no laborables obtenidos correctamente.");
    }

    private static async Task<IReadOnlyList<NonWorkingHolidayDto>> GetHolidaysAsync(
        DbConnection connection,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ID, Fecha, Descripcion, EsOficial
            FROM dbo.MM_DIAS_FESTIVOS
            WHERE Estatus = 1
              AND Fecha >= @from
              AND Fecha <= @to
            ORDER BY Fecha, ID
            """;
        AddParameter(command, "@from", DbType.Date, from.ToDateTime(TimeOnly.MinValue));
        AddParameter(command, "@to", DbType.Date, to.ToDateTime(TimeOnly.MinValue));

        var holidays = new List<NonWorkingHolidayDto>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            holidays.Add(new NonWorkingHolidayDto(
                Convert.ToInt32(reader["ID"], CultureInfo.InvariantCulture),
                ReadDate(reader["Fecha"]),
                reader["Descripcion"] is DBNull ? null : Convert.ToString(reader["Descripcion"], CultureInfo.InvariantCulture),
                Convert.ToBoolean(reader["EsOficial"], CultureInfo.InvariantCulture)));
        }

        return holidays;
    }

    private static async Task<IReadOnlyList<NonWorkingVacationDto>> GetVacationsAsync(
        DbConnection connection,
        int idTrabajador,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ID, FechaInicio, FechaFin, Observaciones
            FROM dbo.MM_TRABAJADOR_VACACIONES
            WHERE IDTrabajador = @idTrabajador
              AND Estatus = 1
              AND FechaInicio <= @to
              AND FechaFin >= @from
            ORDER BY FechaInicio, FechaFin, ID
            """;
        AddParameter(command, "@idTrabajador", DbType.Int32, idTrabajador);
        AddParameter(command, "@from", DbType.Date, from.ToDateTime(TimeOnly.MinValue));
        AddParameter(command, "@to", DbType.Date, to.ToDateTime(TimeOnly.MinValue));

        var vacations = new List<NonWorkingVacationDto>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            vacations.Add(new NonWorkingVacationDto(
                Convert.ToInt32(reader["ID"], CultureInfo.InvariantCulture),
                ReadDate(reader["FechaInicio"]),
                ReadDate(reader["FechaFin"]),
                reader["Observaciones"] is DBNull ? null : Convert.ToString(reader["Observaciones"], CultureInfo.InvariantCulture)));
        }

        return vacations;
    }

    private static async Task<IReadOnlyList<NonWorkingDisabilityDto>> GetDisabilitiesAsync(
        DbConnection connection,
        int idTrabajador,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ID, FechaInicio, FechaFin
            FROM dbo.MM_TRABAJADOR_INCAPACIDADES
            WHERE IDTrabajador = @idTrabajador
              AND Estatus = 1
              AND FechaInicio <= @to
              AND FechaFin >= @from
            ORDER BY FechaInicio, FechaFin, ID
            """;
        AddParameter(command, "@idTrabajador", DbType.Int32, idTrabajador);
        AddParameter(command, "@from", DbType.Date, from.ToDateTime(TimeOnly.MinValue));
        AddParameter(command, "@to", DbType.Date, to.ToDateTime(TimeOnly.MinValue));

        var disabilities = new List<NonWorkingDisabilityDto>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            disabilities.Add(new NonWorkingDisabilityDto(
                Convert.ToInt32(reader["ID"], CultureInfo.InvariantCulture),
                ReadDate(reader["FechaInicio"]),
                ReadDate(reader["FechaFin"])));
        }

        return disabilities;
    }

    private static void AddParameter(DbCommand command, string name, DbType type, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static DateOnly ReadDate(object value) =>
        DateOnly.FromDateTime(Convert.ToDateTime(value, CultureInfo.InvariantCulture));
}
