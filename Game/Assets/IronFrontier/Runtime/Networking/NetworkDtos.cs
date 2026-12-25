using System;
using IronFrontier.Simulation;
using Unity.Netcode;
using UnityEngine;

namespace IronFrontier.Networking
{
    /// <summary>
    /// Wire DTO for client-to-server driving intent. Deliberately separated from core simulation types.
    /// Carries no position, rotation, client deltaTime, or claimed sender identity.
    /// </summary>
    public struct VehicleCommandNet : INetworkSerializable
    {
        public uint Sequence;
        public float Throttle;
        public float Steer;

        public VehicleCommand ToCommand() => new VehicleCommand(Sequence, Throttle, Steer);

        public static VehicleCommandNet FromCommand(in VehicleCommand command) => new VehicleCommandNet
        {
            Sequence = command.Sequence,
            Throttle = command.Throttle,
            Steer = command.Steer
        };

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Sequence);
            serializer.SerializeValue(ref Throttle);
            serializer.SerializeValue(ref Steer);
        }
    }

    /// <summary>
    /// Wire DTO for server-authoritative replicated vehicle state. Written solely by the server.
    /// </summary>
    public struct VehicleStateNet : INetworkSerializable, IEquatable<VehicleStateNet>
    {
        public uint Tick;
        public Vector3 Position;
        public float YawDegrees;
        public Quaternion VisualLocalTilt;
        public bool IsGrounded;
        public uint LastProcessedSequence;
        public ulong OwnerClientId;

        public VehicleStateSnapshot ToSnapshot() => new VehicleStateSnapshot(
            Tick,
            Position,
            YawDegrees,
            VisualLocalTilt,
            IsGrounded,
            LastProcessedSequence,
            isValid: true);

        public static VehicleStateNet FromSnapshot(in VehicleStateSnapshot state, ulong ownerClientId) => new VehicleStateNet
        {
            Tick = state.Tick,
            Position = state.Position,
            YawDegrees = state.YawDegrees,
            VisualLocalTilt = state.VisualLocalTilt,
            IsGrounded = state.IsGrounded,
            LastProcessedSequence = state.LastProcessedSequence,
            OwnerClientId = ownerClientId
        };

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Tick);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref YawDegrees);
            serializer.SerializeValue(ref VisualLocalTilt);
            serializer.SerializeValue(ref IsGrounded);
            serializer.SerializeValue(ref LastProcessedSequence);
            serializer.SerializeValue(ref OwnerClientId);
        }

        public bool Equals(VehicleStateNet other)
        {
            return Tick == other.Tick &&
                   Position.Equals(other.Position) &&
                   YawDegrees.Equals(other.YawDegrees) &&
                   VisualLocalTilt.Equals(other.VisualLocalTilt) &&
                   IsGrounded == other.IsGrounded &&
                   LastProcessedSequence == other.LastProcessedSequence &&
                   OwnerClientId == other.OwnerClientId;
        }

        public override bool Equals(object obj) => obj is VehicleStateNet other && Equals(other);

        public override int GetHashCode()
        {
            return HashCode.Combine(Tick, Position, YawDegrees, VisualLocalTilt, IsGrounded, LastProcessedSequence, OwnerClientId);
        }
    }
}
