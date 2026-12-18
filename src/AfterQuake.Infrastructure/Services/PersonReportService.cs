using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using AfterQuake.Application.DTOs;
using AfterQuake.Application.Interfaces;
using AfterQuake.Domain.Entities;
using AfterQuake.Domain.Enumerations;
using AfterQuake.Domain.Interfaces;

namespace AfterQuake.Infrastructure.Services;

public class PersonReportService : IPersonReportService
{
    public const int MaxPageSize = 100;

    private readonly IUnitOfWork _uow;
    private readonly INotificationService _notificationService;
    private readonly ILogger<PersonReportService> _logger;

    public PersonReportService(IUnitOfWork uow, INotificationService notificationService, ILogger<PersonReportService>? logger = null)
    {
        _uow = uow;
        _notificationService = notificationService;
        _logger = logger ?? NullLogger<PersonReportService>.Instance;
    }

    public async Task<PersonReportDto?> GetByIdAsync(Guid id)
    {
        var repo = _uow.Repository<PersonReport>();
        var entity = await repo.GetByIdAsync(id);
        return entity is null ? null : MapToDto(entity);
    }

    public async Task<PagedResult<PersonReportDto>> SearchAsync(PersonSearchDto search, int page = 1, int pageSize = 20)
    {
        // Page 0, negative or huge values used to reach SQL as a negative OFFSET (500 error).
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        page = Math.Max(1, page);

        var repo = _uow.Repository<PersonReport>();
        var query = repo.Query();

        var text = search.Query?.Trim();
        if (!string.IsNullOrWhiteSpace(text))
            query = query.Where(p => p.MissingPersonName != null && p.MissingPersonName.Contains(text));

        var zone = search.ZoneCode?.Trim();
        if (!string.IsNullOrWhiteSpace(zone))
            query = query.Where(p => p.ZoneCode == zone);

        if (search.ReportType.HasValue)
            query = query.Where(p => p.ReportType == search.ReportType.Value);

        if (search.Status.HasValue)
            query = query.Where(p => p.Status == search.Status.Value);

        if (search.MinAge.HasValue)
            query = query.Where(p => p.Age >= search.MinAge.Value);

        if (search.MaxAge.HasValue)
            query = query.Where(p => p.Age <= search.MaxAge.Value);

        var total = await query.CountAsync();
        var lastPage = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        page = Math.Min(page, lastPage);

        var items = await query.OrderByDescending(p => p.ReportedAt)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

        return new PagedResult<PersonReportDto>
        {
            Items = items.Select(MapToDto).ToList(),
            TotalCount = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<IReadOnlyList<PersonReportDto>> GetPotentialMatchesAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return new List<PersonReportDto>();
        name = name.Trim();

        var repo = _uow.Repository<PersonReport>();
        var matches = await repo.Query()
            .Where(p => p.ReportType == PersonReportType.Missing &&
                        p.Status == PersonReportStatus.Active &&
                        p.MissingPersonName != null &&
                        p.MissingPersonName.Contains(name))
            .OrderByDescending(p => p.ReportedAt)
            .Take(50)
            .ToListAsync();

        return matches.Select(MapToDto).ToList();
    }

    public async Task<PersonReportDto> CreateAsync(CreatePersonReportDto dto, string? userId = null, string? photoUrl = null)
    {
        var entity = new PersonReport
        {
            ReportType = dto.ReportType,
            MissingPersonName = dto.MissingPersonName?.Trim(),
            Age = dto.Age,
            Gender = dto.Gender,
            Description = dto.Description,
            PhysicalCharacteristics = dto.PhysicalCharacteristics,
            LastKnownClothing = dto.LastKnownClothing,
            PhotoUrl = photoUrl,
            LastKnownLatitude = dto.LastKnownLatitude,
            LastKnownLongitude = dto.LastKnownLongitude,
            LastKnownAddress = dto.LastKnownAddress,
            ZoneCode = dto.ZoneCode?.Trim(),
            LastSeenAt = dto.LastSeenAt,
            ContactName = dto.ContactName,
            ContactPhone = dto.ContactPhone,
            ContactEmail = dto.ContactEmail,
            UserId = userId
        };

        var potentialMatches = string.IsNullOrWhiteSpace(entity.MissingPersonName)
            ? new List<PersonReportDto>()
            : await GetPotentialMatchesAsync(entity.MissingPersonName);

        if (potentialMatches.Count == 1 &&
            string.Equals(potentialMatches[0].MissingPersonName, entity.MissingPersonName, StringComparison.OrdinalIgnoreCase))
        {
            entity.MatchedToReportId = potentialMatches[0].Id;
        }

        // Save the report first: it is what matters. Notifications used to be sent before,
        // so a notification failure lost the report while users had already been told about it.
        var repo = _uow.Repository<PersonReport>();
        await repo.AddAsync(entity);
        await _uow.SaveChangesAsync();

        if (potentialMatches.Count > 0)
            await NotifyPotentialMatchesAsync(entity, potentialMatches, userId);

        return MapToDto(entity);
    }

    private async Task NotifyPotentialMatchesAsync(PersonReport entity, IReadOnlyList<PersonReportDto> potentialMatches, string? userId)
    {
        try
        {
            var kind = entity.ReportType switch
            {
                PersonReportType.Safe => "reportó estar a salvo",
                PersonReportType.Found => "fue reportado como encontrado",
                _ => "fue reportado como desaparecido"
            };
            var matchLinks = string.Join(", ", potentialMatches.Take(10).Select(m => m.Id.ToString()));
            var link = $"/Person/Details/{entity.Id}";

            if (!string.IsNullOrEmpty(userId))
            {
                await _notificationService.SendToUserAsync(userId, "Posibles coincidencias encontradas",
                    $"Se encontraron {potentialMatches.Count} reporte(s) con nombre similar a '{entity.MissingPersonName}'. IDs: {matchLinks}", link);
            }
            var message = $"'{entity.MissingPersonName}' {kind} y puede coincidir con {potentialMatches.Count} reporte(s) de desaparecidos. IDs: {matchLinks}";
            await _notificationService.SendToRoleAsync("Administrator", "Revisión de coincidencias requerida", message, link);
            await _notificationService.SendToRoleAsync("Volunteer", "Revisión de coincidencias requerida", message, link);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudieron enviar las notificaciones de coincidencia del reporte {ReportId}", entity.Id);
        }
    }

    public async Task<bool> ReportFoundAsync(ReportFoundDto dto, string? userId = null)
    {
        var repo = _uow.Repository<PersonReport>();
        var entity = await repo.GetByIdAsync(dto.ReportId);
        // Only an open report can be closed; otherwise anyone could overwrite who found a person.
        if (entity is null || entity.Status != PersonReportStatus.Active)
            return false;

        entity.Status = PersonReportStatus.Resolved;
        entity.FoundByName = dto.FoundByName;
        entity.FoundByPhone = dto.FoundByPhone;
        entity.FoundLatitude = dto.FoundLatitude;
        entity.FoundLongitude = dto.FoundLongitude;
        entity.FoundAt = DateTime.UtcNow;
        entity.FoundNotes = string.IsNullOrWhiteSpace(dto.FoundAddress)
            ? dto.FoundNotes
            : string.IsNullOrWhiteSpace(dto.FoundNotes)
                ? $"Ubicación: {dto.FoundAddress}"
                : $"Ubicación: {dto.FoundAddress}. {dto.FoundNotes}";
        entity.UpdatedById = userId;

        await repo.UpdateAsync(entity);
        await _uow.SaveChangesAsync();

        if (!string.IsNullOrEmpty(entity.UserId))
        {
            try
            {
                await _notificationService.SendToUserAsync(entity.UserId, "Persona encontrada",
                    $"{entity.MissingPersonName} fue reportado(a) como encontrado(a). Contacto: {dto.FoundByName} {dto.FoundByPhone}",
                    $"/Person/Details/{entity.Id}");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "No se pudo notificar al autor del reporte {ReportId}", entity.Id);
            }
        }
        return true;
    }

