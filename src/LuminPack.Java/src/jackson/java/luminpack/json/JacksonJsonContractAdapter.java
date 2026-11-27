package luminpack.json;

import com.fasterxml.jackson.core.JsonProcessingException;
import com.fasterxml.jackson.core.type.TypeReference;
import com.fasterxml.jackson.databind.DeserializationFeature;
import com.fasterxml.jackson.databind.JavaType;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.databind.ObjectReader;
import com.fasterxml.jackson.databind.ObjectWriter;
import java.util.Objects;
import java.util.function.Function;

/** Projects application models through an explicit DTO using Jackson 2. */
public final class JacksonJsonContractAdapter<TModel, TContract> {
    private final ObjectReader reader;
    private final ObjectWriter writer;
    private final Function<TModel, TContract> toContract;
    private final Function<TContract, TModel> fromContract;

    /** Creates an adapter for a DTO described by a class. */
    public JacksonJsonContractAdapter(ObjectMapper mapper, Class<TContract> contractType,
            Function<TModel, TContract> toContract, Function<TContract, TModel> fromContract) {
        this(mapper, mapper.constructType(contractType), toContract, fromContract);
    }

    /** Creates an adapter for a DTO described by a generic type. */
    public JacksonJsonContractAdapter(ObjectMapper mapper, TypeReference<TContract> contractType,
            Function<TModel, TContract> toContract, Function<TContract, TModel> fromContract) {
        this(mapper, mapper.constructType(contractType), toContract, fromContract);
    }

    /** Captures the configured Jackson reader and writer for the DTO. */
    private JacksonJsonContractAdapter(ObjectMapper mapper, JavaType contractType,
            Function<TModel, TContract> toContract, Function<TContract, TModel> fromContract) {
        this.reader = mapper.readerFor(contractType).with(DeserializationFeature.FAIL_ON_TRAILING_TOKENS);
        this.writer = mapper.writerFor(contractType);
        this.toContract = Objects.requireNonNull(toContract, "toContract");
        this.fromContract = Objects.requireNonNull(fromContract, "fromContract");
    }

    /** Serializes the DTO returned by the write mapping. */
    public String serialize(TModel model) throws JsonProcessingException {
        return writer.writeValueAsString(toContract.apply(model));
    }

    /** Reads one JSON document and passes the DTO to the read mapping. */
    public TModel deserialize(String json) throws JsonProcessingException {
        return fromContract.apply(reader.<TContract>readValue(json));
    }
}
