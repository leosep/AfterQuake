using AfterQuake.Application.DTOs;

namespace AfterQuake.Application.Interfaces;

public interface IPersonReportService
{
    Task<PersonReportDto?> GetByIdAsync(Guid id);
    Task<PagedResult<PersonReportDto>> SearchAsync(PersonSearchDto search, int page = 1, int pageSize = 20);
    Task<IReadOnlyList<PersonReportDto>> GetPotentialMatchesAsync(string name);
    Task<PersonReportDto> CreateAsync(CreatePersonReportDto dto, string? userId = null, string? photoUrl = null);
    /// <returns>false if the report does not exist or is no longer active.</returns>
    Task<bool> ReportFoundAsync(ReportFoundDto dto, string? userId = null);
    Task<int> GetActiveMissingCountAsync();
    Task<int> GetFoundCountAsync();
}
