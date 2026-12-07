using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using LuminPack.Code;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif

namespace LuminPack.Cryptography
{
    /// <summary>
    /// ChaCha20-Poly1305 AEAD (RFC 8439) — authenticated encryption suitable for
    /// LuminPack binary payloads (save files, network payloads).
    /// <para>
    /// This component is isolated from the LuminPack serialization pipeline and lives in its
    /// own namespace. Its sync core is zero-allocation and runs in constant time (no
    /// data-dependent branches, constant-time tag comparison).
    /// </para>
    /// <para>
    /// A 12-byte random nonce must NEVER be reused with the same key. For high volume use a
    /// fresh key per session, or a monotonic counter-based nonce, and bind the nonce to the
    /// ciphertext (it is not authenticated).
    /// </para>
    /// </summary>
    internal static class LuminChaCha20Poly1305
    {
        /// <summary>Stores the key size.</summary>
        public const int KeySize = 32;        // 256-bit
        /// <summary>Stores the key size128.</summary>
        public const int KeySize128 = 16;     // 128-bit (ChaCha20-128)
        /// <summary>Stores the nonce size.</summary>
        public const int NonceSize = 12;      // RFC 8439
        /// <summary>Stores the tag size.</summary>
        public const int TagSize = 16;        // 128-bit tag

        private const int BlockSize = 64;
        private const int StreamReadSize = 81920;

        /// <summary>
        /// Encrypts <paramref name="plaintext"/> with Authenticated Encryption, producing
        /// <paramref name="ciphertext"/> (same length as plaintext) and a 16-byte
        /// <paramref name="tag"/>.
        /// </summary>
        /// <param name="key">The key used to identify the entry.</param>
        /// <param name="nonce">The nonce used by this operation.</param>
        /// <param name="aad">The aad used by this operation.</param>
        /// <param name="plaintext">The plaintext used by this operation.</param>
        /// <param name="ciphertext">The ciphertext used by this operation.</param>
        /// <param name="tag">The tag used by this operation.</param>
        public static void Encrypt(
            ReadOnlySpan<byte> key,
            ReadOnlySpan<byte> nonce,
            ReadOnlySpan<byte> aad,
            ReadOnlySpan<byte> plaintext,
            Span<byte> ciphertext,
            Span<byte> tag)
        {
            ValidateKey(key.Length);
            ValidateNonce(nonce.Length);
            EnsureLength(ciphertext.Length == plaintext.Length,
                "ciphertext must be the same length as plaintext.");
            EnsureLength(tag.Length >= TagSize, "tag buffer must be at least 16 bytes.");

            ref byte plaintextStart = ref AsRef(plaintext);
            ref byte ciphertextStart = ref AsRef(ciphertext);
            Span<uint> stateStorage = stackalloc uint[16];
            ref uint state = ref MemoryMarshal.GetReference(stateStorage);
            Span<byte> blockStorage = stackalloc byte[BlockSize * 4];
            ref byte block = ref MemoryMarshal.GetReference(blockStorage);

            // Derive the one-time Poly1305 key from keystream block 0.
            ChaCha20.Initialize(ref state, ref AsRef(key), key.Length, ref AsRef(nonce), nonce.Length, 0);
            ChaCha20.Block(ref state, ref block);

            Poly1305 poly = default;
            poly.Initialize(ref block);

            // Authenticate the AAD (padded) first.
            poly.Update(aad);
            poly.PadTo16(aad.Length);

            // Encrypt using keystream counters 1, 2, 3, ...
            uint counter = 1;
            int length = plaintext.Length;
            int pos = 0;
#if NET8_0_OR_GREATER
            if (Avx512F.IsSupported)
            {
                // Quad-block fast path: four keystream blocks (counters c..c+3) per call.
                while (pos + (BlockSize * 4) <= length)
                {
                    Unsafe.Add(ref state, 12) = counter;
                    ChaCha20.Block4(ref state, ref block);
                    XorKeystream(ref Unsafe.Add(ref ciphertextStart, (nint)(uint)pos), ref Unsafe.Add(ref plaintextStart, (nint)(uint)pos), ref block, BlockSize * 4);
                    counter += 4;
                    pos += BlockSize * 4;
                }
            }
            if (Avx2.IsSupported)
            {
                // Dual-block fast path: two keystream blocks (counters c, c+1) per call.
                while (pos + (BlockSize * 2) <= length)
                {
                    Unsafe.Add(ref state, 12) = counter;
                    ChaCha20.Block2(ref state, ref block);
                    XorKeystream(ref Unsafe.Add(ref ciphertextStart, (nint)(uint)pos), ref Unsafe.Add(ref plaintextStart, (nint)(uint)pos), ref block, BlockSize * 2);
                    counter += 2;
                    pos += BlockSize * 2;
                }
            }
#endif
            while (pos < length)
            {
                int take = length - pos;
                if (take > BlockSize)
                    take = BlockSize;

                Unsafe.Add(ref state, 12) = counter++;
                ChaCha20.Block(ref state, ref block);

                XorKeystream(ref Unsafe.Add(ref ciphertextStart, (nint)(uint)pos), ref Unsafe.Add(ref plaintextStart, (nint)(uint)pos), ref block, take);

                pos += take;
            }

            // Authenticate ciphertext, then the little-endian length fields.
            poly.Update(ciphertext);
            poly.PadTo16(ciphertext.Length);
            poly.UpdateLength((ulong)aad.Length);
            poly.UpdateLength((ulong)ciphertext.Length);

            poly.Finish(tag);
        }

