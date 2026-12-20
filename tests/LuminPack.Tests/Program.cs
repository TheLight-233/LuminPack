using System.Collections.Concurrent;
using LuminPack;
using LuminPack.Attribute;
using static LuminPackUnitTest.CircleReferenceSerializationTest;
using static LuminPackUnitTest.CollectionTypesSerializationTest;
using static LuminPackUnitTest.ComplexSerializationTest;
using static LuminPackUnitTest.GenericSerializationTest;
using static LuminPackUnitTest.MultiDimensionalArraySerializationTest;
using static LuminPackUnitTest.MultiThreadSerializationTest;
using static LuminPackUnitTest.PrimitivesSerializationTest;
using static LuminPackUnitTest.SpecialTypesSerializationTest;
using static LuminPackUnitTest.VersionTolerantSerializationTest;

[assembly:LuminPackGeneratorOptions(LuminPackGenerationMode.Minimal)]

namespace LuminPackUnitTest
{
    /// <summary>Provides program functionality.</summary>
    class Program
    {

        /// <summary>Verifies run core tests.</summary>
        /// <param name="results">The results used by this operation.</param>
        public static void RunCoreTests(List<string> results)
        {
            TestEmptyStruct(results);
            TestEnum(results);
            TestString(results);
            TestStringNullAndEmpty(results);
            PhaseOneRegressionTest.Run(results);
            TestStringUtf8Token(results);
            TestStringUtf16(results);
            TestEnumArr(results);
            TestByteArr(results);
            TestSByteArr(results);
            TestShortArr(results);
            TestUShortArr(results);
            TestIntArr(results);
            TestUIntArr(results);
            TestLongArr(results);
            TestULongArr(results);
            TestStringArr(results);
            TestBoolArr(results);
            TestFloatArr(results);
            TestDoubleArr(results);
            TestCharArr(results);
            TestDateTimeArr(results);
            TestEnumList(results);
            TestByteList(results);
            TestSByteList(results);
            TestShortList(results);
            TestUShortList(results);
            TestIntList(results);
            TestUIntList(results);
            TestLongList(results);
            TestULongList(results);
            TestFloatList(results);
            TestDoubleList(results);
            TestDecimalList(results);
            TestCharList(results);
            TestStringList(results);
            TestBoolList(results);
            TestDateTimeList(results);
            TestByteIntDict(results);
            TestStringShortDict(results);
            TestStringStringDict(results);
            TestNullable(results);
            Test_HierarchicalBase(results);
            Test_HierarchicalSub1(results);
            Test_HierarchicalSub2(results);
            Test_SomeNestedPrivateEnum(results);
            Test_Move(results);
            Test_TestMethodCtor(results);
            Test_TestA(results);
            Test_TestB(results);
            Test_CursedGeneric(results);
            Test_PrivateNestedCollection(results);
            Test_ListElementClass(results);
            Test_ListElementClass2Renamed(results);
            Test_ProtectedShouldInclude(results);
            Test_ShouldIgnorePrivate(results);
            Test_Bindable(results);
            Test_TestPrivateMemberClass(results);
            Test_RecordWithPrivateMember(results);
            Test_RecordWithPrivateMember2(results);
            Test_StructWithPrivateMember(results);
            Test_ClassWithPrivateMember(results);
            ShallowPrivateMemberTest.Run(results);
            DeepPrivateMemberTest.Run(results);
            LocalLayoutInvariantTest.Run(results);
            LayoutKindPrivateTest.Run(results);
            OnDemandLocalLayoutTest.Run(results);
            Test_Struct1(results);
            Test_Class1(results);
            Test_Struct2(results);
            Test_StringData(results);
            Test_StringData2(results);
            Test_SaveData(results);
            Test_GenericStruct(results);
            Test_Generic(results);
            Test_ComplexGeneric(results);
            Test_ComplexGeneric2(results);
            Test_Sub1(results);
            Test_Sub3(results);
            Test_TestClass(results);
            Test_TestClass2(results);
            Test_TestClass3(results);
            Test_TestStruct(results);
            Test_TestStruct2(results);
            Test_SimpleClass(results);
            Test_SimpleRecordStruct(results);
            Test_SimpleRecordStruct2(results);
            Test_SimpleRecordStruct2_Generic(results);
            Test_SimpleRecord(results);
            Test_SimpleRecord2(results);
            Test_SimpleRecord3(results);
            Test_SimpleRecord4(results);
            Test_SimpleRecord5(results);
            Test_SimpleRecord6(results);
            Test_SimpleStruct(results);
            Test_SimpleClassWithConstructor(results);
            TestMultiThreadCodeGenSerialize(results);
            TestMultiThreadCodeGenDeserialize(results);
            TestMixedMultiThreadOperations(results);
            TestComplexDataSerialization(results);
            TestNestedDataSerialization(results);
            TestComplexDataWithNullValues(results);
            TestComplexDataWithEmptyCollections(results);
            TestVersionTolerantSerialization(results);
            TestSimpleReference(results);
            TestSimpleCircleReference(results);
            TestSimpleTree(results);
            TestComplexCircleReference(results);
            TestRingCircleReference(results);
            TestGenericIntSerialization(results);
            TestGenericClassSerialization(results);
            TestGenericDoubleSerialization(results);
            TestNestedGenericSerialization(results);
            TestGenericClass2Serialization(results);
            TestGenericPolymorphismWithString(results);
            TestGenericPolymorphismWithInt(results);
            TestNumericGenericPolymorphism(results);
            TestComplexGenericPolymorphism(results);
            TestTwoDimensionalArray(results);
            TestThreeDimensionalArray(results);
            TestFourDimensionalArray(results);
            TestFiveDimensionalArray(results);
            TestSixDimensionalArray(results);
            TestSevenDimensionalArray(results);
            TestAllArraysInOneContainer(results);
            TestLargeTwoDimensionalArray(results);
            TestUri(results);
            TestVersion(results);
            TestBigInteger(results);
            TestBitArray(results);
            //TestCultureInfo(results);
            TestTimeZoneInfo(results);
            TestType(results);
            TestStringBuilder(results);
            TestLazy(results);
            TestTuple(results);
            TestValueTuple(results);
            TestComplex(results);
            TestVector2(results);
            TestVector3(results);
            TestVector4(results);
            TestQuaternion(results);
            TestMatrix3x2(results);
            TestMatrix4x4(results);
            TestPlane(results);
#if NET8_0_OR_GREATER
            TestHalf(results);
            TestInt128(results);
            TestUInt128(results);
            TestDateOnly(results);
            TestTimeOnly(results);
            TestRune(results);
#endif
            TestConcurrentDictionary(results);
            TestSortedDictionary(results);
            TestStack(results);
            TestQueue(results);
            TestLinkedList(results);
            CollectionTypesSerializationTest.TestHashSet(results);
            TestSortedSet(results);
            TestSortedList(results);
            TestBlockingCollection(results);
            TestConcurrentBag(results);
            TestConcurrentQueue(results);
            TestConcurrentStack(results);
            TestCollection(results);
            TestObservableCollection(results);
            TestReadOnlyCollection(results);
            TestReadOnlyObservableCollection(results);
            TestPriorityQueue(results);
            TestImmutableArray(results);
            TestImmutableList(results);
            TestImmutableQueue(results);
            TestImmutableStack(results);
            TestImmutableDictionary(results);
            TestImmutableHashSet(results);
            TestImmutableSortedDictionary(results);
            TestImmutableSortedSet(results);
#if NET8_0_OR_GREATER
            TestFrozenDictionary(results);
            TestFrozenSet(results);
#endif
            TestIEnumerable(results);
            TestICollection(results);
            TestIReadOnlyCollection(results);
            TestIList(results);
            TestIReadOnlyList(results);
            TestIDictionary(results);
            TestIReadOnlyDictionary(results);
            TestILookup(results);
            TestIGrouping(results);
            TestISet(results);
            TestIReadOnlySet(results);
            TestIImmutableList(results);
            TestIImmutableQueue(results);
            TestIImmutableStack(results);
            TestIImmutableDictionary(results);
            TestIImmutableSet(results);
        }
        /// <summary>Verifies main.</summary>
        /// <param name="args">The args used by this operation.</param>
        static void Main(string[] args)
        {
            if (JsonDomTest.RunAllocationWorker(args))
                return;
            if (args.Contains("--registry-initialization-worker", StringComparer.Ordinal))
            {
                Environment.Exit(FormatterRegistryInitializationTest.RunWorker());
                return;
            }
            Console.WriteLine("Starting LuminPack Serialization Tests...");
            Console.WriteLine("=========================================\n");

            var testResults = new List<string>();
            if (args.Contains("--dictionary-layout-regression", StringComparer.Ordinal))
            {
                BinaryDirectResultRegressionTest.VerifyDictionaryLayoutRegression();
                Console.WriteLine("Dictionary layout regression verification passed.");
                return;
            }

            // Run all tests
            TestScalarRoundTrips(testResults);
            RunCoreTests(testResults);
            BufferWriterSerializationTest.Run(testResults);
            JsonWriterSafetyTest.Run(testResults);
            JsonReaderSafetyTest.Run(testResults);
            CompressionSafetyPerfTest.Run(testResults);
            ReaderBoundaryValidationTest.Run(testResults);
            QueueStackRegressionTest.Run(testResults);
            AsyncSerializerRegressionTest.Run(testResults);
            SerializerReentrancyTest.Run(testResults);
            BinaryUnionSafetyTest.Run(testResults);
            BinaryDirectResultRegressionTest.Run(testResults);
            ConfirmedCorrectnessRegressionTest.Run(testResults);
            ObjectPoolRegressionTest.Run(testResults);
            LuminBufferWriterPoolRegressionTest.Run(testResults);
            BufferWriterOperationContextTest.Run(testResults);
            WriterReaderCorrectnessRegressionTest.Run(testResults);
            BufferResizeColdPathRegressionTest.Run(testResults);
            StringSerializerFallbackTest.Run(testResults);
            InterfaceCollectionReadRegressionTest.Run(testResults);
            PruneGenericWrapperTest.Run(testResults);
            ModelBoundaryTest.Run(testResults);
            IBufferWriterInteropTest.Run(testResults);
            ManualRegistrationTest.Run(testResults);
#if NET11_0_OR_GREATER
            Net11UnionTest.Run(testResults);
#endif

            // Print summary
            Console.WriteLine("\n=========================================");
            Console.WriteLine("Test Summary:");
            foreach (var result in testResults)
            {
                Console.WriteLine(result);
            }
            var passedCount = 0;
            var failedCount = 0;
            var skippedCount = 0;

            foreach (var result in testResults)
            {
                if (result.StartsWith("✓")) passedCount++;
                else if (result.StartsWith("✗")) failedCount++;
                else if (result.StartsWith("?")) skippedCount++;
            }

            Console.WriteLine($"\nTotal Tests: {testResults.Count}");
            Console.WriteLine($"Passed: {passedCount}");
            Console.WriteLine($"Failed: {failedCount}");
            Console.WriteLine($"Skipped: {skippedCount}");
            Environment.ExitCode = failedCount == 0 && skippedCount == 0 ? 0 : 1;
        }

