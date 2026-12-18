using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace AfterQuake.Web.Services;

public class JwtService
{
    private const int MinimumKeyBytes = 32;
    private static SymmetricSecurityKey? _signingKey;

    private readonly IConfiguration _config;

    public JwtService(IConfiguration config) => _config = config;

    /// <summary>
    /// Validates Jwt:Key once at startup. An empty or short key used to pass the null check
    /// and then crash every login with a 500. Outside Development/Testing a valid key is
    /// mandatory; locally a random per-process key is used so the app still starts.
    /// </summary>
    public static SymmetricSecurityKey ResolveSigningKey(IConfiguration config, IHostEnvironment environment)
    {
        var configured = config["Jwt:Key"];
        if (!string.IsNullOrWhiteSpace(configured) && Encoding.UTF8.GetByteCount(configured) >= MinimumKeyBytes)
            return _signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(configured));

        if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            throw new InvalidOperationException($"Jwt:Key must be set to a secret of at least {MinimumKeyBytes} bytes.");

        Serilog.Log.Warning("Jwt:Key is missing or shorter than {Bytes} bytes; using a random key for this process. Tokens will not survive a restart.", MinimumKeyBytes);
        return _signingKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(64));
    }

    public string GenerateToken(string userId, string email, IEnumerable<string> roles)
    {
        var key = _signingKey ?? throw new InvalidOperationException("JWT signing key has not been initialised.");
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId),
            new(ClaimTypes.Email, email),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));

        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"] ?? "AfterQuake",
            audience: _config["Jwt:Audience"] ?? "AfterQuakeAPI",
            claims: claims,
            expires: DateTime.UtcNow.AddHours(8),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
