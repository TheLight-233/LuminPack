using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Code;
using LuminPack.Utility;

namespace LuminPack.Option
{
    /// <summary>Provides lumin pack reader optional state functionality.</summary>
    public sealed class LuminPackReaderOptionalState : IDisposable
    {
        internal static readonly LuminPackReaderOptionalState NullOption = new LuminPackReaderOptionalState(true);

        private LuminCircleReferenceMap<uint, object>? refToObject;
        [Flags]
        private enum PopulatedTable : byte
        {
            Overflow = 1,
        }

        private PopulatedTable _populatedTables;

        /// <summary>Gets whether the current operation holds out-of-sequence identifiers.</summary>
        private bool HasOverflow
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (_populatedTables & PopulatedTable.Overflow) != 0;
        }
        private LuminIdentityMap? reusedObjectToRef;
        private bool reuseIndexInitialized;
        // Writers assign identifiers 0, 1, 2, ... in record order, so a read stores them in an array. The map holds only
        // identifiers that arrive out of that order.
        private ReferenceSlot[] _sequential = Array.Empty<ReferenceSlot>();
        private int _sequentialCount;
        internal LuminPackVersionRegistry VersionRegistry;

        /// <summary>Gets whether this operation holds tracked objects or version tables.</summary>
        internal bool HasOperationState
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (_sequentialCount | (int)_populatedTables | VersionRegistry.Count) != 0;
        }

        /// <summary>Retains UTF-8 JSON escape decoding storage in the exclusively owned reader context.</summary>
        internal byte[]? JsonUtf8StringScratch;
        /// <summary>Retains UTF-16 JSON escape decoding storage in the exclusively owned reader context.</summary>
        internal char[]? JsonUtf16StringScratch;

        /// <summary>Initializes a new instance of <c>LuminPackReaderOptionalState</c>.</summary>
        public LuminPackReaderOptionalState()
        {
        }

        /// <summary>Initializes a new instance of <c>LuminPackReaderOptionalState</c>.</summary>
        /// <param name="_">The  used by this operation.</param>
        private LuminPackReaderOptionalState(bool _)
        {
        }

        /// <summary>Whether a generated convenience operation currently leases this state from its thread's cache.</summary>
        private bool _leased;

        /// <summary>Leases the calling thread's cached state, or installs a new cached state when it is absent or active.</summary>
        /// <param name="cache">The calling thread's idle-state slot owned by the generated serializer.</param>
        /// <returns>A reset state owned by the caller until <see cref="Release"/>.</returns>
        /// <remarks>The cached instance stays in its slot while leased, so leasing and releasing store no reference. A nested
        /// or concurrent operation that finds the lease receives an independent state, which then becomes the cached one.</remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static LuminPackReaderOptionalState Lease(ref LuminPackReaderOptionalState? cache)
        {
            var state = cache;
            // Acquire: a release on another thread published its reset before clearing the flag.
            if (state is not null && !Volatile.Read(ref state._leased))
            {
                state._leased = true;
                return state;
            }

            return LeaseSlow(ref cache);
        }

        /// <summary>Creates a leased state and makes it the calling thread's cached state.</summary>
        /// <param name="cache">The calling thread's idle-state slot.</param>
        /// <returns>The new leased state.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static LuminPackReaderOptionalState LeaseSlow(ref LuminPackReaderOptionalState? cache)
        {
            var state = new LuminPackReaderOptionalState();
            state._leased = true;
            cache = state;
            return state;
        }

        /// <summary>Clears the operation's references and ends the lease obtained from <see cref="Lease"/>.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Release()
        {
            ResetOperationState();
            Volatile.Write(ref _leased, false);
        }

        /// <summary>Clears state retained by the previous operation so it can be reused.</summary>
        public void Reset()
        {
            ResetOperationState();

        }

        /// <summary>Clears transient reader reference tracking for reuse by the next operation.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ResetOperationState()
        {
            if (VersionRegistry.Count != 0)
                VersionRegistry.Truncate(0);
            if (_sequentialCount == 0 && !HasOverflow)
                return;
            ResetReferences();
        }

        /// <summary>Clears a nonempty reference table without expanding its cleanup into each entry point.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ResetReferences()
        {
            // Small graphs clear their few slots without a bulk-clear call.
            var sequential = _sequential;
            int count = _sequentialCount;
            if (count <= 16)
                for (int i = 0; i < sequential.Length && i < count; i++)
                    sequential[i].Value = null;
            else
                Array.Clear(sequential, 0, count);
            _sequentialCount = 0;
            if (HasOverflow)
            {
                refToObject!.Clear();
                _populatedTables &= ~PopulatedTable.Overflow;
            }
            reusedObjectToRef?.Clear();
            reuseIndexInitialized = false;
        }

        /// <summary>Obtains the object reference for the supplied input.</summary>
        /// <param name="id">The id used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public object GetObjectReference(uint id)
        {
            if (id < (uint)_sequentialCount)
                return _sequential[id].Value!;
            return GetMappedReference(id);
        }

        /// <summary>Finds an identifier registered out of sequence.</summary>
        /// <param name="id">The id used by this operation.</param>
        /// <returns>The registered object.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private object GetMappedReference(uint id)
        {
            if (HasOverflow && refToObject!.TryGetValue(id, out var value))
            {
                return value;
            }
            LuminPackExceptionHelper.ThrowMessage("Object is not found in this reference id:" + id);
            return null!;
        }

        /// <summary>Performs the add object reference step for the current operation.</summary>
        /// <param name="id">The id used by this operation.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void AddObjectReference(uint id, object value)
        {
            if (!reuseIndexInitialized)
            {
                Store(id, value);
                return;
            }
            var reused = reusedObjectToRef!;
            int index = reused.PrepareSlot(value, out bool exists);
            Store(id, value);
            if (!exists)
                reused.AddKey(index, value);
        }

        /// <summary>Registers an existing instance as the object of a new record unless another record of this read holds it.</summary>
        /// <param name="id">The new record's identifier.</param>
        /// <param name="candidate">The instance the receiving storage already holds.</param>
        /// <returns>Whether the candidate was registered and may be reused; otherwise nothing was registered.</returns>
        /// <remarks>One identity probe both tests and registers the candidate. A few sequential references are scanned
        /// without building the identity index.</remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public bool ClaimReference(uint id, object candidate)
        {
            if (!reuseIndexInitialized)
            {
                if (_sequentialCount <= 8 && !HasOverflow)
                {
                    var sequential = _sequential;
                    foreach (ref readonly var entry in sequential.AsSpan(0, Math.Min(sequential.Length, _sequentialCount)))
                        if (ReferenceEquals(entry.Value, candidate))
                            return false;
                    Store(id, candidate);
                    return true;
                }
                InitializeReuseIndex();
            }
            var reused = reusedObjectToRef!;
            int index = reused.PrepareSlot(candidate, out bool exists);
            if (exists)
                return false;
            Store(id, candidate);
            reused.AddKey(index, candidate);
            return true;
        }

        /// <summary>Stores a registered object under its identifier.</summary>
        /// <param name="id">The id used by this operation.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Store(uint id, object value)
        {
            if (id == (uint)_sequentialCount && id < (uint)_sequential.Length && !HasOverflow)
            {
                _sequential[id].Value = value;
                _sequentialCount++;
                return;
            }
            StoreSlow(id, value);
        }

        /// <summary>Grows the sequential table or registers an identifier that arrives out of order.</summary>
        /// <param name="id">The id used by this operation.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void StoreSlow(uint id, object value)
        {
            if (id == (uint)_sequentialCount && !HasOverflow && id < int.MaxValue / 2)
            {
                Array.Resize(ref _sequential, Math.Max(16, _sequential.Length * 2));
                _sequential[id].Value = value;
                _sequentialCount++;
            }
            else
            {
                if (id < (uint)_sequentialCount || !(refToObject ??= new LuminCircleReferenceMap<uint, object>()).TryAdd(id, value))
                    LuminPackExceptionHelper.ThrowMessage("Object is already added, id:" + id);
                _populatedTables |= PopulatedTable.Overflow;
            }
        }

        /// <summary>Indexes every registered object by identity once reuse checks outgrow the sequential scan.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void InitializeReuseIndex()
        {
            reusedObjectToRef ??= new LuminIdentityMap(storeIds: false);
            for (int i = 0; i < _sequentialCount; i++)
                reusedObjectToRef.TryAddKey(_sequential[i].Value!);
            if (HasOverflow)
                foreach (var entry in refToObject!)
                    reusedObjectToRef.TryAddKey(entry.Value);
            reuseIndexInitialized = true;
        }

        /// <summary>Checks whether an existing instance already represents another record in this read scope.</summary>
        /// <param name="value">The candidate instance for a new reference identifier.</param>
        /// <returns>Whether the instance has already been registered by identity.</returns>
        public bool IsObjectReferenceRegistered(object value)
        {
            if (_sequentialCount == 0 && !HasOverflow)
                return false;
            // A few sequential references are scanned without building the identity index.
            if (!reuseIndexInitialized && _sequentialCount <= 8 && !HasOverflow)
            {
                var sequential = _sequential;
                for (int i = 0; i < sequential.Length && i < _sequentialCount; i++)
                    if (ReferenceEquals(sequential[i].Value, value))
                        return true;
                return false;
            }
            if (!reuseIndexInitialized)
                InitializeReuseIndex();
            return reusedObjectToRef!.Contains(value);
        }

        /// <summary>Releases the resources or pooled state owned by this instance.</summary>
        void IDisposable.Dispose()
        {

        }
    }


}
