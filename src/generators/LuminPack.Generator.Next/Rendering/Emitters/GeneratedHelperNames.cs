using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using LuminPack.SourceGenerator.Next.Model;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

/// <summary>Disambiguates helper declarations which share one legacy identifier and CLR arity.</summary>
internal sealed class GeneratedHelperNames
{
    [ThreadStatic] private static GeneratedHelperNames? _current;

    private readonly Dictionary<(string Payload, string Original), string> _names = new();

    /// <summary>Builds a map for the payload helper declarations retained by this publication.</summary>
    /// <param name="payloads">The payloads and their retained operations.</param>
    /// <param name="options">The consuming project's rendering capabilities.</param>
    /// <param name="distinctClaims">The preceding set of claims whose legacy names were all distinct.</param>
    /// <param name="writerSlot">Whether a retained writer has no binary read operation.</param>
    /// <returns>The replacement names, or null when all helpers can keep their original names.</returns>
    internal static GeneratedHelperNames? Create(IEnumerable<(TypeModel Model, GeneratedOperations Operations)> payloads,
        GeneratorOptions options, ref IReadOnlyList<ClaimSignature>? distinctClaims, out bool writerSlot)
    {
        if (distinctClaims != null && SameClaims(payloads, distinctClaims, out writerSlot))
            return null;
        writerSlot = false;
        List<ClaimSignature>? checkedClaims = new();
        var claimed = new Dictionary<(string Name, int Arity), ((string Payload, string Original) Identity, TypeModel Model)>();
        Dictionary<(string Payload, string Original), (string Name, int Arity)>? conflicts = null;
        foreach (var (model, operations) in payloads)
        {
            if (!ClaimSignature.TryCreate(model, operations, out var signature))
                continue;
            writerSlot |= signature.NeedsWriterSlot(operations);
            checkedClaims?.Add(signature);
            string payload = signature.Identity.GlobalName;
            if (signature.JsonArity >= 0)
            {
                string name = GeneratedNames.JsonHelperName(payload);
                Claim(model, payload, name, name, signature.JsonArity, json: true);
            }
            if (signature.Schema is { } schema)
            {
                string name = VersionSchemaModel.UnqualifiedName(schema);
                int parameters = name.IndexOf('<');
                Claim(model, payload, schema, parameters < 0 ? name : name.Substring(0, parameters),
                    signature.Identity.TypeParameters.Length, json: false);
            }
        }

        distinctClaims = checkedClaims;
        if (conflicts == null)
            return null;
        var result = new GeneratedHelperNames();
        var used = new HashSet<(string Name, int Arity)>(claimed.Keys);
        foreach (var item in conflicts.OrderBy(pair => pair.Key.Payload, StringComparer.Ordinal)
                     .ThenBy(pair => pair.Key.Original, StringComparer.Ordinal))
        {
            var (name, arity) = item.Value;
            string stem = name + "_" + JsonNames.ComputeUtf8BytesHash(Encoding.UTF8.GetBytes(item.Key.Payload))
                .ToString("X16", CultureInfo.InvariantCulture);
            string candidate = stem;
            for (int suffix = 2; !used.Add((candidate, arity)); suffix++)
                candidate = stem + "_" + suffix.ToString(CultureInfo.InvariantCulture);

            // A qualified schema may also carry the original open type parameter list.
            string original = item.Key.Original;
            int nameStart = original.LastIndexOf('.') + 1;
            result._names.Add(item.Key, original.Substring(0, nameStart) + candidate + original.Substring(nameStart + name.Length));
        }
        return result;

        void Claim(TypeModel model, string payload, string original, string name, int arity, bool json)
        {
            var key = (name, arity);
            var identity = (payload, original);
            if (!claimed.TryGetValue(key, out var prior))
            {
                claimed.Add(key, (identity, model));
                return;
            }
            if (prior.Identity == identity)
                return;
            // A name alone cannot prove that an unrenderable contribution still emits nothing after a model edit.
            checkedClaims = null;
            if (RenderModelFactory.Create(model, options, json: json) == null)
                return;
            if (RenderModelFactory.Create(prior.Model, options, json: json) == null)
            {
                claimed[key] = (identity, model);
                return;
            }
            conflicts ??= new();
            conflicts[prior.Identity] = key;
            conflicts[identity] = key;
        }
    }

    /// <summary>Checks whether the declarations would claim the same names as in the preceding publication.</summary>
    /// <param name="payloads">The compiler-independent models and retained operations.</param>
    /// <param name="prior">The preceding ordered claims with distinct names.</param>
    /// <param name="writerSlot">Whether a current writer has no binary read operation.</param>
    /// <returns>Whether the previous check for distinct names still applies.</returns>
    private static bool SameClaims(IEnumerable<(TypeModel Model, GeneratedOperations Operations)> payloads,
        IReadOnlyList<ClaimSignature> prior, out bool writerSlot)
    {
        writerSlot = false;
        int index = 0;
        foreach (var (model, operations) in payloads)
        {
            if (!ClaimSignature.TryCreate(model, operations, out var current))
                continue;
            writerSlot |= current.NeedsWriterSlot(operations);
            if (index >= prior.Count || !prior[index++].Equals(current))
                return false;
        }
        return index == prior.Count;
    }

