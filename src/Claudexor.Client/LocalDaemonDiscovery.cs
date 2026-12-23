using System.Text.Json;

namespace Claudexor.Client;

public static class LocalDaemonDiscovery
{
    public static async Task<(string Address, string Token)> ReadAsync(CancellationToken ct = default)
    {
        var configured = Environment.GetEnvironmentVariable("CLAUDEXOR_CONFIG_DIR");
        var configRoot = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claudexor", "v3")
            : Path.GetFullPath(configured);
        var directory = Path.Combine(configRoot, "daemon");
        try
        {
            var pointer = await File.ReadAllTextAsync(Path.Combine(directory, "control-api.json"), ct);
            var info = JsonSerializer.Deserialize<Pointer>(pointer, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (info is null || string.IsNullOrWhiteSpace(info.Host) || info.Port is < 1 or > 65535)
                throw new GatewayException("The local daemon address file is invalid. Restart the daemon.");
            var address = new UriBuilder("http", info.Host, info.Port).Uri.AbsoluteUri;
            GatewayClient.ValidateAddress(address);
            // Read the sibling token, never an arbitrary tokenPath supplied by a pointer file.
            var token = (await File.ReadAllTextAsync(Path.Combine(directory, "token"), ct)).Trim();
            if (string.IsNullOrWhiteSpace(token)) throw new GatewayException("The local daemon token is empty. Restart the daemon.");
            return (address, token);
        }
        catch (FileNotFoundException) { throw MissingDaemon(); }
        catch (DirectoryNotFoundException) { throw MissingDaemon(); }
        catch (JsonException) { throw new GatewayException("The local daemon address file is invalid. Restart the daemon."); }
        catch (UriFormatException) { throw new GatewayException("The local daemon address is invalid. Restart the daemon."); }
    }

    private static GatewayException MissingDaemon() => new("No local daemon was found. Start it with: claudexor daemon start");
    private sealed record Pointer(string? Host, int Port);
}