        /// <summary>
        /// Decrypts and authenticates. Returns <see langword="true"/> on success and writes
        /// plaintext into <paramref name="plaintext"/>; returns <see langword="false"/> if the
        /// tag does not match, in which case the plaintext buffer is left unmodified.
        /// </summary>
        /// <remarks>The ciphertext and plaintext spans may cover the same exact range.</remarks>
        /// <param name="key">The key used to identify the entry.</param>
        /// <param name="nonce">The nonce used by this operation.</param>
        /// <param name="aad">The aad used by this operation.</param>
        /// <param name="ciphertext">The ciphertext used by this operation.</param>
        /// <param name="tag">The tag used by this operation.</param>
        /// <param name="plaintext">The plaintext used by this operation.</param>
        /// <returns>Whether the requested condition or operation succeeded.</returns>
        public static bool Decrypt(
            ReadOnlySpan<byte> key,
            ReadOnlySpan<byte> nonce,
            ReadOnlySpan<byte> aad,
            ReadOnlySpan<byte> ciphertext,
            ReadOnlySpan<byte> tag,
            Span<byte> plaintext)
        {
            ValidateKey(key.Length);
            ValidateNonce(nonce.Length);
            EnsureLength(plaintext.Length == ciphertext.Length,
                "plaintext must be the same length as ciphertext.");
            EnsureLength(tag.Length >= TagSize, "tag must be at least 16 bytes.");

            // Always compute the MAC before decrypting so no plaintext-dependent branch runs.
            Span<byte> computed = stackalloc byte[TagSize];

            {
                Span<uint> stateStorage = stackalloc uint[16];
                ref uint state = ref MemoryMarshal.GetReference(stateStorage);
                Span<byte> blockStorage = stackalloc byte[BlockSize * 4];
                ref byte block = ref MemoryMarshal.GetReference(blockStorage);

                ChaCha20.Initialize(ref state, ref AsRef(key), key.Length, ref AsRef(nonce), nonce.Length, 0);
                ChaCha20.Block(ref state, ref block);

                Poly1305 poly = default;
                poly.Initialize(ref block);

                poly.Update(aad);
                poly.PadTo16(aad.Length);

                poly.Update(ciphertext);
                poly.PadTo16(ciphertext.Length);
                poly.UpdateLength((ulong)aad.Length);
                poly.UpdateLength((ulong)ciphertext.Length);

                poly.Finish(computed);
            }

            if (!ConstantTimeEquals(computed, tag))
                return false;

            // Tag verified — reveal the plaintext.
            ref byte ciphertextStart = ref AsRef(ciphertext);
            ref byte plaintextStart = ref AsRef(plaintext);
            {
                Span<uint> stateStorage = stackalloc uint[16];
                ref uint state = ref MemoryMarshal.GetReference(stateStorage);
                Span<byte> blockStorage = stackalloc byte[BlockSize * 4];
                ref byte block = ref MemoryMarshal.GetReference(blockStorage);

                ChaCha20.Initialize(ref state, ref AsRef(key), key.Length, ref AsRef(nonce), nonce.Length, 0);

                uint counter = 1;
                int length = ciphertext.Length;
                int pos = 0;
#if NET8_0_OR_GREATER
                if (Avx512F.IsSupported)
                {
                    // Quad-block fast path: four keystream blocks (counters c..c+3) per call.
                    while (pos + (BlockSize * 4) <= length)
                    {
                        Unsafe.Add(ref state, 12) = counter;
                        ChaCha20.Block4(ref state, ref block);
                        XorKeystream(ref Unsafe.Add(ref plaintextStart, (nint)(uint)pos), ref Unsafe.Add(ref ciphertextStart, (nint)(uint)pos), ref block, BlockSize * 4);
                        counter += 4;
                        pos += BlockSize * 4;
                    }
                }
                if (Avx2.IsSupported)
                {
                    // Dual-block fast path: two keystream blocks (counters c, c+1) per call.
                    while (pos + (BlockSize * 2) <= length)
                    {
                        Unsafe.Add(ref state, 12) = counter;
                        ChaCha20.Block2(ref state, ref block);
                        XorKeystream(ref Unsafe.Add(ref plaintextStart, (nint)(uint)pos), ref Unsafe.Add(ref ciphertextStart, (nint)(uint)pos), ref block, BlockSize * 2);
                        counter += 2;
                        pos += BlockSize * 2;
                    }
                }
#endif
                while (pos < length)
                {
                    int take = length - pos;
                    if (take > BlockSize)
                        take = BlockSize;

                    Unsafe.Add(ref state, 12) = counter++;
                    ChaCha20.Block(ref state, ref block);

                    XorKeystream(ref Unsafe.Add(ref plaintextStart, (nint)(uint)pos), ref Unsafe.Add(ref ciphertextStart, (nint)(uint)pos), ref block, take);

                    pos += take;
                }
            }

            return true;
        }

