using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Reschedule;
using GrifballWebApp.Application.StatFlags;
using GrifballWebApp.Application.Blog;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Domain.Blog;
using GrifballWebApp.Domain.LateLeague;

namespace GrifballWebApp.Server;

internal sealed class GlobalExceptionHandler : IExceptionHandler
{
    /// <summary>What an unexpected error says: its message may hold internals (SQL, paths, keys), so it stays in the log.</summary>
    internal const string UnexpectedErrorDetail = "An unexpected error occurred. If it keeps happening, report it with the trace id.";

    private readonly ILogger<GlobalExceptionHandler> _logger;
    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Client has disconnected");
            return true;
        }

        var problemDetails = Expected(exception);
        if (problemDetails is null)
        {
            _logger.LogError(exception, "Exception occurred: {Message}", exception.Message);
            problemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "Server error",
                Detail = UnexpectedErrorDetail,
            };
        }
        else if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Request refused ({Status}): {Message}", problemDetails.Status, exception.Message);
        }
        problemDetails.Extensions["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = problemDetails.Status!.Value;
        await httpContext.Response.WriteAsJsonAsync(problemDetails, cancellationToken);
        return true;
    }

    /// <summary>
    /// The refusals the app means to make, whose messages are written for the user: these keep their message as the
    /// detail, with a 4xx status. Null for anything else.
    /// </summary>
    internal static ProblemDetails? Expected(Exception exception) => exception switch
    {
        TeamServiceException => Refusal(StatusCodes.Status400BadRequest, "Request refused", exception.Message),
        SignupsClosedException => Refusal(StatusCodes.Status400BadRequest, "Request refused", "Signups are closed for this season"),
        SignupNeedsGamertagException => Refusal(StatusCodes.Status400BadRequest, "Request refused", exception.Message),
        SignupTeamNameTooLongException => Refusal(StatusCodes.Status400BadRequest, "Request refused", exception.Message),
        // The player is told what staff wrote; the log (the exception's message) is not
        SignupWithdrawnByStaffException e => Refusal(StatusCodes.Status400BadRequest, "Request refused", e.ForSite()),
        MergeConflictException => Refusal(StatusCodes.Status409Conflict, "Conflict", exception.Message),
        MergeRacedException => Refusal(StatusCodes.Status409Conflict, "Conflict", exception.Message),
        MergeUndoRefusedException => Refusal(StatusCodes.Status409Conflict, "Conflict", exception.Message),
        UserHasHistoricalStatsException => Refusal(StatusCodes.Status409Conflict, "Conflict", "User has historical stats; merge instead."),
        GamertagClaimException => Refusal(StatusCodes.Status400BadRequest, "Request refused", exception.Message),
        GamertagClaimConflictException => Refusal(StatusCodes.Status409Conflict, "Conflict", exception.Message),
        GrifballWebApp.Application.Trades.TradeRefusedException e => Refusal(e.Status, ApiProblems.Title(e.Status), exception.Message),
        SeasonRefusedException e => Refusal(e.Status, ApiProblems.Title(e.Status), exception.Message),
        UserNotFoundException => Refusal(StatusCodes.Status404NotFound, "Not found", exception.Message),
        RescheduleNotAllowedException => Refusal(StatusCodes.Status400BadRequest, "Request refused", exception.Message),
        RescheduleForbiddenException => Refusal(StatusCodes.Status403Forbidden, ApiProblems.Title(StatusCodes.Status403Forbidden), exception.Message),
        RescheduleAlreadyActiveException => Refusal(StatusCodes.Status409Conflict, "Conflict", exception.Message),
        RescheduleAlreadyProcessedException => Refusal(StatusCodes.Status409Conflict, "Conflict", exception.Message),
        GrifballWebApp.Application.SeasonMatchPage.SeasonMatchActionNotAllowedException => Refusal(StatusCodes.Status400BadRequest, "Request refused", exception.Message),
        GrifballWebApp.Application.HaloInfinite.HaloPullRefusedException => Refusal(StatusCodes.Status409Conflict, "Conflict", exception.Message),
        StatFlagNotFoundException => Refusal(StatusCodes.Status404NotFound, "Not found", exception.Message),
        GrifballWebApp.Application.CourtModels.CourtModelNotFoundException => Refusal(StatusCodes.Status404NotFound, "Not found", exception.Message),
        GrifballWebApp.Domain.Halo.MapCourtModelPriorityException => Refusal(StatusCodes.Status409Conflict, "Conflict", exception.Message),
        LateLeagueEventRuleException => Refusal(StatusCodes.Status400BadRequest, "Request refused", exception.Message),
        QueueBusyException => Refusal(StatusCodes.Status409Conflict, "Conflict", exception.Message),
        BlogRuleException => Refusal(StatusCodes.Status400BadRequest, "Request refused", exception.Message),
        GrifballWebApp.Application.Rules.SeasonRulesConflictException => Refusal(StatusCodes.Status409Conflict, "Conflict", exception.Message),
        GrifballWebApp.Domain.Shared.RichTextRuleException => Refusal(StatusCodes.Status400BadRequest, "Request refused", exception.Message),
        BlogPostNotFoundException => Refusal(StatusCodes.Status404NotFound, "Not found", exception.Message),
        BlogCommentNotFoundException => Refusal(StatusCodes.Status404NotFound, "Not found", exception.Message),
        BlogForbiddenException => Refusal(StatusCodes.Status403Forbidden, ApiProblems.Title(StatusCodes.Status403Forbidden), exception.Message),
        _ => null,
    };

    private static ProblemDetails Refusal(int status, string title, string detail) => new()
    {
        Status = status,
        Title = title,
        Detail = detail,
    };
}
