using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using AfterQuake.Application.DTOs;
using AfterQuake.Application.Interfaces;

namespace AfterQuake.Web.Controllers.Api;

[ApiController]
[Authorize]
[EnableRateLimiting("ApiRateLimit")]
[Route("api/emergency")]
public class EmergencyApiController : ControllerBase
{
    private readonly IEmergencyService _emergencyService;

    public EmergencyApiController(IEmergencyService emergencyService) => _emergencyService = emergencyService;

    /// <summary>
    /// Lista todas las emergencias activas.
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<EmergencyReportDto>>> GetActive()
    {
        var emergencies = await _emergencyService.GetActiveAsync();
        return Ok(CanSeeContactData() ? emergencies : emergencies.Select(WithoutContactData).ToList());
    }

    /// <summary>
    /// Obtiene una emergencia por su ID.
    /// </summary>
    [HttpGet("{id:guid}")]
    [AllowAnonymous]
    public async Task<ActionResult<EmergencyReportDto>> GetById(Guid id)
    {
        var emergency = await _emergencyService.GetByIdAsync(id);
        if (emergency is null)
            return NotFound(new { Message = "Emergencia no encontrada." });
        return Ok(CanSeeContactData() ? emergency : WithoutContactData(emergency));
    }

    /// <summary>
    /// Reporta una nueva emergencia (sin autenticación requerida, con rate limit).
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("EmergencyPost")]
    public async Task<ActionResult<EmergencyReportDto>> Create([FromBody] CreateEmergencyReportDto dto)
    {
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var result = await _emergencyService.CreateAsync(dto, userId);
        return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
    }

    // Reporter phone numbers are personal data: only responders may see them.
    private bool CanSeeContactData() =>
        User.IsInRole("SuperAdministrator") || User.IsInRole("Administrator") ||
        User.IsInRole("ReliefOrganization") || User.IsInRole("Volunteer");

    private static EmergencyReportDto WithoutContactData(EmergencyReportDto dto) => new()
    {
        Id = dto.Id,
        Description = dto.Description,
        EmergencyTypeName = dto.EmergencyTypeName,
        EmergencyType = dto.EmergencyType,
        Latitude = dto.Latitude,
        Longitude = dto.Longitude,
        Address = dto.Address,
        ZoneCode = dto.ZoneCode,
        AffectedPeople = dto.AffectedPeople,
        RequiresImmediateRescue = dto.RequiresImmediateRescue,
        ReportedAt = dto.ReportedAt,
        IsActive = dto.IsActive,
        ResolvedAt = dto.ResolvedAt
    };
}
