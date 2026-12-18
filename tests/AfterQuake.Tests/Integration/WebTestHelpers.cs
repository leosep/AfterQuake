using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using AfterQuake.Domain.Entities;
using AfterQuake.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace AfterQuake.Tests.Integration;

public static class WebTestHelpers
{
    public const string Password = "Prueba-Segura-2026!";

    /// <summary>Cliente HTTPS sin redirecciones automáticas: las cookies de sesión son "Secure".</summary>
    public static HttpClient CreateHttpsClient(this CustomWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

    public static async Task<T> WithDbAsync<T>(this CustomWebApplicationFactory factory, Func<ApplicationDbContext, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    public static async Task<ApplicationUser> CreateUserAsync(this CustomWebApplicationFactory factory, params string[] roles)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"u{Guid.NewGuid():N}@test.com";
        var user = new ApplicationUser { UserName = email, Email = email, FullName = "Usuario Prueba", EmailConfirmed = true, IsActive = true };
        var result = await users.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
        foreach (var role in roles) await users.AddToRoleAsync(user, role);
        await users.SetAuthenticationTokenAsync(user, "PasswordExpiration", "LastChanged", DateTime.UtcNow.ToString("O"));
        return user;
    }

    /// <summary>Inicia sesión emitiendo la cookie de Identity, sin pasar por el captcha.</summary>
    public static async Task<HttpClient> SignInAsync(this CustomWebApplicationFactory factory, ApplicationUser user)
    {
        using var scope = factory.Services.CreateScope();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUser>>();
        var principal = await signIn.CreateUserPrincipalAsync(user);
        var options = scope.ServiceProvider
            .GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);
        var properties = new Microsoft.AspNetCore.Authentication.AuthenticationProperties
        {
            IssuedUtc = DateTimeOffset.UtcNow,
            ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1)
        };
        var value = options.TicketDataFormat.Protect(
            new Microsoft.AspNetCore.Authentication.AuthenticationTicket(principal, properties, IdentityConstants.ApplicationScheme));
        var client = factory.CreateDefaultClient(new Uri("https://localhost"),
            new CookieJarHandler($"{options.Cookie.Name}={value}"));
        return client;
    }

    /// <summary>Carga el formulario, toma el token antiforgery y lo envía.</summary>
    public static async Task<HttpResponseMessage> PostFormAsync(this HttpClient client, string formUrl, string postUrl, params (string Key, string Value)[] fields)
    {
        var page = await client.GetAsync(formUrl);
        var html = await page.Content.ReadAsStringAsync();
        Assert.True(page.StatusCode == HttpStatusCode.OK, $"GET {formUrl} devolvió {(int)page.StatusCode}");
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        var all = fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value))
            .Append(new("__RequestVerificationToken", token));
        return await client.PostAsync(postUrl, new FormUrlEncodedContent(all));
    }

    private sealed class CookieJarHandler(string sessionCookie) : DelegatingHandler
    {
        private readonly CookieContainer _jar = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var stored = _jar.GetCookieHeader(request.RequestUri!);
            request.Headers.Add("Cookie", string.IsNullOrEmpty(stored) ? sessionCookie : $"{sessionCookie}; {stored}");
            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
                foreach (var c in cookies) _jar.SetCookies(request.RequestUri!, c);
            return response;
        }
    }
}