        /// <summary>
        /// Async helper: reads the whole <paramref name="source"/> stream, encrypts it and
        /// writes <c>[ciphertext][16-byte tag]</c> to <paramref name="destination"/>.
        /// </summary>
        /// <param name="source">The input data to process.</param>
        /// <param name="destination">The destination receiving the result.</param>
        /// <param name="key">The key used to identify the entry.</param>
        /// <param name="nonce">The nonce used by this operation.</param>
        /// <param name="aad">The aad used by this operation.</param>
        /// <param name="cancellationToken">The token used to cancel the asynchronous operation.</param>
        /// <returns>The result of the operation.</returns>
        public static async ValueTask EncryptAsync(
            Stream source,
            Stream destination,
            ReadOnlyMemory<byte> key,
            ReadOnlyMemory<byte> nonce,
            ReadOnlyMemory<byte> aad,
            CancellationToken cancellationToken = default)
        {
            Memory<byte> plaintext = await ReadAllAsync(source, cancellationToken).ConfigureAwait(false);
            // A virtual destination can retain and inspect the entire ciphertext array.
            bool reuseStaging = destination?.GetType() == typeof(MemoryStream) ||
                !plaintext.IsEmpty && MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)plaintext, out var segment) &&
                segment.Array!.Length == plaintext.Length;
            Memory<byte> ciphertext = reuseStaging ? plaintext : new byte[plaintext.Length];
            byte[] tag = new byte[TagSize];

            Encrypt(key.Span, nonce.Span, aad.Span, plaintext.Span, ciphertext.Span, tag);

