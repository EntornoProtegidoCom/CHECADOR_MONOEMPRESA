namespace ChecadorAPI.Models.DTOs;

/// <summary>Festivos, vacaciones e incapacidades dentro de un intervalo inclusivo.</summary>
public sealed record NonWorkingDaysResponseDto(
    DateOnly Desde,
    DateOnly Hasta,
    IReadOnlyList<NonWorkingHolidayDto> Festivos,
    IReadOnlyList<NonWorkingVacationDto> Vacaciones,
    IReadOnlyList<NonWorkingDisabilityDto> Incapacidad);

/// <summary>Festivo activo dentro del intervalo consultado.</summary>
public sealed record NonWorkingHolidayDto(
    int Id,
    DateOnly Fecha,
    string? Descripcion,
    bool EsOficial);

/// <summary>Periodo vacacional activo asignado al trabajador consultado.</summary>
public sealed record NonWorkingVacationDto(
    int Id,
    DateOnly FechaInicio,
    DateOnly FechaFin,
    string? Observaciones);

/// <summary>Periodo de incapacidad activo asignado al trabajador consultado.</summary>
public sealed record NonWorkingDisabilityDto(
    int Id,
    DateOnly FechaInicio,
    DateOnly FechaFin);
