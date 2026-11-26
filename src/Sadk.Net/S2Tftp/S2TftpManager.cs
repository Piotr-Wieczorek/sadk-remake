using Sadk.Net.TinCat;
using Sadk.Net.Transport;

namespace Sadk.Net.S2Tftp;

/// <summary>
/// Stop-and-wait S2TFTP file transfer manager over TinCat module <see cref="TinCatConstants.ModuleMatch"/>
/// (<c>0x27D9</c>), message type <see cref="TinCatConstants.MatchFileTransfer"/> (1003)
/// (<c>ai::net::S2TftpManager</c> / <c>S2TftpSession</c>, S 00425d10..S 00428110, <c>docs/s2tftp.md</c>) [known].
/// <para>
/// Runs at most one transfer per peer at a time, deduplicates and queues additional requests
/// (<c>RequestFile</c> S 00427140, <c>ProcessQueue</c> S 00427400), rejects write requests with Error 5,
/// and delegates host file lookup to a caller-supplied resolver so path access is strictly sandboxed.
/// </para>
/// </summary>
public sealed class S2TftpManager
{
    sealed class PeerSession
    {
        public bool Sending;
        public bool Receiving;
        public string RemoteName = "";
        public string LocalKey = "";
        public ushort BlockSize;
        public ushort CurrentBlock;
        public ushort TotalBlocks;
        public byte[]? SendData;
        public MemoryStream? ReceiveBuffer;
        public readonly Queue<(string RemoteName, string LocalKey)> Pending = new();
    }

    readonly TinCatPeer transport;
    readonly Func<string, byte[]?>? fileProvider;
    readonly Dictionary<uint, PeerSession> sessions = new();
    readonly ushort blockSize;

    /// <summary>
    /// Creates an S2TFTP manager on <paramref name="transport"/>.
    /// </summary>
    /// <param name="transport">Underlying TinCat transport.</param>
    /// <param name="fileProvider">
    /// Resolves a requested remote file name into its bytes when serving <c>ReadRequest</c> (return <see langword="null"/>
    /// to answer <see cref="S2TftpErrorCode.FileNotFound"/>). Pass <see langword="null"/> on a client that never serves files.
    /// </param>
    /// <param name="connectionType">
    /// Local connection type (0..4) used to pick the sender block size (512..4096 bytes; <c>docs/s2tftp.md</c> "Speed").
    /// </param>
    public S2TftpManager(
        TinCatPeer transport,
        Func<string, byte[]?>? fileProvider = null,
        int connectionType = 4)
    {
        this.transport = transport;
        this.fileProvider = fileProvider;
        blockSize = S2TftpPacket.BlockSizeForConnectionType(connectionType);
    }

    /// <summary>Raised when a file download finishes: <c>(peerId, remoteName, localKey, fileBytes)</c>.</summary>
    public event Action<uint, string, string, byte[]>? FileReceived;

    /// <summary>Raised on each received data block: <c>(peerId, remoteName, receivedBlocks, totalBlocks)</c>.</summary>
    public event Action<uint, string, int, int>? Progress;

    /// <summary>Raised when a transfer fails or is refused: <c>(peerId, remoteName, code, message)</c>.</summary>
    public event Action<uint, string, S2TftpErrorCode, string>? TransferFailed;

    /// <summary>Raised when an outbound file upload finishes: <c>(peerId, remoteName)</c>.</summary>
    public event Action<uint, string>? FileSent;

    /// <summary>
    /// Requests <paramref name="remoteName"/> from <paramref name="peerId"/> (typically
    /// <see cref="TinCatConstants.ServerId"/>; <c>RequestFile</c> S 00427140).
    /// Duplicate active or queued requests for the same peer and file are ignored.
    /// </summary>
    public bool RequestFile(uint peerId, string remoteName, string? localKey = null)
    {
        if (string.IsNullOrEmpty(remoteName)) return false;
        localKey ??= remoteName;
        var session = GetOrCreate(peerId);

        if ((session.Receiving && session.RemoteName == remoteName) ||
            session.Pending.Any(q => q.RemoteName == remoteName))
            return true;

        if (!session.Receiving && !session.Sending)
        {
            BeginReceive(peerId, session, remoteName, localKey);
            return true;
        }

        session.Pending.Enqueue((remoteName, localKey));
        return true;
    }

