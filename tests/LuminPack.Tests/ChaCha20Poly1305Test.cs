using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Globalization;
using LuminPack.Cryptography;
using Xunit;

namespace LuminPackUnitTest
{
    /// <summary>
    /// ChaCha20-Poly1305 AEAD (RFC 8439) tests.
    /// <para>
    /// Correctness is established two ways: an exact RFC 8439 §2.3.2 ChaCha20 keystream vector,
    /// and a byte-for-byte cross-check of my whole AEAD (ciphertext + tag) against the .NET
    /// BCL <see cref="System.Security.Cryptography.ChaCha20Poly1305"/>. Additional tamper-rejection
    /// and round-trip tests round it out.
    /// </para>
    /// </summary>
    public class ChaCha20Poly1305Test
    {
        /// <summary>Verifies from hex.</summary>
        /// <param name="hex">The hex used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        private static byte[] FromHex(string hex)
        {
            hex = hex.Replace(" ", "", StringComparison.Ordinal)
                     .Replace("\r", "", StringComparison.Ordinal)
                     .Replace("\n", "", StringComparison.Ordinal);
            var result = new byte[hex.Length / 2];
            for (int i = 0; i < result.Length; i++)
                result[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return result;
        }

        /// <summary>Verifies cha cha20 keystream rfc8439 2 3 2.</summary>
        [Fact]
        public void ChaCha20_Keystream_Rfc8439_2_3_2()
        {
            // RFC 8439 §2.3.2: count=1, 96-bit nonce.
            byte[] key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
            byte[] nonce = FromHex("000000090000004a00000000");
            const string expectedHex =
                "10f1e7e4d13b5915500fdd1fa32071c4" +
                "c7d1f4c733c068030422aa9ac3d46c4e" +
                "d2826446079faa0914c2d705d98b02a2" +
                "b5129cd1de164eb9cbd083e8a2503c4e";

            {
                Span<uint> state = stackalloc uint[16];
                Span<byte> block = stackalloc byte[64];
                {
                    ChaCha20.Initialize(ref MemoryMarshal.GetReference(state),
                        ref MemoryMarshal.GetArrayDataReference(key), key.Length,
                        ref MemoryMarshal.GetArrayDataReference(nonce), nonce.Length, 1u);
                    ChaCha20.Block(ref MemoryMarshal.GetReference(state), ref MemoryMarshal.GetReference(block));
                }
                var actual = new byte[64];
                block.CopyTo(actual);
                Assert.Equal(FromHex(expectedHex), actual);
            }
        }

        /// <summary>Verifies cross check against bcl twelve byte nonce.</summary>
        [Fact]
        public void CrossCheck_AgainstBcl_TwelveByteNonce()
        {
            var rng = new Random(2026);
            var key = new byte[LuminChaCha20Poly1305.KeySize];
            var nonce = new byte[LuminChaCha20Poly1305.NonceSize];
            byte[] aad = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 };
            var pt = new byte[257]; // non-16-multiple, exercises final partial Poly1305 block
            rng.NextBytes(key);
            rng.NextBytes(nonce);
            rng.NextBytes(pt);

            var myCt = new byte[pt.Length];
            var myTag = new byte[LuminChaCha20Poly1305.TagSize];
            LuminChaCha20Poly1305.Encrypt(key, nonce, aad, pt, myCt, myTag);

            var bclCt = new byte[pt.Length];
            var bclTag = new byte[LuminChaCha20Poly1305.TagSize];
            using var bcl = new System.Security.Cryptography.ChaCha20Poly1305(key);
            bcl.Encrypt(nonce, pt, bclCt, bclTag, aad);

            Assert.Equal(bclCt, myCt);
            Assert.Equal(bclTag, myTag);
        }

