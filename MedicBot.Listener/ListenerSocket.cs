using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using NetCord.Gateway.Voice.UdpSockets;

namespace MedicBot.Listener;

/// <summary>
///     NetCord stops receiving, without a message, after the first socket error. An error can come from a single lost
///     packet ("port unreachable"), so this socket ignores errors as long as it is open.
/// </summary>
internal sealed class ListenerSocket(EndPoint endPoint) : IUdpConnection
{
    private const int KeepAliveLength = 8;
    private static readonly TimeSpan KeepAliveEvery = TimeSpan.FromSeconds(5);

    private readonly Socket _socket = new(SocketType.Dgram, ProtocolType.Udp);
    private volatile bool _isClosed;

    public async ValueTask OpenAsync(CancellationToken cancellationToken = default)
    {
        await _socket.ConnectAsync(endPoint, cancellationToken);
        _ = KeepAliveAsync();
    }

    // The listener never speaks, so without this a firewall or router forgets the connection while nobody talks, and then
    // keeps out everything that is said later.
    private async Task KeepAliveAsync()
    {
        var packet = new byte[KeepAliveLength];
        for (long count = 0; !_isClosed; count++)
        {
            await Task.Delay(KeepAliveEvery);
            try
            {
                BinaryPrimitives.WriteInt64LittleEndian(packet, count);
                await _socket.SendAsync(packet);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                // A lost packet does not matter, and a closed socket ends the loop.
            }
        }
    }

    public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            try
            {
                var length = await _socket.ReceiveAsync(buffer, cancellationToken);
                if (length == KeepAliveLength)
                {
                    // Discord sends them back.
                    continue;
                }

                return length;
            }
            catch (SocketException) when (!_isClosed)
            {
                await Task.Delay(20, cancellationToken);
            }
        }
    }

    public void Send(ReadOnlySpan<byte> datagram) => _socket.Send(datagram);

    public async ValueTask SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken cancellationToken = default) =>
        await _socket.SendAsync(datagram, cancellationToken);

    public void Abort()
    {
        _isClosed = true;
        _socket.Shutdown(SocketShutdown.Both);
    }

    public void Dispose()
    {
        _isClosed = true;
        _socket.Dispose();
    }

    internal sealed class Provider : IUdpConnectionProvider
    {
        public IUdpConnection CreateConnection(string ip, ushort port) => new ListenerSocket(new IPEndPoint(IPAddress.Parse(ip), port));
    }
}
