namespace GrifballWebApp.Application.Trades;

/// <summary>A trade, or a step of one, refused: why, in words for the user, and the status the site answers with.</summary>
public class TradeRefusedException(string message, int status = StatusCodes.Status400BadRequest) : Exception(message)
{
    public int Status { get; } = status;
}
