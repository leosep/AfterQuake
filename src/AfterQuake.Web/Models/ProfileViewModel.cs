using System.ComponentModel.DataAnnotations;

namespace AfterQuake.Web.Models;

public class ProfileViewModel
{
    [Required(ErrorMessage = "Ingresa tu nombre.")]
    [StringLength(200, ErrorMessage = "Nombre demasiado largo.")]
    public string FullName { get; set; } = "";

    public string Email { get; set; } = "";

    [StringLength(20, ErrorMessage = "Documento demasiado largo.")]
    public string? DocumentId { get; set; }

    [StringLength(50, ErrorMessage = "Contacto demasiado largo.")]
    public string? EmergencyContact { get; set; }

    public string PreferredLanguage { get; set; } = "es";
    public bool TwoFactorEnabled { get; set; }
    public bool PasswordExpired { get; set; }
}