            await destination!.WriteAsync(ciphertext, cancellationToken).ConfigureAwait(false);
            await destination.WriteAsync(tag, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Async helper: reads <c>[ciphertext][16-byte tag]</c> from <paramref name="source"/>,
        /// authenticates &amp; decrypts it and writes plaintext to <paramref name="destination"/>.
        /// Returns <see langword="true"/> on success.
        /// </summary>
        /// <param name="source">The input data to process.</param>
        /// <param name="destination">The destination receiving the result.</param>
        /// <param name="key">The key used to identify the entry.</param>
        /// <param name="nonce">The nonce used by this operation.</param>
        /// <param name="aad">The aad used by this operation.</param>
        /// <param name="cancellationToken">The token used to cancel the asynchronous operation.</param>
        /// <returns>The result of the operation.</returns>
        public static async ValueTask<bool> DecryptAsync(
            Stream source,
            Stream destination,
            ReadOnlyMemory<byte> key,
            ReadOnlyMemory<byte> nonce,
            ReadOnlyMemory<byte> aad,
            CancellationToken cancellationToken = default)
        {
            Memory<byte> sealedData = await ReadAllAsync(source, cancellationToken).ConfigureAwait(false);
            if (sealedData.Length < TagSize)
                return false;

            int cipherLength = sealedData.Length - TagSize;
            var ciphertext = sealedData.Slice(0, cipherLength);
            // The exact MemoryStream copies the supplied prefix. Other destinations keep an
            // independent plaintext array, since their WriteAsync can see its backing storage.
            bool reuseStaging = destination?.GetType() == typeof(MemoryStream);
            Memory<byte> plaintext = reuseStaging ? ciphertext : new byte[cipherLength];

            bool ok = Decrypt(
                key.Span,
                nonce.Span,
                aad.Span,
                ciphertext.Span,
                sealedData.Span.Slice(cipherLength, TagSize),
                plaintext.Span);

            if (!ok)
            {
                if (!reuseStaging)
                    plaintext.Span.Clear();
                return false;
            }

            await destination!.WriteAsync(plaintext, cancellationToken).ConfigureAwait(false);
            return true;
        }

        /// <summary>Reads all async from the current input.</summary>
        /// <param name="source">The input data to process.</param>
        /// <param name="cancellationToken">The token used to cancel the asynchronous operation.</param>
        /// <returns>The owned memory holding the complete stream content.</returns>
        private static ValueTask<Memory<byte>> ReadAllAsync(Stream source, CancellationToken cancellationToken)
        {
            if (source is MemoryStream memory && memory.GetType() == typeof(MemoryStream) && memory.CanRead)
            {
                int remaining = (int)(memory.Length - memory.Position);
                if (cancellationToken.CanBeCanceled)
                    return ReadCancelableMemoryAsync(memory, remaining, cancellationToken);
                if (remaining <= 0)
                    return new ValueTask<Memory<byte>>(Memory<byte>.Empty);

                // The exact stream reads synchronously. Take a private snapshot before any
                // destination write, since the streams can share the same backing storage.
                byte[] data = new byte[remaining];
                int count = memory.Read(data, 0, remaining);
                return new ValueTask<Memory<byte>>(data.AsMemory(0, count));
            }

            return ReadStreamAsync(source, cancellationToken);
        }

        /// <summary>Collects successive virtual reads in an independently owned buffer.</summary>
        /// <param name="source">The input stream.</param>
        /// <param name="cancellationToken">The token supplied to every read.</param>
        /// <returns>The complete owned input window.</returns>
        private static async ValueTask<Memory<byte>> ReadStreamAsync(Stream source, CancellationToken cancellationToken)
        {
            using var ms = new MemoryStream();
            byte[] buffer = new byte[StreamReadSize];
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                ms.Write(buffer, 0, read);
            return ms.GetBuffer().AsMemory(0, (int)ms.Length);
        }

        /// <summary>Reads an exact memory stream into private storage with cancellation at each chunk and at EOF.</summary>
        /// <param name="source">The readable exact memory stream.</param>
        /// <param name="remaining">The available bytes from its current position.</param>
        /// <param name="cancellationToken">The token supplied to every read.</param>
        /// <returns>The independently owned input window.</returns>
        private static async ValueTask<Memory<byte>> ReadCancelableMemoryAsync(
            MemoryStream source, int remaining, CancellationToken cancellationToken)
        {
            byte[] data = remaining > 0 && !cancellationToken.IsCancellationRequested
                ? new byte[remaining]
                : Array.Empty<byte>();
            int offset = 0;
            int read;
            do
            {
                int length = Math.Min(data.Length - offset, StreamReadSize);
                read = await source.ReadAsync(data.AsMemory(offset, length), cancellationToken).ConfigureAwait(false);
                offset += read;
            }
            while (read > 0);

            return data.AsMemory(0, offset);
        }

        /// <summary>
        /// XORs <paramref name="length"/> bytes of keystream <paramref name="key"/> into
        /// <paramref name="src"/>, writing the result to <paramref name="dst"/>. Uses the widest
        /// available SIMD (AVX-512 64B / AVX2 32B / SSE2 or AdvSimd 16B), falling back to 32-bit unaligned word XOR.
        /// </summary>
        /// <param name="dst">The destination receiving the result.</param>
        /// <param name="src">The input data to process.</param>
        /// <param name="key">The key used to identify the entry.</param>
        /// <param name="length">The number of bytes or elements to process.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#if NET || NETSTANDARD
        private static void XorKeystream(ref byte dst, ref byte src, ref byte key, int length)
        {
            ref byte d = ref dst;
            ref byte s = ref src;
            ref byte k = ref key;
#else
        private static unsafe void XorKeystream(byte* dst, byte* src, byte* key, int length)
        {
            ref byte d = ref *dst;
            ref byte s = ref *src;
            ref byte k = ref *key;
#endif
#if NETSTANDARD2_1
            if (global::LuminPack.Core.LuminPackBurst.TryXor(ref d, ref s, ref k, length))
                return;
#endif
            int i = 0;
#if NET8_0_OR_GREATER
            if (Avx512F.IsSupported)
            {
                for (; i + 64 <= length; i += 64)
                    Vector512.StoreUnsafe(Vector512.LoadUnsafe(ref s, (nuint)i) ^ Vector512.LoadUnsafe(ref k, (nuint)i), ref d, (nuint)i);
                for (; i + 32 <= length; i += 32)
                    Vector256.StoreUnsafe(Vector256.LoadUnsafe(ref s, (nuint)i) ^ Vector256.LoadUnsafe(ref k, (nuint)i), ref d, (nuint)i);
                for (; i + 16 <= length; i += 16)
                    Vector128.StoreUnsafe(Vector128.LoadUnsafe(ref s, (nuint)i) ^ Vector128.LoadUnsafe(ref k, (nuint)i), ref d, (nuint)i);
                for (; i + 4 <= length; i += 4)
                    Unsafe.WriteUnaligned(ref Unsafe.Add(ref d, unchecked((nint)(uint)(i))),
                        Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref s, unchecked((nint)(uint)(i)))) ^
                        Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref k, unchecked((nint)(uint)(i)))));
                for (; i < length; i++)
                    Unsafe.Add(ref d, unchecked((nint)(uint)(i))) = (byte)(Unsafe.Add(ref s, unchecked((nint)(uint)(i))) ^ Unsafe.Add(ref k, unchecked((nint)(uint)(i))));
                return;
            }
            if (Avx2.IsSupported)
            {
                for (; i + 32 <= length; i += 32)
                    Vector256.StoreUnsafe(Vector256.LoadUnsafe(ref s, (nuint)i) ^ Vector256.LoadUnsafe(ref k, (nuint)i), ref d, (nuint)i);
                for (; i + 16 <= length; i += 16)
                    Vector128.StoreUnsafe(Vector128.LoadUnsafe(ref s, (nuint)i) ^ Vector128.LoadUnsafe(ref k, (nuint)i), ref d, (nuint)i);
                for (; i + 4 <= length; i += 4)
                    Unsafe.WriteUnaligned(ref Unsafe.Add(ref d, unchecked((nint)(uint)(i))),
                        Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref s, unchecked((nint)(uint)(i)))) ^
                        Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref k, unchecked((nint)(uint)(i)))));
                for (; i < length; i++)
                    Unsafe.Add(ref d, unchecked((nint)(uint)(i))) = (byte)(Unsafe.Add(ref s, unchecked((nint)(uint)(i))) ^ Unsafe.Add(ref k, unchecked((nint)(uint)(i))));
                return;
            }
            if (Vector128.IsHardwareAccelerated)
            {
                for (; i + 16 <= length; i += 16)
                    Vector128.StoreUnsafe(Vector128.LoadUnsafe(ref s, (nuint)i) ^ Vector128.LoadUnsafe(ref k, (nuint)i), ref d, (nuint)i);
                for (; i + 4 <= length; i += 4)
                    Unsafe.WriteUnaligned(ref Unsafe.Add(ref d, unchecked((nint)(uint)(i))),
                        Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref s, unchecked((nint)(uint)(i)))) ^
                        Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref k, unchecked((nint)(uint)(i)))));
                for (; i < length; i++)
                    Unsafe.Add(ref d, unchecked((nint)(uint)(i))) = (byte)(Unsafe.Add(ref s, unchecked((nint)(uint)(i))) ^ Unsafe.Add(ref k, unchecked((nint)(uint)(i))));
                return;
            }
