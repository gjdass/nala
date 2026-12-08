using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Nala.Api.Email;
using Nala.Api.Integrations;
using Nala.Core.Auth;
using Nala.Core.Invitations;
using Nala.Core.Users;

namespace Nala.Api.Auth;

public sealed record SetupRequest(string? Email, string? DisplayName, string? Password, string? Language, string? FamilyName);

public sealed record LoginRequest(string? Email, string? Password);

/// <summary><c>FamilyName</c>: the family a new-family invitation creates; ignored for a join invitation.</summary>
public sealed record RegisterRequest(string? Email, string? DisplayName, string? Password, string? Language, string? FamilyName);

/// <summary><c>Kind</c>: <c>join</c> or <c>newFamily</c>; <c>FamilyName</c> is null for a new-family invitation.</summary>
public sealed record InvitationResponse(string Kind, string InvitedBy, string? FamilyName, DateTimeOffset ExpiresAt);

/// <summary><c>FamilyName</c>: the family a new-family invitation creates; ignored for a join invitation.</summary>
public sealed record AcceptInvitationRequest(string? FamilyName);

public sealed record AcceptInvitationResponse(Guid FamilyId);

public sealed record ForgotPasswordRequest(string? Email);

public sealed record PasswordResetLookupResponse(string Email, DateTimeOffset ExpiresAt);

public sealed record ResetPasswordRequest(string? Password);

/// <summary>
/// A failure not tied to a field (<c>invalidCredentials</c>, <c>tooManyAttempts</c>, <c>invitation…</c>,
/// <c>resetLink…</c>, <c>emailResetDisabled</c>).
/// </summary>
public sealed record ErrorResponse(string Code);

public sealed record CurrentUserResponse(Guid Id, string Email, string DisplayName, string Language, bool IsAdmin);

/// <summary><c>SmtpEnabled</c>: "Forgot password" can email a reset link.</summary>
public sealed record AuthStateResponse(
    bool SetupRequired,
    CurrentUserResponse? User,
    bool SmtpEnabled,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IntegrationsEnabled = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AuthentikEnabled = false);

public static class AuthEndpoints
{
    public const string CookieName = "nala.session";

    /// <summary>The server-side session the cookie points to; the cookie carries nothing else but the user id.</summary>
    private const string SessionIdClaim = "sid";