    /// <summary>
    /// Starts the next queued download for each idle peer (<c>ProcessQueue</c> S 00427400).
    /// </summary>
    public void ProcessQueue()
    {
        foreach (var (peerId, session) in sessions)
        {
            if (!session.Receiving && !session.Sending && session.Pending.Count > 0)
            {
                var (remote, local) = session.Pending.Dequeue();
                BeginReceive(peerId, session, remote, local);
            }
        }
    }

    /// <summary>
    /// Aborts any active or queued transfers with <paramref name="peerId"/>
    /// (<c>CancelFileTransfer</c> S 00419130).
    /// </summary>
    public void CancelPeer(uint peerId)
    {
        if (!sessions.TryGetValue(peerId, out var session)) return;
        string? activeName = session.Receiving ? session.RemoteName : null;
        ResetSession(session);
        session.Pending.Clear();
        if (activeName is not null)
            TransferFailed?.Invoke(peerId, activeName, S2TftpErrorCode.NoConnection, S2TftpPacket.ErrorTextKey(S2TftpErrorCode.NoConnection));
    }

    /// <summary>
    /// Handles an incoming TinCat message if it is module <c>0x27D9</c>, message type <c>1003</c>
    /// (<c>S2TftpManager::OnReceive</c> S 00428110).
    /// </summary>
    /// <returns>True if the message belonged to S2TFTP.</returns>
    public bool HandleReceivedData(uint from, ushort moduleId, ushort messageType, ReadOnlySpan<byte> body)
    {
        if (moduleId != TinCatConstants.ModuleMatch || messageType != TinCatConstants.MatchFileTransfer)
            return false;

        S2TftpPacket packet;
        try { packet = S2TftpPacket.Decode(body); }
        catch (InvalidDataException)
        {
            SendError(from, S2TftpErrorCode.ReadError);
            return true;
        }

        switch (packet)
        {
            case S2TftpWriteRequest:
                // S 00428110: write requests are never allowed
                SendError(from, S2TftpErrorCode.NoWriteRequestsAllowed);
                break;

            case S2TftpReadRequest rr:
                HandleReadRequest(from, rr);
                break;

            case S2TftpData data:
                HandleData(from, data);
                break;

            case S2TftpAck ack:
                HandleAck(from, ack);
                break;

            case S2TftpError err:
                HandleError(from, err);
                break;
        }
        return true;
    }

    void BeginReceive(uint peerId, PeerSession session, string remoteName, string localKey)
    {
        ResetSession(session);
        session.Receiving = true;
        session.RemoteName = remoteName;
        session.LocalKey = localKey;
        session.ReceiveBuffer = new MemoryStream();
        SendPacket(peerId, new S2TftpReadRequest(remoteName));
    }

    void HandleReadRequest(uint from, S2TftpReadRequest request)
    {
        if (fileProvider is null)
        {
            SendError(from, S2TftpErrorCode.FileNotFound);
            return;
        }

        byte[]? bytes;
        try { bytes = fileProvider(request.FileName); }
        catch
        {
            SendError(from, S2TftpErrorCode.ReadError);
            return;
        }

        if (bytes is null)
        {
            SendError(from, S2TftpErrorCode.FileNotFound);
            return;
        }

        // Compute total blocks; note docs/s2tftp.md "Pitfalls":
        // Original client completes on a short block (payload.Length < blockSize). For an empty file,
        // send 1 zero-length block; for an exact multiple of blockSize, append a final 0-byte block so
        // original SAdK receivers always terminate cleanly too.
        int blockCount = (bytes.Length / blockSize) + 1;
        if (blockCount > S2TftpPacket.MaxBlocks)
        {
            SendError(from, S2TftpErrorCode.ReadError);
            return;
        }

        var session = GetOrCreate(from);
        ResetSession(session);
        session.Sending = true;
        session.RemoteName = request.FileName;
        session.BlockSize = blockSize;
        session.CurrentBlock = 1;
        session.TotalBlocks = (ushort)blockCount;
        session.SendData = bytes;
        SendCurrentBlock(from, session);
    }