    public async Task<int> GetActiveMissingCountAsync()
    {
        var repo = _uow.Repository<PersonReport>();
        return await repo.CountAsync(p => p.ReportType == PersonReportType.Missing && p.Status == PersonReportStatus.Active);
    }

    public async Task<int> GetFoundCountAsync()
    {
        var repo = _uow.Repository<PersonReport>();
        return await repo.CountAsync(p => p.Status == PersonReportStatus.Resolved &&
            (p.ReportType == PersonReportType.Found || p.ReportType == PersonReportType.Missing));
    }

    private static PersonReportDto MapToDto(PersonReport e) => new()
    {
        Id = e.Id,
        ReportType = e.ReportType,
        ReportTypeName = e.ReportType.ToString(),
        Status = e.Status,
        StatusName = e.Status.ToString(),
        MissingPersonName = e.MissingPersonName,
        Age = e.Age,
        Gender = e.Gender,
        Description = e.Description,
        PhotoUrl = e.PhotoUrl,
        LastKnownLatitude = e.LastKnownLatitude,
        LastKnownLongitude = e.LastKnownLongitude,
        LastKnownAddress = e.LastKnownAddress,
        ZoneCode = e.ZoneCode,
        LastSeenAt = e.LastSeenAt,
        ContactName = e.ContactName,
        ContactPhone = e.ContactPhone,
        ReportedAt = e.ReportedAt,
        MatchedToReportId = e.MatchedToReportId
    };
}
