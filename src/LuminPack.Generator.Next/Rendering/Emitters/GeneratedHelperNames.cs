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
    /// <returns>The replacement names, or null when all helpers can keep their original names.</returns>
    internal static GeneratedHelperNames? Create(IEnumerable<(TypeModel Model, GeneratedOperations Operations)> payloads, GeneratorOptions options)
    {
        var claimed = new Dictionary<(string Name, int Arity), ((string Payload, string Original) Identity, TypeModel Model)>();
        Dictionary<(string Payload, string Original), (string Name, int Arity)>? conflicts = null;
        foreach (var (model, operations) in payloads)
        {
            if (operations == GeneratedOperations.None || model is not (RecordModel or StructModel))
                continue;
            string payload = model.Identity.GlobalName;
            int arity = model.Identity.TypeParameters.Length;
            if ((operations & (GeneratedOperations.JsonRead | GeneratedOperations.JsonWrite)) != 0)
            {
                string name = GeneratedNames.JsonHelperName(payload);
                Claim(model, payload, name, name, model.Policy.TrackReferences ? 0 : arity, json: true);
            }
            VersionSchemaModel? schema = (model as RecordModel)?.Version ?? (model as StructModel)?.Version;
            // A version schema remains in the binary contribution even when only JSON methods are selected.
            if (schema != null && model is not StructModel { StoragePlan: not null })
            {
                string name = VersionSchemaModel.UnqualifiedName(schema.Schema);
                int parameters = name.IndexOf('<');
                Claim(model, payload, schema.Schema, parameters < 0 ? name : name.Substring(0, parameters), arity, json: false);
            }
        }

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
            if (prior.Identity == identity || RenderModelFactory.Create(model, options, json: json) == null)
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
