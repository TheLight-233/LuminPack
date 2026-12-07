package luminpack.json;

import java.util.Objects;
import java.util.function.Function;
import tools.jackson.core.type.TypeReference;
import tools.jackson.databind.DeserializationFeature;
import tools.jackson.databind.JavaType;
import tools.jackson.databind.ObjectMapper;
import tools.jackson.databind.ObjectReader;
import tools.jackson.databind.ObjectWriter;

/** Projects application models through an explicit DTO using Jackson 3. */
public final class Jackson3JsonContractAdapter<TModel, TContract> {
    private final ObjectReader reader;
    private final ObjectWriter writer;
    private final Function<TModel, TContract> toContract;
    private final Function<TContract, TModel> fromContract;

    /** Creates an adapter for a DTO described by a class. */
    public Jackson3JsonContractAdapter(ObjectMapper mapper, Class<TContract> contractType,
            Function<TModel, TContract> toContract, Function<TContract, TModel> fromContract) {
        this(mapper, mapper.constructType(contractType), toContract, fromContract);
    }

    /** Creates an adapter for a DTO described by a generic type. */
    public Jackson3JsonContractAdapter(ObjectMapper mapper, TypeReference<TContract> contractType,
            Function<TModel, TContract> toContract, Function<TContract, TModel> fromContract) {
        this(mapper, mapper.constructType(contractType), toContract, fromContract);
    }

    /** Captures the configured Jackson reader and writer for the DTO. */
    private Jackson3JsonContractAdapter(ObjectMapper mapper, JavaType contractType,
            Function<TModel, TContract> toContract, Function<TContract, TModel> fromContract) {
        this.reader = mapper.readerFor(contractType).with(DeserializationFeature.FAIL_ON_TRAILING_TOKENS);
        this.writer = mapper.writerFor(contractType);
        this.toContract = Objects.requireNonNull(toContract, "toContract");
        this.fromContract = Objects.requireNonNull(fromContract, "fromContract");
    }

    /** Serializes the DTO returned by the write mapping. */
    public String serialize(TModel model) {
        return writer.writeValueAsString(toContract.apply(model));
    }

    /** Reads one JSON document and passes the DTO to the read mapping. */
    public TModel deserialize(String json) {
        return fromContract.apply(reader.<TContract>readValue(json));
    }
}