        /// <summary>Verifies test hierarchical base.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_HierarchicalBase(List<string> results)
        {
            try
            {
                var original = new HierarchicalBase();
                original.B = "Test";

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<HierarchicalBase>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref HierarchicalBase concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.B == deserialized.B)
                    results.Add("✓ Test_HierarchicalBase - PASSED");
                else
                    results.Add("✗ Test_HierarchicalBase - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_HierarchicalBase - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new HierarchicalBase();
                original.B = "Test";

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<HierarchicalBase>(json, static (string concreteReadInput, ref HierarchicalBase concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.B == deserialized.B)
                    results.Add("✓ Test_HierarchicalBase [JSON] - PASSED");
                else
                    results.Add("✗ Test_HierarchicalBase [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_HierarchicalBase [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test hierarchical sub1.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_HierarchicalSub1(List<string> results)
        {
            try
            {
                var original = new HierarchicalSub1();
                original.B = "Test";
                original.D = 1.23f;

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<HierarchicalSub1>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref HierarchicalSub1 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.B == deserialized.B && original.D == deserialized.D)
                    results.Add("✓ Test_HierarchicalSub1 - PASSED");
                else
                    results.Add("✗ Test_HierarchicalSub1 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_HierarchicalSub1 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new HierarchicalSub1();
                original.B = "Test";
                original.D = 1.23f;

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<HierarchicalSub1>(json, static (string concreteReadInput, ref HierarchicalSub1 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.B == deserialized.B && original.D == deserialized.D)
                    results.Add("✓ Test_HierarchicalSub1 [JSON] - PASSED");
                else
                    results.Add("✗ Test_HierarchicalSub1 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_HierarchicalSub1 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test hierarchical sub2.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_HierarchicalSub2(List<string> results)
        {
            try
            {
                var original = new HierarchicalSub2();
                original.B = "Test";
                original.D = 1.23f;
                original.F = new List<int> { 1, 2, 3 };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<HierarchicalSub2>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref HierarchicalSub2 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.B == deserialized.B && original.D == deserialized.D &&
                    ListsEqual(original.F, deserialized.F))
                    results.Add("✓ Test_HierarchicalSub2 - PASSED");
                else
                    results.Add("✗ Test_HierarchicalSub2 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_HierarchicalSub2 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new HierarchicalSub2();
                original.B = "Test";
                original.D = 1.23f;
                original.F = new List<int> { 1, 2, 3 };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<HierarchicalSub2>(json, static (string concreteReadInput, ref HierarchicalSub2 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.B == deserialized.B && original.D == deserialized.D &&
                    ListsEqual(original.F, deserialized.F))
                    results.Add("✓ Test_HierarchicalSub2 [JSON] - PASSED");
                else
                    results.Add("✗ Test_HierarchicalSub2 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_HierarchicalSub2 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test some nested private enum.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SomeNestedPrivateEnum(List<string> results)
        {
            try
            {
                var original = new SomeNestedPrivateEnum();
                original.Id = 123;

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SomeNestedPrivateEnum>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SomeNestedPrivateEnum concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id)
                    results.Add("✓ Test_SomeNestedPrivateEnum - PASSED");
                else
                    results.Add("✗ Test_SomeNestedPrivateEnum - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SomeNestedPrivateEnum - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SomeNestedPrivateEnum();
                original.Id = 123;

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SomeNestedPrivateEnum>(json, static (string concreteReadInput, ref SomeNestedPrivateEnum concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id)
                    results.Add("✓ Test_SomeNestedPrivateEnum [JSON] - PASSED");
                else
                    results.Add("✗ Test_SomeNestedPrivateEnum [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SomeNestedPrivateEnum [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test move.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_Move(List<string> results)
        {
            try
            {
                var original = Move.Create(100, 200);

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<Move>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Move concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.ClientX == deserialized.ClientX && original.ClientY == deserialized.ClientY)
                    results.Add("✓ Test_Move - PASSED");
                else
                    results.Add("✗ Test_Move - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Move - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = Move.Create(100, 200);

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<Move>(json, static (string concreteReadInput, ref Move concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.ClientX == deserialized.ClientX && original.ClientY == deserialized.ClientY)
                    results.Add("✓ Test_Move [JSON] - PASSED");
                else
                    results.Add("✗ Test_Move [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Move [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test test method ctor.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_TestMethodCtor(List<string> results)
        {
            try
            {
                var original = TestMethodCtor.Create(123, "test");

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<TestMethodCtor>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref TestMethodCtor concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A)
                    results.Add("✓ Test_TestMethodCtor - PASSED");
                else
                    results.Add("✗ Test_TestMethodCtor - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestMethodCtor - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = TestMethodCtor.Create(123, "test");

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<TestMethodCtor>(json, static (string concreteReadInput, ref TestMethodCtor concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A)
                    results.Add("✓ Test_TestMethodCtor [JSON] - PASSED");
                else
                    results.Add("✗ Test_TestMethodCtor [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestMethodCtor [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test test a.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_TestA(List<string> results)
        {
            try
            {
                var original = new TestA<int>(42);

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<TestA<int>>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref TestA<int> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.MValue == deserialized.MValue)
                    results.Add("✓ Test_TestA - PASSED");
                else
                    results.Add("✗ Test_TestA - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestA - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new TestA<int>(42);

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<TestA<int>>(json, static (string concreteReadInput, ref TestA<int> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.MValue == deserialized.MValue)
                    results.Add("✓ Test_TestA [JSON] - PASSED");
                else
                    results.Add("✗ Test_TestA [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestA [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test test b.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_TestB(List<string> results)
        {
            try
            {
                var original = new TestB<string>("hello");

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<TestB<string>>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref TestB<string> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.MValue == deserialized.MValue)
                    results.Add("✓ Test_TestB - PASSED");
                else
                    results.Add("✗ Test_TestB - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestB - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new TestB<string>("hello");

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<TestB<string>>(json, static (string concreteReadInput, ref TestB<string> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.MValue == deserialized.MValue)
                    results.Add("✓ Test_TestB [JSON] - PASSED");
                else
                    results.Add("✗ Test_TestB [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestB [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test cursed generic.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_CursedGeneric(List<string> results)
        {
            try
            {
                var original = new CursedGeneric<int>();
                original.field = new ConcurrentDictionary<string, int[]>();
                original.field.TryAdd("test", new[] { 1, 2, 3 });

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<CursedGeneric<int>>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref CursedGeneric<int> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (ArraysEqual(original.field["test"], deserialized.field["test"]))
                    results.Add("✓ Test_CursedGeneric - PASSED");
                else
                    results.Add("✗ Test_CursedGeneric - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_CursedGeneric - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new CursedGeneric<int>();
                original.field = new ConcurrentDictionary<string, int[]>();
                original.field.TryAdd("test", new[] { 1, 2, 3 });

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<CursedGeneric<int>>(json, static (string concreteReadInput, ref CursedGeneric<int> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (ArraysEqual(original.field["test"], deserialized.field["test"]))
                    results.Add("✓ Test_CursedGeneric [JSON] - PASSED");
                else
                    results.Add("✗ Test_CursedGeneric [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_CursedGeneric [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test private nested collection.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_PrivateNestedCollection(List<string> results)
        {
            try
            {
                var original = new PrivateNestedCollection();

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<PrivateNestedCollection>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref PrivateNestedCollection concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (deserialized != null)
                    results.Add("✓ Test_PrivateNestedCollection - PASSED");
                else
                    results.Add("✗ Test_PrivateNestedCollection - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_PrivateNestedCollection - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new PrivateNestedCollection();

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<PrivateNestedCollection>(json, static (string concreteReadInput, ref PrivateNestedCollection concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (deserialized != null)
                    results.Add("✓ Test_PrivateNestedCollection [JSON] - PASSED");
                else
                    results.Add("✗ Test_PrivateNestedCollection [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_PrivateNestedCollection [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test list element class.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_ListElementClass(List<string> results)
        {
            try
            {
                var original = new ListElementClass
                {
                    Id = 1,
                    Name = "Test",
                    CreateTime = DateTime.Now,
                    Extra = true
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<ListElementClass>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref ListElementClass concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime && original.Extra == deserialized.Extra)
                    results.Add("✓ Test_ListElementClass - PASSED");
                else
                    results.Add("✗ Test_ListElementClass - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ListElementClass - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new ListElementClass
                {
                    Id = 1,
                    Name = "Test",
                    CreateTime = DateTime.Now,
                    Extra = true
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<ListElementClass>(json, static (string concreteReadInput, ref ListElementClass concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime && original.Extra == deserialized.Extra)
                    results.Add("✓ Test_ListElementClass [JSON] - PASSED");
                else
                    results.Add("✗ Test_ListElementClass [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ListElementClass [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test list element class2 renamed.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_ListElementClass2Renamed(List<string> results)
        {
            try
            {
                var original = new ListElementClass2Renamed
                {
                    Id = 1,
                    Name = "Test",
                    CreateTime = DateTime.Now,
                    Extra = "extra"
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<ListElementClass2Renamed>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref ListElementClass2Renamed concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime && original.Extra == deserialized.Extra)
                    results.Add("✓ Test_ListElementClass2Renamed - PASSED");
                else
                    results.Add("✗ Test_ListElementClass2Renamed - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ListElementClass2Renamed - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new ListElementClass2Renamed
                {
                    Id = 1,
                    Name = "Test",
                    CreateTime = DateTime.Now,
                    Extra = "extra"
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<ListElementClass2Renamed>(json, static (string concreteReadInput, ref ListElementClass2Renamed concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime && original.Extra == deserialized.Extra)
                    results.Add("✓ Test_ListElementClass2Renamed [JSON] - PASSED");
                else
                    results.Add("✗ Test_ListElementClass2Renamed [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ListElementClass2Renamed [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test protected should include.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_ProtectedShouldInclude(List<string> results)
        {
            try
            {
                var original = new ProtectedShouldInclude();
                original.Id = 123;

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<ProtectedShouldInclude>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref ProtectedShouldInclude concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id)
                    results.Add("✓ Test_ProtectedShouldInclude - PASSED");
                else
                    results.Add("✗ Test_ProtectedShouldInclude - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ProtectedShouldInclude - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new ProtectedShouldInclude();
                original.Id = 123;

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<ProtectedShouldInclude>(json, static (string concreteReadInput, ref ProtectedShouldInclude concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id)
                    results.Add("✓ Test_ProtectedShouldInclude [JSON] - PASSED");
                else
                    results.Add("✗ Test_ProtectedShouldInclude [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ProtectedShouldInclude [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test should ignore private.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_ShouldIgnorePrivate(List<string> results)
        {
            try
            {
                var original = new ShouldIgnorePrivate();
                original.Id = 123;
                original.Name = "Test";
                original.CreateTime = DateTime.Now;

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<ShouldIgnorePrivate>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref ShouldIgnorePrivate concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_ShouldIgnorePrivate - PASSED");
                else
                    results.Add("✗ Test_ShouldIgnorePrivate - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ShouldIgnorePrivate - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new ShouldIgnorePrivate();
                original.Id = 123;
                original.Name = "Test";
                original.CreateTime = DateTime.Now;

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<ShouldIgnorePrivate>(json, static (string concreteReadInput, ref ShouldIgnorePrivate concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_ShouldIgnorePrivate [JSON] - PASSED");
                else
                    results.Add("✗ Test_ShouldIgnorePrivate [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ShouldIgnorePrivate [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test bindable.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_Bindable(List<string> results)
        {
            try
            {
                var original = new Bindable<int>(42);

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<Bindable<int>>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Bindable<int> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Value == deserialized.Value)
                    results.Add("✓ Test_Bindable - PASSED");
                else
                    results.Add("✗ Test_Bindable - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Bindable - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new Bindable<int>(42);

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<Bindable<int>>(json, static (string concreteReadInput, ref Bindable<int> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Value == deserialized.Value)
                    results.Add("✓ Test_Bindable [JSON] - PASSED");
                else
                    results.Add("✗ Test_Bindable [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Bindable [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test test private member class.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_TestPrivateMemberClass(List<string> results)
        {
            try
            {
                var original = new TestPrivateMemberClass();

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<TestPrivateMemberClass>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref TestPrivateMemberClass concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (deserialized != null)
                    results.Add("✓ Test_TestPrivateMemberClass - PASSED");
                else
                    results.Add("✗ Test_TestPrivateMemberClass - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestPrivateMemberClass - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new TestPrivateMemberClass();

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<TestPrivateMemberClass>(json, static (string concreteReadInput, ref TestPrivateMemberClass concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (deserialized != null)
                    results.Add("✓ Test_TestPrivateMemberClass [JSON] - PASSED");
                else
                    results.Add("✗ Test_TestPrivateMemberClass [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestPrivateMemberClass [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test record with private member.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_RecordWithPrivateMember(List<string> results)
        {
            try
            {
                var original = new RecordWithPrivateMember("Test");

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<RecordWithPrivateMember>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref RecordWithPrivateMember concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Name == deserialized.Name)
                    results.Add("✓ Test_RecordWithPrivateMember - PASSED");
                else
                    results.Add("✗ Test_RecordWithPrivateMember - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_RecordWithPrivateMember - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new RecordWithPrivateMember("Test");

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<RecordWithPrivateMember>(json, static (string concreteReadInput, ref RecordWithPrivateMember concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Name == deserialized.Name)
                    results.Add("✓ Test_RecordWithPrivateMember [JSON] - PASSED");
                else
                    results.Add("✗ Test_RecordWithPrivateMember [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_RecordWithPrivateMember [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test record with private member2.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_RecordWithPrivateMember2(List<string> results)
        {
            try
            {
                var original = new RecordWithPrivateMember2("Test");

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<RecordWithPrivateMember2>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref RecordWithPrivateMember2 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Name == deserialized.Name)
                    results.Add("✓ Test_RecordWithPrivateMember2 - PASSED");
                else
                    results.Add("✗ Test_RecordWithPrivateMember2 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_RecordWithPrivateMember2 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new RecordWithPrivateMember2("Test");

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<RecordWithPrivateMember2>(json, static (string concreteReadInput, ref RecordWithPrivateMember2 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Name == deserialized.Name)
                    results.Add("✓ Test_RecordWithPrivateMember2 [JSON] - PASSED");
                else
                    results.Add("✗ Test_RecordWithPrivateMember2 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_RecordWithPrivateMember2 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test struct with private member.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_StructWithPrivateMember(List<string> results)
        {
            try
            {
                var original = new StructWithPrivateMember();
                original.Id = 123;
                original.SetName("Test");

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<StructWithPrivateMember>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref StructWithPrivateMember concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.GetName() == deserialized.GetName())
                    results.Add("✓ Test_StructWithPrivateMember - PASSED");
                else
                    results.Add("✗ Test_StructWithPrivateMember - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_StructWithPrivateMember - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new StructWithPrivateMember();
                original.Id = 123;
                original.SetName("Test");

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<StructWithPrivateMember>(json, static (string concreteReadInput, ref StructWithPrivateMember concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.GetName() == deserialized.GetName())
                    results.Add("✓ Test_StructWithPrivateMember [JSON] - PASSED");
                else
                    results.Add("✗ Test_StructWithPrivateMember [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_StructWithPrivateMember [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test class with private member.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_ClassWithPrivateMember(List<string> results)
        {
            try
            {
                var original = new ClassWithPrivateMember<int>();
                original.Id = 123;
                original.List = new List<int> { 1, 2, 3 };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<ClassWithPrivateMember<int>>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref ClassWithPrivateMember<int> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id)
                    results.Add("✓ Test_ClassWithPrivateMember - PASSED");
                else
                    results.Add("✗ Test_ClassWithPrivateMember - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ClassWithPrivateMember - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new ClassWithPrivateMember<int>();
                original.Id = 123;
                original.List = new List<int> { 1, 2, 3 };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<ClassWithPrivateMember<int>>(json, static (string concreteReadInput, ref ClassWithPrivateMember<int> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id)
                    results.Add("✓ Test_ClassWithPrivateMember [JSON] - PASSED");
                else
                    results.Add("✗ Test_ClassWithPrivateMember [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ClassWithPrivateMember [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test struct1.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_Struct1(List<string> results)
        {
            try
            {
                var original = new Struct1
                {
                    A = 1,
                    B = DateTime.Now,
                    C = Guid.NewGuid()
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<Struct1>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Struct1 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B && original.C == deserialized.C)
                    results.Add("✓ Test_Struct1 - PASSED");
                else
                    results.Add("✗ Test_Struct1 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Struct1 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new Struct1
                {
                    A = 1,
                    B = DateTime.Now,
                    C = Guid.NewGuid()
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<Struct1>(json, static (string concreteReadInput, ref Struct1 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B && original.C == deserialized.C)
                    results.Add("✓ Test_Struct1 [JSON] - PASSED");
                else
                    results.Add("✗ Test_Struct1 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Struct1 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test class1.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_Class1(List<string> results)
        {
            try
            {
                var original = new Class1
                {
                    A = 1,
                    B = DateTime.Now,
                    C = Guid.NewGuid(),
                    D = new Struct1 { A = 2, B = DateTime.Now, C = Guid.NewGuid() }
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<Class1>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Class1 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B && original.C == deserialized.C)
                    results.Add("✓ Test_Class1 - PASSED");
                else
                    results.Add("✗ Test_Class1 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Class1 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new Class1
                {
                    A = 1,
                    B = DateTime.Now,
                    C = Guid.NewGuid(),
                    D = new Struct1 { A = 2, B = DateTime.Now, C = Guid.NewGuid() }
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<Class1>(json, static (string concreteReadInput, ref Class1 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B && original.C == deserialized.C)
                    results.Add("✓ Test_Class1 [JSON] - PASSED");
                else
                    results.Add("✗ Test_Class1 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Class1 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test struct2.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_Struct2(List<string> results)
        {
            try
            {
                var original = new Struct2
                {
                    A = 1,
                    B = DateTime.Now,
                    C = "Test",
                    D = new Class1 { A = 2, B = DateTime.Now, C = Guid.NewGuid() }
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<Struct2>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Struct2 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B && original.C == deserialized.C)
                    results.Add("✓ Test_Struct2 - PASSED");
                else
                    results.Add("✗ Test_Struct2 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Struct2 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new Struct2
                {
                    A = 1,
                    B = DateTime.Now,
                    C = "Test",
                    D = new Class1 { A = 2, B = DateTime.Now, C = Guid.NewGuid() }
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<Struct2>(json, static (string concreteReadInput, ref Struct2 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B && original.C == deserialized.C)
                    results.Add("✓ Test_Struct2 [JSON] - PASSED");
                else
                    results.Add("✗ Test_Struct2 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Struct2 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test string data.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_StringData(List<string> results)
        {
            try
            {
                var original = new StringData
                {
                    Str = "Hello World",
                    ShouldHaveNoEffect = true
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<StringData>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref StringData concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Str == deserialized.Str && original.ShouldHaveNoEffect == deserialized.ShouldHaveNoEffect)
                    results.Add("✓ Test_StringData - PASSED");
                else
                    results.Add("✗ Test_StringData - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_StringData - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new StringData
                {
                    Str = "Hello World",
                    ShouldHaveNoEffect = true
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<StringData>(json, static (string concreteReadInput, ref StringData concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Str == deserialized.Str && original.ShouldHaveNoEffect == deserialized.ShouldHaveNoEffect)
                    results.Add("✓ Test_StringData [JSON] - PASSED");
                else
                    results.Add("✗ Test_StringData [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_StringData [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test string data2.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_StringData2(List<string> results)
        {
            try
            {
                var original = new StringData2
                {
                    Str = "Hello World",
                    ShouldHaveNoEffect = true
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<StringData2>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref StringData2 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Str == deserialized.Str && original.ShouldHaveNoEffect == deserialized.ShouldHaveNoEffect)
                    results.Add("✓ Test_StringData2 - PASSED");
                else
                    results.Add("✗ Test_StringData2 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_StringData2 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new StringData2
                {
                    Str = "Hello World",
                    ShouldHaveNoEffect = true
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<StringData2>(json, static (string concreteReadInput, ref StringData2 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Str == deserialized.Str && original.ShouldHaveNoEffect == deserialized.ShouldHaveNoEffect)
                    results.Add("✓ Test_StringData2 [JSON] - PASSED");
                else
                    results.Add("✗ Test_StringData2 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_StringData2 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test save data.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SaveData(List<string> results)
        {
            try
            {
                var original = new SaveData
                {
                    Id = 1,
                    Name = "Test",
                    NewField1 = DateTime.Now,
                    NewField2 = new Generic<int> { Val = 42 }
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SaveData>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SaveData concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.NewField1 == deserialized.NewField1 &&
                    original.NewField2.Val == deserialized.NewField2.Val)
                    results.Add("✓ Test_SaveData - PASSED");
                else
                    results.Add("✗ Test_SaveData - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SaveData - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SaveData
                {
                    Id = 1,
                    Name = "Test",
                    NewField1 = DateTime.Now,
                    NewField2 = new Generic<int> { Val = 42 }
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SaveData>(json, static (string concreteReadInput, ref SaveData concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.NewField1 == deserialized.NewField1 &&
                    original.NewField2.Val == deserialized.NewField2.Val)
                    results.Add("✓ Test_SaveData [JSON] - PASSED");
                else
                    results.Add("✗ Test_SaveData [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SaveData [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test generic struct.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_GenericStruct(List<string> results)
        {
            try
            {
                var original = new GenericStruct<int> { Val = 42 };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<GenericStruct<int>>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref GenericStruct<int> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Val == deserialized.Val)
                    results.Add("✓ Test_GenericStruct - PASSED");
                else
                    results.Add("✗ Test_GenericStruct - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_GenericStruct - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new GenericStruct<int> { Val = 42 };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<GenericStruct<int>>(json, static (string concreteReadInput, ref GenericStruct<int> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Val == deserialized.Val)
                    results.Add("✓ Test_GenericStruct [JSON] - PASSED");
                else
                    results.Add("✗ Test_GenericStruct [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_GenericStruct [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test generic.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_Generic(List<string> results)
        {
            try
            {
                var original = new Generic<string> { Val = "test" };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<Generic<string>>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Generic<string> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Val == deserialized.Val)
                    results.Add("✓ Test_Generic - PASSED");
                else
                    results.Add("✗ Test_Generic - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Generic - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new Generic<string> { Val = "test" };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<Generic<string>>(json, static (string concreteReadInput, ref Generic<string> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Val == deserialized.Val)
                    results.Add("✓ Test_Generic [JSON] - PASSED");
                else
                    results.Add("✗ Test_Generic [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Generic [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test complex generic.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_ComplexGeneric(List<string> results)
        {
            try
            {
                var original = new ComplexGeneric<List<int>> { Val = new List<int> { 1, 2, 3 } };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<ComplexGeneric<List<int>>>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref ComplexGeneric<List<int>> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (ListsEqual(original.Val, deserialized.Val))
                    results.Add("✓ Test_ComplexGeneric - PASSED");
                else
                    results.Add("✗ Test_ComplexGeneric - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ComplexGeneric - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new ComplexGeneric<List<int>> { Val = new List<int> { 1, 2, 3 } };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<ComplexGeneric<List<int>>>(json, static (string concreteReadInput, ref ComplexGeneric<List<int>> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (ListsEqual(original.Val, deserialized.Val))
                    results.Add("✓ Test_ComplexGeneric [JSON] - PASSED");
                else
                    results.Add("✗ Test_ComplexGeneric [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ComplexGeneric [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test complex generic2.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_ComplexGeneric2(List<string> results)
        {
            try
            {
                var original = new ComplexGeneric2<int> { Val = new Generic<int> { Val = 42 } };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<ComplexGeneric2<int>>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref ComplexGeneric2<int> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Val.Val == deserialized.Val.Val)
                    results.Add("✓ Test_ComplexGeneric2 - PASSED");
                else
                    results.Add("✗ Test_ComplexGeneric2 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ComplexGeneric2 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new ComplexGeneric2<int> { Val = new Generic<int> { Val = 42 } };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<ComplexGeneric2<int>>(json, static (string concreteReadInput, ref ComplexGeneric2<int> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Val.Val == deserialized.Val.Val)
                    results.Add("✓ Test_ComplexGeneric2 [JSON] - PASSED");
                else
                    results.Add("✗ Test_ComplexGeneric2 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_ComplexGeneric2 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test sub1.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_Sub1(List<string> results)
        {
            try
            {
                var original = new Sub1 { A = 1, B = 2 };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<Sub1>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Sub1 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B)
                    results.Add("✓ Test_Sub1 - PASSED");
                else
                    results.Add("✗ Test_Sub1 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Sub1 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new Sub1 { A = 1, B = 2 };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<Sub1>(json, static (string concreteReadInput, ref Sub1 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B)
                    results.Add("✓ Test_Sub1 [JSON] - PASSED");
                else
                    results.Add("✗ Test_Sub1 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Sub1 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test sub3.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_Sub3(List<string> results)
        {
            try
            {
                var original = new Sub3 { A = 1, C = 3, E = 5 };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<Sub3>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Sub3 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.C == deserialized.C && original.E == deserialized.E)
                    results.Add("✓ Test_Sub3 - PASSED");
                else
                    results.Add("✗ Test_Sub3 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Sub3 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new Sub3 { A = 1, C = 3, E = 5 };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<Sub3>(json, static (string concreteReadInput, ref Sub3 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.C == deserialized.C && original.E == deserialized.E)
                    results.Add("✓ Test_Sub3 [JSON] - PASSED");
                else
                    results.Add("✗ Test_Sub3 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_Sub3 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test test class.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_TestClass(List<string> results)
        {
            try
            {
                var original = new TestClass { A = 1, B = "test" };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<TestClass>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref TestClass concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B)
                    results.Add("✓ Test_TestClass - PASSED");
                else
                    results.Add("✗ Test_TestClass - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestClass - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new TestClass { A = 1, B = "test" };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<TestClass>(json, static (string concreteReadInput, ref TestClass concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B)
                    results.Add("✓ Test_TestClass [JSON] - PASSED");
                else
                    results.Add("✗ Test_TestClass [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestClass [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test test class2.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_TestClass2(List<string> results)
        {
            try
            {
                var original = new TestClass2 { A = 1, B = "test", C = 3 };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<TestClass2>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref TestClass2 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B && original.C == deserialized.C)
                    results.Add("✓ Test_TestClass2 - PASSED");
                else
                    results.Add("✗ Test_TestClass2 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestClass2 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new TestClass2 { A = 1, B = "test", C = 3 };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<TestClass2>(json, static (string concreteReadInput, ref TestClass2 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B && original.C == deserialized.C)
                    results.Add("✓ Test_TestClass2 [JSON] - PASSED");
                else
                    results.Add("✗ Test_TestClass2 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestClass2 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test test class3.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_TestClass3(List<string> results)
        {
            try
            {
                var original = new TestClass3
                {
                    A = 1,
                    B = "test",
                    C = 3,
                    D = true,
                    E = new TestClass { A = 2, B = "inner" },
                    F = new TestStruct { A = 4, B = "struct" },
                    G = new TestStruct { A = 5, B = "nullable" },
                    H = new List<TestStruct2> { new TestStruct2 { A = 6, B = true } },
                    I = new List<TestStruct2?> { new TestStruct2 { A = 7, B = false }, null },
                    J = new TestStruct3[] { new TestStruct3 { A = 8, B = 1.5f } },
                    K = new Dictionary<int, int> { { 1, 100 } },
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<TestClass3>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref TestClass3 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                bool success = original.A == deserialized.A &&
                              original.B == deserialized.B &&
                              original.C == deserialized.C &&
                              original.D == deserialized.D &&
                              original.E.A == deserialized.E.A &&
                              original.E.B == deserialized.E.B &&
                              original.F.A == deserialized.F.A &&
                              original.F.B == deserialized.F.B &&
                              original.G.Value.A == deserialized.G.Value.A &&
                              original.H.Count == deserialized.H.Count &&
                              original.I[0].Value.A == deserialized.I[0].Value.A &&
                              original.J.Length == deserialized.J.Length &&
                              original.K[1] == deserialized.K[1];

                if (success)
                    results.Add("✓ Test_TestClass3 - PASSED");
                else
                    results.Add("✗ Test_TestClass3 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestClass3 - ERROR: {ex}");
            }

            // JSON Test
            try
            {
                var original = new TestClass3
                {
                    A = 1,
                    B = "test",
                    C = 3,
                    D = true,
                    E = new TestClass { A = 2, B = "inner" },
                    F = new TestStruct { A = 4, B = "struct" },
                    G = new TestStruct { A = 5, B = "nullable" },
                    H = new List<TestStruct2> { new TestStruct2 { A = 6, B = true } },
                    I = new List<TestStruct2?> { new TestStruct2 { A = 7, B = false }, null },
                    J = new TestStruct3[] { new TestStruct3 { A = 8, B = 1.5f } },
                    K = new Dictionary<int, int> { { 1, 100 } },
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<TestClass3>(json, static (string concreteReadInput, ref TestClass3 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                bool success = original.A == deserialized.A &&
                              original.B == deserialized.B &&
                              original.C == deserialized.C &&
                              original.D == deserialized.D &&
                              original.E.A == deserialized.E.A &&
                              original.E.B == deserialized.E.B &&
                              original.F.A == deserialized.F.A &&
                              original.F.B == deserialized.F.B &&
                              original.G.Value.A == deserialized.G.Value.A &&
                              original.H.Count == deserialized.H.Count &&
                              original.I[0].Value.A == deserialized.I[0].Value.A &&
                              original.J.Length == deserialized.J.Length &&
                              original.K[1] == deserialized.K[1];

                if (success)
                    results.Add("✓ Test_TestClass3 [JSON] - PASSED");
                else
                    results.Add("✗ Test_TestClass3 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestClass3 [JSON] - ERROR: {ex}");
            }
        }

        /// <summary>Verifies test test struct.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_TestStruct(List<string> results)
        {
            try
            {
                var original = new TestStruct { A = 1, B = "test" };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<TestStruct>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref TestStruct concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B)
                    results.Add("✓ Test_TestStruct - PASSED");
                else
                    results.Add("✗ Test_TestStruct - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestStruct - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new TestStruct { A = 1, B = "test" };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<TestStruct>(json, static (string concreteReadInput, ref TestStruct concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B)
                    results.Add("✓ Test_TestStruct [JSON] - PASSED");
                else
                    results.Add("✗ Test_TestStruct [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestStruct [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test test struct2.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_TestStruct2(List<string> results)
        {
            try
            {
                var original = new TestStruct2
                {
                    A = 1,
                    B = true,
                    C = new TestStruct3 { A = 2, B = 1.5f }
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<TestStruct2>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref TestStruct2 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B)
                    results.Add("✓ Test_TestStruct2 - PASSED");
                else
                    results.Add("✗ Test_TestStruct2 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestStruct2 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new TestStruct2
                {
                    A = 1,
                    B = true,
                    C = new TestStruct3 { A = 2, B = 1.5f }
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<TestStruct2>(json, static (string concreteReadInput, ref TestStruct2 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.A == deserialized.A && original.B == deserialized.B)
                    results.Add("✓ Test_TestStruct2 [JSON] - PASSED");
                else
                    results.Add("✗ Test_TestStruct2 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_TestStruct2 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test simple class.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SimpleClass(List<string> results)
        {
            try
            {
                var original = new SimpleClass
                {
                    Id = 1,
                    Name = "Test",
                    CreateTime = DateTime.Now
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SimpleClass>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleClass concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_SimpleClass - PASSED");
                else
                    results.Add("✗ Test_SimpleClass - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleClass - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SimpleClass
                {
                    Id = 1,
                    Name = "Test",
                    CreateTime = DateTime.Now
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleClass>(json, static (string concreteReadInput, ref SimpleClass concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_SimpleClass [JSON] - PASSED");
                else
                    results.Add("✗ Test_SimpleClass [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleClass [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test simple record struct.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SimpleRecordStruct(List<string> results)
        {
            try
            {
                var original = new SimpleRecordStruct(1, "Test", DateTime.Now);

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SimpleRecordStruct>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleRecordStruct concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_SimpleRecordStruct - PASSED");
                else
                    results.Add("✗ Test_SimpleRecordStruct - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecordStruct - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SimpleRecordStruct(1, "Test", DateTime.Now);

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleRecordStruct>(json, static (string concreteReadInput, ref SimpleRecordStruct concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_SimpleRecordStruct [JSON] - PASSED");
                else
                    results.Add("✗ Test_SimpleRecordStruct [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecordStruct [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test simple record struct2.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SimpleRecordStruct2(List<string> results)
        {
            try
            {
                var original = new SimpleRecordStruct2(1, DateTime.Now);

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SimpleRecordStruct2>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleRecordStruct2 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_SimpleRecordStruct2 - PASSED");
                else
                    results.Add("✗ Test_SimpleRecordStruct2 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecordStruct2 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SimpleRecordStruct2(1, DateTime.Now);

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleRecordStruct2>(json, static (string concreteReadInput, ref SimpleRecordStruct2 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_SimpleRecordStruct2 [JSON] - PASSED");
                else
                    results.Add("✗ Test_SimpleRecordStruct2 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecordStruct2 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test simple record struct2 generic.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SimpleRecordStruct2_Generic(List<string> results)
        {
            try
            {
                var original = new SimpleRecordStruct2<string>(1, "test data");

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SimpleRecordStruct2<string>>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleRecordStruct2<string> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Data == deserialized.Data)
                    results.Add("✓ Test_SimpleRecordStruct2_Generic - PASSED");
                else
                    results.Add("✗ Test_SimpleRecordStruct2_Generic - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecordStruct2_Generic - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SimpleRecordStruct2<string>(1, "test data");

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleRecordStruct2<string>>(json, static (string concreteReadInput, ref SimpleRecordStruct2<string> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Data == deserialized.Data)
                    results.Add("✓ Test_SimpleRecordStruct2_Generic [JSON] - PASSED");
                else
                    results.Add("✗ Test_SimpleRecordStruct2_Generic [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecordStruct2_Generic [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test simple record.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SimpleRecord(List<string> results)
        {
            try
            {
                var original = new SimpleRecord(1, "Test");

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SimpleRecord>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleRecord concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name)
                    results.Add("✓ Test_SimpleRecord - PASSED");
                else
                    results.Add("✗ Test_SimpleRecord - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecord - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SimpleRecord(1, "Test");

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleRecord>(json, static (string concreteReadInput, ref SimpleRecord concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name)
                    results.Add("✓ Test_SimpleRecord [JSON] - PASSED");
                else
                    results.Add("✗ Test_SimpleRecord [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecord [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test simple record2.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SimpleRecord2(List<string> results)
        {
            try
            {
                var original = new SimpleRecord2(1, "Test", DateTime.Now);

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SimpleRecord2>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleRecord2 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_SimpleRecord2 - PASSED");
                else
                    results.Add("✗ Test_SimpleRecord2 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecord2 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SimpleRecord2(1, "Test", DateTime.Now);

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleRecord2>(json, static (string concreteReadInput, ref SimpleRecord2 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_SimpleRecord2 [JSON] - PASSED");
                else
                    results.Add("✗ Test_SimpleRecord2 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecord2 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test simple record3.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SimpleRecord3(List<string> results)
        {
            try
            {
                var original = new SimpleRecord3(1, "Test", DateTime.Now)
                {
                    Flag = true,
                    Ignored = 999
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SimpleRecord3>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleRecord3 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime && original.Flag == deserialized.Flag)
                    results.Add("✓ Test_SimpleRecord3 - PASSED");
                else
                    results.Add("✗ Test_SimpleRecord3 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecord3 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SimpleRecord3(1, "Test", DateTime.Now)
                {
                    Flag = true,
                    Ignored = 999
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleRecord3>(json, static (string concreteReadInput, ref SimpleRecord3 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime && original.Flag == deserialized.Flag)
                    results.Add("✓ Test_SimpleRecord3 [JSON] - PASSED");
                else
                    results.Add("✗ Test_SimpleRecord3 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecord3 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test simple record4.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SimpleRecord4(List<string> results)
        {
            try
            {
                var original = new SimpleRecord4(1, "Test", DateTime.Now)
                {
                    Flag = true,
                    ShouldNotIgnore = 42
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SimpleRecord4>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleRecord4 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime && original.ShouldNotIgnore == deserialized.ShouldNotIgnore)
                    results.Add("✓ Test_SimpleRecord4 - PASSED");
                else
                    results.Add("✗ Test_SimpleRecord4 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecord4 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SimpleRecord4(1, "Test", DateTime.Now)
                {
                    Flag = true,
                    ShouldNotIgnore = 42
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleRecord4>(json, static (string concreteReadInput, ref SimpleRecord4 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime && original.ShouldNotIgnore == deserialized.ShouldNotIgnore)
                    results.Add("✓ Test_SimpleRecord4 [JSON] - PASSED");
                else
                    results.Add("✗ Test_SimpleRecord4 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecord4 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test simple record5.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SimpleRecord5(List<string> results)
        {
            try
            {
                var original = new SimpleRecord5(1, "Test", DateTime.Now)
                {
                    Flag = true,
                    ShouldNotIgnore = 42
                };

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SimpleRecord5>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleRecord5 concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.ShouldNotIgnore == deserialized.ShouldNotIgnore)
                    results.Add("✓ Test_SimpleRecord5 - PASSED");
                else
                    results.Add("✗ Test_SimpleRecord5 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecord5 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SimpleRecord5(1, "Test", DateTime.Now)
                {
                    Flag = true,
                    ShouldNotIgnore = 42
                };

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleRecord5>(json, static (string concreteReadInput, ref SimpleRecord5 concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.ShouldNotIgnore == deserialized.ShouldNotIgnore)
                    results.Add("✓ Test_SimpleRecord5 [JSON] - PASSED");
                else
                    results.Add("✗ Test_SimpleRecord5 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecord5 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test simple record6.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SimpleRecord6(List<string> results)
        {
            try
            {
                var original = new SimpleRecord6<int>(1, 42);

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SimpleRecord6<int>>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleRecord6<int> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Data == deserialized.Data)
                    results.Add("✓ Test_SimpleRecord6 - PASSED");
                else
                    results.Add("✗ Test_SimpleRecord6 - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecord6 - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SimpleRecord6<int>(1, 42);

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleRecord6<int>>(json, static (string concreteReadInput, ref SimpleRecord6<int> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Data == deserialized.Data)
                    results.Add("✓ Test_SimpleRecord6 [JSON] - PASSED");
                else
                    results.Add("✗ Test_SimpleRecord6 [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleRecord6 [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test simple struct.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SimpleStruct(List<string> results)
        {
            try
            {
                var original = new SimpleStruct(1, "Test", DateTime.Now);

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SimpleStruct>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleStruct concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_SimpleStruct - PASSED");
                else
                    results.Add("✗ Test_SimpleStruct - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleStruct - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SimpleStruct(1, "Test", DateTime.Now);

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleStruct>(json, static (string concreteReadInput, ref SimpleStruct concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_SimpleStruct [JSON] - PASSED");
                else
                    results.Add("✗ Test_SimpleStruct [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleStruct [JSON] - ERROR: {ex.Message}");
            }
        }

        /// <summary>Verifies test simple class with constructor.</summary>
        /// <param name="results">The results used by this operation.</param>
        static void Test_SimpleClassWithConstructor(List<string> results)
        {
            try
            {
                var original = new SimpleClassWithConstructor(1, "Test", DateTime.Now);

                var bytes = LuminPackSerializer.Serialize(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.Read<SimpleClassWithConstructor>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleClassWithConstructor concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_SimpleClassWithConstructor - PASSED");
                else
                    results.Add("✗ Test_SimpleClassWithConstructor - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleClassWithConstructor - ERROR: {ex.Message}");
            }

            // JSON Test
            try
            {
                var original = new SimpleClassWithConstructor(1, "Test", DateTime.Now);

                var json = LuminPackSerializer.SerializeJson(original);
                var deserialized = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleClassWithConstructor>(json, static (string concreteReadInput, ref SimpleClassWithConstructor concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

                if (original.Id == deserialized.Id && original.Name == deserialized.Name &&
                    original.CreateTime == deserialized.CreateTime)
                    results.Add("✓ Test_SimpleClassWithConstructor [JSON] - PASSED");
                else
                    results.Add("✗ Test_SimpleClassWithConstructor [JSON] - FAILED");
            }
            catch (Exception ex)
            {
                results.Add($"✗ Test_SimpleClassWithConstructor [JSON] - ERROR: {ex.Message}");
            }
        }

        // Helper methods for comparison
        /// <summary>Verifies lists equal.</summary>
        /// <param name="list1">The list1 used by this operation.</param>
        /// <param name="list2">The list2 used by this operation.</param>
        /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
        /// <returns>Whether the requested condition or operation succeeded.</returns>
        static bool ListsEqual<T>(List<T> list1, List<T> list2)
        {
            if (list1 == null && list2 == null) return true;
            if (list1 == null || list2 == null) return false;
            if (list1.Count != list2.Count) return false;

            for (int i = 0; i < list1.Count; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(list1[i], list2[i]))
                    return false;
            }
            return true;
        }

        /// <summary>Verifies arrays equal.</summary>
        /// <param name="array1">The array1 used by this operation.</param>
        /// <param name="array2">The array2 used by this operation.</param>
        /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
        /// <returns>Whether the requested condition or operation succeeded.</returns>
        static bool ArraysEqual<T>(T[] array1, T[] array2)
        {
            if (array1 == null && array2 == null) return true;
            if (array1 == null || array2 == null) return false;
            if (array1.Length != array2.Length) return false;

            for (int i = 0; i < array1.Length; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(array1[i], array2[i]))
                    return false;
            }
            return true;
        }
    }
}
