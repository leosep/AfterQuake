using System.ComponentModel.DataAnnotations;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using AfterQuake.Domain.Entities;
using AfterQuake.Web.Middleware;
using AfterQuake.Web.Services;

namespace AfterQuake.Web.Controllers.Api;

[ApiController]
[EnableRateLimiting("StrictRateLimit")]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly JwtService _jwtService;
    private readonly EmailService _emailService;
    private readonly ILogger<AuthController> _logger;

    public AuthController(UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager,
        JwtService jwtService, EmailService emailService, ILogger<AuthController> logger)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _jwtService = jwtService;
        _emailService = emailService;
        _logger = logger;
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var ip = HttpContext.Items["ClientIp"] as string ?? "unknown";
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user == null || !user.IsActive)
        {
            IpBlockingMiddleware.RecordFailure(ip);
            return Unauthorized(new { error = "Credenciales inválidas" });
        }

        var result = await _signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
            return Unauthorized(new { error = "Cuenta bloqueada" });
        if (result.IsNotAllowed)
            return Unauthorized(new { error = "Debes confirmar tu correo antes de iniciar sesión" });
        if (!result.Succeeded)
        {
            IpBlockingMiddleware.RecordFailure(ip);
            return Unauthorized(new { error = "Credenciales inválidas" });
        }

        // CheckPasswordSignInAsync ignores two-factor: enforce it here, otherwise the API
        // would be a way around 2FA.
        if (await _userManager.GetTwoFactorEnabledAsync(user))
        {
            var code = (request.TwoFactorCode ?? string.Empty).Replace(" ", string.Empty).Replace("-", string.Empty);
            if (code.Length == 0)
                return Unauthorized(new { error = "Se requiere el código de verificación", requiresTwoFactor = true });
            if (!await _userManager.VerifyTwoFactorTokenAsync(user, _userManager.Options.Tokens.AuthenticatorTokenProvider, code))
            {
                await _userManager.AccessFailedAsync(user);
                IpBlockingMiddleware.RecordFailure(ip);
                return Unauthorized(new { error = "Código de verificación inválido", requiresTwoFactor = true });
            }
        }

        IpBlockingMiddleware.RecordSuccess(ip);
        await _userManager.ResetAccessFailedCountAsync(user);
        var roles = await _userManager.GetRolesAsync(user);
        var token = _jwtService.GenerateToken(user.Id, user.Email!, roles);

        return Ok(new { token, user.Email, user.FullName, role = roles.FirstOrDefault(), roles });
    }

    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        var user = new ApplicationUser
        {
            UserName = request.Email,
            Email = request.Email,
            FullName = request.FullName,
            PreferredLanguage = "es",
            IsActive = true
        };
        var result = await _userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
            return BadRequest(new { errors = result.Errors.Select(e => e.Description) });

        await _userManager.AddToRoleAsync(user, "Citizen");
        await PasswordExpiration.StampAsync(_userManager, user);

        // Accounts must be confirmed before they can sign in, so the API has to send the
        // confirmation e-mail too; without it API-registered users could never log in.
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

        return Ok(new { message = "Usuario registrado. Revisa tu correo para confirmar la cuenta." });
    }
}

public class LoginRequest
{
    [Required, EmailAddress]
    public string Email { get; set; } = "";

    [Required]
    public string Password { get; set; } = "";

    public string? TwoFactorCode { get; set; }
}

public class RegisterRequest
{
    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = "";

    [Required, StringLength(128, MinimumLength = 12)]
    public string Password { get; set; } = "";

    [Required, StringLength(200)]
    public string FullName { get; set; } = "";
}
