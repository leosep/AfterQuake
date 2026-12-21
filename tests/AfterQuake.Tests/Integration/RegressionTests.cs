using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AfterQuake.Domain.Entities;
using AfterQuake.Domain.Enumerations;
using Microsoft.EntityFrameworkCore;

namespace AfterQuake.Tests.Integration;

[Collection("Integration Testing")]
public class RegressionTests(CustomWebApplicationFactory factory)
{
    [Fact]
    public async Task EmergencyForm_WithGpsCoordinates_StoresThemUnchanged()
    {
        var marker = Guid.NewGuid().ToString("N");
        var response = await factory.CreateHttpsClient().PostFormAsync("/Emergency/Report", "/Emergency/Report",
            ("EmergencyType", "Fire"), ("Description", marker), ("AffectedPeople", "2"),
            ("Latitude", "18.4861"), ("Longitude", "-69.9312"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        // Un ciudadano anónimo no debe terminar en la pantalla de login.
        Assert.Equal("/", response.Headers.Location!.ToString());
        var saved = await factory.WithDbAsync(db => db.EmergencyReports.SingleAsync(e => e.Description == marker));
        Assert.Equal(18.4861, saved.Latitude, 4);
        Assert.Equal(-69.9312, saved.Longitude, 4);
    }

    [Fact]
    public async Task EmergencyForm_OffersAddressField_ForUsersWithoutGps()
    {
        var html = await factory.CreateHttpsClient().GetStringAsync("/Emergency/Report");
        Assert.Contains("name=\"Address\"", html);
    }

    [Fact]
    public async Task CreateEmergencyApi_ReturnsCreated()
    {
        var response = await factory.CreateHttpsClient().PostAsJsonAsync("/api/emergency",
            new { EmergencyType = 4, Latitude = 18.49, Longitude = -69.93 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task EmergencyApi_HidesReporterPhone_FromAnonymous()
    {
        var phone = "809" + Random.Shared.Next(1000000, 9999999);
        var client = factory.CreateHttpsClient();
        await client.PostAsJsonAsync("/api/emergency",
            new { EmergencyType = 4, Latitude = 18.49, Longitude = -69.93, ReporterPhone = phone });
        Assert.DoesNotContain(phone, await client.GetStringAsync("/api/emergency"));
    }

    [Theory]
    [InlineData("/Admin/Dashboard")]
    [InlineData("/Admin/CreateAlert")]
    [InlineData("/Admin/AuditLogs")]
    [InlineData("/Admin/AuditLogs?page=0")]
    [InlineData("/Admin/KpiDashboard")]
    [InlineData("/Admin/ManageServices")]
    [InlineData("/Admin/ExportEmergencies")]
    [InlineData("/Admin/ExportPersons")]
    [InlineData("/Admin/ExportDonations")]
    [InlineData("/Admin/ExportDashboard")]
    [InlineData("/Shelter/Create")]
    [InlineData("/Person/RegisterHospitalPatient")]
    [InlineData("/Volunteer")]
    [InlineData("/Volunteer/Register")]
    [InlineData("/Volunteer/MyTasks")]
    [InlineData("/Emergency")]
    [InlineData("/HelpRequest")]
    [InlineData("/TwoFactor/Setup")]
    [InlineData("/Account/Profile")]
    public async Task AdminCanOpen(string url)
    {
        var client = await factory.SignInAsync(await factory.CreateUserAsync("SuperAdministrator"));
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/Directory/ServiceStatus")]
    [InlineData("/Person?page=0")]
    [InlineData("/Person?page=2147483647")]
    [InlineData("/Person/ReportMissing")]
    [InlineData("/Person/ReportFound")]
    [InlineData("/Person/ImSafe")]
    [InlineData("/Donation/Create")]
    [InlineData("/Donation/Transparency")]
    [InlineData("/Home/Communications")]
    [InlineData("/Home/Privacy")]
    [InlineData("/Home/Terms")]
    [InlineData("/Account/Login")]
    [InlineData("/Account/Register")]
    [InlineData("/Account/ForgotPassword")]
    [InlineData("/Account/ResetPassword")]
    [InlineData("/Account/ConfirmEmail?userId=USER&token=malo")]
    [InlineData("/api/persons?page=0")]
    [InlineData("/api/persons?pageSize=0")]
    [InlineData("/offline.html")]
    public async Task AnyoneCanOpen(string url)
    {
        if (url.Contains("USER")) url = url.Replace("USER", (await factory.CreateUserAsync()).Id);
        var response = await factory.CreateHttpsClient().GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/map/nearby")]
    [InlineData("/api/map/nearby?lat=500&lng=0")]
    [InlineData("/api/map/nearby?lat=18&lng=-69&radius=-1")]
    public async Task Nearby_RejectsInvalidInput(string url) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await factory.CreateHttpsClient().GetAsync(url)).StatusCode);

    [Fact]
    public async Task JwtToken_AuthenticatesApiCalls()
    {
        var user = await factory.CreateUserAsync("Citizen");
        var client = factory.CreateHttpsClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { user.Email, WebTestHelpers.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var created = await client.PostAsJsonAsync("/api/emergency", new { EmergencyType = 4, Latitude = 18.49, Longitude = -69.93 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var saved = await factory.WithDbAsync(db => db.EmergencyReports.SingleAsync(e => e.Id == id));
        Assert.Equal(user.Id, saved.UserId);
    }

    [Fact]
    public async Task Hub_WithoutCredentials_Returns401_NotLoginRedirect()
    {
        var response = await factory.CreateHttpsClient().PostAsync("/hubs/emergency/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ImSafe_ActuallyStoresTheReport()
    {
        var name = "Persona " + Guid.NewGuid().ToString("N");
        var response = await factory.CreateHttpsClient().PostFormAsync("/Person/ImSafe", "/Person/AmSafe", ("FullName", name));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var saved = await factory.WithDbAsync(db => db.PersonReports.SingleOrDefaultAsync(p => p.MissingPersonName == name));
        Assert.NotNull(saved);
        Assert.Equal(PersonReportType.Safe, saved.ReportType);
    }

    [Fact]
    public async Task ReportFound_UnknownId_IsNotReportedAsSuccess()
    {
        var response = await factory.CreateHttpsClient().PostFormAsync("/Person/ReportFound", "/Person/ReportFound",
            ("ReportId", Guid.NewGuid().ToString()), ("FoundByName", "Ana"), ("FoundByPhone", "8095551234"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Volunteer_CannotCloseSomeoneElsesTask()
    {
        var owner = await factory.CreateUserAsync("Volunteer");
        var taskId = await factory.WithDbAsync(async db =>
        {
            var volunteer = new Volunteer { UserId = owner.Id, Skills = "x" };
            var task = new VolunteerTask { Title = "Tarea", Volunteer = volunteer };
            db.Add(task);
            await db.SaveChangesAsync();
            return task.Id;
        });
        var intruder = await factory.SignInAsync(await factory.CreateUserAsync("Citizen"));
        await intruder.PostFormAsync("/Account/Profile", "/Volunteer/CheckOut", ("taskId", taskId.ToString()));
        Assert.False(await factory.WithDbAsync(db => db.VolunteerTasks.Where(t => t.Id == taskId).Select(t => t.IsCompleted).SingleAsync()));
    }

    [Fact]
    public async Task Volunteer_RegisteringTwice_DoesNotCrash()
    {
        var user = await factory.CreateUserAsync("Citizen");
        var client = await factory.SignInAsync(user);
        for (var i = 0; i < 2; i++)
        {
            var response = await client.PostFormAsync("/Account/Profile", "/Volunteer/Register", ("Skills", "Rescate"), ("MaxHoursPerDay", "8"));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        }
        Assert.Equal(1, await factory.WithDbAsync(db => db.Volunteers.CountAsync(v => v.UserId == user.Id)));
    }

    [Fact]
    public async Task AdminLayout_LogoutForm_PointsToRealAction()
    {
        var client = await factory.SignInAsync(await factory.CreateUserAsync("SuperAdministrator"));
        Assert.Contains("action=\"/Account/Logout\"", await client.GetStringAsync("/Admin"));
    }

    [Fact]
    public async Task Transparency_CsvExport_HidesAnonymousDonorsAndCancelled()
    {
        var secret = "Donante" + Guid.NewGuid().ToString("N");
        var cancelled = "Cancelada" + Guid.NewGuid().ToString("N");
        await factory.WithDbAsync(async db =>
        {
            db.Add(new Donation { DonationType = DonationType.InKind, ItemName = "Agua", ItemQuantity = 1, DonorName = secret, IsAnonymous = true });
            db.Add(new Donation { DonationType = DonationType.InKind, ItemName = cancelled, ItemQuantity = 1, Status = DonationStatus.Cancelled });
            return await db.SaveChangesAsync();
        });
        var response = await factory.CreateHttpsClient().GetAsync("/Donation/Transparency?export=csv");
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        var csv = await response.Content.ReadAsStringAsync();
        Assert.Contains("Agua", csv);
        Assert.DoesNotContain(secret, csv);
        Assert.DoesNotContain(cancelled, csv);
    }

    [Fact]
    public async Task DonationForm_AfterValidationError_KeepsChosenType()
    {
        var response = await factory.CreateHttpsClient().PostFormAsync("/Donation/Create", "/Donation/Create",
            ("DonationType", "1"), ("ItemQuantity", "5"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Matches("value=\"1\"[^>]*checked", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PersonDetails_FoundButton_LinksToThatPerson()
    {
        var id = await factory.WithDbAsync(async db =>
        {
            var report = new PersonReport { MissingPersonName = "Persona Prueba", ReportType = PersonReportType.Missing, Status = PersonReportStatus.Active };
            db.Add(report);
            await db.SaveChangesAsync();
            return report.Id;
        });
        Assert.Contains($"/Person/ReportFound?id={id}", await factory.CreateHttpsClient().GetStringAsync($"/Person/Details/{id}"));
    }

    [Fact]
    public async Task HospitalPatients_HideMedicalCondition_FromThePublic()
    {
        var diagnosis = "Diagnostico" + Guid.NewGuid().ToString("N");
        await factory.WithDbAsync(async db =>
        {
            db.Add(new UnidentifiedPatient { HospitalName = "Hospital Prueba", MedicalCondition = diagnosis });
            return await db.SaveChangesAsync();
        });
        var anonymous = factory.CreateHttpsClient();
        Assert.DoesNotContain(diagnosis, await anonymous.GetStringAsync("/Person/HospitalPatients"));
        Assert.DoesNotContain(diagnosis, await anonymous.GetStringAsync("/api/persons/hospital-patients"));
        var responder = await factory.SignInAsync(await factory.CreateUserAsync("ReliefOrganization"));
        Assert.Contains(diagnosis, await responder.GetStringAsync("/Person/HospitalPatients"));
    }

    [Fact]
    public async Task Admin_CanWithdrawAnAlert()
    {
        var title = "Alerta" + Guid.NewGuid().ToString("N");
        var id = await factory.WithDbAsync(async db =>
        {
            var alert = new Alert { Title = title, IsActive = true, PublishedAt = DateTime.UtcNow };
            db.Add(alert);
            await db.SaveChangesAsync();
            return alert.Id;
        });
        var admin = await factory.SignInAsync(await factory.CreateUserAsync("Administrator"));
        Assert.Contains(title, await admin.GetStringAsync("/Admin/CreateAlert"));
        var response = await admin.PostFormAsync("/Admin/CreateAlert", $"/Admin/DeactivateAlert/{id}");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.False(await factory.WithDbAsync(db => db.Alerts.Where(a => a.Id == id).Select(a => a.IsActive).SingleAsync()));
    }

    [Fact]
    public async Task Navigation_LeadsVolunteersBackToTheirTasks()
    {
        var volunteer = await factory.SignInAsync(await factory.CreateUserAsync("Volunteer"));
        Assert.Contains("href=\"/Volunteer/MyTasks\"", await volunteer.GetStringAsync("/"));
        var citizen = await factory.SignInAsync(await factory.CreateUserAsync("Citizen"));
        Assert.Contains("href=\"/Volunteer\"", await citizen.GetStringAsync("/"));
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_ShowsSpanishMessage()
    {
        var client = await factory.SignInAsync(await factory.CreateUserAsync("Citizen"));
        await client.PostFormAsync("/Account/Profile", "/Account/ChangePassword",
            ("CurrentPassword", "Incorrecta-2026!"), ("NewPassword", "Otra-Segura-2027!"), ("ConfirmNewPassword", "Otra-Segura-2027!"));
        var html = await client.GetStringAsync("/Account/Profile");
        Assert.Contains("La contraseña actual no es correcta.", System.Net.WebUtility.HtmlDecode(html));
        Assert.DoesNotContain("Incorrect password", html);
    }

    [Fact]
    public async Task EnablingTwoFactor_ShowsRecoveryCodesOnce()
    {
        var user = await factory.CreateUserAsync("Citizen");
        var client = await factory.SignInAsync(user);
        var setup = await client.GetStringAsync("/TwoFactor/Setup");
        var key = System.Text.RegularExpressions.Regex.Match(setup, ">\\s*([A-Z2-7]{16,})\\s*<").Groups[1].Value;
        Assert.NotEmpty(key);

        var response = await client.PostFormAsync("/TwoFactor/Setup", "/TwoFactor/Setup", ("code", Totp(key)));
        Assert.Equal("/TwoFactor/RecoveryCodes", response.Headers.Location!.ToString());
        var page = await client.GetStringAsync("/TwoFactor/RecoveryCodes");
        Assert.Equal(8, System.Text.RegularExpressions.Regex.Matches(page, "<li class=\"bg-gray-100 rounded-lg py-2\">").Count);
        // Shown only once.
        var again = await client.GetAsync("/TwoFactor/RecoveryCodes");
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
    }

    private static string Totp(string base32)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = string.Concat(base32.Select(c => Convert.ToString(alphabet.IndexOf(c), 2).PadLeft(5, '0')));
        var key = Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
        var counter = BitConverter.GetBytes(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        if (BitConverter.IsLittleEndian) Array.Reverse(counter);
        var hash = new System.Security.Cryptography.HMACSHA1(key).ComputeHash(counter);
        var offset = hash[^1] & 15;
        var value = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (value % 1_000_000).ToString("D6");
    }
}
