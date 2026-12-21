using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using AfterQuake.Domain.Entities;

namespace AfterQuake.Web.Controllers;

[Authorize]
public class TwoFactorController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;

    public TwoFactorController(UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager)
    {
        _userManager = userManager;
        _signInManager = signInManager;
    }

    [HttpGet]
    public async Task<IActionResult> Setup()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return NotFound();
        await LoadSetupDataAsync(user);
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Setup(string? code)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return NotFound();

        var normalized = (code ?? string.Empty).Replace(" ", string.Empty).Replace("-", string.Empty);
        var isValid = normalized.Length > 0 && await _userManager.VerifyTwoFactorTokenAsync(
            user, _userManager.Options.Tokens.AuthenticatorTokenProvider, normalized);
        if (!isValid)
        {
            ModelState.AddModelError("", "Código inválido. Intenta nuevamente.");
            // Show the same key/QR again, otherwise the page is left empty.
            await LoadSetupDataAsync(user);
            return View();
        }

        await _userManager.SetTwoFactorEnabledAsync(user, true);
        await _signInManager.RefreshSignInAsync(user);
        TempData["SuccessMessage"] = "Autenticación de dos factores activada exitosamente.";
        // Without recovery codes a lost phone meant a locked account.
        return await ShowNewRecoveryCodesAsync(user);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegenerateRecoveryCodes()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return NotFound();
        if (!user.TwoFactorEnabled) return RedirectToAction("Profile", "Account");
        TempData["SuccessMessage"] = "Nuevos códigos generados. Los anteriores ya no sirven.";
        return await ShowNewRecoveryCodesAsync(user);
    }

    [HttpGet]
    public IActionResult RecoveryCodes()
    {
        // Codes are shown once, right after they are generated; they are not stored in readable form.
        if (TempData["RecoveryCodes"] is not string codes) return RedirectToAction("Profile", "Account");
        return View(codes.Split(','));
    }

    private async Task<IActionResult> ShowNewRecoveryCodesAsync(ApplicationUser user)
    {
        var codes = await _userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 8);
        TempData["RecoveryCodes"] = string.Join(",", codes ?? Array.Empty<string>());
        return RedirectToAction(nameof(RecoveryCodes));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Disable()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return NotFound();
        await _userManager.SetTwoFactorEnabledAsync(user, false);
        // A new key next time, so a leaked old key is useless.
        await _userManager.ResetAuthenticatorKeyAsync(user);
        await _signInManager.RefreshSignInAsync(user);
        TempData["SuccessMessage"] = "Autenticación de dos factores desactivada.";
        return RedirectToAction("Profile", "Account");
    }

    private async Task LoadSetupDataAsync(ApplicationUser user)
    {
        var key = await _userManager.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await _userManager.ResetAuthenticatorKeyAsync(user);
            key = await _userManager.GetAuthenticatorKeyAsync(user);
        }

        ViewBag.SharedKey = key;
        ViewBag.AuthenticatorUri =
            $"otpauth://totp/{Uri.EscapeDataString("AfterQuake:" + user.Email)}?secret={key}&issuer=AfterQuake&digits=6";
    }
}
