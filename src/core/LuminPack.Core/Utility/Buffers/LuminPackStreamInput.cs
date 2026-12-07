using System.Buffers;
using System.ComponentModel;
using LuminPack.Code;

namespace LuminPack.Utility;

/// <summary>Holds a complete stream payload in pooled storage for one asynchronous read operation.</summary>
/// <remarks>Generated asynchronous facades read the stream into rented storage, deserialize from it and return it to the
/// shared pool, so buffering allocates no staging stream and makes no final copy.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public struct LuminPackStreamInput : IDisposable
{
    private const int InitialCapacity = 4096;
    private const int MaximumInitialCapacityHint = 128 * 1024;
    private byte[]? _array;
    private int _length;

    /// <summary>Gets the number of payload bytes.</summary>
    public readonly int Length => _length;

    /// <summary>Gets the payload.</summary>
    public readonly ReadOnlySpan<byte> Span => _array is null ? default : new ReadOnlySpan<byte>(_array, 0, _length);

    /// <summary>Gets the payload as memory.</summary>
    public readonly ReadOnlyMemory<byte> Memory => _array is null ? default : new ReadOnlyMemory<byte>(_array, 0, _length);

    /// <summary>Reads a stream to its end into rented storage.</summary>
    /// <param name="stream">The caller-owned source.</param>
    /// <param name="maximum">The encoded byte limit; <see cref="int.MaxValue"/> leaves the input unbounded.</param>
    /// <param name="cancellationToken">A token that can cancel stream reads.</param>
    /// <returns>The pooled payload, which the caller disposes.</returns>
    /// <remarks>At most one byte beyond the limit is read before the input is rejected, and the storage is returned on any failure.</remarks>
    public static async ValueTask<LuminPackStreamInput> ReadAsync(Stream stream, int maximum, CancellationToken cancellationToken)
    {
        if (stream is null)
            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(stream));
        long ceiling = (long)maximum + 1;
        long capacity = InitialCapacity;
        long capacityHint = 0;
        bool useSynchronousMemoryRead = false;
        if (stream.CanSeek)
        {
            capacity = Math.Max(1, stream.Length - stream.Position);
            Type streamType = stream.GetType();
            // The exact framework stream consumes its known remainder inline.
            useSynchronousMemoryRead = streamType == typeof(MemoryStream) &&
                !cancellationToken.CanBeCanceled;
            // Allow virtual streams with an uncertain extent to observe EOF without growing a full lease.
            if (streamType != typeof(MemoryStream) && capacity < MaxArrayLength)
                capacity++;

            // Other implementations can report a length unrelated to what their ReadAsync supplies.
            if (streamType != typeof(MemoryStream) && streamType != typeof(FileStream))
            {
                capacityHint = capacity;
                capacity = Math.Min(capacity, MaximumInitialCapacityHint);
            }
        }
        byte[] array = ArrayPool<byte>.Shared.Rent((int)Math.Min(Math.Min(capacity, ceiling), MaxArrayLength));
        int length = 0;
        try
        {
            while (true)
            {
                if (length == array.Length)
                {
                    if (length >= MaxArrayLength)
                        global::LuminPack.Security.LuminPackInputPolicy.CheckInput((long)length + 1, MaxArrayLength);
                    if (stream.GetType() == typeof(MemoryStream) && stream.Position >= stream.Length)
                    {
                        // A cancellable read must still observe the token at EOF.
                        if (useSynchronousMemoryRead)
                            break;
                    }
                    else
                    {
                        // Past the first rental, size near a plausible hint to avoid repeated copies of a growing payload.
                        long nextCapacity = Math.Max((long)length * 2, Math.Min(capacityHint, (long)length * 4 + 1));
                        byte[] grown = ArrayPool<byte>.Shared.Rent((int)Math.Min(Math.Min(nextCapacity, ceiling), MaxArrayLength));
                        Buffer.BlockCopy(array, 0, grown, 0, length);
                        ArrayPool<byte>.Shared.Return(array);
                        array = grown;
                    }
                }
                int request = (int)Math.Min(array.Length - length, ceiling - length);
                int read = useSynchronousMemoryRead
                    ? stream.Read(array.AsSpan(length, request))
                    : await stream.ReadAsync(array.AsMemory(length, request), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    break;
                length += read;
                global::LuminPack.Security.LuminPackInputPolicy.CheckInput(length, maximum);
                // A rent callback can change the stream's extent, so check its current position before ending the exact read.
                if (useSynchronousMemoryRead && length < MaxArrayLength && stream.Position >= stream.Length)
                    break;
            }
        }
        catch (global::System.Exception error)
        {
            ArrayPool<byte>.Shared.Return(array);
            LuminPackExceptionHelper.Rethrow(error);
        }
        return new LuminPackStreamInput { _array = array, _length = length };
    }

    /// <summary>Returns the storage to the shared pool.</summary>
    public void Dispose()
    {
        var array = _array;
        _array = null;
        _length = 0;
        if (array is not null)
            ArrayPool<byte>.Shared.Return(array);
    }

    /// <summary>The largest byte array the runtime allocates.</summary>
    private const int MaxArrayLength = 0x7FFFFFC7;
}
