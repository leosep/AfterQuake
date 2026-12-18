using System.Globalization;
using System.Net;
using System.Text;
using AfterQuake.Domain.Entities;
using AfterQuake.Domain.Interfaces;
using AfterQuake.Application.DTOs;
using AfterQuake.Web.Helpers;

namespace AfterQuake.Web.Services;

public class ExportService
{
    private readonly IUnitOfWork _uow;

    public ExportService(IUnitOfWork uow) => _uow = uow;

    public async Task<byte[]> ExportEmergenciesToCsvAsync()
    {
        var items = await _uow.Repository<EmergencyReport>().FindAsync(e => !e.IsDeleted);
        return BuildCsv(
            new[] { "Id", "Tipo", "Severidad", "Estado", "Zona", "Dirección", "Latitud", "Longitud", "Afectados", "Fecha (hora RD)", "Descripción" },
            items.OrderByDescending(e => e.ReportedAt).Select(e => new object?[]
            {
                e.Id, e.EmergencyType.ToLabel(), e.Severity.ToLabel(), e.Status.ToLabel(), e.ZoneCode, e.Address,
                e.Latitude, e.Longitude, e.AffectedPeople, e.ReportedAt.ToLocalString(), e.Description
            }));
    }

    public async Task<byte[]> ExportPersonsToCsvAsync()
    {
        var items = await _uow.Repository<PersonReport>().FindAsync(p => !p.IsDeleted);
        return BuildCsv(
            new[] { "Id", "Tipo", "Nombre", "Edad", "Género", "Zona", "Estado", "Fecha (hora RD)" },
            items.OrderByDescending(p => p.ReportedAt).Select(p => new object?[]
            {
                p.Id, p.ReportType.ToLabel(), p.MissingPersonName, p.Age, p.Gender, p.ZoneCode, p.Status.ToLabel(), p.ReportedAt.ToLocalString()
            }));
    }

    public async Task<byte[]> ExportDonationsToCsvAsync(bool includeCancelled = true)
    {
        var items = await _uow.Repository<Donation>().FindAsync(d => !d.IsDeleted &&
            (includeCancelled || d.Status != Domain.Enumerations.DonationStatus.Cancelled));
        return BuildCsv(
            new[] { "Id", "Tipo", "Monto", "Artículo", "Cantidad", "Donante", "Estado", "Fecha (hora RD)" },
            items.OrderByDescending(d => d.DonatedAt).Select(d => new object?[]
            {
                d.Id, d.DonationType.ToLabel(), d.MonetaryAmount, d.ItemName, d.ItemQuantity,
                d.IsAnonymous ? "Anónimo" : d.DonorName, d.Status.ToLabel(), d.DonatedAt.ToLocalString()
            }));
    }

    public Task<byte[]> ExportDashboardToPdfAsync(DashboardDto dashboard)
    {
        var html = BuildDashboardHtml(dashboard);
        return Task.FromResult(Encoding.UTF8.GetBytes(html));
    }

    /// <summary>
    /// RFC 4180 CSV. Values with commas, quotes or line breaks used to break the columns, and
    /// text starting with = + - @ could run as a formula when the file is opened in Excel.
    /// </summary>
    internal static byte[] BuildCsv(IEnumerable<string> headers, IEnumerable<object?[]> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(Escape)));
        foreach (var row in rows)
            sb.AppendLine(string.Join(",", row.Select(Format)));
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static string Format(object? value) => value switch
    {
        null => "",
        double d => d.ToString(CultureInfo.InvariantCulture),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        int or long or Guid => Convert.ToString(value, CultureInfo.InvariantCulture)!,
        _ => Escape(Convert.ToString(value, CultureInfo.InvariantCulture))
    };

    internal static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if ("=+-@\t\r".Contains(value[0]))
            value = "'" + value;
        return value.IndexOfAny(new[] { ',', '"', '\n', '\r', ';' }) >= 0 || value.StartsWith('\'')
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }

    private static string BuildDashboardHtml(DashboardDto d)
    {
        var amount = d.TotalDonationAmount.ToString("N2", CultureInfo.GetCultureInfo("es-DO"));
        return $@"<!DOCTYPE html><html lang='es'><head><meta charset='utf-8'><title>AfterQuake - Reporte</title><style>
            body {{ font-family: Arial; padding: 20px; }}
            h1 {{ color: #dc2626; font-size: 24px; }}
            .card {{ border: 1px solid #ddd; padding: 15px; margin: 10px 0; border-radius: 8px; }}
            .stat {{ font-size: 18px; font-weight: bold; }}
        </style></head><body>
        <h1>AfterQuake - Reporte de Dashboard</h1>
        <p>Generado: {WebUtility.HtmlEncode(DateTime.UtcNow.ToLocalString())} (hora RD)</p>
        <div class='card'>
            <p><span class='stat'>{d.ActiveEmergencies}</span> Emergencias activas</p>
            <p><span class='stat'>{d.ActiveAlerts}</span> Alertas activas</p>
            <p><span class='stat'>{d.MissingPersons}</span> Personas desaparecidas</p>
            <p><span class='stat'>{d.FoundPersons}</span> Personas encontradas</p>
            <p><span class='stat'>{d.PendingHelpRequests}</span> Solicitudes de ayuda pendientes</p>
            <p><span class='stat'>{d.ActiveShelters}</span> Albergues activos</p>
            <p><span class='stat'>{d.AvailableVolunteers}</span> Voluntarios disponibles</p>
            <p><span class='stat'>{d.TotalDonations}</span> Donaciones confirmadas</p>
            <p><span class='stat'>RD$ {amount}</span> Monto total donado</p>
        </div></body></html>";
    }
}
