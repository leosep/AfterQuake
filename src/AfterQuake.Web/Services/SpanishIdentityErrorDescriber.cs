using Microsoft.AspNetCore.Identity;

namespace AfterQuake.Web.Services;

/// <summary>
/// Identity's built-in messages are English only; they reach users on registration,
/// password change and password reset, so they are given in Spanish here.
/// </summary>
public class SpanishIdentityErrorDescriber : IdentityErrorDescriber
{
    private static IdentityError Error(string code, string description) => new() { Code = code, Description = description };

    public override IdentityError DefaultError() => Error(nameof(DefaultError), "Ocurrió un error. Intenta nuevamente.");
    public override IdentityError ConcurrencyFailure() => Error(nameof(ConcurrencyFailure), "Los datos cambiaron mientras guardabas. Recarga la página e intenta de nuevo.");
    public override IdentityError PasswordMismatch() => Error(nameof(PasswordMismatch), "La contraseña actual no es correcta.");
    public override IdentityError InvalidToken() => Error(nameof(InvalidToken), "El enlace no es válido o ya expiró. Solicita uno nuevo.");
    public override IdentityError RecoveryCodeRedemptionFailed() => Error(nameof(RecoveryCodeRedemptionFailed), "El código de recuperación no es válido.");
    public override IdentityError LoginAlreadyAssociated() => Error(nameof(LoginAlreadyAssociated), "Ya existe una cuenta vinculada a este inicio de sesión.");
    public override IdentityError InvalidUserName(string? userName) => Error(nameof(InvalidUserName), "El nombre de usuario no es válido.");
    public override IdentityError InvalidEmail(string? email) => Error(nameof(InvalidEmail), "El correo electrónico no es válido.");
    public override IdentityError DuplicateUserName(string userName) => Error(nameof(DuplicateUserName), "Ya existe una cuenta con ese correo.");
    public override IdentityError DuplicateEmail(string email) => Error(nameof(DuplicateEmail), "Ya existe una cuenta con ese correo.");
    public override IdentityError InvalidRoleName(string? role) => Error(nameof(InvalidRoleName), "El rol no es válido.");
    public override IdentityError DuplicateRoleName(string role) => Error(nameof(DuplicateRoleName), "El rol ya existe.");
    public override IdentityError UserAlreadyHasPassword() => Error(nameof(UserAlreadyHasPassword), "La cuenta ya tiene contraseña.");
    public override IdentityError UserLockoutNotEnabled() => Error(nameof(UserLockoutNotEnabled), "El bloqueo no está habilitado para esta cuenta.");
    public override IdentityError UserAlreadyInRole(string role) => Error(nameof(UserAlreadyInRole), "La cuenta ya tiene ese rol.");
    public override IdentityError UserNotInRole(string role) => Error(nameof(UserNotInRole), "La cuenta no tiene ese rol.");
    public override IdentityError PasswordTooShort(int length) => Error(nameof(PasswordTooShort), $"La contraseña debe tener al menos {length} caracteres.");
    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) => Error(nameof(PasswordRequiresUniqueChars), $"La contraseña debe tener al menos {uniqueChars} caracteres distintos.");
    public override IdentityError PasswordRequiresNonAlphanumeric() => Error(nameof(PasswordRequiresNonAlphanumeric), "La contraseña debe tener al menos un símbolo (por ejemplo ! o #).");
    public override IdentityError PasswordRequiresDigit() => Error(nameof(PasswordRequiresDigit), "La contraseña debe tener al menos un número.");
    public override IdentityError PasswordRequiresLower() => Error(nameof(PasswordRequiresLower), "La contraseña debe tener al menos una minúscula.");
    public override IdentityError PasswordRequiresUpper() => Error(nameof(PasswordRequiresUpper), "La contraseña debe tener al menos una mayúscula.");
}