        /// <summary>Verifies cross check against bcl empty plaintext.</summary>
        [Fact]
        public void CrossCheck_AgainstBcl_EmptyPlaintext()
        {
            var rng = new Random(7);
            var key = new byte[LuminChaCha20Poly1305.KeySize];
            var nonce = new byte[LuminChaCha20Poly1305.NonceSize];
            rng.NextBytes(key);
            rng.NextBytes(nonce);
            byte[] aad = { 0x50, 0x51, 0x52, 0x53 };

            var myTag = new byte[LuminChaCha20Poly1305.TagSize];
            LuminChaCha20Poly1305.Encrypt(key, nonce, aad, Array.Empty<byte>(), Array.Empty<byte>(), myTag);

            var bclTag = new byte[LuminChaCha20Poly1305.TagSize];
            using var bcl = new System.Security.Cryptography.ChaCha20Poly1305(key);
            bcl.Encrypt(nonce, Array.Empty<byte>(), Array.Empty<byte>(), bclTag, aad);

            Assert.Equal(bclTag, myTag);
        }

        /// <summary>Verifies cross check against bcl multiple of16.</summary>
        [Fact]
        public void CrossCheck_AgainstBcl_MultipleOf16()
        {
            var rng = new Random(99);
            var key = new byte[LuminChaCha20Poly1305.KeySize];
            var nonce = new byte[LuminChaCha20Poly1305.NonceSize];
            rng.NextBytes(key);
            rng.NextBytes(nonce);
            var pt = new byte[256]; // exactly 16 * 16: no leftover Poly1305 block
            rng.NextBytes(pt);

            var myCt = new byte[pt.Length];
            var myTag = new byte[LuminChaCha20Poly1305.TagSize];
            LuminChaCha20Poly1305.Encrypt(key, nonce, ReadOnlySpan<byte>.Empty, pt, myCt, myTag);

            var bclCt = new byte[pt.Length];
            var bclTag = new byte[LuminChaCha20Poly1305.TagSize];
            using var bcl = new System.Security.Cryptography.ChaCha20Poly1305(key);
            bcl.Encrypt(nonce, pt, bclCt, bclTag, Array.Empty<byte>());

            Assert.Equal(bclCt, myCt);
            Assert.Equal(bclTag, myTag);
        }

        /// <summary>Verifies rejects tampered tag.</summary>
        [Fact]
        public void Rejects_TamperedTag()
        {
            byte[] key = new byte[LuminChaCha20Poly1305.KeySize];
            byte[] nonce = new byte[LuminChaCha20Poly1305.NonceSize];
            var rng = new Random(1);
            rng.NextBytes(key);
            rng.NextBytes(nonce);
            byte[] aad = { 9, 8, 7, 6 };
            byte[] pt = new byte[64];
            rng.NextBytes(pt);
            byte[] ct = new byte[pt.Length];
            byte[] tag = new byte[LuminChaCha20Poly1305.TagSize];
            LuminChaCha20Poly1305.Encrypt(key, nonce, aad, pt, ct, tag);

            var wrongTag = (byte[])tag.Clone();
            wrongTag[0] ^= 0xff;
            var recovered = new byte[pt.Length];
            Assert.False(LuminChaCha20Poly1305.Decrypt(key, nonce, aad, ct, wrongTag, recovered));
        }

        /// <summary>Verifies rejects tampered ciphertext.</summary>
        [Fact]
        public void Rejects_TamperedCiphertext()
        {
            byte[] key = new byte[LuminChaCha20Poly1305.KeySize];
            byte[] nonce = new byte[LuminChaCha20Poly1305.NonceSize];
            var rng = new Random(2);
            rng.NextBytes(key);
            rng.NextBytes(nonce);
            byte[] aad = { 1, 2, 3 };
            byte[] pt = new byte[80];
            rng.NextBytes(pt);
            byte[] ct = new byte[pt.Length];
            byte[] tag = new byte[LuminChaCha20Poly1305.TagSize];
            LuminChaCha20Poly1305.Encrypt(key, nonce, aad, pt, ct, tag);

            var tampered = (byte[])ct.Clone();
            tampered[5] ^= 0x01;
            var recovered = new byte[pt.Length];
            Assert.False(LuminChaCha20Poly1305.Decrypt(key, nonce, aad, tampered, tag, recovered));
        }

