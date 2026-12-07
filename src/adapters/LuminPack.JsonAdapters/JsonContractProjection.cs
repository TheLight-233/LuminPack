namespace LuminPack.JsonAdapters;

/// <summary>Applies the typed mappings around a standalone JSON serializer.</summary>
internal sealed class JsonContractProjection<TModel, TContract>
    where TModel : notnull
    where TContract : notnull
{
    private readonly Func<TModel, TContract> _toContract;
    private readonly Func<TContract, TModel> _fromContract;

    /// <summary>Stores the mappings for one public contract.</summary>
    /// <param name="toContract">Maps a nonnull model to a nonnull contract.</param>
    /// <param name="fromContract">Maps a nonnull contract to a nonnull model.</param>
    internal JsonContractProjection(Func<TModel, TContract> toContract, Func<TContract, TModel> fromContract)
    {
        _toContract = LuminPackExceptionHelper.RequireArgument(toContract, nameof(toContract));
        _fromContract = LuminPackExceptionHelper.RequireArgument(fromContract, nameof(fromContract));
    }

    /// <summary>Serializes a model through the declared public contract.</summary>
    /// <param name="model">The model to write.</param>
    /// <param name="serialize">The library's contract writer.</param>
    /// <returns>The serialized JSON document.</returns>
    internal string Serialize(TModel? model, Func<TContract, string> serialize)
    {
        if (model is null)
            return "null";

        TContract contract = LuminPackExceptionHelper.RequireJsonValue(_toContract(model),
            "The model mapping returned a null JSON contract.");
        return serialize(contract);
    }

    /// <summary>Deserializes a public contract and maps it to the application model.</summary>
    /// <param name="json">The JSON document to read.</param>
    /// <param name="deserialize">The library's contract reader.</param>
    /// <returns>The mapped model or null for a nullable reference model.</returns>
    internal TModel? Deserialize(string json, Func<string, TContract?> deserialize)
    {
        LuminPackExceptionHelper.RequireArgument(json, nameof(json));
        ReadOnlySpan<char> document = json.AsSpan().Trim(" \t\r\n".AsSpan());
        if (document.IsEmpty)
            LuminPackExceptionHelper.ThrowInvalidJson("Expected a JSON document.");
        if (document.SequenceEqual("null".AsSpan()))
        {
            if (default(TModel) is null)
                return default;

            LuminPackExceptionHelper.ThrowInvalidJson("Expected a nonnull JSON contract value.");
        }

        TContract contract = LuminPackExceptionHelper.RequireJsonValue(deserialize(json),
            "Expected a nonnull JSON contract value.");
        return LuminPackExceptionHelper.RequireJsonValue(_fromContract(contract), "The contract mapping returned a null model.");
    }
}
