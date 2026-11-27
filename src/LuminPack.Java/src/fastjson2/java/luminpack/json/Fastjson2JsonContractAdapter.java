package luminpack.json;

import com.alibaba.fastjson2.JSON;
import com.alibaba.fastjson2.JSONException;
import com.alibaba.fastjson2.TypeReference;
import java.lang.reflect.Type;
import java.util.Objects;
import java.util.function.Function;

/** Projects application models through an explicit DTO using fastjson2. */
public final class Fastjson2JsonContractAdapter<TModel, TContract> {
    private final Type contractType;
    private final Function<TModel, TContract> toContract;
    private final Function<TContract, TModel> fromContract;

    /** Creates an adapter for a DTO described by a class. */
    public Fastjson2JsonContractAdapter(Class<TContract> contractType,
            Function<TModel, TContract> toContract, Function<TContract, TModel> fromContract) {
        this((Type) contractType, toContract, fromContract);
    }

    /** Creates an adapter for a DTO described by a generic type. */
    public Fastjson2JsonContractAdapter(TypeReference<TContract> contractType,
            Function<TModel, TContract> toContract, Function<TContract, TModel> fromContract) {
        this(contractType.getType(), toContract, fromContract);
    }

    /** Stores the concrete read type and both DTO mappings. */
    private Fastjson2JsonContractAdapter(Type contractType,
            Function<TModel, TContract> toContract, Function<TContract, TModel> fromContract) {
        this.contractType = Objects.requireNonNull(contractType, "contractType");
        this.toContract = Objects.requireNonNull(toContract, "toContract");
        this.fromContract = Objects.requireNonNull(fromContract, "fromContract");
    }

    /** Serializes the concrete DTO returned by the write mapping. */
    public String serialize(TModel model) {
        return JSON.toJSONString(toContract.apply(model));
    }

    /** Reads one JSON document into the configured DTO type before mapping it. */
    public TModel deserialize(String json) {
        if (Objects.requireNonNull(json, "json").isBlank()) {
            throw new JSONException("Expected a JSON document.");
        }
        return fromContract.apply(JSON.<TContract>parseObject(json, contractType));
    }
}
