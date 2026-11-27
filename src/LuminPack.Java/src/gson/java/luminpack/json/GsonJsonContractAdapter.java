package luminpack.json;

import com.google.gson.Gson;
import com.google.gson.JsonSyntaxException;
import com.google.gson.reflect.TypeToken;
import com.google.gson.stream.JsonReader;
import com.google.gson.stream.JsonToken;
import java.io.IOException;
import java.io.StringReader;
import java.util.Objects;
import java.util.function.Function;

/** Projects application models through an explicit DTO using Gson. */
public final class GsonJsonContractAdapter<TModel, TContract> {
    private final Gson gson;
    private final TypeToken<TContract> contractType;
    private final Function<TModel, TContract> toContract;
    private final Function<TContract, TModel> fromContract;

    /** Creates an adapter for a DTO described by a class. */
    public GsonJsonContractAdapter(Gson gson, Class<TContract> contractType,
            Function<TModel, TContract> toContract, Function<TContract, TModel> fromContract) {
        this(gson, TypeToken.get(contractType), toContract, fromContract);
    }

    /** Creates an adapter for a DTO described by a generic type. */
    public GsonJsonContractAdapter(Gson gson, TypeToken<TContract> contractType,
            Function<TModel, TContract> toContract, Function<TContract, TModel> fromContract) {
        this.gson = Objects.requireNonNull(gson, "gson");
        this.contractType = Objects.requireNonNull(contractType, "contractType");
        this.toContract = Objects.requireNonNull(toContract, "toContract");
        this.fromContract = Objects.requireNonNull(fromContract, "fromContract");
    }

    /** Serializes the DTO returned by the write mapping. */
    public String serialize(TModel model) {
        return gson.toJson(toContract.apply(model), contractType.getType());
    }

    /** Reads one JSON document and passes the DTO to the read mapping. */
    public TModel deserialize(String json) {
        TContract contract;
        try (JsonReader reader = gson.newJsonReader(new StringReader(json))) {
            if (reader.peek() == JsonToken.END_DOCUMENT) {
                throw new JsonSyntaxException("Expected a JSON document.");
            }
            contract = gson.fromJson(reader, contractType);
            if (reader.peek() != JsonToken.END_DOCUMENT) {
                throw new JsonSyntaxException("Expected one JSON document.");
            }
        } catch (IOException exception) {
            throw new JsonSyntaxException(exception);
        }
        return fromContract.apply(contract);
    }
}
