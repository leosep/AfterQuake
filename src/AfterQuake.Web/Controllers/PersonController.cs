using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using AfterQuake.Application.DTOs;
using AfterQuake.Application.Interfaces;
using AfterQuake.Domain.Entities;
using AfterQuake.Domain.Enumerations;
using AfterQuake.Domain.Interfaces;
using AfterQuake.Web.Helpers;

namespace AfterQuake.Web.Controllers;

public class PersonController : Controller
{
    private const long MaxPhotoBytes = 5 * 1024 * 1024;

    private readonly IPersonReportService _personReportService;
    private readonly IFileUploadService _fileUploadService;
    private readonly IUnitOfWork _uow;
    private readonly ILogger<PersonController> _logger;

    public PersonController(IPersonReportService personReportService, IFileUploadService fileUploadService,
        IUnitOfWork uow, ILogger<PersonController> logger)
    {
        _personReportService = personReportService;
        _fileUploadService = fileUploadService;
        _uow = uow;
        _logger = logger;
    }

    public async Task<IActionResult> Index(PersonSearchDto search, int page = 1)
    {
        var result = await _personReportService.SearchAsync(search, page);
        return View(result);
    }

    [AllowAnonymous]
    public IActionResult ReportMissing()
    {
        return View(new CreatePersonReportDto());
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> ReportMissing(CreatePersonReportDto dto, IFormFile? photo)
    {
        // This form only reports missing people; "safe" and "found" have their own flows.
        dto.ReportType = PersonReportType.Missing;
        dto.PhotoBase64 = null;
        if (photo is { Length: > MaxPhotoBytes })
            ModelState.AddModelError("photo", "La foto supera el tamaño máximo de 5 MB.");
        if (!ModelState.IsValid) return View(dto);

        string? photoUrl = null;
        if (photo is { Length: > 0 })
        {
            try
            {
                await using var stream = photo.OpenReadStream();
                photoUrl = await _fileUploadService.UploadAsync(stream, photo.FileName);
            }
            catch (InvalidOperationException ex)
            {
                ModelState.AddModelError("photo", ex.Message);
                return View(dto);
            }
        }

        var matches = await _personReportService.GetPotentialMatchesAsync(dto.MissingPersonName ?? "");
        if (matches.Count > 0)
        {
            TempData["PotentialMatches"] = System.Text.Json.JsonSerializer.Serialize(
                matches.Take(5).Select(m => new PersonReportDto { Id = m.Id, MissingPersonName = m.MissingPersonName, ZoneCode = m.ZoneCode }).ToList());
        }

        await _personReportService.CreateAsync(dto, User.FindFirstValue(ClaimTypes.NameIdentifier), photoUrl);
        TempData["SuccessMessage"] = "Reporte registrado. Notificaremos si encontramos coincidencias.";
        return RedirectToAction(nameof(Index));
    }

    [AllowAnonymous]
    public async Task<IActionResult> ReportFound(Guid? id)
    {
        var dto = new ReportFoundDto();
        if (id is { } reportId)
        {
            var person = await _personReportService.GetByIdAsync(reportId);
            if (person is { Status: PersonReportStatus.Active })
            {
                dto.ReportId = reportId;
                ViewBag.Person = person;
            }
        }
        return View(dto);
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReportFound(ReportFoundDto dto)
    {
        if (!ModelState.IsValid) return View(dto);
        var found = await _personReportService.ReportFoundAsync(dto, User.FindFirstValue(ClaimTypes.NameIdentifier));
        if (!found)
        {
            // It used to say "thank you" even when nothing had been recorded.
            ModelState.AddModelError(nameof(dto.ReportId),
                "No encontramos un reporte de desaparecido activo con ese ID. Búscalo en la lista y usa \"La encontré\".");
            return View(dto);
        }
        TempData["SuccessMessage"] = "¡Gracias! La persona ha sido marcada como encontrada y avisaremos a quien la reportó.";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Details(Guid id)
    {
        var report = await _personReportService.GetByIdAsync(id);
        if (report is null) return NotFound();
        return View(report);
    }

    [AllowAnonymous]
    public IActionResult ImSafe()
    {
        return View(new MarkSafeDto());
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AmSafe(MarkSafeDto dto)
    {
        if (!ModelState.IsValid) return View(nameof(ImSafe), dto);

        // Before, this only showed a message: nothing was stored, so nobody could find the person.
        await _personReportService.CreateAsync(new CreatePersonReportDto
        {
            ReportType = PersonReportType.Safe,
            MissingPersonName = dto.FullName,
            ZoneCode = dto.ZoneCode,
            LastKnownAddress = dto.Address,
            Description = dto.Message,
            ContactName = dto.FullName,
            ContactPhone = dto.ContactPhone,
            // LastSeenAt holds local time, as typed in the missing-person form.
            LastSeenAt = DateTime.UtcNow.ToLocal()
        }, User.FindFirstValue(ClaimTypes.NameIdentifier));

        TempData["SuccessMessage"] = "¡Qué bueno que estás a salvo! Tu estado ha sido registrado.";
        return RedirectToAction(nameof(Index));
    }

    [AllowAnonymous]
    public async Task<IActionResult> HospitalPatients()
    {
        var repo = _uow.Repository<UnidentifiedPatient>();
        var patients = await repo.Query().Where(p => !p.IsIdentified).OrderByDescending(p => p.AdmittedAt).Take(500).ToListAsync();
        return View(patients);
    }

    [Authorize(Roles = "ReliefOrganization,Administrator,SuperAdministrator")]
    public IActionResult RegisterHospitalPatient()
    {
        return View(new RegisterHospitalPatientDto());
    }

    [Authorize(Roles = "ReliefOrganization,Administrator,SuperAdministrator")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegisterHospitalPatient(RegisterHospitalPatientDto dto)
    {
        // Binding to the entity directly let a form set any column (Id, IsIdentified, ...).
        if (!ModelState.IsValid) return View(dto);
        var patient = new UnidentifiedPatient
        {
            HospitalName = dto.HospitalName,
            HospitalContact = dto.HospitalContact,
            EstimatedAge = dto.EstimatedAge,
            Gender = dto.Gender,
            PhysicalDescription = dto.PhysicalDescription,
            Clothing = dto.Clothing,
            DistinctiveMarks = dto.DistinctiveMarks,
            MedicalCondition = dto.MedicalCondition,
            ZoneCode = dto.ZoneCode,
            Notes = dto.Notes,
            AdmittedAt = DateTime.UtcNow
        };
        var repo = _uow.Repository<UnidentifiedPatient>();
        await repo.AddAsync(patient);
        await _uow.SaveChangesAsync();
        TempData["SuccessMessage"] = "Paciente registrado en el hospital. Si alguien lo busca, podrá encontrarlo.";
        return RedirectToAction(nameof(HospitalPatients));
    }
}
