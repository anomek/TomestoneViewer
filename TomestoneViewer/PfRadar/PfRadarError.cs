using TomestoneViewer.Character;
using TomestoneViewer.Character.Client;

namespace TomestoneViewer.PfRadar;

public record PfRadarError(string Message, IRenderableError.ErrorType Type, bool Cachable) : IClientError
{
    public static readonly PfRadarError NameUnknown = new(
        "Name not received from server yet", IRenderableError.ErrorType.WARN, false);

    public static PfRadarError From(IClientError error)
    {
        return new(error.Message, error.Type, error.Cachable);
    }
}
