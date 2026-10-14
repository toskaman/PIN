using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Dataflow;
using Serilog;

namespace Shared.Udp;

public abstract class PacketServer : IPacketSender
{
    public const int MTU = 1400;

    /// <summary>
    /// Release 2026-10-03: maximum datagrams waiting for the handler. The queue was unbounded, so a UDP flood
    /// could exhaust memory. Excess datagrams are dropped (UDP semantics) and counted.
    /// </summary>
    public const int MaxQueuedIncomingPackets = 65536;

    private long _droppedIncomingPackets;

    /// <summary>Datagrams dropped because the incoming queue was full.</summary>
    public long DroppedIncomingPackets => Interlocked.Read(ref _droppedIncomingPackets);

    protected readonly ILogger Logger;

    protected readonly Socket ServerSocket;
    protected readonly IPEndPoint ListenEndpoint;
    protected BufferBlock<Packet?> IncomingPackets;
    protected BufferBlock<Packet?> OutgoingPackets;
    protected CancellationTokenSource Source;

    private readonly ManualResetEventSlim _stopped = new(false);
    private PosixSignalRegistration _sigterm;
    private RawUdpTrace _rawTrace;

    protected PacketServer(ushort port, ILogger logger)
    {
        Logger = logger.ForContext<PacketServer>();
        ListenEndpoint = new IPEndPoint(IPAddress.Any, port);
        ServerSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    }

    public bool IsRunning { get; private set; }
    public int BoundPort => ((IPEndPoint)ServerSocket.LocalEndPoint)?.Port ?? ListenEndpoint.Port;