    public static IServiceCollection AddNalaAuth(this IServiceCollection services, IHostEnvironment environment)
    {
        services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = CookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Strict;
                // Plain http://localhost must work in every browser while developing; everywhere else the cookie is Secure.
                options.Cookie.SecurePolicy = environment.IsDevelopment()
                    ? CookieSecurePolicy.SameAsRequest
                    : CookieSecurePolicy.Always;
                // Persistent and rolling: the cookie is reissued whenever the server-side session is extended.
                options.ExpireTimeSpan = SessionPolicy.IdleTimeout;
                options.SlidingExpiration = false;
                options.Events.OnValidatePrincipal = ValidateSessionAsync;
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            });
        // Every endpoint needs a session unless it opts out with AllowAnonymous.
        services.AddAuthorization(options =>
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();
        services.AddScoped<SetupService>();
        services.AddScoped<LoginService>();
        services.AddScoped<SessionService>();
        services.AddScoped<RegistrationService>();
        services.AddScoped<PasswordResetService>();
        return services;
    }

    public static IEndpointRouteBuilder MapNalaAuth(this IEndpointRouteBuilder endpoints)
    {
        var auth = endpoints.MapGroup("/api/auth");
        auth.MapGet("/state", GetState).AllowAnonymous();
        auth.MapPost("/setup", SetupAsync).AllowAnonymous();
        auth.MapPost("/login", LoginAsync).AllowAnonymous();
        auth.MapPost("/logout", LogoutAsync);
        auth.MapGet("/invitations/{token}", LookupInvitationAsync).AllowAnonymous();
        auth.MapPost("/invitations/{token}/register", RegisterAsync).AllowAnonymous();
        auth.MapPost("/invitations/{token}/accept", AcceptInvitationAsync);
        auth.MapPost("/password-resets", RequestPasswordResetAsync).AllowAnonymous();
        auth.MapGet("/password-resets/{token}", LookupResetLinkAsync).AllowAnonymous();
        auth.MapPost("/password-resets/{token}", ResetPasswordAsync).AllowAnonymous();
        return endpoints;
    }

    private static async Task<AuthStateResponse> GetState(
        HttpContext context, IUserRepository users, EmailOptions email, McpOptions mcp, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var user = CurrentUser(context);
        var setupRequired = user is null && !await users.AnyAsync(cancellationToken);
        return new AuthStateResponse(setupRequired, user is null ? null : ToResponse(user), email.Enabled, mcp.Enabled,
            context.RequestServices.GetRequiredService<AuthentikOptions>().Enabled);
    }

    /// <summary>The state after signing <paramref name="user"/> in.</summary>
    private static IResult SignedIn(HttpContext context, User user) =>
        Results.Ok(new AuthStateResponse(
            false, ToResponse(user), context.RequestServices.GetRequiredService<EmailOptions>().Enabled,
            context.RequestServices.GetRequiredService<McpOptions>().Enabled,
            context.RequestServices.GetRequiredService<AuthentikOptions>().Enabled));

    private static async Task<IResult> SetupAsync(
        SetupRequest request, SetupService setup, SessionService sessions, HttpContext context, CancellationToken cancellationToken)
    {
        var result = await setup.SetupAsync(
            new SetupCommand(request.Email, request.DisplayName, request.Password, request.Language, request.FamilyName), cancellationToken);

        switch (result)
        {
            case SetupResult.Created created:
                await SignInAsync(context, sessions, created.User, cancellationToken);
                return SignedIn(context, created.User);
            case SetupResult.Invalid invalid:
                return ValidationProblem(invalid.Errors);
            default:
                return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request, LoginService login, SessionService sessions, HttpContext context, CancellationToken cancellationToken)
    {
        var result = await login.LoginAsync(new LoginCommand(request.Email, request.Password), cancellationToken);

        switch (result)
        {
            case LoginResult.Success success:
                await SignInAsync(context, sessions, success.User, cancellationToken);
                return SignedIn(context, success.User);
            case LoginResult.Invalid invalid:
                return ValidationProblem(invalid.Errors);
            case LoginResult.LockedOut:
                return Results.Json(new ErrorResponse("tooManyAttempts"), statusCode: StatusCodes.Status429TooManyRequests);
            default:
                return Results.Json(new ErrorResponse("invalidCredentials"), statusCode: StatusCodes.Status401Unauthorized);
        }
    }

    private static async Task<IResult> LookupInvitationAsync(
        string token, RegistrationService registration, CancellationToken cancellationToken)
    {
        var lookup = await registration.LookupAsync(token, cancellationToken);
        return lookup is InvitationLookup.Valid valid
            ? Results.Ok(new InvitationResponse(
                valid.Kind == InvitationKind.Join ? "join" : "newFamily", valid.InvitedBy, valid.FamilyName, valid.ExpiresAt))
            : InvitationUnavailable(((InvitationLookup.Unavailable)lookup).Problem);
    }

    private static async Task<IResult> RegisterAsync(
        string token,
        RegisterRequest request,
        RegistrationService registration,
        SessionService sessions,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var result = await registration.RegisterAsync(
            new RegisterCommand(token, request.Email, request.DisplayName, request.Password, request.Language, request.FamilyName),
            cancellationToken);

        switch (result)
        {
            case RegisterResult.Registered registered:
                await SignInAsync(context, sessions, registered.User, cancellationToken);
                return SignedIn(context, registered.User);
            case RegisterResult.Invalid invalid:
                return ValidationProblem(invalid.Errors);
            default:
                return InvitationUnavailable(((RegisterResult.Unavailable)result).Problem);
        }
    }

    /// <summary>
    /// Accepts an invitation with the signed-in account; 409 <c>alreadyMember</c> leaves the invitation unused, as does a
    /// 400 on the family name of a new-family invitation.
    /// </summary>
    private static async Task<IResult> AcceptInvitationAsync(
        string token, AcceptInvitationRequest request, RegistrationService registration, HttpContext context, CancellationToken cancellationToken) =>
        await registration.AcceptAsync(CurrentUser(context)!, token, request.FamilyName, cancellationToken) switch
        {
            AcceptResult.Accepted accepted => Results.Ok(new AcceptInvitationResponse(accepted.FamilyId)),
            AcceptResult.Invalid invalid => ValidationProblem(invalid.Errors),
            AcceptResult.AlreadyMember => Results.Json(new ErrorResponse("alreadyMember"), statusCode: StatusCodes.Status409Conflict),
            var result => InvitationUnavailable(((AcceptResult.Unavailable)result).Problem),
        };

    /// <summary>404 for an unknown link, 410 for one that existed but can no longer be used; the code tells why.</summary>
    public static IResult InvitationUnavailable(InvitationProblem problem) =>
        Results.Json(
            new ErrorResponse($"invitation{problem}"),
            statusCode: problem == InvitationProblem.Unknown ? StatusCodes.Status404NotFound : StatusCodes.Status410Gone);

    /// <summary>"Forgot password": the same 202 whether or not an email goes out, which happens in the background.</summary>
    private static async Task<IResult> RequestPasswordResetAsync(
        ForgotPasswordRequest request, PasswordResetService resets, EmailOptions email, CancellationToken cancellationToken)
    {
        if (!email.Enabled)
        {
            return Results.Json(new ErrorResponse("emailResetDisabled"), statusCode: StatusCodes.Status404NotFound);
        }

        return await resets.RequestByEmailAsync(request.Email, email.PublicUrl!, cancellationToken) switch
        {
            RequestResetResult.Invalid invalid => ValidationProblem(invalid.Errors),
            _ => Results.Accepted(),
        };
    }

    private static async Task<IResult> LookupResetLinkAsync(
        string token, PasswordResetService resets, CancellationToken cancellationToken) =>
        await resets.LookupAsync(token, cancellationToken) switch
        {
            ResetLinkLookup.Valid valid => Results.Ok(new PasswordResetLookupResponse(valid.Email, valid.ExpiresAt)),
            var refused => Unavailable(((ResetLinkLookup.Unavailable)refused).Problem),
        };

    /// <summary>Sets the new password, ends every session of the user, then signs them in on this device.</summary>
    private static async Task<IResult> ResetPasswordAsync(
        string token,
        ResetPasswordRequest request,
        PasswordResetService resets,
        SessionService sessions,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var result = await resets.ResetAsync(new ResetPasswordCommand(token, request.Password), cancellationToken);

        switch (result)
        {
            case ResetPasswordResult.Reset reset:
                await SignInAsync(context, sessions, reset.User, cancellationToken);
                return SignedIn(context, reset.User);
            case ResetPasswordResult.Invalid invalid:
                return ValidationProblem(invalid.Errors);
            default:
                return Unavailable(((ResetPasswordResult.Unavailable)result).Problem);
        }
    }

    /// <summary>404 for an unknown link, 410 for one that existed but can no longer be used; the code tells why.</summary>
    private static IResult Unavailable(ResetLinkProblem problem) =>
        Results.Json(
            new ErrorResponse($"resetLink{problem}"),
            statusCode: problem == ResetLinkProblem.Unknown ? StatusCodes.Status404NotFound : StatusCodes.Status410Gone);

    internal static void UseExpectedNalaAccount(this WebApplication app) =>
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api") &&
                context.Request.Headers.TryGetValue("X-Nala-Account", out var expected) &&
                CurrentUser(context) is { } user &&
                (!Guid.TryParse(expected, out var id) || id != user.Id))
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.StatusCode = StatusCodes.Status412PreconditionFailed;
                return;
            }

            await next(context);
        });

    /// <summary>Ends this device's session only.</summary>
    private static async Task<IResult> LogoutAsync(
        ClaimsPrincipal principal, SessionService sessions, HttpContext context, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var site = context.Request.Headers["Sec-Fetch-Site"].ToString();
        var origin = context.Request.Headers.Origin.ToString();
        // Browsers attach these headers themselves. Reject cross-origin POSTs even from a
        // same-site sibling host that could send the Strict session cookie.
        if (site is not ("" or "same-origin") ||
            (origin.Length != 0 && (!Uri.TryCreate(origin, UriKind.Absolute, out var url) ||
                !string.Equals(url.Authority, context.Request.Host.Value, StringComparison.OrdinalIgnoreCase))))
        {
            return Results.BadRequest();
        }

        if (CurrentSessionId(principal) is { } sessionId)
        {
            await sessions.EndAsync(sessionId, cancellationToken);
        }

        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.NoContent();
    }

    private static async Task SignInAsync(
        HttpContext context, SessionService sessions, User user, CancellationToken cancellationToken)
    {
        var session = await sessions.StartAsync(user, cancellationToken);
        await IssueSessionCookieAsync(context, session);
    }

    internal static Task IssueSessionCookieAsync(HttpContext context, Session session) =>
        context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, session.UserId.ToString()),
                    new Claim(SessionIdClaim, session.Id.ToString()),
                ],
                CookieAuthenticationDefaults.AuthenticationScheme)),
            new AuthenticationProperties { IsPersistent = true });

    /// <summary>
    /// Runs on every request carrying the cookie: the server-side session must still exist and be live.
    /// Each use extends it, and the cookie is reissued with it.
    /// </summary>
    private static async Task ValidateSessionAsync(CookieValidatePrincipalContext context)
    {
        var validation = context.Principal is not null && CurrentSessionId(context.Principal) is { } sessionId
            ? await context.HttpContext.RequestServices.GetRequiredService<SessionService>()
                .ValidateAsync(sessionId, context.HttpContext.RequestAborted)
            : null;

        if (validation is null)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        context.HttpContext.Items[typeof(User)] = validation.User;
        context.ShouldRenew = validation.Renewed;
    }

    /// <summary>The signed-in user, loaded while validating the session; null when anonymous.</summary>
    internal static User? CurrentUser(HttpContext context) =>
        context.User.Identity?.IsAuthenticated == true ? context.Items[typeof(User)] as User : null;

    /// <summary>The server-side session the request's cookie points to; null when anonymous.</summary>
    internal static Guid? CurrentSessionId(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(SessionIdClaim), out var sessionId) ? sessionId : null;

    /// <summary>400 validation problem with one error code per field.</summary>
    internal static IResult ValidationProblem(IReadOnlyDictionary<string, string> errors) =>
        Results.ValidationProblem(errors.ToDictionary(e => e.Key, e => new[] { e.Value }));

    internal static CurrentUserResponse ToResponse(User user) =>
        new(user.Id, user.Email!, user.DisplayName, user.PreferredLanguage, user.IsAdmin);
}
