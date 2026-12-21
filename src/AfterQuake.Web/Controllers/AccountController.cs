using System.ComponentModel.DataAnnotations;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using AfterQuake.Domain.Entities;
using AfterQuake.Web.Middleware;
using AfterQuake.Web.Services;
using AfterQuake.Web.Models;

namespace AfterQuake.Web.Controllers;

public class AccountController : Controller
{
    // A real hash of a random password, so that a login for an unknown e-mail costs the same
    // as a real one (no user enumeration by timing). It must be in the hasher's own format:
    // the former bcrypt-style literal made VerifyHashedPassword throw and return a 500.
    private static readonly Lazy<string> DummyPasswordHash = new(() =>
        new PasswordHasher<ApplicationUser>().HashPassword(new ApplicationUser(), Guid.NewGuid().ToString()));

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly CaptchaService _captchaService;
    private readonly EmailService _emailService;
    private readonly ILogger<AccountController> _logger;

    public AccountController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        CaptchaService captchaService,
        EmailService emailService,
        ILogger<AccountController> logger)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _captchaService = captchaService;
        _emailService = emailService;
        _logger = logger;
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Login(string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        return await ViewWithCaptchaAsync(new LoginViewModel());
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        if (!ModelState.IsValid) return await ViewWithCaptchaAsync(model);

        if (!await _captchaService.ValidateAsync(model.CaptchaId, model.CaptchaCode))
        {
            ModelState.AddModelError(string.Empty, "Código captcha incorrecto.");
            return await ViewWithCaptchaAsync(model);
        }

        var ip = HttpContext.Items["ClientIp"] as string ?? "unknown";
        var user = await _userManager.FindByEmailAsync(model.Email);
        if (user == null)
        {
            _userManager.PasswordHasher.VerifyHashedPassword(new ApplicationUser(), DummyPasswordHash.Value, model.Password);
            IpBlockingMiddleware.RecordFailure(ip);
            ModelState.AddModelError(string.Empty, "Usuario o contraseña incorrectos.");
            return await ViewWithCaptchaAsync(model);
        }

        if (!user.IsActive)
        {
            ModelState.AddModelError(string.Empty, "Tu cuenta ha sido desactivada.");
            return await ViewWithCaptchaAsync(model);
        }

        var result = await _signInManager.PasswordSignInAsync(user, model.Password, model.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            IpBlockingMiddleware.RecordSuccess(ip);
            await RecordLoginAsync(user);
            return RedirectToLocal(returnUrl);
        }

        if (result.RequiresTwoFactor)
        {
            // The password was right: the second factor is checked on the next page.
            IpBlockingMiddleware.RecordSuccess(ip);
            return RedirectToAction(nameof(LoginWith2fa), new { returnUrl, model.RememberMe });
        }

        if (result.IsNotAllowed)
        {
            ModelState.AddModelError(string.Empty, "Debes confirmar tu correo antes de iniciar sesión. ¿No te llegó? Usa \"Reenviar confirmación\".");
            return await ViewWithCaptchaAsync(model);
        }

        IpBlockingMiddleware.RecordFailure(ip);
        ModelState.AddModelError(string.Empty, result.IsLockedOut
            ? "Cuenta bloqueada por muchos intentos. Espera 15 minutos."
            : "Usuario o contraseña incorrectos.");
        return await ViewWithCaptchaAsync(model);
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> LoginWith2fa(bool rememberMe, string? returnUrl = null)
    {
        if (await _signInManager.GetTwoFactorAuthenticationUserAsync() is null)
            return RedirectToAction(nameof(Login));
        ViewData["ReturnUrl"] = returnUrl;
        return View(new LoginWith2faViewModel { RememberMe = rememberMe });
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LoginWith2fa(LoginWith2faViewModel model, string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        if (!ModelState.IsValid) return View(model);

        var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();
        if (user is null) return RedirectToAction(nameof(Login));

        // Six digits come from the authenticator app; anything else is one of the recovery codes.
        var code = model.Code.Replace(" ", string.Empty);
        var digits = code.Replace("-", string.Empty);
        var result = digits.Length == 6 && digits.All(char.IsDigit)
            ? await _signInManager.TwoFactorAuthenticatorSignInAsync(digits, model.RememberMe, model.RememberMachine)
            : await _signInManager.TwoFactorRecoveryCodeSignInAsync(code);
        if (result.Succeeded)
        {
            await RecordLoginAsync(user);
            return RedirectToLocal(returnUrl);
        }

        IpBlockingMiddleware.RecordFailure(HttpContext.Items["ClientIp"] as string ?? "unknown");
        ModelState.AddModelError(string.Empty, result.IsLockedOut
            ? "Cuenta bloqueada por muchos intentos. Espera 15 minutos."
            : "Código inválido.");
        return View(model);
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> RefreshCaptcha()
    {
        var captcha = await _captchaService.GenerateAsync();
        return Json(new { id = captcha.id, svg = captcha.svg });
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Register() => await ViewWithCaptchaAsync(new RegisterViewModel());

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        if (!ModelState.IsValid) return await ViewWithCaptchaAsync(model);

        if (!await _captchaService.ValidateAsync(model.CaptchaId, model.CaptchaCode))
        {
            ModelState.AddModelError(string.Empty, "Código captcha incorrecto.");
            return await ViewWithCaptchaAsync(model);
        }

        var user = new ApplicationUser
        {
            UserName = model.Email,
            Email = model.Email,
            FullName = model.FullName,
            DocumentId = model.DocumentId,
            EmergencyContact = model.EmergencyContact,
            PreferredLanguage = "es",
            IsActive = true
        };

        var result = await _userManager.CreateAsync(user, model.Password);
        if (result.Succeeded)
        {
            await _userManager.AddToRoleAsync(user, "Citizen");
            await PasswordExpiration.StampAsync(_userManager, user);
            await SendConfirmationEmailAsync(user);

            TempData["SuccessMessage"] = "Cuenta creada exitosamente. Revisa tu correo para confirmar la cuenta antes de iniciar sesión.";
            return RedirectToAction(nameof(Login));
        }

        foreach (var error in result.Errors)
            ModelState.AddModelError(string.Empty, error.Description);

        return await ViewWithCaptchaAsync(model);
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> ConfirmEmail(string userId, string token)
    {
        if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(token))
            return RedirectToAction(nameof(HomeController.Index), "Home");

        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
            return RedirectToAction(nameof(HomeController.Index), "Home");

        var result = await _userManager.ConfirmEmailAsync(user, token);
        if (result.Succeeded)
            return View("ConfirmEmail");

        return View("Error", new ErrorViewModel
        {
            StatusCode = 400,
            Title = "Enlace inválido o expirado",
            Message = "No pudimos confirmar tu correo. Solicita un nuevo enlace desde \"Reenviar confirmación\"."
        });
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult ResendConfirmation() => View(new ForgotPasswordViewModel());

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendConfirmation(ForgotPasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var user = await _userManager.FindByEmailAsync(model.Email);
        if (user is { EmailConfirmed: false, IsActive: true })
            await SendConfirmationEmailAsync(user);

        // Same answer whether or not the account exists.
        ViewBag.Message = "Si la cuenta existe y no está confirmada, recibirás un nuevo enlace.";
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();
        return RedirectToAction(nameof(HomeController.Index), "Home");
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult AccessDenied()
    {
        return View();
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult ForgotPassword()
    {
        return View(new ForgotPasswordViewModel());
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var user = await _userManager.FindByEmailAsync(model.Email);
        if (user is { IsActive: true })
        {
            var token = await _userManager.GeneratePasswordResetTokenAsync(user);
            var resetLink = Url.Action("ResetPassword", "Account", new { email = user.Email, token }, Request.Scheme)!;
            try
            {
                await _emailService.SendAsync(user.Email!, "Recuperación de contraseña - AfterQuake",
                    $"<h2>Recupera tu contraseña</h2><p>Haz clic <a href=\"{HtmlEncoder.Default.Encode(resetLink)}\">aquí</a> para restablecer tu contraseña.</p>");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al enviar correo de recuperación a {UserId}", user.Id);
            }
        }

        ViewBag.Message = "Si el correo existe, recibirás un enlace de recuperación.";
        return View(model);
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult ResetPassword(string? email = null, string? token = null)
    {
        var model = new ResetPasswordViewModel { Email = email ?? "", Token = token ?? "" };
        return View(model);
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var user = await _userManager.FindByEmailAsync(model.Email);
        if (user == null)
        {
            // Do not reveal whether the account exists.
            ModelState.AddModelError(string.Empty, "El enlace no es válido o ha expirado.");
            return View(model);
        }

        var result = await _userManager.ResetPasswordAsync(user, model.Token, model.Password);
        if (result.Succeeded)
        {
            await PasswordExpiration.StampAsync(_userManager, user);
            TempData["SuccessMessage"] = "Contraseña restablecida exitosamente. Ya puedes iniciar sesión.";
            return RedirectToAction(nameof(Login));
        }

        foreach (var error in result.Errors)
            ModelState.AddModelError(string.Empty, error.Code == "InvalidToken" ? "El enlace no es válido o ha expirado." : error.Description);

        return View(model);
    }

    [HttpGet]
    [Authorize]
    public async Task<IActionResult> Profile()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction(nameof(Login));

        return View(await BuildProfileAsync(user));
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Profile(ProfileViewModel model)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction(nameof(Login));

        if (!ModelState.IsValid)
        {
            var current = await BuildProfileAsync(user);
            model.Email = current.Email;
            model.TwoFactorEnabled = current.TwoFactorEnabled;
            model.PasswordExpired = current.PasswordExpired;
            return View(model);
        }

        user.FullName = model.FullName;
        user.DocumentId = model.DocumentId;
        user.EmergencyContact = model.EmergencyContact;
        if (model.PreferredLanguage is "es" or "en")
            user.PreferredLanguage = model.PreferredLanguage;

        var result = await _userManager.UpdateAsync(user);
        if (result.Succeeded)
        {
            TempData["SuccessMessage"] = "Perfil actualizado exitosamente.";
            return RedirectToAction(nameof(Profile));
        }

        foreach (var error in result.Errors)
            ModelState.AddModelError(string.Empty, error.Description);

        return View(model);
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(string? currentPassword, string? newPassword, string? confirmNewPassword)
    {
        if (string.IsNullOrEmpty(currentPassword) || string.IsNullOrEmpty(newPassword))
        {
            TempData["ErrorMessage"] = "Completa la contraseña actual y la nueva.";
            return RedirectToAction(nameof(Profile));
        }
        if (newPassword != confirmNewPassword)
        {
            TempData["ErrorMessage"] = "Las contraseñas no coinciden.";
            return RedirectToAction(nameof(Profile));
        }
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction(nameof(Login));
        var result = await _userManager.ChangePasswordAsync(user, currentPassword, newPassword);
        if (result.Succeeded)
        {
            await PasswordExpiration.StampAsync(_userManager, user);
            // The security stamp changed: re-issue the cookie or the user is logged out soon.
            await _signInManager.RefreshSignInAsync(user);
            TempData["SuccessMessage"] = "Contraseña cambiada exitosamente.";
            return RedirectToAction(nameof(Profile));
        }
        TempData["ErrorMessage"] = string.Join(" ", result.Errors.Select(e => e.Description));
        return RedirectToAction(nameof(Profile));
    }

    private async Task<ProfileViewModel> BuildProfileAsync(ApplicationUser user) => new()
    {
        FullName = user.FullName ?? "",
        Email = user.Email ?? "",
        DocumentId = user.DocumentId,
        EmergencyContact = user.EmergencyContact,
        PreferredLanguage = user.PreferredLanguage ?? "es",
        TwoFactorEnabled = await _userManager.GetTwoFactorEnabledAsync(user),
        PasswordExpired = await PasswordExpiration.IsExpiredAsync(_userManager, user)
    };

    private async Task RecordLoginAsync(ApplicationUser user)
    {
        user.LastLoginAt = DateTime.UtcNow;
        await _userManager.UpdateAsync(user);
    }

    private async Task SendConfirmationEmailAsync(ApplicationUser user)
    {
        var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
        var callbackUrl = Url.Action("ConfirmEmail", "Account", new { userId = user.Id, token }, Request.Scheme)!;
        try
        {
            await _emailService.SendAsync(user.Email!, "Confirma tu cuenta en AfterQuake",
                $"<h2>Bienvenido a AfterQuake</h2><p>Haz clic <a href=\"{HtmlEncoder.Default.Encode(callbackUrl)}\">aquí</a> para confirmar tu correo.</p>");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error al enviar correo de confirmación a {UserId}", user.Id);
        }
    }

    private async Task<IActionResult> ViewWithCaptchaAsync(object model)
    {
        var captcha = await _captchaService.GenerateAsync();
        ViewBag.CaptchaId = captcha.id;
        ViewBag.CaptchaSvg = captcha.svg;
        // Never echo the captcha answer or the password back into the form.
        ModelState.Remove("CaptchaCode");
        ModelState.Remove("CaptchaId");
        ModelState.Remove("Password");
        ModelState.Remove("ConfirmPassword");
        return View(model);
    }

    private IActionResult RedirectToLocal(string? returnUrl)
    {
        if (Url.IsLocalUrl(returnUrl))
            return Redirect(returnUrl);
        return RedirectToAction(nameof(HomeController.Index), "Home");
    }
}

public class LoginViewModel
{
    [Required(ErrorMessage = "Ingresa tu correo.")]
    [EmailAddress(ErrorMessage = "Correo inválido.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresa tu contraseña.")]
    public string Password { get; set; } = string.Empty;

    public bool RememberMe { get; set; }
    public string? CaptchaId { get; set; }
    public string? CaptchaCode { get; set; }
}

public class LoginWith2faViewModel
{
    [Required(ErrorMessage = "Ingresa el código de tu aplicación autenticadora o un código de recuperación.")]
    [StringLength(15, MinimumLength = 6, ErrorMessage = "Ingresa el código de 6 dígitos o un código de recuperación.")]
    public string Code { get; set; } = string.Empty;

    public bool RememberMe { get; set; }
    public bool RememberMachine { get; set; }
}

public class RegisterViewModel
{
    [Required(ErrorMessage = "Ingresa tu correo.")]
    [EmailAddress(ErrorMessage = "Correo inválido.")]
    [StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresa una contraseña.")]
    [StringLength(128, MinimumLength = 12, ErrorMessage = "La contraseña debe tener al menos 12 caracteres.")]
    public string Password { get; set; } = string.Empty;

    [Compare(nameof(Password), ErrorMessage = "Las contraseñas no coinciden.")]
    public string ConfirmPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresa tu nombre.")]
    [StringLength(200, ErrorMessage = "Nombre demasiado largo.")]
    public string FullName { get; set; } = string.Empty;

    [StringLength(20, ErrorMessage = "Documento demasiado largo.")]
    public string? DocumentId { get; set; }

    [StringLength(50, ErrorMessage = "Contacto demasiado largo.")]
    public string? EmergencyContact { get; set; }

    public string? CaptchaId { get; set; }
    public string? CaptchaCode { get; set; }
}

public class ForgotPasswordViewModel
{
    [Required(ErrorMessage = "Ingresa tu correo.")]
    [EmailAddress(ErrorMessage = "Correo inválido.")]
    public string Email { get; set; } = string.Empty;
}

public class ResetPasswordViewModel
{
    [Required]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "El enlace no es válido o ha expirado.")]
    public string Token { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresa una contraseña.")]
    [StringLength(128, MinimumLength = 12, ErrorMessage = "La contraseña debe tener al menos 12 caracteres.")]
    public string Password { get; set; } = string.Empty;

    [Compare(nameof(Password), ErrorMessage = "Las contraseñas no coinciden.")]
    public string ConfirmPassword { get; set; } = string.Empty;
}
