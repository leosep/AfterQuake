using Microsoft.Extensions.Diagnostics.HealthChecks;
using AfterQuake.Domain.Interfaces;
using AfterQuake.Domain.Entities;

namespace AfterQuake.Web.HealthChecks;

public class AfterQuakeHealthCheck : IHealthCheck
{
    private readonly IUnitOfWork _uow;

    public AfterQuakeHealthCheck(IUnitOfWork uow) => _uow = uow;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object>();

        try
        {
            // Reaching this line without an exception means the database answered.
            var contactCount = await _uow.Repository<ContactDirectory>().CountAsync(_ => true, cancellationToken);
            data["Database:Connectivity"] = "Healthy";
            data["SeedData:EmergencyContacts"] = contactCount;
            data["Data:Shelters"] = await _uow.Repository<Shelter>().CountAsync(_ => true, cancellationToken);
            data["Data:Emergencies"] = await _uow.Repository<EmergencyReport>().CountAsync(_ => true, cancellationToken);

            // The emergency phone directory is the essential seeded data; shelters are created later by staff.
            if (contactCount > 0)
                return HealthCheckResult.Healthy("La aplicación funciona correctamente. Base de datos conectada y datos esenciales presentes.", data);

            return HealthCheckResult.Degraded("La base de datos está conectada pero faltan datos semilla esenciales.", data: data);
        }
        catch (Exception ex)
        {
            data["Database:Error"] = ex.Message;
            return HealthCheckResult.Unhealthy("Error al verificar el estado de la aplicación.", ex, data);
        }
    }
}