#endif
            {
                for (; i + 4 <= length; i += 4)
                    Unsafe.WriteUnaligned(ref Unsafe.Add(ref d, unchecked((nint)(uint)(i))),
                        Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref s, unchecked((nint)(uint)(i)))) ^
                        Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref k, unchecked((nint)(uint)(i)))));
                for (; i < length; i++)
                    Unsafe.Add(ref d, unchecked((nint)(uint)(i))) = (byte)(Unsafe.Add(ref s, unchecked((nint)(uint)(i))) ^ Unsafe.Add(ref k, unchecked((nint)(uint)(i))));
            }
        }

        /// <summary>Validates key before the operation continues.</summary>
        /// <param name="length">The number of bytes or elements to process.</param>
        private static void ValidateKey(int length)
        {
            EnsureLength(length == KeySize || length == KeySize128,
                "Key must be 16 or 32 bytes.");
        }

        /// <summary>Validates nonce before the operation continues.</summary>
        /// <param name="length">The number of bytes or elements to process.</param>
        private static void ValidateNonce(int length)
        {
            EnsureLength(length == NonceSize, "Nonce must be 12 bytes.");
        }

        /// <summary>Performs the ensure length step for the current operation.</summary>
        /// <param name="condition">The condition used by this operation.</param>
        /// <param name="message">The message describing the failure.</param>
        private static void EnsureLength(bool condition, string message)
        {
            if (!condition)
                LuminPackExceptionHelper.ThrowArgumentException(message);
        }

        /// <summary>Performs the as ref step for the current operation.</summary>
        /// <param name="span">The buffer used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ref byte AsRef(ReadOnlySpan<byte> span)
            => ref System.Runtime.InteropServices.MemoryMarshal.GetReference(span);

        /// <summary>Constant-time byte comparison (no early exit on mismatch).</summary>
        /// <param name="left">The left used by this operation.</param>
        /// <param name="right">The right used by this operation.</param>
        /// <returns>Whether the requested condition or operation succeeded.</returns>
        private static bool ConstantTimeEquals(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        {
            uint diff = unchecked((uint)(left.Length ^ right.Length));
            int count = left.Length < right.Length ? left.Length : right.Length;
            for (int i = 0; i < count; i++)
                diff |= (uint)(left[i] ^ right[i]);
            return diff == 0;
        }
    }
}
