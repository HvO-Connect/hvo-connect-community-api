using System.Buffers.Binary;
using System.Security.Cryptography;

namespace API.Services.Export;

// Encrypts large files in chunks with AES-256-GCM.
// Header: "HVOE", version (1 byte), 3 empty bytes.
// Chunk: length (4 bytes), nonce (12 bytes), encrypted data, tag (16 bytes). A length of 0 marks the end.
public static class AesGcmChunkedStream
{
    public const int ChunkSize = 64 * 1024; // 64 KB per chunk
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private static readonly byte[] Magic = [0x48, 0x56, 0x4F, 0x45]; // "HVOE"
    private const byte Version = 0x01;

    // Closing the returned stream writes the end marker.
    public static Stream CreateEncryptingStream(Stream destination, byte[] key)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (key.Length != 32)
            throw new ArgumentException("AES-256 key must be exactly 32 bytes.", nameof(key));

        return new EncryptingStream(destination, key);
    }

    public static Stream CreateDecryptingStream(Stream source, byte[] key)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (key.Length != 32)
            throw new ArgumentException("AES-256 key must be exactly 32 bytes.", nameof(key));

        return new DecryptingStream(source, key);
    }

    private sealed class EncryptingStream : Stream
    {
        private readonly Stream _dest;
        private readonly AesGcm _aes;
        private readonly byte[] _plainBuffer;
        private int _plainOffset;
        private bool _headerWritten;
        private bool _disposed;

        internal EncryptingStream(Stream dest, byte[] key)
        {
            _dest = dest;
            _aes = new AesGcm(key, TagSize);
            _plainBuffer = new byte[ChunkSize];
        }

        public override bool CanWrite => true;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
            => WriteAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            if (!_headerWritten)
            {
                await WriteHeaderAsync(ct).ConfigureAwait(false);
                _headerWritten = true;
            }

            while (buffer.Length > 0)
            {
                var space = ChunkSize - _plainOffset;
                var take = Math.Min(space, buffer.Length);
                buffer[..take].CopyTo(_plainBuffer.AsMemory(_plainOffset));
                _plainOffset += take;
                buffer = buffer[take..];

                if (_plainOffset == ChunkSize)
                    await FlushChunkAsync(ct).ConfigureAwait(false);
            }
        }

        public override void Flush() { }
        public override async Task FlushAsync(CancellationToken ct)
        {
            if (_plainOffset > 0)
                await FlushChunkAsync(ct).ConfigureAwait(false);
            await _dest.FlushAsync(ct).ConfigureAwait(false);
        }

        protected override void Dispose(bool disposing)
        {
            if (_disposed) return;
            _disposed = true;
            if (disposing)
            {
                if (!_headerWritten)
                {
                    WriteHeaderAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult();
                    _headerWritten = true;
                }
                if (_plainOffset > 0)
                    FlushChunkAsync(CancellationToken.None).GetAwaiter().GetResult();
                WriteEofAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult();
                _aes.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            if (!_headerWritten)
            {
                await WriteHeaderAsync(CancellationToken.None).ConfigureAwait(false);
                _headerWritten = true;
            }
            if (_plainOffset > 0)
                await FlushChunkAsync(CancellationToken.None).ConfigureAwait(false);
            await WriteEofAsync(CancellationToken.None).ConfigureAwait(false);
            _aes.Dispose();
            await base.DisposeAsync().ConfigureAwait(false);
        }

        private async ValueTask WriteHeaderAsync(CancellationToken ct)
        {
            var header = new byte[8];
            Magic.CopyTo(header, 0);
            header[4] = Version;
            await _dest.WriteAsync(header, ct).ConfigureAwait(false);
        }

        private async ValueTask FlushChunkAsync(CancellationToken ct)
        {
            var plainLen = _plainOffset;
            _plainOffset = 0;

            var nonce = new byte[NonceSize];
            RandomNumberGenerator.Fill(nonce);

            var cipher = new byte[plainLen];
            var tag = new byte[TagSize];
            _aes.Encrypt(nonce, _plainBuffer.AsSpan(0, plainLen), cipher, tag);

            var lenBuf = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(lenBuf, plainLen);

            await _dest.WriteAsync(lenBuf, ct).ConfigureAwait(false);
            await _dest.WriteAsync(nonce, ct).ConfigureAwait(false);
            await _dest.WriteAsync(cipher, ct).ConfigureAwait(false);
            await _dest.WriteAsync(tag, ct).ConfigureAwait(false);
        }

        private async ValueTask WriteEofAsync(CancellationToken ct)
        {
            // End marker
            await _dest.WriteAsync(new byte[4], ct).ConfigureAwait(false);
        }
    }

    private sealed class DecryptingStream : Stream
    {
        private readonly Stream _src;
        private readonly AesGcm _aes;
        private byte[] _plainBuffer = [];
        private int _plainPos;
        private int _plainLen;
        private bool _headerRead;
        private bool _eof;
        private bool _disposed;

        internal DecryptingStream(Stream src, byte[] key)
        {
            _src = src;
            _aes = new AesGcm(key, TagSize);
        }

        public override bool CanRead => true;
        public override bool CanWrite => false;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
            => ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_eof) return 0;

            if (!_headerRead)
            {
                await ReadAndValidateHeaderAsync(ct).ConfigureAwait(false);
                _headerRead = true;
            }

            var totalRead = 0;
            while (buffer.Length > 0)
            {
                if (_plainPos < _plainLen)
                {
                    var available = _plainLen - _plainPos;
                    var take = Math.Min(available, buffer.Length);
                    _plainBuffer.AsMemory(_plainPos, take).CopyTo(buffer);
                    _plainPos += take;
                    buffer = buffer[take..];
                    totalRead += take;
                }
                else
                {
                    if (!await TryLoadNextChunkAsync(ct).ConfigureAwait(false))
                    {
                        _eof = true;
                        break;
                    }
                }
            }
            return totalRead;
        }

        private async ValueTask ReadAndValidateHeaderAsync(CancellationToken ct)
        {
            var header = new byte[8];
            await ReadExactlyAsync(header, ct).ConfigureAwait(false);
            for (var i = 0; i < 4; i++)
            {
                if (header[i] != Magic[i])
                    throw new InvalidDataException("Invalid export file magic bytes.");
            }
            if (header[4] != Version)
                throw new InvalidDataException($"Unsupported export format version: {header[4]}.");
        }

        private async ValueTask<bool> TryLoadNextChunkAsync(CancellationToken ct)
        {
            var lenBuf = new byte[4];
            await ReadExactlyAsync(lenBuf, ct).ConfigureAwait(false);
            var cipherLen = BinaryPrimitives.ReadInt32LittleEndian(lenBuf);
            if (cipherLen == 0) return false; // End marker

            var nonce = new byte[NonceSize];
            await ReadExactlyAsync(nonce, ct).ConfigureAwait(false);

            var cipher = new byte[cipherLen];
            await ReadExactlyAsync(cipher, ct).ConfigureAwait(false);

            var tag = new byte[TagSize];
            await ReadExactlyAsync(tag, ct).ConfigureAwait(false);

            if (_plainBuffer.Length < cipherLen)
                _plainBuffer = new byte[cipherLen];

            _aes.Decrypt(nonce, cipher, tag, _plainBuffer.AsSpan(0, cipherLen));
            _plainPos = 0;
            _plainLen = cipherLen;
            return true;
        }

        private async ValueTask ReadExactlyAsync(byte[] buffer, CancellationToken ct)
        {
            var offset = 0;
            while (offset < buffer.Length)
            {
                var read = await _src.ReadAsync(buffer.AsMemory(offset), ct).ConfigureAwait(false);
                if (read == 0)
                    throw new EndOfStreamException("Unexpected end of encrypted export stream.");
                offset += read;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (_disposed) return;
            _disposed = true;
            if (disposing) _aes.Dispose();
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            _aes.Dispose();
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}
