/** A JSON document boundary for a model and its public contract. */
export interface JsonContractAdapter<TModel> {
    stringify(model: TModel): string;
    parse(text: string): TModel;
}

/** Projects a model through an explicit contract using JavaScript's JSON methods. */
export function createJsonContractAdapter<TModel, TContract>(
    toContract: (model: TModel) => TContract,
    fromContract: (value: unknown) => TModel,
): JsonContractAdapter<TModel> {
    return {
        stringify(model) {
            const text = JSON.stringify(toContract(model));
            if (text === undefined) {
                throw new TypeError("The model mapping must produce a JSON value.");
            }
            return text;
        },
        parse(text) {
            return fromContract(JSON.parse(text));
        },
    };
}
