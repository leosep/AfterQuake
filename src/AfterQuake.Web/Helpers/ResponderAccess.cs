using System.Security.Claims;
using AfterQuake.Application.DTOs;

namespace AfterQuake.Web.Helpers;

/// <summary>Who may see the contact data (names, phones, e-mails) of people asking for help.</summary>
public static class ResponderAccess
{
    public static bool IsResponder(this ClaimsPrincipal user) =>
        user.IsInRole("SuperAdministrator") || user.IsInRole("Administrator") ||
        user.IsInRole("ReliefOrganization") || user.IsInRole("Volunteer");

    public static bool IsAdmin(this ClaimsPrincipal user) =>
        user.IsInRole("SuperAdministrator") || user.IsInRole("Administrator");

    public static HelpRequestDto WithoutContactData(this HelpRequestDto dto) => new()
    {
        Id = dto.Id,
        RequestTypeName = dto.RequestTypeName,
        RequestType = dto.RequestType,
        PriorityName = dto.PriorityName,
        Priority = dto.Priority,
        StatusName = dto.StatusName,
        Status = dto.Status,
        Description = dto.Description,
        PeopleCount = dto.PeopleCount,
        Latitude = dto.Latitude,
        Longitude = dto.Longitude,
        Address = dto.Address,
        ZoneCode = dto.ZoneCode,
        RequestedAt = dto.RequestedAt,
        IsUrgent = dto.IsUrgent,
        ResolvedAt = dto.ResolvedAt
    };
}
