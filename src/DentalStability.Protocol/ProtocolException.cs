namespace DentalStability.Protocol;

/// <summary>Protocol-level failure (version mismatch, unexpected payload, ...).</summary>
public sealed class ProtocolException : Exception
{
    public ProtocolException(string message) : base(message) { }
    public ProtocolException(string message, Exception inner) : base(message, inner) { }
}
