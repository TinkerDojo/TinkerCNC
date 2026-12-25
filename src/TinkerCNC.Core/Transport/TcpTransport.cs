using System.Net.Sockets;
using TinkerCNC.Localization;

namespace TinkerCNC.Transport;

/// <summary>
/// Wi-Fi/LAN connection. The address is "ip" or "ip:port"; without a port the machine's control port 2222 is used.
/// </summary>
public sealed class TcpTransport : IMachineTransport
{
    public const int DefaultPort = 2222;

    private TcpClient? _client;

    public TcpTransport(string host, int port = DefaultPort)
    {
        Host = host;
        Port = port;
    }

    public string Host { get; }
    public int Port { get; }
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public string Description => $"WiFi {Host}:{Port}";

    /// <summary>A host name or IPv4 address, with a port when one follows a colon.</summary>
    /// <exception cref="InvalidAddressException">It is neither: empty, with spaces or other signs, or a port that is none.</exception>
    public static TcpTransport Parse(string address)
    {
        var parts = address.Trim().Split(':');
        if (parts.Length is 1 or 2 && IsHost(parts[0]))
        {
            if (parts.Length == 1) return new TcpTransport(parts[0]);
            if (int.TryParse(parts[1], out var port) && port is > 0 and <= ushort.MaxValue) return new TcpTransport(parts[0], port);
        }
        throw new InvalidAddressException(CoreTexts.Of("Address.Invalid", address));
    }

    private static bool IsHost(string host) =>
        host.Length > 0 && host.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    public async Task<Stream> OpenAsync(CancellationToken cancellationToken = default)
    {
        _client = new TcpClient { NoDelay = true };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ConnectTimeout);
        await _client.ConnectAsync(Host, Port, timeout.Token).ConfigureAwait(false);
        return _client.GetStream();
    }

    public ValueTask DisposeAsync()
    {
        _client?.Dispose();
        _client = null;
        return ValueTask.CompletedTask;
    }
}

/// <summary>An address that is neither "host" nor "host:port"; the reason for people is <see cref="Text"/>.</summary>
public sealed class InvalidAddressException(Text text) : FormatException(text.ToString()), ILocalizedException
{
    public Text Text { get; } = text;
}
