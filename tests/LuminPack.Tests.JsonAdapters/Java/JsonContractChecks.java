import com.alibaba.fastjson2.JSONException;
import com.fasterxml.jackson.core.JsonProcessingException;
import com.fasterxml.jackson.core.type.TypeReference;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonParser;
import com.google.gson.JsonSyntaxException;
import com.google.gson.Strictness;
import com.google.gson.reflect.TypeToken;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Arrays;
import java.util.List;
import java.util.Map;
import luminpack.json.Fastjson2JsonContractAdapter;
import luminpack.json.GsonJsonContractAdapter;
import luminpack.json.Jackson3JsonContractAdapter;
import luminpack.json.JacksonJsonContractAdapter;
import tools.jackson.core.JacksonException;
import tools.jackson.databind.json.JsonMapper;

public final class JsonContractChecks {
    public record Model(List<Integer> scores, int tail) {}
    public record Message(String kind, Map<String, Integer> scores) {}
    public record Envelope(List<Message> items, int tail) {}

    /** Verifies the public contract across the Java adapters. */
    public static void main(String[] args) throws Exception {
        String fixture = Files.readString(Path.of(args[0]));
        var expected = new Model(Arrays.asList(7, null), 9);
        var mapper = new ObjectMapper();
        var gson = new GsonBuilder().setStrictness(Strictness.STRICT).create();
        var jackson = new JacksonJsonContractAdapter<>(mapper, Envelope.class,
                JsonContractChecks::toContract, JsonContractChecks::fromContract);
        var google = new GsonJsonContractAdapter<>(gson, Envelope.class,
                JsonContractChecks::toContract, JsonContractChecks::fromContract);
        var mapper3 = JsonMapper.builder().build();
        var jackson3 = new Jackson3JsonContractAdapter<>(mapper3, Envelope.class,
                JsonContractChecks::toContract, JsonContractChecks::fromContract);
        var fastjson = new Fastjson2JsonContractAdapter<>(Envelope.class,
                JsonContractChecks::toContract, JsonContractChecks::fromContract);

        var expectedJson = JsonParser.parseString(fixture);
        for (String json : List.of(jackson.serialize(jackson.deserialize(fixture)),
                google.serialize(google.deserialize(fixture)), jackson3.serialize(jackson3.deserialize(fixture)),
                fastjson.serialize(fastjson.deserialize(fixture)))) {
            check(expectedJson.equals(JsonParser.parseString(json)), "The adapter writes the public DTO.");
            check(expected.equals(jackson.deserialize(json)), "Jackson 2 reads the public DTO.");
            check(expected.equals(google.deserialize(json)), "Gson reads the public DTO.");
            check(expected.equals(jackson3.deserialize(json)), "Jackson 3 reads the public DTO.");
            check(expected.equals(fastjson.deserialize(json)), "fastjson2 reads the public DTO.");
        }
        check(jackson.deserialize(" null ") == null && google.deserialize(" null ") == null &&
                jackson3.deserialize(" null ") == null && fastjson.deserialize(" null ") == null,
                "Mappings receive root nulls.");

        String unknown = fixture.replace("\"score\"", "\"unknown\"");
        expect(IllegalArgumentException.class, () -> jackson.deserialize(unknown));
        expect(IllegalArgumentException.class, () -> google.deserialize(unknown));
        expect(IllegalArgumentException.class, () -> jackson3.deserialize(unknown));
        expect(IllegalArgumentException.class, () -> fastjson.deserialize(unknown));
        for (String invalid : List.of("", " \r\n\t", "{", fixture + "{}", "null {}")) {
            expect(JsonProcessingException.class, () -> jackson.deserialize(invalid));
            expect(JsonSyntaxException.class, () -> google.deserialize(invalid));
            expect(JacksonException.class, () -> jackson3.deserialize(invalid));
            expect(JSONException.class, () -> fastjson.deserialize(invalid));
        }

        var jacksonNumbers = new JacksonJsonContractAdapter<>(mapper, new TypeReference<List<Integer>>() {},
                (Integer score) -> List.of(score), dto -> dto.get(0));
        var gsonNumbers = new GsonJsonContractAdapter<>(gson, new TypeToken<List<Integer>>() {},
                (Integer score) -> List.of(score), dto -> dto.get(0));
        var jackson3Numbers = new Jackson3JsonContractAdapter<>(mapper3, new tools.jackson.core.type.TypeReference<List<Integer>>() {},
                (Integer score) -> List.of(score), dto -> dto.get(0));
        var fastjsonNumbers = new Fastjson2JsonContractAdapter<>(new com.alibaba.fastjson2.TypeReference<List<Integer>>() {},
                (Integer score) -> List.of(score), dto -> dto.get(0));
        check(jacksonNumbers.deserialize(gsonNumbers.serialize(7)) == 7, "Jackson reads a generic DTO.");
        check(gsonNumbers.deserialize(jacksonNumbers.serialize(7)) == 7, "Gson reads a generic DTO.");
        check(jackson3Numbers.deserialize(fastjsonNumbers.serialize(7)) == 7, "Jackson 3 reads a generic DTO.");
        check(fastjsonNumbers.deserialize(jackson3Numbers.serialize(7)) == 7, "fastjson2 reads a generic DTO.");
        System.out.println("Jackson 2, Jackson 3, Gson and fastjson2 passed the public JSON contract checks.");
    }

    /** Projects model data onto the shared public DTO. */
    private static Envelope toContract(Model model) {
        var items = model.scores().stream()
                .map(score -> score == null ? null : new Message("score", Map.of("42", score)))
                .toList();
        return new Envelope(items, model.tail());
    }

    /** Validates the public discriminator before reconstructing the model. */
    private static Model fromContract(Envelope contract) {
        if (contract == null) {
            return null;
        }
        var scores = contract.items().stream().map(message -> {
            if (message == null) {
                return null;
            }
            if (!"score".equals(message.kind())) {
                throw new IllegalArgumentException("Unknown public case.");
            }
            return message.scores().get("42");
        }).toList();
        return new Model(scores, contract.tail());
    }

    /** Fails when a contract assertion is false. */
    private static void check(boolean condition, String message) {
        if (!condition) {
            throw new AssertionError(message);
        }
    }

    /** Fails when the action does not throw an expected exception. */
    private static void expect(Class<? extends Exception> type, CheckedAction action) throws Exception {
        try {
            action.run();
        } catch (Exception exception) {
            if (type.isInstance(exception)) {
                return;
            }
            throw exception;
        }
        throw new AssertionError("Expected " + type.getName());
    }

    @FunctionalInterface
    private interface CheckedAction {
        /** Runs an operation that may throw a checked exception. */
        void run() throws Exception;
    }
}
