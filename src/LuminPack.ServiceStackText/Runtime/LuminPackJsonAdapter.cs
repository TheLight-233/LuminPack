using LuminPack.JsonAdapters;
using ServiceStack.Text;

namespace LuminPack.ServiceStackText;

/// <summary>Uses ServiceStack.Text and a typed DTO at a public JSON document boundary.</summary>
/// <typeparam name="TModel">The application model.</typeparam>
/// <typeparam name="TContract">The public JSON contract.</typeparam>
public sealed class LuminPackJsonAdapter<TModel, TContract>
    where TModel : notnull
    where TContract : notnull
{
    private readonly JsonContractProjection<TModel, TContract> _projection;

    /// <summary>Creates a document adapter with mappings for one public contract.</summary>
    /// <param name="toContract">Maps a nonnull model to a nonnull contract.</param>
    /// <param name="fromContract">Maps a nonnull contract to a nonnull model.</param>
    public LuminPackJsonAdapter(Func<TModel, TContract> toContract, Func<TContract, TModel> fromContract)
    {
        _projection = new(toContract, fromContract);
    }

    /// <summary>Serializes a model using the current ServiceStack.Text JSON settings.</summary>
    /// <param name="model">The model to write.</param>
    /// <returns>The public JSON document.</returns>
    public string Serialize(TModel? model) => _projection.Serialize(model, JsonSerializer.SerializeToString<TContract>);

    /// <summary>Reads a model using the current ServiceStack.Text JSON settings.</summary>
    /// <param name="json">The public JSON document.</param>
    /// <returns>The mapped model or null for a nullable reference model.</returns>
    public TModel? Deserialize(string json) => _projection.Deserialize(json, JsonSerializer.DeserializeFromString<TContract>);
}
