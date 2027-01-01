using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using TradingErp.Application;
using TradingErp.Application.Accounts;
using TradingErp.Domain;

namespace TradingErp.Api.Controllers;

/// <summary>
/// The link with EasyBilling Staff (attendance and payroll), an add-on installed on the same PC. The menu asks whether it is
/// running; the Staff program sends each approved month's salary here. Settings: StaffLink:Url (where Staff runs, default
/// http://localhost:5015) and StaffLink:Key, the key both programs share; with no key, no salary is accepted.
/// </summary>
[Route("api/v1/staff-link")]
public class StaffLinkController(IConfiguration config, IAppDbContext db, StaffSalaryService salaries) : ApiController
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private Uri StaffUrl => new(config["StaffLink:Url"] is { Length: > 0 } u ? u : "http://localhost:5015");

    /// <summary>Whether EasyBilling Staff is running on this PC, and the port its screens are on.</summary>
    [HttpGet]
    public async Task<object> Status(CancellationToken ct)
    {
        try
        {
            using var r = await Http.GetAsync(new Uri(StaffUrl, "/api/health"), ct);
            return new { available = r.IsSuccessStatusCode, port = StaffUrl.Port };
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return new { available = false, port = StaffUrl.Port };
        }
    }

    /// <summary>A month's salary from EasyBilling Staff, booked as expense vouchers. Only from this PC, with the shared key.</summary>
    [AllowAnonymous, HttpPost("salary")]
    public async Task<ActionResult<StaffSalaryResult>> Salary(StaffSalaryRequest request, CancellationToken ct)
    {
        if (!FromThisPc() || !KeyMatches()) return StatusCode(StatusCodes.Status403Forbidden, new { error = "Not allowed: wrong key, or not from this PC." });

        // Vouchers need a user and a branch: book them as the owner (the first active user with every permission).
        var users = await db.Set<User>().AsNoTracking().Include(u => u.Role).Where(u => u.IsActive).OrderBy(u => u.Id).ToListAsync(ct);
        var owner = users.FirstOrDefault(u => u.Role!.Permissions.Contains(Permissions.All));
        if (owner is null) return StatusCode(StatusCodes.Status409Conflict, new { error = "No active owner login to book the salary under." });
        HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(JwtRegisteredClaimNames.Sub, owner.Id.ToString()), new Claim(JwtRegisteredClaimNames.Name, owner.Username),
            new Claim("branch", owner.DefaultBranchId.ToString()), new Claim("perm", Permissions.All),
        ], "StaffLink"));
        return await salaries.BookAsync(request, ct);
    }

    /// <summary>Straight from this PC: not through a web server in front of the app, which would also look local.</summary>
    private bool FromThisPc()
    {
        if (Request.Headers.ContainsKey("X-Forwarded-For")) return false;
        var ip = HttpContext.Connection.RemoteIpAddress;
        return ip is null || System.Net.IPAddress.IsLoopback(ip);   // null only for the in-memory test server
    }

    private bool KeyMatches()
    {
        var key = config["StaffLink:Key"];
        var sent = Request.Headers["X-Link-Key"].FirstOrDefault();
        return !string.IsNullOrEmpty(key) && sent is not null
               && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(sent));
    }
}
