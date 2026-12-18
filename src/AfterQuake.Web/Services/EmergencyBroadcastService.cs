using Microsoft.AspNetCore.SignalR;
using AfterQuake.Application.DTOs;
using AfterQuake.Application.Interfaces;
using AfterQuake.Web.Hubs;

namespace AfterQuake.Web.Services;

/// <summary>
/// Real-time push. A failure here must never undo or fail the report that triggered it,
/// so errors are logged and swallowed.
/// </summary>
public class EmergencyBroadcastService : IEmergencyBroadcastService
{
    private readonly IHubContext<EmergencyHub> _hubContext;
    private readonly ILogger<EmergencyBroadcastService> _logger;

    public EmergencyBroadcastService(IHubContext<EmergencyHub> hubContext, ILogger<EmergencyBroadcastService> logger)
    {
        _hubContext = hubContext;
        _logger = logger;
    }

    public async Task BroadcastEmergencyAsync(EmergencyReportDto dto)
    {
        try
        {
            // Responders see every emergency; people following a zone see that zone's.
            // Reporter phone numbers are never broadcast.
            var payload = new
            {
                dto.Id,
                dto.EmergencyType,
                dto.EmergencyTypeName,
                dto.Description,
                dto.Address,
                dto.ZoneCode,
                dto.Latitude,
                dto.Longitude,
                dto.RequiresImmediateRescue,
                dto.ReportedAt
            };
            var groups = new List<string> { EmergencyHub.RespondersGroup };
            if (!string.IsNullOrWhiteSpace(dto.ZoneCode))
                groups.Add($"zone_{dto.ZoneCode}");
            await _hubContext.Clients.Groups(groups).SendAsync("ReceiveEmergencyAlert", payload);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudo difundir la emergencia {EmergencyId}", dto.Id);
        }
    }

    public async Task BroadcastAlertAsync(AlertDto dto)
    {
        try
        {
            var group = string.IsNullOrWhiteSpace(dto.ZoneCode) ? EmergencyHub.GeneralGroup : $"zone_{dto.ZoneCode}";
            await _hubContext.Clients.Group(group).SendAsync("ReceiveEmergencyAlert", dto);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudo difundir la alerta {AlertId}", dto.Id);
        }
    }
}
