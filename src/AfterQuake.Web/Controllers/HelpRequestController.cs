using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using AfterQuake.Application.DTOs;
using AfterQuake.Application.Interfaces;
using AfterQuake.Web.Helpers;

namespace AfterQuake.Web.Controllers;

public class HelpRequestController : Controller
{
    private readonly IHelpRequestService _helpRequestService;

    public HelpRequestController(IHelpRequestService helpRequestService) => _helpRequestService = helpRequestService;

    public async Task<IActionResult> Index()
    {
        var requests = await _helpRequestService.GetAllAsync();
        // Names and phone numbers of people in need are visible to responders only.
        if (!User.IsResponder())
            requests = requests.Select(r => r.WithoutContactData()).ToList();
        return View(requests);
    }

    [AllowAnonymous]
    public IActionResult Create()
    {
        return View(new CreateHelpRequestDto());
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateHelpRequestDto dto)
    {
        if (!ModelState.IsValid) return View(dto);
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        await _helpRequestService.CreateAsync(dto, userId);
        TempData["SuccessMessage"] = "Solicitud registrada. Pronto alguien te contactará.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Policy = "RequireAdmin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Assign(Guid id, Guid volunteerId)
    {
        if (await _helpRequestService.AssignAsync(id, volunteerId))
            TempData["SuccessMessage"] = "Solicitud asignada.";
        else
            TempData["ErrorMessage"] = "No se encontró la solicitud o el voluntario.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Policy = "RequireAdmin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Resolve(Guid id, string? notes)
    {
        await _helpRequestService.ResolveAsync(id, notes);
        TempData["SuccessMessage"] = "Solicitud marcada como resuelta.";
        return RedirectToAction(nameof(Index));
    }
}
