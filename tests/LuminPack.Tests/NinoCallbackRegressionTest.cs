#if LUMINPACK_NEXT_GENERATOR
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;
using Xunit;
using ReadCompletion = LuminPack.Attribute.LuminPackOnDeserializedAttribute;

namespace LuminPackUnitTest;

/// <summary>Checks callback order and the receiver selected by the binary record modes.</summary>
public class NinoCallbackRegressionTest
{
    [ThreadStatic]
    private static List<string>? log;

    /// <summary>Runs static hooks before instance hooks in base-to-derived order and observes the chosen receiver.</summary>
    [Fact]
    public void HierarchyUsesBaseFirstWithStaticCallbacksBeforeInstanceCallbacks()
    {
        byte[] bytes = LuminPackSerializer.Serialize(new CallbackDerived { Number = 12, Text = "encoded" });
        Assert.Equal(new[] { "Base static write", "Derived static write", "Base write", "Derived write" }, TakeLog());

        CallbackDerived fresh = LuminPackSerializer.Deserialize<CallbackDerived>(bytes);
        Assert.Equal("encoded", fresh.Text);
        Assert.Equal(new[] { "Base static read", "Derived static read", "Base read 3", "Derived read initial", "Base read done 12", "Derived read done encoded" }, TakeLog());

        var existing = new CallbackDerived { Number = 99, Text = "old" };
        CallbackDerived target = existing;
        LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.Same(existing, target);
        Assert.Equal(new[] { "Base static read", "Derived static read", "Base read 99", "Derived read old", "Base read done 12", "Derived read done encoded" }, TakeLog());
    }

    /// <summary>Calls an attributed virtual hook once even when an override carries the same attribute.</summary>
    [Fact]
    public void ARepeatedVirtualCallbackAttributeKeepsOneVirtualSlot()
    {
        byte[] bytes = LuminPackSerializer.Serialize(new CallbackVirtualDerived { Number = 12 });
        Assert.Equal(new[] { "Virtual derived" }, TakeLog());
        Assert.Equal(12, LuminPackSerializer.Deserialize<CallbackVirtualDerived>(bytes).Number);
    }