    /// <summary>The model facts that identify a payload's possible helper declarations.</summary>
    internal readonly struct ClaimSignature
    {
        internal readonly TypeIdentity Identity;
        internal readonly string? Schema;
        internal readonly int JsonArity;

        /// <summary>Captures one potential helper claimant.</summary>
        /// <param name="identity">The declared or closed type identity.</param>
        /// <param name="schema">The qualified version schema, if emitted.</param>
        /// <param name="jsonArity">The name table arity, or minus one if omitted.</param>
        private ClaimSignature(TypeIdentity identity, string? schema, int jsonArity)
        {
            Identity = identity;
            Schema = schema;
            JsonArity = jsonArity;
        }

        /// <summary>Captures the possible claims without formatting an identifier.</summary>
        /// <param name="model">The normalized payload model.</param>
        /// <param name="operations">The operation selection for this publication.</param>
        /// <param name="signature">Receives the compact claim.</param>
        /// <returns>Whether this model could publish a helper.</returns>
        internal static bool TryCreate(TypeModel model, GeneratedOperations operations, out ClaimSignature signature)
        {
            signature = default;
            if (operations == GeneratedOperations.None || model is not (RecordModel or StructModel))
                return false;
            // A version schema remains in the binary contribution even when only JSON methods are selected.
            string? schema = (model as RecordModel)?.Version?.Schema ??
                (model is StructModel { StoragePlan: null } value ? value.Version?.Schema : null);
            int jsonArity = (operations & (GeneratedOperations.JsonRead | GeneratedOperations.JsonWrite)) == 0 ? -1 :
                model.Policy.TrackReferences ? 0 : model.Identity.TypeParameters.Length;
            if (schema == null && jsonArity < 0)
                return false;
            signature = new(model.Identity, schema, jsonArity);
            return true;
        }

        /// <summary>Checks the facts that determine which names are claimed.</summary>
        /// <param name="other">The corresponding claim from the preceding publication.</param>
        /// <returns>Whether the name and arity of each helper are unchanged.</returns>
        internal bool Equals(ClaimSignature other) => JsonArity == other.JsonArity && Schema == other.Schema && Identity.Equals(other.Identity);

        /// <summary>Checks whether the version schema only needs the binary writer's registration owner.</summary>
        /// <param name="operations">The current operations retained by the payload.</param>
        /// <returns>True when the slot mapping is unreachable and the existing writer still needs a cache.</returns>
        internal bool NeedsWriterSlot(GeneratedOperations operations) => Schema != null &&
            (operations & (GeneratedOperations.BinaryWrite | GeneratedOperations.BinaryRead)) == GeneratedOperations.BinaryWrite;
    }

    /// <summary>Checks whether both publications use the same replacement names.</summary>
    /// <param name="left">The first publication's name map.</param>
    /// <param name="right">The second publication's name map.</param>
    /// <returns>Whether cached sources can use the same helper references.</returns>
    internal static bool Same(GeneratedHelperNames? left, GeneratedHelperNames? right) => ReferenceEquals(left, right) ||
        left != null && right != null && left._names.Count == right._names.Count &&
        left._names.All(pair => right._names.TryGetValue(pair.Key, out string? name) && name == pair.Value);

    /// <summary>Looks up a helper name within the active publication.</summary>
    /// <param name="payload">The fully qualified payload type.</param>
    /// <param name="original">The original bare JSON table or qualified binary schema name.</param>
    /// <returns>The helper declaration and reference name.</returns>
    internal static string Resolve(string payload, string original) =>
        _current != null && _current._names.TryGetValue((payload, original), out string? name) ? name : original;

    /// <summary>Installs the publication's helper names for its synchronous render.</summary>
    /// <param name="names">The selected names.</param>
    /// <returns>The scope which restores the preceding publication's names.</returns>
    internal static Scope Use(GeneratedHelperNames? names)
    {
        var previous = _current;
        _current = names;
        return new Scope(previous);
    }

    /// <summary>Restores the helper name scope after rendering.</summary>
    internal readonly struct Scope : IDisposable
    {
        private readonly GeneratedHelperNames? _previous;

        /// <summary>Captures the previous name scope.</summary>
        /// <param name="previous">The preceding publication's names.</param>
        internal Scope(GeneratedHelperNames? previous) => _previous = previous;

        /// <inheritdoc/>
        public void Dispose() => _current = _previous;
    }
}
