using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using AfterQuake.Application.Interfaces;
using AfterQuake.Application.DTOs;
using AfterQuake.Domain.Enumerations;
using AfterQuake.Domain.Entities;
using AfterQuake.Domain.Interfaces;
using AfterQuake.Web.Helpers;
using AfterQuake.Web.Services;

namespace AfterQuake.Web.Controllers;

[Authorize(Policy = "RequireAdmin")]
[Area("Admin")]
public class AdminController : Controller
{
    private readonly IDashboardService _dashboardService;
    private readonly IEmergencyService _emergencyService;
    private readonly IPersonReportService _personReportService;
    private readonly IHelpRequestService _helpRequestService;
    private readonly IShelterService _shelterService;
    private readonly IAlertService _alertService;
    private readonly IUnitOfWork _uow;
    private readonly ExportService _exportService;
    private readonly SlaService _slaService;

    public AdminController(
        IDashboardService dashboardService,
        IEmergencyService emergencyService,
        IPersonReportService personReportService,
        IHelpRequestService helpRequestService,
        IShelterService shelterService,
        IAlertService alertService,
        IUnitOfWork uow,
        ExportService exportService,
        SlaService slaService)
    {
        _slaService = slaService;
        _dashboardService = dashboardService;
        _emergencyService = emergencyService;
        _personReportService = personReportService;
        _helpRequestService = helpRequestService;
        _shelterService = shelterService;
        _alertService = alertService;
        _uow = uow;
        _exportService = exportService;
    }

    public async Task<IActionResult> Dashboard()
    {
        var data = await _dashboardService.GetDashboardAsync();
        return View(data);
    }

    public async Task<IActionResult> AuditLogs(int page = 1, int pageSize = 50)
    {
        // page=0 or negative values reached SQL as a negative OFFSET (500 error).
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        ViewBag.Page = page;
        var repo = _uow.Repository<AuditLog>();
        var logs = await repo.Query()
            .Include(l => l.User)
            .OrderByDescending(l => l.Timestamp)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();
        return View(logs);
    }

    public async Task<IActionResult> KpiDashboard()
    {
        var data = await _dashboardService.GetDashboardAsync();
        ViewBag.Sla = await _slaService.GetReportAsync();
        var zoneCounts = await _uow.Repository<EmergencyReport>().Query()
            .Where(e => e.IsActive)
            .GroupBy(e => e.ZoneCode)
            .Select(g => new { Zone = g.Key, Count = g.Count() })
            .ToListAsync();
        ViewBag.Zones = zoneCounts
            .Select(z => new KeyValuePair<string, int>(string.IsNullOrWhiteSpace(z.Zone) ? "Sin zona" : z.Zone, z.Count))
            .OrderByDescending(z => z.Value)
            .Take(10)
            .ToList();
        return View(data);
    }

    [HttpGet]
    public async Task<IActionResult> ExportEmergencies()
    {
        var data = await _exportService.ExportEmergenciesToCsvAsync();
        return File(data, "text/csv", $"emergencias_{DateTime.Now:yyyyMMdd}.csv");
    }

    [HttpGet]
    public async Task<IActionResult> ExportPersons()
    {
        var data = await _exportService.ExportPersonsToCsvAsync();
        return File(data, "text/csv", $"personas_{DateTime.Now:yyyyMMdd}.csv");
    }

    [HttpGet]
    public async Task<IActionResult> ExportDonations()
    {
        var data = await _exportService.ExportDonationsToCsvAsync();
        return File(data, "text/csv", $"donaciones_{DateTime.Now:yyyyMMdd}.csv");
    }

    [HttpGet]
    public async Task<IActionResult> ExportDashboard()
    {
        var dashboard = await _dashboardService.GetDashboardAsync();
        var data = await _exportService.ExportDashboardToPdfAsync(dashboard);
        return File(data, "text/html", $"dashboard_{DateTime.Now:yyyyMMdd}.html");
    }

    [HttpGet]
    public async Task<IActionResult> CreateAlert()
    {
        ViewBag.ActiveAlerts = await _alertService.GetActiveAsync();
        return View(new CreateAlertDto());
    }

    /// <summary>Withdraws an alert that is wrong or no longer applies; it stops showing on the home page.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeactivateAlert(Guid id)
    {
        await _alertService.DeactivateAsync(id);
        TempData["SuccessMessage"] = "Alerta retirada.";
        return RedirectToAction(nameof(CreateAlert));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateAlert(CreateAlertDto dto)
    {
        // The form sends Dominican local time; alerts are stored and compared in UTC.
        if (dto.ExpiresAt is { } localExpiry)
        {
            dto.ExpiresAt = DisplayHelpers.LocalToUtc(localExpiry);
            if (dto.ExpiresAt <= DateTime.UtcNow)
                ModelState.AddModelError(nameof(dto.ExpiresAt), "La fecha de expiración debe estar en el futuro.");
        }
        if (!ModelState.IsValid)
        {
            if (dto.ExpiresAt is { } utc) dto.ExpiresAt = utc.ToLocal();
            ViewBag.ActiveAlerts = await _alertService.GetActiveAsync();
            return View(dto);
        }
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        await _alertService.CreateAsync(dto, userId);
        TempData["SuccessMessage"] = "Alerta publicada exitosamente.";
        return RedirectToAction(nameof(Dashboard));
    }

    [HttpGet]
    public async Task<IActionResult> ManageServices()
    {
        var statuses = await _uow.Repository<ServiceStatus>().Query()
            .OrderBy(s => s.ServiceType).ThenBy(s => s.ZoneCode)
            .ToListAsync();
        ViewBag.Statuses = statuses;
        return View(new UpdateServiceStatusDto());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateServiceStatus(UpdateServiceStatusDto dto)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToAction(nameof(ManageServices));
        }
        dto.ZoneCode = string.IsNullOrWhiteSpace(dto.ZoneCode) ? null : dto.ZoneCode.Trim();
        var repo = _uow.Repository<ServiceStatus>();
        var existing = await repo.FirstOrDefaultAsync(s => s.ServiceType == dto.ServiceType && s.ZoneCode == dto.ZoneCode);
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (existing is not null)
        {
            existing.StatusType = dto.StatusType;
            existing.Description = dto.Description;
            existing.UpdatedAt = DateTime.UtcNow;
            existing.UpdatedById = userId;
            await repo.UpdateAsync(existing);
        }
        else
        {
            await repo.AddAsync(new ServiceStatus
            {
                ServiceType = dto.ServiceType,
                StatusType = dto.StatusType,
                ZoneCode = dto.ZoneCode,
                Description = dto.Description,
                UpdatedById = userId
            });
        }
        await _uow.SaveChangesAsync();
        TempData["SuccessMessage"] = "Estado de servicio actualizado.";
        return RedirectToAction(nameof(ManageServices));
    }
}
