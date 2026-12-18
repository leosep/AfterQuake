using FluentValidation;
using AfterQuake.Application.DTOs;

namespace AfterQuake.Application.Validators;

internal static class Limits
{
    // ZoneCode is an indexed nvarchar(450) column; longer values would fail in SQL with a 500.
    public const int ZoneCode = 50;
    public const int Name = 200;
    public const int Phone = 20;
    public const int Email = 256;
    public const int Address = 500;
    public const int Text = 2000;
}

public class CreateEmergencyReportValidator : AbstractValidator<CreateEmergencyReportDto>
{
    public CreateEmergencyReportValidator()
    {
        RuleFor(x => x.EmergencyType).IsInEnum().WithMessage("Selecciona un tipo de emergencia válido.");
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90).WithMessage("Latitud inválida.");
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180).WithMessage("Longitud inválida.");
        RuleFor(x => x.AffectedPeople).InclusiveBetween(0, 100000).WithMessage("Número de afectados inválido.");
        RuleFor(x => x.ReporterPhone).MaximumLength(Limits.Phone).WithMessage("Teléfono demasiado largo.");
        RuleFor(x => x.Description).MaximumLength(Limits.Text).WithMessage("La descripción es demasiado larga (máx. 2000 caracteres).");
        RuleFor(x => x.Address).MaximumLength(Limits.Address).WithMessage("La dirección es demasiado larga.");
        RuleFor(x => x.ZoneCode).MaximumLength(Limits.ZoneCode).WithMessage("Código de zona demasiado largo.");
        RuleFor(x => x).Must(x => !(x.Latitude == 0 && x.Longitude == 0 && string.IsNullOrWhiteSpace(x.Address)))
            .WithMessage("No se pudo determinar tu ubicación. Indica una dirección de referencia.");
    }
}

public class CreatePersonReportValidator : AbstractValidator<CreatePersonReportDto>
{
    public CreatePersonReportValidator()
    {
        RuleFor(x => x.ReportType).IsInEnum().WithMessage("Tipo de reporte inválido.");
        RuleFor(x => x.MissingPersonName).NotEmpty().WithMessage("El nombre de la persona es obligatorio.")
            .MaximumLength(Limits.Name).WithMessage("El nombre es demasiado largo.");
        RuleFor(x => x.ContactPhone).NotEmpty().WithMessage("El teléfono de contacto es obligatorio.")
            .MaximumLength(Limits.Phone).WithMessage("Teléfono demasiado largo.");
        RuleFor(x => x.ContactName).MaximumLength(Limits.Name).WithMessage("Nombre de contacto demasiado largo.");
        RuleFor(x => x.ContactEmail).MaximumLength(Limits.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.ContactEmail))
            .WithMessage("Correo de contacto inválido.");
        RuleFor(x => x.Description).MaximumLength(Limits.Text).WithMessage("La descripción es demasiado larga.");
        RuleFor(x => x.PhysicalCharacteristics).MaximumLength(Limits.Text).WithMessage("Las señas son demasiado largas.");
        RuleFor(x => x.LastKnownAddress).MaximumLength(Limits.Address).WithMessage("La dirección es demasiado larga.");
        RuleFor(x => x.ZoneCode).MaximumLength(Limits.ZoneCode).WithMessage("Código de zona demasiado largo.");
        RuleFor(x => x.LastKnownLatitude).InclusiveBetween(-90, 90).When(x => x.LastKnownLatitude.HasValue).WithMessage("Latitud inválida.");
        RuleFor(x => x.LastKnownLongitude).InclusiveBetween(-180, 180).When(x => x.LastKnownLongitude.HasValue).WithMessage("Longitud inválida.");
        RuleFor(x => x.LastSeenAt).Must(d => d is null || d <= DateTime.Now.AddDays(1))
            .WithMessage("La fecha de última vez visto no puede estar en el futuro.");
        When(x => x.Age.HasValue, () =>
        {
            RuleFor(x => x.Age!.Value).InclusiveBetween(0, 120).WithMessage("Edad inválida.");
        });
    }
}

public class ReportFoundValidator : AbstractValidator<ReportFoundDto>
{
    public ReportFoundValidator()
    {
        RuleFor(x => x.ReportId).NotEmpty().WithMessage("Indica el ID del reporte de la persona desaparecida.");
        RuleFor(x => x.FoundByName).NotEmpty().WithMessage("Indica tu nombre.")
            .MaximumLength(Limits.Name).WithMessage("Nombre demasiado largo.");
        RuleFor(x => x.FoundByPhone).NotEmpty().WithMessage("Indica tu teléfono.")
            .MaximumLength(Limits.Phone).WithMessage("Teléfono demasiado largo.");
        RuleFor(x => x.FoundAddress).MaximumLength(Limits.Address).WithMessage("La ubicación es demasiado larga.");
        RuleFor(x => x.FoundNotes).MaximumLength(Limits.Text).WithMessage("Las notas son demasiado largas.");
        RuleFor(x => x.FoundLatitude).InclusiveBetween(-90, 90).When(x => x.FoundLatitude.HasValue).WithMessage("Latitud inválida.");
        RuleFor(x => x.FoundLongitude).InclusiveBetween(-180, 180).When(x => x.FoundLongitude.HasValue).WithMessage("Longitud inválida.");
    }
}