        /// <summary>Verifies rejects wrong aad.</summary>
        [Fact]
        public void Rejects_WrongAad()
        {
            byte[] key = new byte[LuminChaCha20Poly1305.KeySize];
            byte[] nonce = new byte[LuminChaCha20Poly1305.NonceSize];
            var rng = new Random(3);
            rng.NextBytes(key);
            rng.NextBytes(nonce);
            byte[] pt = new byte[32];
            rng.NextBytes(pt);
            byte[] ct = new byte[pt.Length];
            byte[] tag = new byte[LuminChaCha20Poly1305.TagSize];
            LuminChaCha20Poly1305.Encrypt(key, nonce, new byte[] { 1, 2, 3 }, pt, ct, tag);

            var recovered = new byte[pt.Length];
            Assert.False(LuminChaCha20Poly1305.Decrypt(key, nonce, new byte[] { 1, 2, 3, 4 }, ct, tag, recovered));
        }

        /// <summary>Verifies round trip twelve byte nonce random payload.</summary>
        [Fact]
        public void RoundTrip_TwelveByteNonce_RandomPayload()
        {
            var rng = new Random(42);
            var key = new byte[LuminChaCha20Poly1305.KeySize];
            var nonce = new byte[LuminChaCha20Poly1305.NonceSize];
            byte[] aad = { 1, 2, 3, 4, 5 };
            var pt = new byte[4097]; // deliberately non-16-multiple
            rng.NextBytes(key);
            rng.NextBytes(nonce);
            rng.NextBytes(pt);

            var ct = new byte[pt.Length];
            var tag = new byte[LuminChaCha20Poly1305.TagSize];
            LuminChaCha20Poly1305.Encrypt(key, nonce, aad, pt, ct, tag);

            var recovered = new byte[pt.Length];
            Assert.True(LuminChaCha20Poly1305.Decrypt(key, nonce, aad, ct, tag, recovered));
            Assert.Equal(pt, recovered);
        }

        /// <summary>Verifies block2 matches two sequential blocks.</summary>
        [Fact]
        public void Block2_Matches_TwoSequentialBlocks()
        {
            // Block2(c) must equal Block(c) followed by Block(c+1), covering counter wrap.
            byte[] key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
            byte[] nonce = FromHex("000000090000004a00000000");
            uint[] counters = { 0u, 1u, 0xFFFFFFFEu, 0xFFFFFFFFu };

            Span<uint> state = stackalloc uint[16];
            Span<byte> block1 = stackalloc byte[64];
            Span<byte> block2 = stackalloc byte[64];
            Span<byte> pair = stackalloc byte[128];
            foreach (uint c in counters)
            {
                ChaCha20.Initialize(ref MemoryMarshal.GetReference(state),
                    ref MemoryMarshal.GetArrayDataReference(key), key.Length,
                    ref MemoryMarshal.GetArrayDataReference(nonce), nonce.Length, c);
                ChaCha20.Block(ref MemoryMarshal.GetReference(state), ref MemoryMarshal.GetReference(block1));        // counter c
                ChaCha20.Block2(ref MemoryMarshal.GetReference(state), ref MemoryMarshal.GetReference(pair));         // counters c, c+1 (state untouched)

                Unsafe.Add(ref MemoryMarshal.GetReference(state), 12) = c + 1u;
                ChaCha20.Block(ref MemoryMarshal.GetReference(state), ref MemoryMarshal.GetReference(block2));        // counter c+1

                var first = new byte[64];
                var second = new byte[64];
                var firstPair = new byte[64];
                var secondPair = new byte[64];
                block1.CopyTo(first);
                block2.CopyTo(second);
                pair.Slice(0, 64).CopyTo(firstPair);
                pair.Slice(64).CopyTo(secondPair);

                Assert.Equal(first, firstPair);
                Assert.Equal(second, secondPair);
            }
        }

