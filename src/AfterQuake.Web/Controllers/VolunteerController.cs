using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using AfterQuake.Application.DTOs;
using AfterQuake.Domain.Entities;
using AfterQuake.Domain.Enumerations;
using AfterQuake.Domain.Interfaces;

namespace AfterQuake.Web.Controllers;

[Authorize]
public class VolunteerController : Controller
{
    private readonly IUnitOfWork _uow;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;

    public VolunteerController(IUnitOfWork uow, UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager)
    {
        _uow = uow;
        _userManager = userManager;
        _signInManager = signInManager;
    }

    private string? CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier);

    public async Task<IActionResult> Index()
    {
        var volunteers = await _uow.Repository<Volunteer>().Query()
            .Include(v => v.User)
            .Where(v => v.IsAvailable)
            .OrderByDescending(v => v.RegisteredAt)
            .Take(500)
            .ToListAsync();
        return View(volunteers);
    }

    public async Task<IActionResult> Register()
    {
        var userId = CurrentUserId;
        var existing = await _uow.Repository<Volunteer>().FirstOrDefaultAsync(v => v.UserId == userId);
        if (existing is not null)
            return RedirectToAction(nameof(MyTasks));
        return View(new RegisterVolunteerDto());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterVolunteerDto dto)
    {
        var userId = CurrentUserId;
        var repo = _uow.Repository<Volunteer>();
        // A second submission (double click, back button) used to create a duplicate volunteer.
        if (await repo.AnyAsync(v => v.UserId == userId))
        {
            TempData["SuccessMessage"] = "Ya estás registrado como voluntario.";
            return RedirectToAction(nameof(MyTasks));
        }
        if (!ModelState.IsValid) return View(dto);

        var volunteer = new Volunteer
        {
            UserId = userId,
            Skills = dto.Skills,
            Certifications = dto.Certifications,
            Latitude = dto.Latitude,
            Longitude = dto.Longitude,
            ZoneCode = dto.ZoneCode,
            MaxHoursPerDay = dto.MaxHoursPerDay,
            Notes = dto.Notes
        };
        await repo.AddAsync(volunteer);
        await _uow.SaveChangesAsync();

        // Give the account the Volunteer role so it receives volunteer alerts and notifications.
        var user = await _userManager.GetUserAsync(User);
        if (user is not null && !await _userManager.IsInRoleAsync(user, "Volunteer"))
        {
            await _userManager.AddToRoleAsync(user, "Volunteer");
            await _signInManager.RefreshSignInAsync(user);
        }

        TempData["SuccessMessage"] = "Te has registrado como voluntario. Te notificaremos cuando te necesiten.";
        return RedirectToAction(nameof(MyTasks));
    }

    public async Task<IActionResult> MyTasks()
    {
        var userId = CurrentUserId;
        var volunteer = await _uow.Repository<Volunteer>().Query()
            .Include(v => v.AssignedTasks)
            .FirstOrDefaultAsync(v => v.UserId == userId);
        ViewBag.Volunteer = volunteer;
        var tasks = volunteer?.AssignedTasks
            .OrderBy(t => t.IsCompleted)
            .ThenByDescending(t => t.AssignedAt)
            .ToList() ?? new List<VolunteerTask>();
        return View(tasks);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckIn(Guid taskId)
    {
        var task = await FindOwnTaskAsync(taskId);
        if (task is null) return NotFound();
        if (task.StartedAt is null && !task.IsCompleted)
        {
            task.StartedAt = DateTime.UtcNow;
            if (task.Volunteer is not null)
            {
                task.Volunteer.Status = VolunteerStatus.OnDuty;
                task.Volunteer.LastActiveAt = DateTime.UtcNow;
            }
            await _uow.SaveChangesAsync();
        }
        return RedirectToAction(nameof(MyTasks));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckOut(Guid taskId, string? notes)
    {
        var task = await FindOwnTaskAsync(taskId);
        if (task is null) return NotFound();
        if (!task.IsCompleted)
        {
            var now = DateTime.UtcNow;
            task.StartedAt ??= now;
            task.EndedAt = now;
            task.IsCompleted = true;
            task.CompletedAt = now;
            if (!string.IsNullOrWhiteSpace(notes))
                task.CompletionNotes = notes.Length > 2000 ? notes[..2000] : notes;
            if (task.Volunteer is not null)
            {
                task.Volunteer.Status = task.Volunteer.IsAvailable ? VolunteerStatus.Available : VolunteerStatus.Unavailable;
                task.Volunteer.LastActiveAt = now;
            }
            await _uow.SaveChangesAsync();
        }
        return RedirectToAction(nameof(MyTasks));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleAvailability()
    {
        var userId = CurrentUserId;
        var repo = _uow.Repository<Volunteer>();
        var volunteer = await repo.FirstOrDefaultAsync(v => v.UserId == userId);
        if (volunteer is not null)
        {
            volunteer.IsAvailable = !volunteer.IsAvailable;
            volunteer.Status = volunteer.IsAvailable ? VolunteerStatus.Available : VolunteerStatus.Unavailable;
            await repo.UpdateAsync(volunteer);
            await _uow.SaveChangesAsync();
        }
        return RedirectToAction(nameof(MyTasks));
    }

    /// <summary>
    /// Only the volunteer the task is assigned to may start or finish it; before, any signed-in
    /// user could close any task by its id.
    /// </summary>
    private Task<VolunteerTask?> FindOwnTaskAsync(Guid taskId)
    {
        var userId = CurrentUserId;
        return _uow.Repository<VolunteerTask>().Query()
            .Include(t => t.Volunteer)
            .FirstOrDefaultAsync(t => t.Id == taskId && t.Volunteer != null && t.Volunteer.UserId == userId);
    }
}
