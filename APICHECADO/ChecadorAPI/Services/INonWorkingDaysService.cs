using ChecadorAPI.Models.DTOs;

namespace ChecadorAPI.Services;

public interface INonWorkingDaysService
{
    Task<ApiResponseDto<NonWorkingDaysResponseDto>> GetNonWorkingDaysAsync(
        int idTrabajador,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken);
}
