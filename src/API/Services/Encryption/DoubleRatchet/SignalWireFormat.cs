using System.Buffers.Binary;

namespace API.Services.Encryption.DoubleRatchet;

// Reads only the needed parts of a Signal message: a version byte, then protobuf. An inner message also ends with a
// MAC, which the caller must check.
public static class SignalWireFormat
{
    // Field numbers of PreKeyWhisperMessage
    private const int FieldPreKeyId        = 1;
    private const int FieldBaseKey         = 2;
    private const int FieldIdentityKey     = 3;
    private const int FieldMessage         = 4;
    private const int FieldRegistrationId  = 5;
    private const int FieldSignedPreKeyId  = 6;

    // Field numbers of WhisperMessage
    private const int FieldRatchetKey      = 1;
    private const int FieldCounter         = 2;
    private const int FieldPrevCounter     = 3;
    private const int FieldCiphertext      = 4;

    private const int WireTypeVarint   = 0;
    private const int WireTypeLengthDelimited = 2;

    // Bytes of the MAC at the end of a WhisperMessage
    public const int MacSize = 8;

    // First message of a session, all keys as raw bytes
    public sealed class PreKeyWhisperMessage
    {
        // Public key of the sender for this session
        public byte[]? BaseKey { get; set; }

        // Permanent public key of the sender
        public byte[]? IdentityKey { get; set; }

        public int SignedPreKeyId { get; set; }

        // 0 if there is none
        public int PreKeyId { get; set; }

        public int RegistrationId { get; set; }

        // Inner message including the MAC
        public byte[]? MessageBytes { get; set; }

        public WhisperMessagePayload? InnerMessage { get; set; }
    }

    // Inner message
    public sealed class WhisperMessagePayload
    {
        // Current public key of the sender
        public byte[]? RatchetKey { get; set; }

        // Number of the message in the chain
        public int Counter { get; set; }

        // Length of the previous chain
        public int PreviousCounter { get; set; }

        // AES-256-CBC, without the MAC
        public byte[]? Ciphertext { get; set; }
    }

    // False if the data can't be read.
    public static bool TryParsePreKeyWhisperMessage(byte[] data, out PreKeyWhisperMessage? result)
    {
        result = null;
        if (data == null || data.Length < 3) return false;

        var protoSpan = data.AsSpan(1);

        var msg = new PreKeyWhisperMessage();
        try
        {
            var pos = 0;
            while (pos < protoSpan.Length)
            {
                if (!TryReadTag(protoSpan, ref pos, out var fieldNumber, out var wireType)) break;

                switch (wireType)
                {
                    case WireTypeVarint:
                        if (!TryReadVarint(protoSpan, ref pos, out var varintValue)) return false;
                        if (fieldNumber == FieldRegistrationId) msg.RegistrationId = (int)varintValue;
                        else if (fieldNumber == FieldPreKeyId) msg.PreKeyId = (int)varintValue;
                        else if (fieldNumber == FieldSignedPreKeyId) msg.SignedPreKeyId = (int)varintValue;
                        break;

                    case WireTypeLengthDelimited:
                        if (!TryReadBytes(protoSpan, ref pos, out var bytes) || bytes == null) return false;
                        if (fieldNumber == FieldBaseKey) msg.BaseKey = bytes;
                        else if (fieldNumber == FieldIdentityKey) msg.IdentityKey = bytes;
                        else if (fieldNumber == FieldMessage) msg.MessageBytes = bytes;
                        break;

                    default:
                        // Unknown type, stop instead of reading wrong data.
                        return false;
                }
            }
        }
        catch
        {
            return false;
        }

        if (msg.BaseKey == null || msg.MessageBytes == null) return false;

        if (!TryParseWhisperMessage(msg.MessageBytes, out var inner) || inner == null)
            return false;

        msg.InnerMessage = inner;
        result = msg;
        return true;
    }

    // The last 8 bytes are the MAC. The caller must check it.
    public static bool TryParseWhisperMessage(byte[] data, out WhisperMessagePayload? result)
    {
        result = null;
        // Version byte, at least one byte of content and the MAC
        if (data == null || data.Length < MacSize + 2) return false;

        var protoLength = data.Length - 1 - MacSize;
        if (protoLength <= 0) return false;

        var protoSpan = data.AsSpan(1, protoLength);

        var msg = new WhisperMessagePayload();
        try
        {
            var pos = 0;
            while (pos < protoSpan.Length)
            {
                if (!TryReadTag(protoSpan, ref pos, out var fieldNumber, out var wireType)) break;

                switch (wireType)
                {
                    case WireTypeVarint:
                        if (!TryReadVarint(protoSpan, ref pos, out var varintValue)) return false;
                        if (fieldNumber == FieldCounter) msg.Counter = (int)varintValue;
                        else if (fieldNumber == FieldPrevCounter) msg.PreviousCounter = (int)varintValue;
                        break;

                    case WireTypeLengthDelimited:
                        if (!TryReadBytes(protoSpan, ref pos, out var bytes) || bytes == null) return false;
                        if (fieldNumber == FieldRatchetKey) msg.RatchetKey = bytes;
                        else if (fieldNumber == FieldCiphertext) msg.Ciphertext = bytes;
                        break;

                    default:
                        return false;
                }
            }
        }
        catch
        {
            return false;
        }

        if (msg.RatchetKey == null || msg.Ciphertext == null) return false;

        result = msg;
        return true;
    }

    private static bool TryReadTag(ReadOnlySpan<byte> data, ref int pos, out int fieldNumber, out int wireType)
    {
        fieldNumber = 0;
        wireType = 0;
        if (pos >= data.Length) return false;

        if (!TryReadVarint(data, ref pos, out var tag)) return false;
        fieldNumber = (int)(tag >> 3);
        wireType = (int)(tag & 0x07);
        return fieldNumber > 0;
    }

    private static bool TryReadVarint(ReadOnlySpan<byte> data, ref int pos, out ulong value)
    {
        value = 0;
        var shift = 0;
        while (pos < data.Length)
        {
            var b = data[pos++];
            value |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return true;
            shift += 7;
            if (shift >= 64) return false;
        }
        return false;
    }

    private static bool TryReadBytes(ReadOnlySpan<byte> data, ref int pos, out byte[]? value)
    {
        value = null;
        if (!TryReadVarint(data, ref pos, out var length)) return false;
        if (length > (ulong)(data.Length - pos)) return false;
        value = data.Slice(pos, (int)length).ToArray();
        pos += (int)length;
        return true;
    }
}

