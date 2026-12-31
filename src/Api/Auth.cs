using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MySuccess.Api;

public static class Roles
{
    public const string Admin = "Admin", Sales = "Sales", Viewer = "Viewer";
    public const string Editors = Admin + "," + Sales;
    public static readonly string[] All = [Admin, Sales, Viewer];
}

public record LoginRequest([Required, EmailAddress] string Email, [Required] string Password);
public record PasswordRequest([Required] string Current, [Required] string Next);
public record UserRequest([Required, EmailAddress] string Email, [Required] string Password, [Required] string Role);

public class CompanyClaims(UserManager<AppUser> users, RoleManager<IdentityRole<Guid>> roles, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<AppUser, IdentityRole<Guid>>(users, roles, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim("company", user.CompanyId.ToString()));
        return identity;
    }
}

public static class Auth
{
    public static Guid CompanyId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("company")!);

    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/auth/login", async (LoginRequest input, UserManager<AppUser> users, SignInManager<AppUser> signIn) =>
        {
            var user = await users.FindByEmailAsync(input.Email);
            if (user is null || !(await signIn.CheckPasswordSignInAsync(user, input.Password, lockoutOnFailure: true)).Succeeded)
                return Results.Unauthorized();
            return Results.SignIn(await signIn.CreateUserPrincipalAsync(user),
                authenticationScheme: IdentityConstants.BearerScheme);
        }).RequireRateLimiting("login");

        app.MapGet("/api/auth/me", (ClaimsPrincipal user) => new
        {
            email = user.Identity!.Name,
            roles = user.FindAll(ClaimTypes.Role).Select(x => x.Value)
        }).RequireAuthorization();

        app.MapPost("/api/auth/password", async (PasswordRequest input, ClaimsPrincipal principal, UserManager<AppUser> users) =>
        {
            var user = await users.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();
            return Result(await users.ChangePasswordAsync(user, input.Current, input.Next));
        }).RequireAuthorization();

        var admin = app.MapGroup("/api/users").RequireAuthorization(p => p.RequireRole(Roles.Admin));
        admin.MapGet("/", async (ClaimsPrincipal me, ErpDb db) =>
        {
            var company = me.CompanyId();
            return await (from user in db.Users
                          where user.CompanyId == company
                          join link in db.UserRoles on user.Id equals link.UserId
                          join role in db.Roles on link.RoleId equals role.Id
                          orderby user.Email
                          select new { user.Email, Role = role.Name }).ToListAsync();
        });
        admin.MapPost("/", async (UserRequest input, ClaimsPrincipal me, UserManager<AppUser> users) =>
        {
            if (!Roles.All.Contains(input.Role)) return Results.BadRequest(new { error = "Unknown role." });
            return Result(await CreateUser(users, input.Email, input.Password, input.Role, me.CompanyId()));
        });
    }

    private static IResult Result(IdentityResult result) => result.Succeeded
        ? Results.NoContent()
        : Results.BadRequest(new { error = string.Join(" ", result.Errors.Select(x => x.Description)) });

    private static async Task<IdentityResult> CreateUser(UserManager<AppUser> users, string email, string password, string role, Guid company)
    {
        var user = new AppUser { UserName = email, Email = email, CompanyId = company };
        var created = await users.CreateAsync(user, password);
        return created.Succeeded ? await users.AddToRoleAsync(user, role) : created;
    }

    /// <summary>Creates the roles and, from configuration only, the first administrator.</summary>
    public static async Task Seed(IServiceProvider services, IConfiguration config)
    {
        var roles = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var name in Roles.All)
            if (!await roles.RoleExistsAsync(name)) await roles.CreateAsync(new IdentityRole<Guid>(name));

        var email = config["Seed:AdminEmail"];
        var password = config["Seed:AdminPassword"];
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password)) return;
        var users = services.GetRequiredService<UserManager<AppUser>>();
        if (await users.FindByEmailAsync(email) is not null) return;
        var result = await CreateUser(users, email, password, Roles.Admin, config.GetValue<Guid>("CompanyId"));
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(" ", result.Errors.Select(x => x.Description)));
    }
}
