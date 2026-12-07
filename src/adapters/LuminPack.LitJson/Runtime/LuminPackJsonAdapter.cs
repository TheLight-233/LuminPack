using LitJson;
using LuminPack.JsonAdapters;

namespace LuminPack.LitJson;

/// <summary>Uses LitJSON and a typed DTO at a public JSON document boundary.</summary>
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

    /// <summary>Serializes a model through LitJSON's contract writer.</summary>
    /// <param name="model">The model to write.</param>
    /// <returns>The public JSON document.</returns>
    public string Serialize(TModel? model) => _projection.Serialize(model, static contract => JsonMapper.ToJson(contract));

    /// <summary>Reads a model from one complete LitJSON document.</summary>
    /// <param name="json">The public JSON document.</param>
    /// <returns>The mapped model or null for a nullable reference model.</returns>
    public TModel? Deserialize(string json) => _projection.Deserialize(json, ReadContract);

    /// <summary>Reads the public DTO with comments and single-quoted strings disabled.</summary>
    /// <param name="json">The public JSON document.</param>
    /// <returns>The decoded contract.</returns>
    private static TContract ReadContract(string json)
    {
        var reader = new JsonReader(json) { AllowComments = false, AllowSingleQuotedStrings = false };
        TContract contract = JsonMapper.ToObject<TContract>(reader);
        if (reader.Read())
            LuminPackExceptionHelper.ThrowInvalidJson("Expected one JSON document.");

        return contract;
    }
}
