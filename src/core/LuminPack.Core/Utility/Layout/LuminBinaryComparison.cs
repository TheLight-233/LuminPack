using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Code;

namespace LuminPack.Utility;

/// <summary>Compares complete binary records using the field descriptions supplied by generated callers.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class LuminBinaryComparison
{
    /// <summary>Compares a scalar or packed representation with no gaps.</summary>
    /// <param name="left">The first record.</param>
    /// <param name="right">The second record.</param>
    /// <param name="width">The packed element width, possibly zero.</param>
    /// <param name="collection">Whether the records start with an element count.</param>
    /// <returns>Whether framing and all field bytes match.</returns>
    public static bool Packed(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right, int width, bool collection)
    {
        int count = collection ? ReadCount(ref left, ref right) : 1;
        return count >= 0 && left.Length == (long)count * width && left.SequenceEqual(right);
    }

    /// <summary>Compares headerless elements using the actual field positions of the local runtime.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <typeparam name="TLayout">The generated field description.</typeparam>
    /// <param name="left">The first record.</param>
    /// <param name="right">The second record.</param>
    /// <param name="collection">Whether the records start with an element count.</param>
    /// <returns>Whether framing and all field bytes match.</returns>
    public static bool Native<T, TLayout>(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right, bool collection)
        where TLayout : struct, ILuminPortableLayout
    {
        int count = collection ? ReadCount(ref left, ref right) : 1;
        return count >= 0 && Local<T, TLayout>.Layout.FieldsEqual(left, right, count);
    }

    /// <summary>Compares modeled blocks under their respective tags, implicit for a single model.</summary>
    /// <typeparam name="TLayout">The generated layout models.</typeparam>
    /// <param name="left">The first collection record.</param>
    /// <param name="right">The second collection record.</param>
    /// <returns>Whether both records have known layouts, equal counts and matching fields.</returns>
    public static bool Tagged<TLayout>(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        where TLayout : struct, ILuminStorageLayout
    {
        int count = ReadCount(ref left, ref right);
        if (count <= 0)
            return count == 0 && left.IsEmpty && right.IsEmpty;
        int models = default(TLayout).ModelCount;
        // A single-model nullable block still uses the canonical model on an unmodeled host.
        if (models == 1)
            return TaggedLayouts<TLayout>.Pairs[0].FieldsEqual(left, right, count);
        if (left.IsEmpty || right.IsEmpty || left[0] == 0 || left[0] > models || right[0] == 0 || right[0] > models)
            return false;
        int a = left[0] - 1, b = right[0] - 1;
        return TaggedLayouts<TLayout>.Pairs[a * models + b].FieldsEqual(left.Slice(1), right.Slice(1), count);
    }

    /// <summary>Checks both collection headers before treating a matching null pair as zero elements.</summary>
    /// <param name="left">The first record, advanced past its header on success.</param>
    /// <param name="right">The second record, advanced past its header on success.</param>
    /// <returns>The common payload count, or a negative value for mismatched or malformed headers.</returns>
    private static int ReadCount(ref ReadOnlySpan<byte> left, ref ReadOnlySpan<byte> right)
    {
        if (left.Length < sizeof(int) || right.Length < sizeof(int))
            return -1;
        int count = BinaryPrimitives.ReadInt32LittleEndian(left);
        if (count < LuminPackCode.NullCollection || count != BinaryPrimitives.ReadInt32LittleEndian(right))
            return -1;
        left = left.Slice(sizeof(int));
        right = right.Slice(sizeof(int));
        return count == LuminPackCode.NullCollection ? 0 : count;
    }

    /// <summary>Caches field runs for one verified local stride.</summary>
    private static class Local<T, TLayout> where TLayout : struct, ILuminPortableLayout
    {
        internal static readonly LuminLayout Layout;

        /// <summary>Measures the generated storage view once without touching user data.</summary>
        static Local()
        {
            var layout = default(TLayout);
            int width = Unsafe.SizeOf<T>();
            var offsets = new int[layout.WireSize];
            layout.Describe(offsets);
            CheckOffsets(offsets, width);
            Layout = new LuminLayout(offsets, width, offsets, width, allowVectors: false);
        }
    }

    /// <summary>Caches ordered pairs of generated models independently of the machine doing the comparison.</summary>
    private static class TaggedLayouts<TLayout> where TLayout : struct, ILuminStorageLayout
    {
        internal static readonly LuminLayout[] Pairs;

        /// <summary>Groups adjacent field bytes that are contiguous on both sides of a comparison.</summary>
        static TaggedLayouts()
        {
            var layout = default(TLayout);
            int models = layout.ModelCount;
            if (models < 1 || models > 250)
                LuminPackExceptionHelper.ThrowInvalidDataException("Invalid storage model count.");
            var offsets = new int[models][];
            var widths = new int[models];
            for (int i = 0; i < models; i++)
            {
                widths[i] = layout.ModelSize(i + 1);
                offsets[i] = new int[layout.WireSize];
                layout.DescribeModel(i + 1, offsets[i]);
                CheckOffsets(offsets[i], widths[i]);
            }
            Pairs = new LuminLayout[models * models];
            for (int i = 0; i < models; i++)
                for (int j = 0; j < models; j++)
                    Pairs[i * models + j] = new LuminLayout(offsets[i], widths[i], offsets[j], widths[j], allowVectors: false);
        }
    }

    /// <summary>Rejects a generated description that reaches outside an element.</summary>
    /// <param name="offsets">The field bytes in declaration order.</param>
    /// <param name="width">The complete storage stride.</param>
    private static void CheckOffsets(int[] offsets, int width)
    {
        foreach (int offset in offsets)
            if (offset < 0 || offset >= width)
                LuminPackExceptionHelper.ThrowInvalidDataException("Invalid storage field offset.");
    }
}
