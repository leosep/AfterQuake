using AfterQuake.Domain.Enumerations;

namespace AfterQuake.Web.Helpers;

/// <summary>Spanish labels for enum values and local (Dominican Republic) times for display.</summary>
public static class DisplayHelpers
{
    private static readonly Dictionary<Enum, string> Labels = new()
    {
        [EmergencyType.StructuralCollapse] = "Colapso estructural",
        [EmergencyType.Fire] = "Incendio",
        [EmergencyType.Flood] = "Inundación",
        [EmergencyType.Landslide] = "Deslizamiento",
        [EmergencyType.Medical] = "Emergencia médica",
        [EmergencyType.Tsunami] = "Tsunami",
        [EmergencyType.GasLeak] = "Fuga de gas",
        [EmergencyType.Other] = "Otra",

        [EmergencyStatus.Pending] = "Pendiente",
        [EmergencyStatus.Assigned] = "Asignada",
        [EmergencyStatus.InProgress] = "En curso",
        [EmergencyStatus.Resolved] = "Resuelta",
        [EmergencyStatus.Cancelled] = "Cancelada",

        [EmergencySeverity.Low] = "Baja",
        [EmergencySeverity.Medium] = "Media",
        [EmergencySeverity.High] = "Alta",
        [EmergencySeverity.Critical] = "Crítica",

        [AlertLevel.Green] = "Verde",
        [AlertLevel.Yellow] = "Amarilla",
        [AlertLevel.Orange] = "Naranja",
        [AlertLevel.Red] = "Roja",

        [AlertType.Aftershock] = "Réplica",
        [AlertType.Tsunami] = "Tsunami",
        [AlertType.Evacuation] = "Evacuación",
        [AlertType.ShelterUpdate] = "Albergues",
        [AlertType.ServiceRestoration] = "Servicios",
        [AlertType.General] = "General",
        [AlertType.Weather] = "Clima",

        [PersonReportType.Missing] = "Desaparecido",
        [PersonReportType.Found] = "Encontrado",
        [PersonReportType.Safe] = "A salvo",

        [PersonReportStatus.Active] = "Activo",
        [PersonReportStatus.Resolved] = "Resuelto",
        [PersonReportStatus.Duplicate] = "Duplicado",
        [PersonReportStatus.Closed] = "Cerrado",

        [HelpRequestType.Water] = "Agua",
        [HelpRequestType.Food] = "Alimentos",
        [HelpRequestType.Shelter] = "Albergue",
        [HelpRequestType.Medicine] = "Medicamentos",
        [HelpRequestType.MedicalAttention] = "Atención médica",
        [HelpRequestType.Rescue] = "Rescate",
        [HelpRequestType.Transportation] = "Transporte",
        [HelpRequestType.Clothing] = "Ropa",
        [HelpRequestType.Hygiene] = "Higiene",
        [HelpRequestType.Communication] = "Comunicación",
        [HelpRequestType.Other] = "Otra",

        [HelpRequestPriority.Low] = "Baja",
        [HelpRequestPriority.Medium] = "Media",
        [HelpRequestPriority.High] = "Alta",
        [HelpRequestPriority.Critical] = "Crítica",

        [HelpRequestStatus.Pending] = "Pendiente",
        [HelpRequestStatus.Assigned] = "Asignada",
        [HelpRequestStatus.InProgress] = "En curso",
        [HelpRequestStatus.Resolved] = "Resuelta",
        [HelpRequestStatus.Cancelled] = "Cancelada",

        [ShelterStatus.Active] = "Abierto",
        [ShelterStatus.Full] = "Lleno",
        [ShelterStatus.Closed] = "Cerrado",
        [ShelterStatus.UnderRepair] = "En reparación",

        [DonationType.Monetary] = "Monetaria",
        [DonationType.InKind] = "En especie",

        [DonationStatus.Pending] = "Pendiente",
        [DonationStatus.Received] = "Recibida",
        [DonationStatus.Distributed] = "Distribuida",
        [DonationStatus.Cancelled] = "Cancelada",

        [ServiceType.Water] = "Agua",
        [ServiceType.Electricity] = "Electricidad",
        [ServiceType.Gas] = "Gas",
        [ServiceType.Telecommunications] = "Telefonía",
        [ServiceType.Roads] = "Vías",
        [ServiceType.Internet] = "Internet",

        [ServiceStatusType.Operational] = "Operativo",
        [ServiceStatusType.Partial] = "Parcial",
        [ServiceStatusType.Interrupted] = "Interrumpido",
        [ServiceStatusType.Critical] = "Crítico",

        [VolunteerStatus.Available] = "Disponible",
        [VolunteerStatus.Assigned] = "Asignado",
        [VolunteerStatus.OnDuty] = "En servicio",
        [VolunteerStatus.Resting] = "Descansando",
        [VolunteerStatus.Unavailable] = "No disponible",
    };

    public static string ToLabel(this Enum value) =>
        Labels.TryGetValue(value, out var label) ? label : value.ToString();

    private static readonly TimeZoneInfo LocalZone = FindLocalZone();

    private static TimeZoneInfo FindLocalZone()
    {
        foreach (var id in new[] { "America/Santo_Domingo", "SA Western Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("AST", TimeSpan.FromHours(-4), "AST", "AST");
    }

    /// <summary>Dates are stored in UTC; people read them in Dominican time (UTC-4).</summary>
    public static DateTime ToLocal(this DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), LocalZone);

    public static string ToLocalString(this DateTime utc, string format = "dd/MM/yyyy HH:mm") =>
        utc.ToLocal().ToString(format);

    public static string ToLocalString(this DateTime? utc, string format = "dd/MM/yyyy HH:mm") =>
        utc.HasValue ? utc.Value.ToLocalString(format) : "—";

    /// <summary>Converts a time typed in Dominican local time (datetime-local input) to UTC.</summary>
    public static DateTime LocalToUtc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), LocalZone);
}
