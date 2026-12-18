using AfterQuake.Application.DTOs;

namespace AfterQuake.Application.Interfaces;

public interface IHelpRequestService
{
    Task<HelpRequestDto?> GetByIdAsync(Guid id);
    Task<IReadOnlyList<HelpRequestDto>> GetAllAsync();
    Task<IReadOnlyList<HelpRequestDto>> GetPendingAsync();
    Task<IReadOnlyList<HelpRequestDto>> GetUrgentAsync();
    Task<HelpRequestDto> CreateAsync(CreateHelpRequestDto dto, string? userId = null);
    /// <returns>false if the request or the volunteer does not exist.</returns>
    Task<bool> AssignAsync(Guid id, Guid volunteerId);
    Task ResolveAsync(Guid id, string? notes);
    Task<int> GetPendingCountAsync();
}
