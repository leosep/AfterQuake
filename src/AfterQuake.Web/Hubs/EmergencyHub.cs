using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace AfterQuake.Web.Hubs;

[Authorize]
public class EmergencyHub : Hub
{
    public const string GeneralGroup = "zone_general";
    public const string RespondersGroup = "responders";
    private static readonly string[] ResponderRoles = { "SuperAdministrator", "Administrator", "ReliefOrganization", "Volunteer" };

    // Everybody receives general alerts; responders also receive every new emergency.
    // Before, nobody was ever added to any group, so no broadcast reached anyone.
    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, GeneralGroup);
        if (ResponderRoles.Any(role => Context.User?.IsInRole(role) == true))
            await Groups.AddToGroupAsync(Context.ConnectionId, RespondersGroup);
        await base.OnConnectedAsync();
    }

    public Task SubscribeToZone(string zoneCode) =>
        IsValidZone(zoneCode) ? Groups.AddToGroupAsync(Context.ConnectionId, $"zone_{zoneCode}") : Task.CompletedTask;

    public Task UnsubscribeFromZone(string zoneCode) =>
        IsValidZone(zoneCode) ? Groups.RemoveFromGroupAsync(Context.ConnectionId, $"zone_{zoneCode}") : Task.CompletedTask;

    private static bool IsValidZone(string? zoneCode) =>
        !string.IsNullOrWhiteSpace(zoneCode) && zoneCode.Length <= 50;
}
