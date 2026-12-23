namespace Claudexor.Client;

public sealed record EngineIdentity(string? Version, string? Sha, string? Entry);
public sealed record HandshakeResponse(int ProtocolMajor, bool Compatible,
    EngineIdentity? Engine, string? ServingMode);
public sealed record RegisteredProject(string Id, string Root)
{
    // Paths belong to the engine host, which can use either separator.
    public string Name => Root.TrimEnd('/', '\\').Split('/', '\\').LastOrDefault() is { Length: > 0 } name
        ? name : Root;
}
public sealed record ConnectionSnapshot(HandshakeResponse Handshake,
    IReadOnlyList<RegisteredProject> Projects)
{
    public bool RecoveryOnly => Handshake.ServingMode == "recovery_only";
}

public sealed class GatewayException(string message) : Exception(message);