        /// <summary>Verifies block4 matches four sequential blocks.</summary>
        [Fact]
        public void Block4_Matches_FourSequentialBlocks()
        {
            // Block4(c) must equal Block(c..c+3), covering counter wrap.
            byte[] key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
            byte[] nonce = FromHex("000000090000004a00000000");
            uint[] counters = { 0u, 1u, 0xFFFFFFFDu, 0xFFFFFFFEu };

            Span<uint> state = stackalloc uint[16];
            Span<byte> quad = stackalloc byte[256];
            Span<byte> single = stackalloc byte[64];
            foreach (uint c in counters)
            {
                ChaCha20.Initialize(ref MemoryMarshal.GetReference(state),
                    ref MemoryMarshal.GetArrayDataReference(key), key.Length,
                    ref MemoryMarshal.GetArrayDataReference(nonce), nonce.Length, c);
                ChaCha20.Block4(ref MemoryMarshal.GetReference(state), ref MemoryMarshal.GetReference(quad));         // counters c..c+3 (state untouched)

                for (int b = 0; b < 4; b++)
                {
                    Unsafe.Add(ref MemoryMarshal.GetReference(state), 12) = c + (uint)b;
                    ChaCha20.Block(ref MemoryMarshal.GetReference(state), ref MemoryMarshal.GetReference(single));    // counter c+b

                    var expected = new byte[64];
                    var actual = new byte[64];
                    single.CopyTo(expected);
                    quad.Slice(b * 64, 64).CopyTo(actual);
                    Assert.Equal(expected, actual);
                }
            }
        }

        /// <summary>Verifies simd matches scalar.</summary>
        [Fact]
        public void Simd_Matches_Scalar()
        {
            // Dispatched Block (SSE2/AVX2) must be byte-identical to the scalar implementation.
            byte[] key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
            byte[] nonce = FromHex("000000090000004a00000000");

            {
                Span<uint> state = stackalloc uint[16];
                Span<byte> simd = stackalloc byte[64];
                Span<byte> scalar = stackalloc byte[64];

                ChaCha20.Initialize(ref MemoryMarshal.GetReference(state),
                    ref MemoryMarshal.GetArrayDataReference(key), key.Length,
                    ref MemoryMarshal.GetArrayDataReference(nonce), nonce.Length, 1u);
                ChaCha20.Block(ref MemoryMarshal.GetReference(state), ref MemoryMarshal.GetReference(simd));          // dispatched to SSE2/AVX2 path
                ChaCha20.BlockScalar(ref MemoryMarshal.GetReference(state), ref MemoryMarshal.GetReference(scalar));

                var a = new byte[64];
                var b = new byte[64];
                simd.CopyTo(a);
                scalar.CopyTo(b);
                Assert.Equal(a, b);
            }
        }

        /// <summary>Verifies authentication precedes writes when ciphertext and plaintext share storage.</summary>
        /// <param name="length">The plaintext length around an XOR kernel boundary.</param>
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(64)]
        [InlineData(128)]
        [InlineData(256)]
        [InlineData(257)]
        public void Decrypt_ExactAlias_PreservesCiphertextOnFailure(int length)
        {
            var key = new byte[LuminChaCha20Poly1305.KeySize];
            var nonce = new byte[LuminChaCha20Poly1305.NonceSize];
            var plaintext = new byte[length];
            new Random(31).NextBytes(plaintext);
            var staging = new byte[length + LuminChaCha20Poly1305.TagSize];
            var ciphertext = staging.AsSpan(0, length);
            var tag = staging.AsSpan(length);
            LuminChaCha20Poly1305.Encrypt(key, nonce, ReadOnlySpan<byte>.Empty, plaintext, ciphertext, tag);

            tag[^1] ^= 1;
            byte[] tampered = staging.ToArray();
            Assert.False(LuminChaCha20Poly1305.Decrypt(key, nonce, ReadOnlySpan<byte>.Empty, ciphertext, tag, ciphertext));
            Assert.Equal(tampered, staging);

            tag[^1] ^= 1;
            byte[] authenticatedTag = tag.ToArray();
            Assert.True(LuminChaCha20Poly1305.Decrypt(key, nonce, ReadOnlySpan<byte>.Empty, ciphertext, tag, ciphertext));
            Assert.Equal(plaintext, ciphertext.ToArray());
            Assert.Equal(authenticatedTag, tag.ToArray());
        }

