using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace AfterQuake.Web.Hubs;

[Authorize]
public class NotificationHub : Hub
{
    // Clients may join public topic groups only. Joining "user_<id>" would have let anyone
    // read another user's private notifications.
    public Task JoinGroup(string groupName) =>
        IsJoinable(groupName) ? Groups.AddToGroupAsync(Context.ConnectionId, groupName) : Task.CompletedTask;

    public Task LeaveGroup(string groupName) =>
        IsJoinable(groupName) ? Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName) : Task.CompletedTask;

    public override async Task OnConnectedAsync()
    {
        if (!string.IsNullOrEmpty(Context.UserIdentifier))
            await Groups.AddToGroupAsync(Context.ConnectionId, $"user_{Context.UserIdentifier}");
        await base.OnConnectedAsync();
    }

    private static bool IsJoinable(string? groupName) =>
        !string.IsNullOrWhiteSpace(groupName) && groupName.Length <= 60 &&
        !groupName.StartsWith("user_", StringComparison.OrdinalIgnoreCase) &&
        !groupName.Equals("responders", StringComparison.OrdinalIgnoreCase);
}
