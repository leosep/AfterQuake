using Microsoft.AspNetCore.Mvc;
using AfterQuake.Domain.Entities;
using AfterQuake.Domain.Interfaces;

namespace AfterQuake.Web.Controllers;

public class GuideController : Controller
{
    private readonly IUnitOfWork _uow;

    public GuideController(IUnitOfWork uow) => _uow = uow;

    public async Task<IActionResult> Index(string? category)
    {
        var repo = _uow.Repository<GuideContent>();
        var published = await repo.FindAsync(g => g.IsPublished);
        ViewBag.Categories = published.Select(g => g.Category).Where(c => c != null).Distinct().ToList();
        var guides = string.IsNullOrEmpty(category) ? published : published.Where(g => g.Category == category).ToList();
        return View(guides.OrderBy(g => g.DisplayOrder).ToList());
    }

    public async Task<IActionResult> Details(Guid id)
    {
        var repo = _uow.Repository<GuideContent>();
        var guide = await repo.GetByIdAsync(id);
        // Drafts must not be readable by guessing their id.
        if (guide is null || !guide.IsPublished) return NotFound();
        return View(guide);
    }
}
