using Microsoft.AspNetCore.Antiforgery;
using Nala.Core.Auth;
using Nala.Sql.Auth;

namespace Nala.Api.Auth;

internal static class AuthentikRecoveryEndpoints
{
    public static void MapAuthentikRecovery(this IEndpointRouteBuilder endpoints)
    {
        var recovery = endpoints.MapGroup(AuthentikOptions.Path + "/admin/{id:guid}");
        recovery.MapGet("", StatusAsync);
        recovery.MapPost("/{operation}", ManageAsync);
    }

    private static async Task<IResult> StatusAsync(Guid id, HttpContext context, IAntiforgery antiforgery,
        AuthentikLinkRepository links, TimeProvider time)
    {
        var actor = AuthEndpoints.CurrentUser(context)!;
        if (!actor.IsAdmin)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!await links.IsActiveUserAsync(id, context.RequestAborted))
        {
            return Results.NotFound();
        }

        var status = await links.GetStatusAsync(id, time.GetUtcNow(), context.RequestAborted);
        return Results.Ok(new
        {
            status.Linked,
            status.HasHistory,
            status.RecoveryExpiresAt,
            canRecover = AuthentikRecoveryPolicy.CanManage(actor, id, AuthentikRecoveryAction.Start),
            requestToken = antiforgery.GetAndStoreTokens(context).RequestToken,
        });
    }

    private static async Task<IResult> ManageAsync(Guid id, string operation, HttpContext context,
        IAntiforgery antiforgery, LoginService login, AuthentikLinkRepository links, TimeProvider time,
        ILogger<AuthentikLinkRepository> logger)
    {
        var action = operation switch
        {
            "start" => AuthentikRecoveryAction.Start,
            "cancel" => AuthentikRecoveryAction.Cancel,
            "revoke" => AuthentikRecoveryAction.Revoke,
            _ => (AuthentikRecoveryAction?)null,
        };
        if (action is null)
        {
            return Results.NotFound();
        }

        var actor = AuthEndpoints.CurrentUser(context)!;
        if (!AuthentikRecoveryPolicy.CanManage(actor, id, action.Value))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var now = time.GetUtcNow();
        var cancellationToken = context.RequestAborted;
        if (!await AuthentikLinkEndpoints.ValidateFormAsync(context, antiforgery))
        {
            return Results.BadRequest();
        }

        var form = await context.Request.ReadFormAsync(cancellationToken);
        if ((action == AuthentikRecoveryAction.Start && form["verified"] != "true") ||
            await login.LoginAsync(new LoginCommand(actor.Email, form["password"].ToString()), cancellationToken)
                is not LoginResult.Success success || success.User.Id != actor.Id)
        {
            Audit("rejected");
            return Results.BadRequest();
        }

        var applied = await links.ManageRecoveryAsync(id, action.Value, now, cancellationToken);
        Audit(applied ? "applied" : "unavailable");
        return applied ? Results.NoContent() : Results.NotFound();

        void Audit(string outcome) => logger.LogInformation(
            "Authentik recovery {Action} for user {UserId} by admin {AdminId} at {Time}: {Outcome}",
            action.Value, id, actor.Id, now, outcome);
    }
}
