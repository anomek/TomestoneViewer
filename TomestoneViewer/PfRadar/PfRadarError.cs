using TomestoneViewer.Character;
using TomestoneViewer.Character.Client;

namespace TomestoneViewer.PfRadar;

public record PfRadarError(string Message, IRenderableError.ErrorType Type, bool Cachable) : IClientError
{
    public static readonly PfRadarError PlateUnavailable = new(
        "Adventurer plate is private or unavailable", IRenderableError.ErrorType.WARN, false);

    public static readonly PfRadarError ResolveFailed = new(
        "Failed to resolve player (unknown internal error)", IRenderableError.ErrorType.ERROR, false);
}
