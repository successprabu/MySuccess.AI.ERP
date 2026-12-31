using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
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
public record SetupRequest([Required, EmailAddress, MaxLength(256)] string Email,
    [Required, MaxLength(256)] string Password, [Required, MaxLength(1024)] string Key);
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
        app.MapPost("/api/auth/setup", SetupAdmin)
            .RequireRateLimiting("login").ExcludeFromDescription();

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

    private static async Task<IResult> SetupAdmin(SetupRequest input, IConfiguration config,
        IServiceScopeFactory scopes, ErpDb database, CancellationToken ct)
    {
        var expected = config["ERP_BOOTSTRAP_KEY"];
        if (string.IsNullOrWhiteSpace(expected) || expected.Length < 32 ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(input.Key)))
            return Results.StatusCode(StatusCodes.Status403Forbidden);

        var company = config.GetValue<Guid>("CompanyId");
        if (company == Guid.Empty) return Results.StatusCode(503);
        // Retried transactions need a new Identity change tracker on each attempt.
        var strategy = database.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async Task<IResult> () =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ErpDb>();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlRawAsync(
                "DECLARE @rc int; EXEC @rc = sp_getapplock @Resource='MySuccess.FirstAdmin', " +
                "@LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=5000; " +
                "IF @rc < 0 THROW 50001, 'Setup busy', 1;", ct);
            if (await db.Users.AnyAsync(ct))
                return Results.Conflict(new { error = "Setup has already been completed. Sign in instead." });
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var result = await CreateUser(users, input.Email.Trim(), input.Password, Roles.Admin, company);
            if (result.Succeeded) await tx.CommitAsync(ct);
            return Result(result);
        });
    }

    /// <summary>Creates the roles and optionally seeds an empty installation.</summary>
    public static async Task Seed(IServiceProvider services, IConfiguration config)
    {
        var roles = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var name in Roles.All)
            if (!await roles.RoleExistsAsync(name)) await roles.CreateAsync(new IdentityRole<Guid>(name));

        var email = config["Seed:AdminEmail"];
        var password = config["Seed:AdminPassword"];
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password)) return;
        var users = services.GetRequiredService<UserManager<AppUser>>();
        if (await users.Users.AnyAsync()) return;
        var result = await CreateUser(users, email, password, Roles.Admin, config.GetValue<Guid>("CompanyId"));
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(" ", result.Errors.Select(x => x.Description)));
    }
}
