using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using AfterQuake.Application.DTOs;
using AfterQuake.Domain.Entities;
using AfterQuake.Domain.Enumerations;
using AfterQuake.Domain.Interfaces;
using AfterQuake.Web.Services;

namespace AfterQuake.Web.Controllers;

public class DonationController : Controller
{
    private readonly IUnitOfWork _uow;

    private readonly ExportService _exportService;

    public DonationController(IUnitOfWork uow, ExportService exportService)
    {
        _uow = uow;
        _exportService = exportService;
    }

    public async Task<IActionResult> Index()
    {
        var repo = _uow.Repository<Donation>();
        var donations = await repo.FindAsync(d => d.Status != DonationStatus.Cancelled);
        return View(donations.OrderByDescending(d => d.DonatedAt).ToList());
    }

    [AllowAnonymous]
    public async Task<IActionResult> Create()
    {
        await LoadDonationPointsAsync();
        return View(new CreateDonationDto());
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateDonationDto dto)
    {
        if (dto.DonationPointId is { } pointId &&
            !await _uow.Repository<DonationPoint>().AnyAsync(p => p.Id == pointId && p.IsActive))
        {
            // An unknown id would break the foreign key and end in a 500.
            ModelState.AddModelError(nameof(dto.DonationPointId), "Selecciona un punto de acopio válido.");
        }
        if (!ModelState.IsValid)
        {
            // The list of donation points has to be loaded again, or the form loses it.
            await LoadDonationPointsAsync();
            return View(dto);
        }

        var donation = new Donation
        {
            DonationType = dto.DonationType,
            MonetaryAmount = dto.DonationType == DonationType.Monetary ? dto.MonetaryAmount : null,
            ItemName = dto.DonationType == DonationType.InKind ? dto.ItemName : null,
            ItemQuantity = dto.DonationType == DonationType.InKind ? dto.ItemQuantity : null,
            ItemUnit = dto.DonationType == DonationType.InKind ? dto.ItemUnit : null,
            Description = dto.Description,
            DonorName = dto.DonorName,
            IsAnonymous = dto.IsAnonymous,
            DonationPointId = dto.DonationPointId,
            UserId = User.FindFirstValue(ClaimTypes.NameIdentifier)
        };
        var repo = _uow.Repository<Donation>();
        await repo.AddAsync(donation);
        await _uow.SaveChangesAsync();
        TempData["SuccessMessage"] = "Gracias por tu donación. Cada aporte salva vidas.";
        return RedirectToAction(nameof(Index));
    }

    [AllowAnonymous]
    public async Task<IActionResult> Transparency(string? export = null)
    {
        // Same data as the page; anonymous donors stay anonymous in the file.
        if (string.Equals(export, "csv", StringComparison.OrdinalIgnoreCase))
            return File(await _exportService.ExportDonationsToCsvAsync(includeCancelled: false), "text/csv", $"transparencia_{DateTime.UtcNow:yyyyMMdd}.csv");

        var repo = _uow.Repository<Donation>();
        var donations = await repo.FindAsync(d => d.Status != DonationStatus.Cancelled);
        // Totals only count donations an administrator confirmed; pledges are listed but not summed.
        var confirmed = donations.Where(d => d.Status is DonationStatus.Received or DonationStatus.Distributed).ToList();
        ViewBag.TotalMonetary = confirmed.Sum(d => d.MonetaryAmount ?? 0);
        ViewBag.TotalItems = confirmed.Sum(d => d.ItemQuantity ?? 0);
        return View(donations.OrderByDescending(d => d.DonatedAt).ToList());
    }

    [Authorize(Policy = "RequireAdmin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> MarkReceived(Guid id) =>
        ChangeStatusAsync(id, DonationStatus.Pending, DonationStatus.Received, "Donación marcada como recibida.");

    [Authorize(Policy = "RequireAdmin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> MarkDistributed(Guid id) =>
        ChangeStatusAsync(id, DonationStatus.Received, DonationStatus.Distributed, "Donación marcada como distribuida.");

    private async Task<IActionResult> ChangeStatusAsync(Guid id, DonationStatus from, DonationStatus to, string message)
    {
        var repo = _uow.Repository<Donation>();
        var donation = await repo.GetByIdAsync(id);
        if (donation is null) return NotFound();
        if (donation.Status == from)
        {
            donation.Status = to;
            if (to == DonationStatus.Distributed) donation.DistributedAt = DateTime.UtcNow;
            await repo.UpdateAsync(donation);
            await _uow.SaveChangesAsync();
            TempData["SuccessMessage"] = message;
        }
        return RedirectToAction(nameof(Transparency));
    }

    private async Task LoadDonationPointsAsync() =>
        ViewBag.DonationPoints = await _uow.Repository<DonationPoint>().FindAsync(d => d.IsActive);
}