        /// <summary>Verifies virtual writes receive separate ciphertext and tag arrays of the exact published lengths.</summary>
        /// <param name="length">The plaintext length.</param>
        /// <returns>The pending stream operation.</returns>
        [Theory]
        [InlineData(0)]
        [InlineData(257)]
        [InlineData(4096)]
        public async Task EncryptAsync_VirtualDestinationOwnsExactArrays(int length)
        {
            byte[] input = new byte[length];
            new Random(45).NextBytes(input);
            var key = new byte[LuminChaCha20Poly1305.KeySize];
            var nonce = new byte[LuminChaCha20Poly1305.NonceSize];
            var expected = new byte[length];
            var tag = new byte[LuminChaCha20Poly1305.TagSize];
            LuminChaCha20Poly1305.Encrypt(key, nonce, ReadOnlySpan<byte>.Empty, input, expected, tag);

            using var first = new MemoryStream(input);
            using var second = new BufferedStream(new MemoryStream(input));
            using var destination = new CapturingStream();
            await LuminChaCha20Poly1305.EncryptAsync(first, destination, key, nonce, ReadOnlyMemory<byte>.Empty);
            await LuminChaCha20Poly1305.EncryptAsync(second, destination, key, nonce, ReadOnlyMemory<byte>.Empty);
            Assert.Equal(4, destination.Buffers.Count);
            Assert.NotSame(input, destination.Buffers[0]);
            Assert.NotSame(destination.Buffers[0], destination.Buffers[2]);
            Assert.NotSame(destination.Buffers[1], destination.Buffers[3]);
            Assert.Equal(expected, destination.Buffers[0]);
            Assert.Equal(expected, destination.Buffers[2]);
            Assert.Equal(tag, destination.Buffers[1]);
            Assert.Equal(tag, destination.Buffers[3]);
        }

        /// <summary>Checks cancellation on the final input read even when a destination ignores the token.</summary>
        /// <param name="position">The current position relative to the one-byte source.</param>
        /// <returns>The pending cancellation check.</returns>
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public async Task EncryptAsync_CancelledMemoryInputPreservesPosition(int position)
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            using var source = new MemoryStream(new byte[1]) { Position = position };
            using var destination = new CapturingStream();
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                LuminChaCha20Poly1305.EncryptAsync(source, destination, new byte[LuminChaCha20Poly1305.KeySize],
                    new byte[LuminChaCha20Poly1305.NonceSize], ReadOnlyMemory<byte>.Empty, cancellation.Token).AsTask());
            Assert.Equal(cancellation.Token, error.CancellationToken);
            Assert.Equal(position, source.Position);
            Assert.Empty(destination.Buffers);
        }

        private sealed class CapturingStream : MemoryStream
        {
            internal readonly List<byte[]> Buffers = new();

            /// <inheritdoc/>
            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            {
                Assert.True(System.Runtime.InteropServices.MemoryMarshal.TryGetArray(buffer, out var segment));
                Assert.Equal(0, segment.Offset);
                Assert.Equal(buffer.Length, segment.Array!.Length);
                Buffers.Add(segment.Array);
                return default;
            }
        }

        /// <summary>Verifies async stream encrypt decrypt round trip.</summary>
        /// <returns>The result of the operation.</returns>
        [Fact]
        public async Task AsyncStream_EncryptDecrypt_RoundTrip()
        {
            var rng = new Random(7);
            var key = new byte[LuminChaCha20Poly1305.KeySize];
            var nonce = new byte[LuminChaCha20Poly1305.NonceSize];
            rng.NextBytes(key);
            rng.NextBytes(nonce);
            byte[] aad = { 9, 8, 7, 6 };
            var pt = new byte[100_000];
            rng.NextBytes(pt);

            using var src = new MemoryStream(pt);
            using var sealedStream = new MemoryStream();
            await LuminChaCha20Poly1305.EncryptAsync(src, sealedStream, key, nonce, aad);

            sealedStream.Position = 0;
            using var dest = new MemoryStream();
            bool ok = await LuminChaCha20Poly1305.DecryptAsync(sealedStream, dest, key, nonce, aad);

            Assert.True(ok);
            Assert.Equal(pt, dest.ToArray());
        }
    }
}
