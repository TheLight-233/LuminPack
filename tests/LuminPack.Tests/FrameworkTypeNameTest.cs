#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using LuminPack;
using LuminPack.Code;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the exact type-name boundary independently of the caller's current value.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class FrameworkTypeNameTest
{
    /// <summary>Rotates framework names and verifies complete payload consumption on cache hits and misses.</summary>
    [Fact]
    public void FrameworkCandidatesKeepTheirExactNames()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return;
        Type[] types = [typeof(string), typeof(int), typeof(long), typeof(Guid), typeof(DayOfWeek), typeof(decimal),
            typeof(char), typeof(object), typeof(DateTime), typeof(byte), typeof(double), typeof(float), typeof(short),
            typeof(bool), typeof(uint), typeof(ulong), typeof(TimeSpan), typeof(Type)];
        Type destination = typeof(FrameworkTypeNameTest);
        for (int pass = 0; pass < 3; pass++)
        {
            foreach (var type in types)
            {
                string name = CanonicalName(type);
                string json = LuminPackSerializer.SerializeJson(type);
                Assert.Equal("\"" + name + "\"", json);
                var bytes = LuminPackSerializer.Serialize(type);
                Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref destination));
                Assert.Same(type, destination);
                LuminPackSerializer.DeserializeJson(json, ref destination);
                Assert.Same(type, destination);
                Assert.Same(type, LuminPackCoreTypeName.Match(name));
                string escaped = json.Replace("System.", "\\u0053ystem.", StringComparison.Ordinal);
                LuminPackSerializer.DeserializeJson<Type, LuminPackUtf8LengthOptions>(Encoding.UTF8.GetBytes(escaped), ref destination);
                Assert.Same(type, destination);
                Assert.Equal(bytes, LuminPackSerializer.Serialize(destination));
            }
        }
    }

    /// <summary>Excludes applications, element types, constructed generics and mismatched name/type pairs.</summary>
    [Fact]
    public void AHintCannotSubstituteAnotherResolution()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return;
        foreach (Type type in new[] { typeof(FrameworkTypeNameTest), typeof(int[,]), typeof(List<int>),
            typeof(Dictionary<string, List<int[]>>), typeof(string).MakeByRefType(), typeof(Uri) })
        {
            var bytes = LuminPackSerializer.Serialize(type);
            string json = LuminPackSerializer.SerializeJson(type);
            Assert.Same(type, LuminPackSerializer.Deserialize<Type>(bytes));
            Assert.Same(type, LuminPackSerializer.DeserializeJson<Type>(json));
            string name = System.Text.Json.JsonSerializer.Deserialize<string>(json)!;
            if (type.Assembly != typeof(object).Assembly || type.IsGenericType || type.HasElementType)
                Assert.Null(LuminPackCoreTypeName.Match(name));
        }
        string mismatch = "System.StaleName, " + typeof(object).Assembly.GetName().Name;
        LuminPackCoreTypeName.Remember(mismatch, typeof(string));
        LuminPackCoreTypeName.Remember(mismatch, new TypeDelegator(typeof(int)));
        Assert.Null(LuminPackCoreTypeName.Match(mismatch));
        Assert.Throws<TypeLoadException>(() => LuminPackSerializer.DeserializeJson<Type>("\"" + mismatch + "\""));
    }

    /// <summary>Contextual reflection always retains ordinary type resolution, even with a prior exact hit.</summary>
    [Fact]
    public void ContextualReflectionBypassesPriorHits()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return;
        string json = LuminPackSerializer.SerializeJson(typeof(string));
        string name = CanonicalName(typeof(string));
        Assert.Same(typeof(string), LuminPackSerializer.DeserializeJson<Type>(json));
        Assert.Same(typeof(string), LuminPackCoreTypeName.Match(name));
        using (AssemblyLoadContext.Default.EnterContextualReflection())
        {
            Assert.Null(LuminPackCoreTypeName.Match(name));
            Assert.Same(typeof(string), LuminPackSerializer.DeserializeJson<Type>(json));
        }
        Assert.Same(typeof(string), LuminPackCoreTypeName.Match(name));
    }

    /// <summary>Cache hits still validate bounds and null markers in binary and JSON.</summary>
    [Fact]
    public void TruncationAndNullRemainObservable()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return;
        Type type = typeof(string);
        byte[] binary = LuminPackSerializer.Serialize(type);
        Type result = LuminPackSerializer.Deserialize<Type>(binary);
        for (int i = 0; i < binary.Length; i++)
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(binary.AsSpan(0, i), ref result));
        Assert.Same(type, result);
        string json = LuminPackSerializer.SerializeJson(type);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(json.Substring(0, json.Length - 1), ref result));
        Assert.Same(type, result);
        LuminPackSerializer.DeserializeJson("null", ref result);
        Assert.Null(result);
        type = null!;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(type), ref result);
        Assert.Null(result);
    }

    /// <summary>Returns the shortened name of a simple framework type.</summary>
    /// <param name="type">The runtime type.</param>
    /// <returns>The expected name including its simple assembly identity.</returns>
    private static string CanonicalName(Type type) => type.FullName + ", " + type.Assembly.GetName().Name;
}
#endif