public class MarkSafeValidator : AbstractValidator<MarkSafeDto>
{
    public MarkSafeValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().WithMessage("Indica tu nombre completo para que tu familia pueda encontrarte.")
            .MaximumLength(Limits.Name).WithMessage("Nombre demasiado largo.");
        RuleFor(x => x.ContactPhone).MaximumLength(Limits.Phone).WithMessage("Teléfono demasiado largo.");
        RuleFor(x => x.ZoneCode).MaximumLength(Limits.ZoneCode).WithMessage("Código de zona demasiado largo.");
        RuleFor(x => x.Address).MaximumLength(Limits.Address).WithMessage("La ubicación es demasiado larga.");
        RuleFor(x => x.Message).MaximumLength(Limits.Text).WithMessage("El mensaje es demasiado largo.");
    }
}

public class RegisterHospitalPatientValidator : AbstractValidator<RegisterHospitalPatientDto>
{
    public RegisterHospitalPatientValidator()
    {
        RuleFor(x => x.HospitalName).NotEmpty().WithMessage("Indica el hospital.")
            .MaximumLength(Limits.Name).WithMessage("Nombre de hospital demasiado largo.");
        RuleFor(x => x.HospitalContact).MaximumLength(Limits.Phone).WithMessage("Teléfono demasiado largo.");
        RuleFor(x => x.EstimatedAge).MaximumLength(20).WithMessage("Edad estimada demasiado larga.");
        RuleFor(x => x.Gender).MaximumLength(20);
        RuleFor(x => x.ZoneCode).MaximumLength(Limits.ZoneCode).WithMessage("Código de zona demasiado largo.");
        RuleFor(x => x.PhysicalDescription).MaximumLength(Limits.Text);
        RuleFor(x => x.Clothing).MaximumLength(Limits.Text);
        RuleFor(x => x.DistinctiveMarks).MaximumLength(Limits.Text);
        RuleFor(x => x.MedicalCondition).MaximumLength(Limits.Text);
        RuleFor(x => x.Notes).MaximumLength(Limits.Text);
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.PhysicalDescription) || !string.IsNullOrWhiteSpace(x.DistinctiveMarks) || !string.IsNullOrWhiteSpace(x.Clothing))
            .WithMessage("Describe al paciente (descripción física, vestimenta o señas) para que su familia pueda reconocerlo.");
    }
}

public class CreateHelpRequestValidator : AbstractValidator<CreateHelpRequestDto>
{
    public CreateHelpRequestValidator()
    {
        RuleFor(x => x.RequestType).IsInEnum().WithMessage("Selecciona un tipo de ayuda válido.");
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90).WithMessage("Latitud inválida.");
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180).WithMessage("Longitud inválida.");
        RuleFor(x => x.PeopleCount).InclusiveBetween(1, 100).WithMessage("Número de personas inválido.");
        RuleFor(x => x.RequesterPhone).NotEmpty().WithMessage("El teléfono es obligatorio.")
            .MaximumLength(Limits.Phone).WithMessage("Teléfono demasiado largo.");
        RuleFor(x => x.RequesterName).MaximumLength(Limits.Name).WithMessage("Nombre demasiado largo.");
        RuleFor(x => x.RequesterEmail).MaximumLength(Limits.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.RequesterEmail))
            .WithMessage("Correo inválido.");
        RuleFor(x => x.Description).MaximumLength(Limits.Text).WithMessage("La descripción es demasiado larga.");
        RuleFor(x => x.Address).MaximumLength(Limits.Address).WithMessage("La dirección es demasiado larga.");
        RuleFor(x => x.ZoneCode).MaximumLength(Limits.ZoneCode).WithMessage("Código de zona demasiado largo.");
        RuleFor(x => x).Must(x => !(x.Latitude == 0 && x.Longitude == 0 && string.IsNullOrWhiteSpace(x.Address)))
            .WithMessage("No se pudo determinar tu ubicación. Indica una dirección de referencia.");
    }
}

public class CreateHelpOfferValidator : AbstractValidator<CreateHelpOfferDto>
{
    public CreateHelpOfferValidator()
    {
        RuleFor(x => x.OfferType).IsInEnum().WithMessage("Tipo de ofrecimiento inválido.");
        RuleFor(x => x.Quantity).InclusiveBetween(1, 100000).WithMessage("Cantidad inválida.");
        RuleFor(x => x.Description).MaximumLength(Limits.Text);
        RuleFor(x => x.Address).MaximumLength(Limits.Address);
        RuleFor(x => x.ZoneCode).MaximumLength(Limits.ZoneCode);
        RuleFor(x => x.ContactName).MaximumLength(Limits.Name);
        RuleFor(x => x.ContactPhone).MaximumLength(Limits.Phone);
        RuleFor(x => x.ContactEmail).MaximumLength(Limits.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.ContactEmail));
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90).When(x => x.Latitude.HasValue);
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180).When(x => x.Longitude.HasValue);
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.ContactPhone) || !string.IsNullOrWhiteSpace(x.ContactEmail))
            .WithMessage("Indica un teléfono o correo de contacto.");
    }
}

