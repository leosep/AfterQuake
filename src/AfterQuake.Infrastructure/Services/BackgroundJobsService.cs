using AfterQuake.Application.Interfaces;
using AfterQuake.Domain.Entities;
using AfterQuake.Domain.Enumerations;
using AfterQuake.Domain.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AfterQuake.Infrastructure.Services;

/// <summary>
/// Periodic jobs. Each job runs in its own loop, so a slow run can never overlap the next
/// one (the old timers could), and every match is notified only once: the old version
/// re-sent the same notification every 5-10 minutes forever.
/// </summary>
public class BackgroundJobsService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<BackgroundJobsService> _logger;

    public BackgroundJobsService(IServiceScopeFactory scopeFactory, ILogger<BackgroundJobsService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        RunPeriodicallyAsync(CrossReferenceMissingAsync, "Cross-reference missing persons with hospital patients", TimeSpan.FromMinutes(5), stoppingToken),
        RunPeriodicallyAsync(DeactivateExpiredAlertsAsync, "Deactivate expired alerts", TimeSpan.FromMinutes(15), stoppingToken),
        RunPeriodicallyAsync(MatchHelpOffersAsync, "Match help offers to pending requests", TimeSpan.FromMinutes(10), stoppingToken));

    private async Task RunPeriodicallyAsync(Func<IServiceProvider, CancellationToken, Task> job, string jobName, TimeSpan period, CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(period);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    await job(scope.ServiceProvider, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Background job failed: {JobName}", jobName);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    private async Task CrossReferenceMissingAsync(IServiceProvider services, CancellationToken ct)
    {
        var uow = services.GetRequiredService<IUnitOfWork>();
        var notificationService = services.GetRequiredService<INotificationService>();

        var missingPersons = await uow.Repository<PersonReport>().FindAsync(p =>
            p.ReportType == PersonReportType.Missing && p.Status == PersonReportStatus.Active, ct);
        var patients = await uow.Repository<UnidentifiedPatient>().FindAsync(p => !p.IsIdentified, ct);

        var matchCount = 0;
        foreach (var patient in patients)
        {
            foreach (var match in missingPersons.Where(m => PatientMatchesPerson(m, patient)))
            {
                matchCount++;
                var message = $"Paciente {patient.Id} ({patient.HospitalName}) podría coincidir con la persona desaparecida {match.MissingPersonName} ({match.Id}) en zona {match.ZoneCode}.";
                if (await AlreadyNotifiedAsync(uow, message, ct))
                    continue;

                _logger.LogInformation("Potential match: patient {PatientId} -> missing person report {PersonId}", patient.Id, match.Id);
                await notificationService.SendToRoleAsync("Administrator", "Posible coincidencia paciente-desaparecido", message, $"/Person/Details/{match.Id}");
            }
        }

        if (patients.Count > 0 || missingPersons.Count > 0)
            _logger.LogInformation("Cross-reference check: {PatientCount} patients, {MissingCount} missing persons, {MatchCount} potential matches",
                patients.Count, missingPersons.Count, matchCount);
    }

    internal static bool PatientMatchesPerson(PersonReport person, UnidentifiedPatient patient)
    {
        if (!string.IsNullOrEmpty(patient.ZoneCode) && !string.IsNullOrEmpty(person.ZoneCode) &&
            !string.Equals(patient.ZoneCode, person.ZoneCode, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrWhiteSpace(patient.Gender) && !string.IsNullOrWhiteSpace(person.Gender) &&
            !string.Equals(patient.Gender.Trim(), person.Gender.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrWhiteSpace(patient.PhysicalDescription) &&
            !string.IsNullOrWhiteSpace(person.Description) &&
            person.Description.Contains(patient.PhysicalDescription, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrWhiteSpace(patient.Clothing) &&
            ((!string.IsNullOrWhiteSpace(person.LastKnownClothing) && person.LastKnownClothing.Contains(patient.Clothing, StringComparison.OrdinalIgnoreCase)) ||
             (!string.IsNullOrWhiteSpace(person.PhysicalCharacteristics) && person.PhysicalCharacteristics.Contains(patient.Clothing, StringComparison.OrdinalIgnoreCase))))
            return true;

        if (!string.IsNullOrWhiteSpace(patient.EstimatedAge) &&
            person.Age.HasValue &&
            int.TryParse(patient.EstimatedAge, out var estAge) &&
            Math.Abs(person.Age.Value - estAge) <= 5)
            return true;

        return false;
    }

    private async Task DeactivateExpiredAlertsAsync(IServiceProvider services, CancellationToken ct)
    {
        var uow = services.GetRequiredService<IUnitOfWork>();
        var repo = uow.Repository<Alert>();
        var now = DateTime.UtcNow;
        var expired = await repo.FindAsync(a => a.IsActive && a.ExpiresAt != null && a.ExpiresAt <= now, ct);
        if (expired.Count == 0)
            return;

        foreach (var alert in expired)
        {
            alert.IsActive = false;
            await repo.UpdateAsync(alert, ct);
        }

        await uow.SaveChangesAsync(ct);
        _logger.LogInformation("Deactivated {Count} expired alerts", expired.Count);
    }

    private async Task MatchHelpOffersAsync(IServiceProvider services, CancellationToken ct)
    {
        var uow = services.GetRequiredService<IUnitOfWork>();
        var notificationService = services.GetRequiredService<INotificationService>();

        var offers = await uow.Repository<HelpOffer>().FindAsync(o => o.IsAvailable && o.ZoneCode != null, ct);
        var pendingRequests = await uow.Repository<HelpRequest>().FindAsync(r => r.Status == HelpRequestStatus.Pending && r.ZoneCode != null, ct);

        var matchCount = 0;
        foreach (var offer in offers)
        {
            foreach (var request in pendingRequests.Where(r => string.Equals(r.ZoneCode, offer.ZoneCode, StringComparison.OrdinalIgnoreCase)))
            {
                matchCount++;
                if (!string.IsNullOrEmpty(offer.UserId))
                {
                    var message = $"Tu ofrecimiento de ayuda ({offer.OfferType}) podría coincidir con una solicitud ({request.RequestType}) en {request.ZoneCode}. Ref: {request.Id}";
                    if (!await AlreadyNotifiedAsync(uow, message, ct))
                        await notificationService.SendToUserAsync(offer.UserId, "Posible coincidencia de ayuda", message, "/HelpRequest");
                }

                if (!string.IsNullOrEmpty(request.UserId))
                {
                    var message = $"Tu solicitud de ayuda ({request.RequestType}) podría coincidir con un ofrecimiento ({offer.OfferType}) en {request.ZoneCode}. Ref: {offer.Id}";
                    if (!await AlreadyNotifiedAsync(uow, message, ct))
                        await notificationService.SendToUserAsync(request.UserId, "Posible coincidencia de ayuda", message, "/HelpRequest");
                }
            }
        }

        _logger.LogInformation("Help offer matching: {OfferCount} offers checked, {RequestCount} pending requests, {MatchCount} potential matches",
            offers.Count, pendingRequests.Count, matchCount);
    }

    private static Task<bool> AlreadyNotifiedAsync(IUnitOfWork uow, string message, CancellationToken ct) =>
        uow.Repository<Notification>().AnyAsync(n => n.Message == message, ct);
}