    void HandleAck(uint from, S2TftpAck ack)
    {
        if (!sessions.TryGetValue(from, out var session) || !session.Sending) return;
        if (ack.BlockNumber != session.CurrentBlock) return;

        if (session.CurrentBlock >= session.TotalBlocks)
        {
            string finished = session.RemoteName;
            ResetSession(session);
            FileSent?.Invoke(from, finished);
            ProcessQueue();
            return;
        }

        session.CurrentBlock++;
        SendCurrentBlock(from, session);
    }

    void SendCurrentBlock(uint peerId, PeerSession session)
    {
        var data = session.SendData!;
        int offset = (session.CurrentBlock - 1) * session.BlockSize;
        int remaining = Math.Max(0, data.Length - offset);
        int length = Math.Min(session.BlockSize, remaining);
        var chunk = length == 0 ? Array.Empty<byte>() : data.AsSpan(offset, length).ToArray();
        SendPacket(peerId, new S2TftpData(session.BlockSize, session.CurrentBlock, session.TotalBlocks, chunk));
    }

    void HandleData(uint from, S2TftpData data)
    {
        if (!sessions.TryGetValue(from, out var session) || !session.Receiving) return;
        ushort expected = (ushort)(session.CurrentBlock + 1);
        if (data.BlockNumber != expected)
        {
            // Re-ack last accepted block on duplicate
            if (data.BlockNumber == session.CurrentBlock && session.CurrentBlock > 0)
                SendPacket(from, new S2TftpAck(session.CurrentBlock));
            return;
        }

        session.CurrentBlock = data.BlockNumber;
        session.TotalBlocks = data.TotalBlocks;
        if (data.Payload.Length > 0)
            session.ReceiveBuffer!.Write(data.Payload, 0, data.Payload.Length);

        SendPacket(from, new S2TftpAck(data.BlockNumber));
        Progress?.Invoke(from, session.RemoteName, data.BlockNumber, data.TotalBlocks);

        // Complete on a short block (original SAdK rule, OnData S 00427cf0) OR when final block arrives
        bool isLast = data.Payload.Length < data.BlockSize || (data.TotalBlocks > 0 && data.BlockNumber >= data.TotalBlocks);
        if (isLast)
        {
            var completedBytes = session.ReceiveBuffer!.ToArray();
            string remoteName = session.RemoteName;
            string localKey = session.LocalKey;
            ResetSession(session);
            FileReceived?.Invoke(from, remoteName, localKey, completedBytes);
            ProcessQueue();
        }
    }

    void HandleError(uint from, S2TftpError error)
    {
        if (!sessions.TryGetValue(from, out var session)) return;
        string name = session.RemoteName;
        ResetSession(session);
        TransferFailed?.Invoke(from, name, error.Code, error.Message);
        ProcessQueue();
    }

    void SendError(uint peerId, S2TftpErrorCode code) =>
        SendPacket(peerId, new S2TftpError(code, S2TftpPacket.ErrorTextKey(code)));

    void SendPacket(uint peerId, S2TftpPacket packet) =>
        transport.SendData(peerId, TinCatConstants.ModuleMatch, TinCatConstants.MatchFileTransfer, packet.Encode());

    PeerSession GetOrCreate(uint peerId)
    {
        if (!sessions.TryGetValue(peerId, out var s))
            sessions[peerId] = s = new PeerSession();
        return s;
    }

    static void ResetSession(PeerSession session)
    {
        session.Sending = false;
        session.Receiving = false;
        session.RemoteName = "";
        session.LocalKey = "";
        session.BlockSize = 0;
        session.CurrentBlock = 0;
        session.TotalBlocks = 0;
        session.SendData = null;
        session.ReceiveBuffer?.Dispose();
        session.ReceiveBuffer = null;
    }
}