public class CreateAlertValidator : AbstractValidator<CreateAlertDto>
{
    public CreateAlertValidator()
    {
        RuleFor(x => x.AlertType).IsInEnum().WithMessage("Tipo de alerta inválido.");
        RuleFor(x => x.Severity).IsInEnum().WithMessage("Severidad inválida.");
        RuleFor(x => x.Title).NotEmpty().WithMessage("El título es obligatorio.")
            .MaximumLength(Limits.Name).WithMessage("El título es demasiado largo.");
        RuleFor(x => x.Message).MaximumLength(4000).WithMessage("El mensaje es demasiado largo.");
        RuleFor(x => x.ZoneCode).MaximumLength(Limits.ZoneCode).WithMessage("Código de zona demasiado largo.");
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90).When(x => x.Latitude.HasValue).WithMessage("Latitud inválida.");
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180).When(x => x.Longitude.HasValue).WithMessage("Longitud inválida.");
    }
}

public class CreateShelterValidator : AbstractValidator<CreateShelterDto>
{
    public CreateShelterValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("El nombre del albergue es obligatorio.")
            .MaximumLength(Limits.Name).WithMessage("Nombre demasiado largo.");
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90).WithMessage("Latitud inválida.");
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180).WithMessage("Longitud inválida.");
        RuleFor(x => x).Must(x => !(x.Latitude == 0 && x.Longitude == 0))
            .WithMessage("Indica las coordenadas del albergue para que aparezca en el mapa.");
        RuleFor(x => x.TotalCapacity).InclusiveBetween(1, 100000).WithMessage("La capacidad debe ser mayor a 0.");
        RuleFor(x => x.Description).MaximumLength(Limits.Text);
        RuleFor(x => x.Address).MaximumLength(Limits.Address);
        RuleFor(x => x.ZoneCode).MaximumLength(Limits.ZoneCode).WithMessage("Código de zona demasiado largo.");
        RuleFor(x => x.ContactPhone).MaximumLength(Limits.Phone).WithMessage("Teléfono demasiado largo.");
    }
}

public class UpdateServiceStatusValidator : AbstractValidator<UpdateServiceStatusDto>
{
    public UpdateServiceStatusValidator()
    {
        RuleFor(x => x.ServiceType).IsInEnum().WithMessage("Servicio inválido.");
        RuleFor(x => x.StatusType).IsInEnum().WithMessage("Estado inválido.");
        RuleFor(x => x.ZoneCode).MaximumLength(Limits.ZoneCode).WithMessage("Código de zona demasiado largo.");
        RuleFor(x => x.Description).MaximumLength(Limits.Text);
    }
}

public class CreateDonationValidator : AbstractValidator<CreateDonationDto>
{
    public CreateDonationValidator()
    {
        RuleFor(x => x.DonationType).IsInEnum().WithMessage("Tipo de donación inválido.");
        When(x => x.DonationType == Domain.Enumerations.DonationType.Monetary, () =>
        {
            // The column is decimal(18,2): anything larger would fail in SQL with a 500.
            RuleFor(x => x.MonetaryAmount).NotNull().WithMessage("El monto es obligatorio.")
                .GreaterThan(0).WithMessage("El monto debe ser mayor a 0.")
                .LessThanOrEqualTo(1_000_000_000m).WithMessage("El monto es demasiado alto.");
        });
        When(x => x.DonationType == Domain.Enumerations.DonationType.InKind, () =>
        {
            RuleFor(x => x.ItemName).NotEmpty().WithMessage("El nombre del artículo es obligatorio.")
                .MaximumLength(Limits.Name).WithMessage("Nombre de artículo demasiado largo.");
            RuleFor(x => x.ItemQuantity).NotNull().WithMessage("La cantidad es obligatoria.")
                .InclusiveBetween(1, 10_000_000).WithMessage("La cantidad debe ser mayor a 0.");
        });
        RuleFor(x => x.ItemUnit).MaximumLength(50);
        RuleFor(x => x.Description).MaximumLength(Limits.Text);
        RuleFor(x => x.DonorName).MaximumLength(Limits.Name).WithMessage("Nombre demasiado largo.");
    }
}

public class RegisterVolunteerValidator : AbstractValidator<RegisterVolunteerDto>
{
    public RegisterVolunteerValidator()
    {
        RuleFor(x => x.Skills).NotEmpty().WithMessage("Indica al menos una habilidad.")
            .MaximumLength(1000).WithMessage("La lista de habilidades es demasiado larga.");
        RuleFor(x => x.Certifications).MaximumLength(1000);
        RuleFor(x => x.Notes).MaximumLength(Limits.Text);
        RuleFor(x => x.ZoneCode).MaximumLength(Limits.ZoneCode).WithMessage("Código de zona demasiado largo.");
        RuleFor(x => x.MaxHoursPerDay).InclusiveBetween(1, 24).WithMessage("Horas por día inválidas.");
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90).When(x => x.Latitude.HasValue);
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180).When(x => x.Longitude.HasValue);
    }
}
