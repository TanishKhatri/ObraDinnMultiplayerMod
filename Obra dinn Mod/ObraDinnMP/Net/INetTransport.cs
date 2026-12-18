using System;

namespace ObraDinnMP.Net
{
    public enum TransportEventType : byte
    {
        Connected = 1,
        Disconnected = 2,
        Data = 3,
        Error = 4
    }

    public struct TransportEvent
    {
        public TransportEventType Type;
        public byte PeerId;
        public byte[] Payload;
        public string Message;
    }

    public interface INetTransport : IDisposable
    {
        bool IsRunning { get; }
        bool StartHost(int port, out string error);
        void Connect(string host, int port);
        void Stop();
        void SendToPeer(byte peerId, byte[] payload);
        void Broadcast(byte[] payload, byte excludePeerId = 255);
        void SendToServer(byte[] payload);
        bool TryDequeueEvent(out TransportEvent evt);
    }
}