    public void Run()
    {
        Source = new CancellationTokenSource();
        var ct = Source.Token;

        IncomingPackets = new BufferBlock<Packet?>(new DataflowBlockOptions { BoundedCapacity = MaxQueuedIncomingPackets });
        OutgoingPackets = new BufferBlock<Packet?>();

        Console.CancelKeyPress += OnCancelKeyPress;

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            _sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                RequestStop();
            });
        }

        var listenThread = Utils.RunThread(ListenThreadAsync, ct);
        var runThread = Utils.RunThread(ServerRunThreadAsync, ct);
        var sendThread = Utils.RunThread(SendThreadAsync, ct);

        Startup(ct);

        IsRunning = true;

        _stopped.Wait();

        IsRunning = false;

        if (!Source.IsCancellationRequested)
        {
            Source.Cancel();
        }

        ServerSocket.Close();
        _sigterm?.Dispose();

        Shutdown(ct);
    }

    /// <summary>
    ///     Requests the server to stop. <see cref="Run" /> returns once the shutdown has been triggered.
    /// </summary>
    public void RequestStop()
    {
        _stopped.Set();
    }

    public async Task<bool> SendAsync(Memory<byte> packet, IPEndPoint endPoint)
    {
        return await OutgoingPackets.SendAsync(new Packet(endPoint, packet));
    }

    protected abstract void HandlePacket(Packet p, CancellationToken ct);
    protected virtual void Startup(CancellationToken ct)
    {
    }

    protected virtual async void ServerRunThreadAsync(CancellationToken ct)
    {
        try
        {
            Packet? p;
            while ((p = await IncomingPackets.ReceiveAsync(ct)) != null)
            {
                try
                {
                    HandlePacket(p.Value, ct);
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "Unhandled exception in HandlePacket for {RemoteEndpoint}", p.Value.RemoteEndpoint);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown
        }
    }

    protected virtual void Shutdown(CancellationToken ct)
    {
    }

    private void OnCancelKeyPress(object sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        RequestStop();
    }

    private void ListenThreadAsync(CancellationToken ct)
    {
        ServerSocket.Blocking = true;
        ServerSocket.DontFragment = false;
        ServerSocket.ReceiveBufferSize = 256 * 1024;
        ServerSocket.SendBufferSize = 256 * 1024;
        ServerSocket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.PacketInformation, true);

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try
            {
                const int SIO_UDP_CONNRESET = -1744830452; // 0x9800000C
                ServerSocket.IOControl(SIO_UDP_CONNRESET, new byte[] { 0 }, null);
            }
            catch
            {
                // Ignored if unsupported
            }
        }

        ServerSocket.Bind(ListenEndpoint);

        var traceDirectory = Environment.GetEnvironmentVariable("PIN_E2E_TRACE_DIR");
        if (!string.IsNullOrWhiteSpace(traceDirectory))
        {
            _rawTrace = new RawUdpTrace(Path.Combine(traceDirectory, $"udp_{BoundPort}_{Environment.ProcessId}.jsonl"), BoundPort);
            Logger.Information("Raw UDP evidence enabled for port {Port}", BoundPort);
        }

        Logger.Information("Listening on {0}", ListenEndpoint);

        var buffer = new byte[65536];
        EndPoint remoteEndPoint = new IPEndPoint(IPAddress.Any, 0);

        Thread.CurrentThread.Priority = ThreadPriority.Highest;

        while (true)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            try
            {
                // Sockets don't support async yet :( Blocking here bc the win api will yield and wait better on the native side than we can here
                int numberOfBytesReceived;
                if ((numberOfBytesReceived = ServerSocket.ReceiveFrom(buffer, SocketFlags.None, ref remoteEndPoint)) > 0)
                {
                    // Should probably change to ArrayPool<byte>, but can't return a Memory<byte> :(
                    // TODO: Move Endpoint and Memory<byte> management to Packet (constructor + destructor)
                    var buf = new byte[numberOfBytesReceived];
                    buffer.AsSpan()[..numberOfBytesReceived].CopyTo(buf);
                    _rawTrace?.Record("client_to_server", (IPEndPoint)remoteEndPoint, buf);
                    // Post never blocks the receive loop: a full queue drops the datagram instead of growing memory.
                    if (!IncomingPackets.Post(new Packet((IPEndPoint)remoteEndPoint, buf.AsMemory(0, numberOfBytesReceived), DateTime.Now)) &&
                        Interlocked.Increment(ref _droppedIncomingPackets) % 10000 == 1)
                    {
                        Logger.Warning("Incoming UDP queue full on port {Port}: {Dropped} datagrams dropped so far", BoundPort, DroppedIncomingPackets);
                    }

                    // Not 100% sure this needs to be cleared?
                    remoteEndPoint = new IPEndPoint(IPAddress.Any, 0);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested)
                {
                    Logger.Error(ex, "Error {0}", "listenThread");
                }
            }

            _ = Thread.Yield();
        }
    }

    private async void SendThreadAsync(CancellationToken ct)
    {
        while (OutgoingPackets == null)
        {
            Thread.Sleep(10);
        }

        Thread.CurrentThread.Priority = ThreadPriority.Highest;

        while (true)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            try
            {
                Packet? packet;
                while ((packet = await OutgoingPackets.ReceiveAsync(ct)) != null)
                {
                    try
                    {
                        var bytes = packet.Value.PacketData.ToArray();
                        var sent = ServerSocket.SendTo(bytes, bytes.Length, SocketFlags.None, packet.Value.RemoteEndpoint);
                        if (sent != bytes.Length)
                        {
                            Logger.Error("[PacketServer {Port}] Sent only {Sent} of {Length} bytes to {RemoteEndpoint}", ListenEndpoint.Port, sent, bytes.Length, packet.Value.RemoteEndpoint);
                        }
                        else
                        {
                            _rawTrace?.Record("server_to_client", packet.Value.RemoteEndpoint, bytes);
                        }
                    }
                    catch (Exception sendEx)
                    {
                        Logger.Error(sendEx, "[PacketServer {Port}] Error sending packet of {Length} bytes to {RemoteEndpoint}", ListenEndpoint.Port, packet.Value.PacketData.Length, packet.Value.RemoteEndpoint);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested)
                {
                    Logger.Error(ex, "[PacketServer {Port}] Error in SendThreadAsync", ListenEndpoint.Port);
                }
            }

            _ = Thread.Yield();
        }
    }
}
