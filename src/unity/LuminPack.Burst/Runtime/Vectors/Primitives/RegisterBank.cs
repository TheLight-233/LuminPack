#if LUMINPACK_BURST
namespace LuminPack.Burst
{
    /// <summary>Inline storage for the two output vectors of an AVX layout plan.</summary>
    /// <typeparam name="T">Stored value.</typeparam>
    internal struct RegisterPair<T> where T : unmanaged
    {
        private T _first, _second;

        internal T this[int index]
        {
            get => index == 0 ? _first : _second;
            set
            {
                if (index == 0)
                    _first = value;
                else
                    _second = value;
            }
        }
    }

    /// <summary>Inline storage for up to four groups.</summary>
    /// <typeparam name="T">Stored value.</typeparam>
    internal struct RegisterBank<T> where T : unmanaged
    {
        private RegisterPair<T> _low, _high;

        internal T this[int index]
        {
            get => index < 2 ? _low[index] : _high[index - 2];
            set
            {
                if (index < 2)
                    _low[index] = value;
                else
                    _high[index - 2] = value;
            }
        }
    }

    /// <summary>Two sets of four quarter-shuffle masks.</summary>
    internal struct ShuffleBanks
    {
        private RegisterBank<Vector256<byte>> _first, _second;

        internal Vector256<byte> this[int output, int bank]
        {
            get => output == 0 ? _first[bank] : _second[bank];
            set
            {
                if (output == 0)
                    _first[bank] = value;
                else
                    _second[bank] = value;
            }
        }
    }
}
#endif