    /// <summary>Recognizes only the LuminPack namespace in callback discovery and virtual deduplication.</summary>
    [Fact]
    public void CallbackDiscoveryUsesQualifiedAttributeNames()
    {
        byte[] bytes = LuminPackSerializer.Serialize(new QualifiedCallbackRecord { Number = 73 });
        var existing = new QualifiedCallbackRecord { Number = 3 };
        QualifiedCallbackRecord target = existing;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref target));
        Assert.Same(existing, target);
        Assert.Equal(73, target.Number);
        Assert.Equal(new[] { "Qualified callback 73" }, TakeLog());

        QualifiedCallbackRecord fresh = LuminPackSerializer.Deserialize<QualifiedCallbackRecord>(bytes);
        Assert.Equal(73, fresh.Number);
        Assert.Equal(new[] { "Qualified callback 73" }, TakeLog());
    }

    /// <summary>A tracked cycle invokes each callback only for the complete first occurrence of an instance.</summary>
    [Fact]
    public void TrackedCallbacksSkipBackReferences()
    {
        var first = new CallbackNode { Text = "first" };
        var second = new CallbackNode { Text = "second", Next = first };
        first.Next = second;

        byte[] bytes = LuminPackSerializer.Serialize(first);
        Assert.Equal(new[] { "Write first", "Write second", "Written second", "Written first" }, TakeLog());
        CallbackNode result = LuminPackSerializer.Deserialize<CallbackNode>(bytes);
        Assert.Same(result, result.Next!.Next);
        Assert.Equal(new[] { "Read initial", "Read initial", "Read done second", "Read done first" }, TakeLog());
    }

    /// <summary>Runs an instance hook when default construction or rental can choose the receiver before the payload.</summary>
    [Fact]
    public void VersionedAndPooledUnionRunFreshInstanceCallbacks()
    {
        byte[] versioned = LuminPackSerializer.Serialize(new CallbackVersioned { Number = 19, Label = "label" });
        CallbackVersioned versionedCopy = LuminPackSerializer.Deserialize<CallbackVersioned>(versioned);
        Assert.Equal(19, versionedCopy.Number);
        Assert.Equal("label", versionedCopy.Label);
        Assert.Equal(new[] { "Versioned read 3", "Versioned read done 19" }, TakeLog());

        CallbackUnion source = new CallbackPooled { Number = 23 };
        byte[] union = LuminPackSerializer.Serialize(source);
        CallbackPooled rented = Assert.IsType<CallbackPooled>(LuminPackSerializer.Deserialize<CallbackUnion>(union));
        Assert.Equal(23, rented.Number);
        Assert.Equal(new[] { "Rented", "Pooled read 17" }, TakeLog());
    }

    /// <summary>Runs only static before-read hooks when constructor arguments require the serialized fields.</summary>
    [Fact]
    public void ConstructorBoundRecordRunsInstanceBeforeReadOnlyForAnExistingReceiver()
    {
        byte[] bytes = LuminPackSerializer.Serialize(new CallbackConstructed("encoded"));
        Assert.Equal("encoded", LuminPackSerializer.Deserialize<CallbackConstructed>(bytes).Text);
        Assert.Equal(new[] { "Constructed static read", "Constructed read done encoded" }, TakeLog());

        var existing = new CallbackConstructed("old");
        CallbackConstructed target = existing;
        LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.Same(existing, target);
        Assert.Equal(new[] { "Constructed static read", "Constructed read old", "Constructed read done encoded" }, TakeLog());
    }

    /// <summary>Invokes the marked constructor when a decoded member matches an unmarked overload more closely.</summary>
    [Fact]
    public void VersionedRecordUsesTheSelectedConstructorOverload()
    {
        var source = new OverloadedVersionRecord(73L);
        byte[] bytes = LuminPackSerializer.Serialize(source);
        OverloadedVersionRecord fresh = LuminPackSerializer.Deserialize<OverloadedVersionRecord>(bytes);
        Assert.Equal(73, fresh.Number);
        Assert.True(fresh.UsedSelectedConstructor);

        string json = LuminPackSerializer.SerializeJson(source);
        Assert.True(LuminPackSerializer.DeserializeJson<OverloadedVersionRecord>(json).UsedSelectedConstructor);

        var existing = new OverloadedVersionRecord(3);
        OverloadedVersionRecord target = existing;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref target));
        Assert.Same(existing, target);
        Assert.Equal(73, target.Number);
        Assert.False(target.UsedSelectedConstructor);
    }

    /// <summary>Creates and registers a tracked shell through the selected readonly-reference constructor.</summary>
    [Fact]
    public void TrackedRecordUsesTheSelectedShellConstructor()
    {
        int number = 73;
        var source = new TrackedOverloadedRecord(in number);
        source.Self = source;
        byte[] bytes = LuminPackSerializer.Serialize(source);

        TrackedOverloadedRecord fresh = LuminPackSerializer.Deserialize<TrackedOverloadedRecord>(bytes);
        Assert.True(fresh.UsedSelectedConstructor);
        Assert.Same(fresh, fresh.Self);
        Assert.Equal(73, fresh.Number);
        Assert.Equal(new[] { "Tracked shell before 0", "Tracked shell after 73 True" }, TakeLog());

        var existing = new TrackedOverloadedRecord(3);
        TrackedOverloadedRecord target = existing;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref target));
        Assert.Same(existing, target);
        Assert.Same(existing, target.Self);
        Assert.False(target.UsedSelectedConstructor);
        Assert.Equal(new[] { "Tracked shell before 3", "Tracked shell after 73 True" }, TakeLog());

        string json = LuminPackSerializer.SerializeJson(source);
        TrackedOverloadedRecord jsonFresh = LuminPackSerializer.DeserializeJson<TrackedOverloadedRecord>(json);
        Assert.True(jsonFresh.UsedSelectedConstructor);
        Assert.Same(jsonFresh, jsonFresh.Self);
        Assert.Equal(73, jsonFresh.Number);
    }

    /// <summary>Invokes the completion callback on the filled instance if a recursive field aliases the target slot.</summary>
    [Fact]
    public void PositionalReadCompletesOnTheInstanceItFilled()
    {
        byte[] bytes = LuminPackSerializer.Serialize(new CallbackSelfSlot { Tail = 73 });
        var existing = new CallbackSelfSlot { Tail = 3 };
        existing.Next = existing;

        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref existing.Next));
        Assert.Null(existing.Next);
        Assert.Equal(73, existing.Tail);
        Assert.Equal(new[] { "Self slot read 3", "Self slot read done 73" }, TakeLog());
    }

    /// <summary>Seeds a mirrored managed struct member and retains the list seen by its read callback.</summary>
    [Fact]
    public void ManagedStructPropertyReusesItsMembers()
    {
        var source = new NestedStructProperty { Inner = new NestedStructValue { Items = new List<int> { 17, 19 } } };
        byte[] bytes = LuminPackSerializer.Serialize(source);
        var existing = new List<int> { 3, 5 };
        var target = new NestedStructProperty { Inner = new NestedStructValue { Items = existing } };

        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref target));
        Assert.Same(existing, target.Inner.Items);
        Assert.Equal(new[] { 17, 19 }, existing);
        Assert.Equal(new[] { "Nested before 3", "Nested after 17" }, TakeLog());
    }

    /// <summary>Reuses a pooled child when it is the only reference in a JSON struct.</summary>
    [Fact]
    public void ManagedJsonStructReusesItsPooledChild()
    {
        var source = new JsonPooledRecord(new CallbackPooled { Number = 41 }) { End = 43 };
        string json = LuminPackSerializer.SerializeJson(source);
        var child = new CallbackPooled { Number = -1 };
        var existing = new JsonPooledRecord(child);
        LuminPackSerializer.DeserializeJson(json, ref existing);
        Assert.Same(child, existing.Child);
        Assert.Equal(41, child.Number);
        Assert.Equal(43, existing.End);
        Assert.Empty(TakeLog());

        var fresh = LuminPackSerializer.DeserializeJson<JsonPooledRecord>(json);
        Assert.Equal(41, fresh.Child.Number);
        Assert.Equal(43, fresh.End);
        Assert.Equal(137, fresh.Constructed);
        Assert.Equal(new[] { "Rented" }, TakeLog());
    }

    /// <summary>Uses the member's compiled codec when reusing an ordinary managed struct.</summary>
    [Fact]
    public void ManagedStructReuseKeepsMemberStringProfiles()
    {
        const string text = "water-\u6c34-\U0001f600";
        var source = new ScopedManagedStruct { Field = text, Property = text, Tail = 73 };
        byte[] bytes = LuminPackSerializer.Serialize<ScopedManagedStruct, LuminPackUtf16LengthOptions>(source);
        var fresh = default(ScopedManagedStruct);
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<ScopedManagedStruct, LuminPackUtf16LengthOptions>(bytes.AsSpan(), ref fresh));
        Assert.Equal(text, fresh.Field);
        Assert.Equal(text, fresh.Property);
        Assert.Equal(73, fresh.Tail);

        var field = new string(text.ToCharArray());
        var property = new string(text.ToCharArray());
        var reused = new ScopedManagedStruct { Field = field, Property = property };
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<ScopedManagedStruct, LuminPackUtf16LengthOptions>(bytes.AsSpan(), ref reused));
        Assert.Same(field, reused.Field);
        Assert.Same(property, reused.Property);
        Assert.Equal(73, reused.Tail);
    }

    /// <summary>Uses the declared string codecs when reading into an existing constructor-bound object.</summary>
    [Fact]
    public void ConstructedRecordReuseKeepsMemberStringProfiles()
    {
        const string text = "water-\u6c34-\U0001f600";
        var source = new ScopedConstructedClass(text, text, 73);
        byte[] bytes = LuminPackSerializer.Serialize<ScopedConstructedClass, LuminPackUtf16LengthOptions>(source);
        Assert.Equal(bytes, LuminPackSerializer.Serialize<ScopedConstructedClass, LuminPackUtf8TokenOptions>(source));

        ScopedConstructedClass fresh = LuminPackSerializer.Deserialize<ScopedConstructedClass, LuminPackUtf16LengthOptions>(bytes.AsSpan());
        Assert.Equal(text, fresh.Field);
        Assert.Equal(text, fresh.Property);
        Assert.Equal(73, fresh.Tail);
        Assert.Equal(new[] { "Scoped constructed 73", "Scoped constructed 73", "Scoped read done 73" }, TakeLog());

        var field = new string(text.ToCharArray());
        var property = new string(text.ToCharArray());
        var existing = new ScopedConstructedClass(field, property, 3);
        ScopedConstructedClass target = existing;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<ScopedConstructedClass, LuminPackUtf16LengthOptions>(bytes.AsSpan(), ref target));
        Assert.Same(existing, target);
        Assert.Same(field, target.Field);
        Assert.Same(property, target.Property);
        Assert.Equal(73, target.Tail);
        Assert.Equal(new[] { "Scoped constructed 3", "Scoped read done 73" }, TakeLog());
    }

    /// <summary>Records a callback on the test thread.</summary>
    /// <param name="entry">The observed callback and value.</param>
    private static void AddLog(string entry) => (log ??= new()).Add(entry);

    /// <summary>Returns and clears the observed callbacks.</summary>
    /// <returns>The observed callbacks in execution order.</returns>
    private static string[] TakeLog()
    {
        List<string> entries = log ??= new();
        string[] result = entries.ToArray();
        entries.Clear();
        return result;
    }

    /// <summary>Lets a nested storage field alias the instance that owns it.</summary>
    [LuminPackable]
    public sealed partial class CallbackSelfSlot
    {
        /// <summary>The potentially self-referencing destination slot.</summary>
        public CallbackSelfSlot? Next;

        /// <summary>The scalar following the recursive member.</summary>
        public int Tail;

        /// <summary>Observes the original scalar on the selected receiver.</summary>
        [LuminPackOnDeserializing]
        public void BeforeRead() => AddLog("Self slot read " + Tail);

        /// <summary>Observes the new scalar after the recursive slot was cleared.</summary>
        [LuminPackOnDeserialized]
        public void AfterRead() => AddLog("Self slot read done " + Tail);
    }

    /// <summary>Exposes which public constructor populated the decoded immutable member.</summary>
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
    public sealed partial class OverloadedVersionRecord
    {
        /// <summary>Gets the value to deserialize.</summary>
        public int Number { get; }

        /// <summary>Gets whether the opted-in constructor was selected.</summary>
        [LuminPackIgnore]
        public bool UsedSelectedConstructor { get; }

        /// <summary>Receives the decoded value through its implicit widening conversion.</summary>
        /// <param name="number">The decoded value.</param>
        [LuminPackConstructor]
        public OverloadedVersionRecord(long number)
        {
            Number = checked((int)number);
            UsedSelectedConstructor = true;
        }

        /// <summary>Provides another public overload with a better conversion from the wire member.</summary>
        /// <param name="number">The supplied value.</param>
        public OverloadedVersionRecord(int number) => Number = number;
    }

    /// <summary>Exposes tracked shell construction and the selected receiver's first-occurrence callbacks.</summary>
    [LuminPackable, LuminPackOption(TrackReferences = true)]
    public sealed partial class TrackedOverloadedRecord
    {
        /// <summary>Gets the number assigned by the read.</summary>
        public int Number { get; }

        /// <summary>Stores the reference to the same tracked instance.</summary>
        public TrackedOverloadedRecord? Self;

        /// <summary>Gets whether the opted-in constructor created this shell.</summary>
        [LuminPackIgnore]
        public bool UsedSelectedConstructor { get; }

        /// <summary>Receives a readonly reference to the initial shell value.</summary>
        /// <param name="number">The initial value.</param>
        [LuminPackConstructor]
        public TrackedOverloadedRecord(in int number)
        {
            Number = number;
            UsedSelectedConstructor = true;
        }

        /// <summary>Provides the competing public by-value overload.</summary>
        /// <param name="number">The initial value.</param>
        public TrackedOverloadedRecord(int number) => Number = number;

        /// <summary>Records the initial state of the reused or newly registered shell.</summary>
        [LuminPackOnDeserializing]
        public void BeforeRead() => AddLog("Tracked shell before " + Number);

        /// <summary>Records completion after the cycle resolved.</summary>
        [LuminPackOnDeserialized]
        public void AfterRead() => AddLog("Tracked shell after " + Number + " " + ReferenceEquals(Self, this));
    }

    private static class ApplicationCallbacks
    {
        [AttributeUsage(AttributeTargets.Method)]
        public sealed class LuminPackOnDeserializingAttribute : System.Attribute;

        [AttributeUsage(AttributeTargets.Method)]
        public sealed class LuminPackOnDeserializedAttribute : System.Attribute;
    }

    /// <summary>Declares a virtual method carrying an unrelated lifecycle attribute.</summary>
    [LuminPackable]
    public partial class QualifiedCallbackBase
    {
        /// <summary>Records the application lifecycle event.</summary>
        [ApplicationCallbacks.LuminPackOnDeserialized]
        public virtual void AfterRead() => AddLog("Application base callback");
    }

    /// <summary>Combines an application lifecycle and a LuminPack completion callback.</summary>
    [LuminPackable]
    public sealed partial class QualifiedCallbackRecord : QualifiedCallbackBase
    {
        /// <summary>The integer observed by the completion callback.</summary>
        public int Number;

        /// <summary>Records an event belonging to the application lifecycle.</summary>
        [ApplicationCallbacks.LuminPackOnDeserializing]
        public void BeforeApplicationRead() => AddLog("Application before callback");

        /// <summary>Records the legitimate LuminPack completion event.</summary>
        [ReadCompletion]
        public override void AfterRead() => AddLog("Qualified callback " + Number);
    }

    [LuminPackable]
    public partial class CallbackBase
    {
        public int Number = 3;

        [LuminPackOnSerializing]
        public void BeforeWrite() => AddLog("Base write");

        [LuminPackOnSerializing]
        public static void BeforeWriteStatic() => AddLog("Base static write");

        [LuminPackOnDeserializing]
        public void BeforeRead() => AddLog("Base read " + Number);

        [LuminPackOnDeserializing]
        public static void BeforeReadStatic() => AddLog("Base static read");

        [LuminPackOnDeserialized]
        public void AfterRead() => AddLog("Base read done " + Number);
    }

    [LuminPackable]
    public partial class CallbackDerived : CallbackBase
    {
        public string Text = "initial";

        [LuminPackOnSerializing]
        public new void BeforeWrite() => AddLog("Derived write");

        [LuminPackOnSerializing]
        public new static void BeforeWriteStatic() => AddLog("Derived static write");

        [LuminPackOnDeserializing]
        public new void BeforeRead() => AddLog("Derived read " + Text);

        [LuminPackOnDeserializing]
        public new static void BeforeReadStatic() => AddLog("Derived static read");

        [LuminPackOnDeserialized]
        public new void AfterRead() => AddLog("Derived read done " + Text);
    }

    [LuminPackable]
    public partial class CallbackVirtualBase
    {
        public int Number;

        [LuminPackOnSerializing]
        public virtual void BeforeWrite() => AddLog("Virtual base");
    }

    [LuminPackable]
    public partial class CallbackVirtualDerived : CallbackVirtualBase
    {
        [LuminPackOnSerializing]
        public override void BeforeWrite() => AddLog("Virtual derived");
    }

    [LuminPackable, LuminPackOption(TrackReferences = true)]
    public partial class CallbackNode
    {
        public string Text = "initial";
        public CallbackNode? Next;

        [LuminPackOnSerializing]
        public void BeforeWrite() => AddLog("Write " + Text);

        [LuminPackOnSerialized]
        public void AfterWrite() => AddLog("Written " + Text);

        [LuminPackOnDeserializing]
        public void BeforeRead() => AddLog("Read " + Text);

        [LuminPackOnDeserialized]
        public void AfterRead() => AddLog("Read done " + Text);
    }

    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
    public partial class CallbackVersioned
    {
        public int Number = 3;
        public required string Label;

        [LuminPackOnDeserializing]
        public void BeforeRead() => AddLog("Versioned read " + Number);

        [LuminPackOnDeserialized]
        public void AfterRead() => AddLog("Versioned read done " + Number);
    }

    [LuminPackable, LuminPackUnion(11, typeof(CallbackPooled))]
    public abstract partial class CallbackUnion { }

    [LuminPackable]
    public sealed partial class CallbackPooled : CallbackUnion
    {
        public int Number;

        [LuminPackPoolRent]
        public static CallbackPooled Rent()
        {
            AddLog("Rented");
            return new CallbackPooled { Number = 17 };
        }

        [LuminPackOnDeserializing]
        public void BeforeRead() => AddLog("Pooled read " + Number);
    }

    [LuminPackable]
    public partial record CallbackConstructed(string Text)
    {
        [LuminPackOnDeserializing]
        public static void BeforeReadStatic() => AddLog("Constructed static read");

        [LuminPackOnDeserializing]
        public void BeforeRead() => AddLog("Constructed read " + Text);

        [LuminPackOnDeserialized]
        public void AfterRead() => AddLog("Constructed read done " + Text);
    }

    /// <summary>Stores a reusable managed struct behind an auto-property.</summary>
    [LuminPackable]
    public partial struct NestedStructProperty
    {
        /// <summary>Gets or sets the nested value.</summary>
        public NestedStructValue Inner { get; set; }
    }

    /// <summary>Records the reused list at the original read boundaries.</summary>
    [LuminPackable]
    public partial struct NestedStructValue
    {
        /// <summary>The list held by the nested value.</summary>
        public List<int> Items;

        /// <summary>Records the original list contents before refill.</summary>
        [LuminPackOnDeserializing]
        public void BeforeRead() => AddLog("Nested before " + (Items is { Count: > 0 } ? Items[0] : -1));

        /// <summary>Records the newly decoded contents after refill.</summary>
        [LuminPackOnDeserialized]
        public void AfterRead() => AddLog("Nested after " + Items[0]);
    }

    /// <summary>Contains a pooled reference and an observed selected constructor.</summary>
    [LuminPackable]
    public partial struct JsonPooledRecord
    {
        public CallbackPooled Child { get; set; }
        public int End;
        [LuminPackIgnore] public int Constructed { get; }

        [LuminPackConstructor]
        public JsonPooledRecord(CallbackPooled child)
        {
            Child = child;
            End = 0;
            Constructed = 137;
        }
    }

    /// <summary>Provides both direct and mirrored member scopes within a managed struct.</summary>
    [LuminPackable]
    public partial struct ScopedManagedStruct
    {
        /// <summary>The direct string field in a different encoding.</summary>
        [LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8, StringRecording = LuminPackStringRecording.Token)]
        public string Field;

        /// <summary>Gets or sets the scoped string property.</summary>
        [LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8, StringRecording = LuminPackStringRecording.Token)]
        public string Property { get; set; }

        /// <summary>The field following the scoped strings.</summary>
        public int Tail;
    }

    /// <summary>Provides direct and mirrored string storage on a constructor-bound object.</summary>
    [LuminPackable]
    public sealed partial class ScopedConstructedClass
    {
        /// <summary>The directly accessible string.</summary>
        [LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8, StringRecording = LuminPackStringRecording.Token)]
        public string Field;

        /// <summary>Gets the string stored in the mirrored backing field.</summary>
        [LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8, StringRecording = LuminPackStringRecording.Token)]
        public string Property { get; }

        /// <summary>Gets the integer following both strings.</summary>
        public int Tail { get; }

        /// <summary>Assigns the decoded fields on fresh construction.</summary>
        /// <param name="field">The directly accessible string.</param>
        /// <param name="property">The mirrored string.</param>
        /// <param name="tail">The integer following the strings.</param>
        [LuminPackConstructor]
        public ScopedConstructedClass(string field, string property, int tail)
        {
            Field = field;
            Property = property;
            Tail = tail;
            AddLog("Scoped constructed " + Tail);
        }

        /// <summary>Observes the decoded integer after the read.</summary>
        [LuminPackOnDeserialized]
        public void AfterRead() => AddLog("Scoped read done " + Tail);
    }
}
#endif
