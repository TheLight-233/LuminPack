using System.Buffers;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack.Code;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Core;

/// <summary>Provides allocation-free assembly-qualified name writing through the existing text kernels.</summary>
public ref partial struct LuminPackJsonWriter
{
    /// <summary>Writes a non-null type name after removing its established assembly qualifiers.</summary>
    /// <param name="fullName">The validated assembly-qualified name.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void WriteTypeName(string fullName) => WriteTypeName<LuminPackDefaultOptions>(fullName);

    /// <summary>Writes a compact type name without constructing a replacement string.</summary>
    /// <typeparam name="TOptions">The compiled encoding and recording profile.</typeparam>
    /// <param name="fullName">The validated assembly-qualified name.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void WriteTypeName<TOptions>(string fullName) where TOptions : struct, ILuminPackOptions
    {
        if (!LuminPackTypeNameText.FindRemoval(fullName.AsSpan(), out int start, out int end))
        {
            Write<TOptions>(fullName);
            return; }
        char[]? rented = null;
        scoped Span<char> scratch;
        if (fullName.Length <= 512)
            scratch = stackalloc char[fullName.Length];
        else if (end == fullName.Length)
        {
            WriteStringSnapshot<TOptions>(fullName.AsSpan(0, start));
            return;
        }
        else
            scratch = rented = ArrayPool<char>.Shared.Rent(fullName.Length);
        try
        {
            int length = LuminPackTypeNameText.Compact(fullName.AsSpan(), scratch, start, end);
            WriteStringSnapshot<TOptions>(scratch.Slice(0, length));
        }
        finally
        {
            if (rented is not null)
                ArrayPool<char>.Shared.Return(rented); }
    }
}
