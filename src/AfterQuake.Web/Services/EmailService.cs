using System.Net;
using System.Net.Mail;

namespace AfterQuake.Web.Services;

public class EmailService
{
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(15);
    private readonly IConfiguration _config;

    public EmailService(IConfiguration config) => _config = config;

    public async Task SendAsync(string to, string subject, string body)
    {
        // Empty values come from blank variables in .env: treat them as "not set"
        // instead of letting int.Parse("") throw.
        var smtpHost = NotBlank(_config["Email:SmtpHost"]) ?? "localhost";
        var smtpPort = int.TryParse(_config["Email:SmtpPort"], out var port) ? port : 25;
        var username = NotBlank(_config["Email:Username"]);
        var password = _config["Email:Password"];
        var from = NotBlank(_config["Email:FromAddress"]) ?? "noreply@afterquake.com.do";
        var fromName = NotBlank(_config["Email:FromName"]) ?? "AfterQuake";

        using var msg = new MailMessage(new MailAddress(from, fromName), new MailAddress(to))
        {
            Subject = subject,
            Body = body,
            IsBodyHtml = true
        };
        using var client = new SmtpClient(smtpHost, smtpPort);
        if (username is not null)
            client.Credentials = new NetworkCredential(username, password);
        client.EnableSsl = bool.TryParse(_config["Email:EnableSsl"], out var ssl) && ssl;

        // SendMailAsync ignores SmtpClient.Timeout: without a token an unreachable server
        // would keep the user's registration request hanging.
        using var cts = new CancellationTokenSource(SendTimeout);
        await client.SendMailAsync(msg, cts.Token);
    }

    private static string? NotBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
