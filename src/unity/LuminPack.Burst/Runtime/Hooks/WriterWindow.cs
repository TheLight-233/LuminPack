#if LUMINPACK_BURST
using System;

namespace LuminPack.Burst
{
    /// <summary>Bounded view of the pinned, disjoint output. Only the host publishes the final position.</summary>
    internal unsafe struct WriterWindow
    {
        internal byte* Start;
        internal int Capacity;
        internal int Written;
        internal bool Owned;

        /// <summary>Checks remaining space after the host proved that the two owners are disjoint.</summary>
        /// <param name="value">Complete input or suffix.</param><param name="count">Required bytes.</param>
        /// <returns>Whether this window has the required capacity.</returns>
        internal bool Fits(ReadOnlySpan<char> value, int count) => (uint)count <= (uint)Capacity && value.Length <= int.MaxValue / 2;

        /// <summary>Records the completed prefix locally.</summary>
        /// <param name="written">Bytes produced.</param>
        internal void Advance(int written) => Written = written;
    }
}
#endif
