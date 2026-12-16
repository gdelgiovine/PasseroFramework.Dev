using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Microsoft.VisualBasic;
using Passero.Framework;
using Xunit;

namespace Passero.Framework.Model.Tests;

public sealed class ReflectionBindingAndCacheTests
{
    public sealed class Target
    {
        public string Value { get; set; } = "initial";
        public int Count { get; private set; }

        // Deliberately put the broad overload first. The old reflection
        // order/arity-based implementation could select it for string/int.
        public string Pick(object value) => "object";
        public string Pick(string value) => "string";
        public string Pick(int value) => "int";
        public string Pick(double value) => "double";

        public string Pair(object a, object b) => "object";
        public string Pair(string a, int b) => "exact";
        public string Pair(int a, string b) => "reverse";

        public string Ambiguous(IComparable value) { Count++; return "comparable"; }
        public string Ambiguous(IFormattable value) { Count++; return "formattable"; }

        public string Widen(long value) => "long:" + value;
        public string Widen(double value) => "double:" + value;
        public string Optional(string value, int times = 2) => string.Concat(Enumerable.Repeat(value, times));
        public string Many(params string[] values) => string.Join("|", values);
        public string Generic<T>(T value) => typeof(T).Name;
        public string NullableValue(int? value) => value.HasValue ? value.Value.ToString() : "null";
        public string ReferenceOnly(object value) => value?.GetType().Name ?? "null";
        public int Number { get; set; }
        public string this[int index]
        {
            get => Value + index;
            set => Value = value + index;
        }

        public void Increment(ref int value) { Count++; value++; }
        public void Fail(string value) { Count++; throw new ArgumentException("target failure"); }
        public void Fail(object value) { Count++; throw new InvalidOperationException("wrong overload"); }
        public void OptionalFailure(string value, int count = 1) { Count++; throw new InvalidOperationException("fallback target failure"); }
    }

    public class BaseTarget
    {
        public string Choose(string value) => "base";
    }

    public sealed class DerivedTarget : BaseTarget
    {
        public string Choose(object value) => "derived";
    }

    public sealed class CaseTarget
    {
        public string Match(string value) => "upper";
        public string match(int value) => "lower";
    }

    [Theory]
    [InlineData("text", "string")]
    [InlineData(42, "int")]
    [InlineData(1.25, "double")]
    public void ExactRuntimeTypeWinsOverBroadObjectOverload(object value, string expected)
    {
        var target = new Target();
        Assert.Equal(expected, ReflectionHelper.CallByName(target, nameof(Target.Pick), CallType.Method, value));
        Assert.Equal(expected, ReflectionHelper.CallByNameNC(target, nameof(Target.Pick), CallType.Method, value));
    }

    [Fact]
    public void CachedNameDoesNotCacheAnOverloadByArityOrFirstArgument()
    {
        var target = new Target();
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal("exact", ReflectionHelper.CallByName(target, nameof(Target.Pair), CallType.Method, "x", i));
            Assert.Equal("reverse", ReflectionHelper.CallByName(target, nameof(Target.Pair), CallType.Method, i, "x"));
            Assert.Equal("object", ReflectionHelper.CallByName(target, nameof(Target.Pair), CallType.Method, new object(), new object()));
        }
    }

    // Characterize the VB fallback rather than encoding an independent set of
    // conversion/optional/params/late-binding rules in Passero.
    private static void AssertSameResult(object baseline, object optimized, string name, CallType kind, params object[] args)
    {
        object? expected = null, actual = null;
        Exception? expectedError = Record.Exception(() => expected = ReflectionHelper.CallByNameNC(baseline, name, kind, (object[])args.Clone()));
        Exception? actualError = Record.Exception(() => actual = ReflectionHelper.CallByName(optimized, name, kind, (object[])args.Clone()));
        if (expectedError != null)
        {
            Assert.NotNull(actualError);
            Assert.Equal(expectedError.GetType(), actualError!.GetType());
        }
        else
        {
            Assert.Null(actualError);
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void ComplexBindingsAgreeWithLegacyVB()
    {
        AssertSameResult(new Target(), new Target(), nameof(Target.Widen), CallType.Method, (short)7);
        AssertSameResult(new Target(), new Target(), nameof(Target.Pick), CallType.Method, (short)7);
        AssertSameResult(new Target(), new Target(), nameof(Target.Pick), CallType.Method, 1.5f);
        AssertSameResult(new Target(), new Target(), nameof(Target.Optional), CallType.Method, "x");
        AssertSameResult(new Target(), new Target(), nameof(Target.Many), CallType.Method, "x", "y");
        AssertSameResult(new Target(), new Target(), nameof(Target.Many), CallType.Method, (object)new[] { "a", "b" });
        AssertSameResult(new Target(), new Target(), nameof(Target.Generic), CallType.Method, 7);
        AssertSameResult(new Target(), new Target(), nameof(Target.NullableValue), CallType.Method, 7);
        AssertSameResult(new Target(), new Target(), nameof(Target.Pick), CallType.Method, new object[] { null! });
        AssertSameResult(new Target(), new Target(), nameof(Target.NullableValue), CallType.Method, new object[] { null! });
        AssertSameResult(new Target(), new Target(), nameof(Target.ReferenceOnly), CallType.Method, new object[] { null! });
        AssertSameResult(new DerivedTarget(), new DerivedTarget(), nameof(DerivedTarget.Choose), CallType.Method, "x");
        AssertSameResult(new CaseTarget(), new CaseTarget(), "MATCH", CallType.Method, 7);
        AssertSameResult(new Target(), new Target(), "pick", CallType.Method, "x");
        AssertSameResult(new Target(), new Target(), "NotAMember", CallType.Method, 1);
    }

    [Fact]
    public void PropertyAccessAndConversionsPreserveLegacyBinding()
    {
        var baseline = new Target();
        var optimized = new Target();
        AssertSameResult(baseline, optimized, nameof(Target.Value), CallType.Get);
        AssertSameResult(baseline, optimized, nameof(Target.Value), CallType.Let, "updated");
        Assert.Equal(baseline.Value, optimized.Value);
        AssertSameResult(baseline, optimized, nameof(Target.Number), CallType.Set, "123");
        Assert.Equal(baseline.Number, optimized.Number);
        AssertSameResult(baseline, optimized, nameof(Target.Value), CallType.Set, new object[] { null! });
        Assert.Equal(baseline.Value, optimized.Value);
        AssertSameResult(baseline, optimized, "Item", CallType.Set, 2, "index");
        Assert.Equal(baseline.Value, optimized.Value);
        AssertSameResult(baseline, optimized, "Item", CallType.Get, 2);
    }

    [Fact]
    public void ByRefArgumentsAndSideEffectsMatchLegacy()
    {
        var baseline = new Target();
        var optimized = new Target();
        object[] oldArgs = { 12 };
        object[] newArgs = { 12 };
        ReflectionHelper.CallByNameNC(baseline, nameof(Target.Increment), CallType.Method, oldArgs);
        ReflectionHelper.CallByName(optimized, nameof(Target.Increment), CallType.Method, newArgs);
        Assert.Equal(oldArgs, newArgs);
        Assert.Equal(1, baseline.Count);
        Assert.Equal(1, optimized.Count);
    }

    [Fact]
    public void AmbiguousOverloadsUseLegacyBinderWithoutSpeculativeInvocation()
    {
        var baseline = new Target();
        var optimized = new Target();
        AssertSameResult(baseline, optimized, nameof(Target.Ambiguous), CallType.Method, 7);
        Assert.Equal(baseline.Count, optimized.Count);
        Assert.InRange(optimized.Count, 0, 1);
    }

    [Fact]
    public void MissingMemberNamesDoNotPopulatePositiveMetadataCache()
    {
        var target = new Target();
        ReflectionHelper.CallByName(target, nameof(Target.Value), CallType.Get);
        var cache = typeof(ReflectionHelper).GetField("_typeCache", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        object?[] lookup = { typeof(Target), null };
        Assert.True((bool)cache.GetType().GetMethod("TryGetValue")!.Invoke(cache, lookup)!);
        var members = lookup[1]!;
        var count = members.GetType().GetProperty("Count")!;
        int before = (int)count.GetValue(members)!;
        for (int i = 0; i < 32; i++)
            AssertSameResult(new Target(), target, "NotARealMember" + i, CallType.Method, 1);
        Assert.Equal(before, (int)count.GetValue(members)!);
    }

    [Fact]
    public void FailingExactOverloadIsNeverReplayed()
    {
        var target = new Target();
        var error = Assert.Throws<ArgumentException>(() => ReflectionHelper.CallByName(
            target, nameof(Target.Fail), CallType.Method, "x"));
        Assert.Equal("target failure", error.Message);
        Assert.Equal(1, target.Count);
    }

    [Fact]
    public void FailingFallbackIsNeverReplayed()
    {
        var baseline = new Target();
        var optimized = new Target();
        var expected = Record.Exception(() => ReflectionHelper.CallByNameNC(baseline, nameof(Target.OptionalFailure), CallType.Method, "x"));
        var actual = Record.Exception(() => ReflectionHelper.CallByName(optimized, nameof(Target.OptionalFailure), CallType.Method, "x"));
        Assert.NotNull(expected);
        Assert.NotNull(actual);
        Assert.Equal(expected!.GetType(), actual!.GetType());
        Assert.Equal(baseline.Count, optimized.Count);
        Assert.Equal(1, optimized.Count);
    }

    private static Type BuildSameNamedType(string assemblyName, string marker)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assemblyName), AssemblyBuilderAccess.RunAndCollect);
        var module = assembly.DefineDynamicModule("Main");
        var type = module.DefineType("Passero.Dynamic.SameName", TypeAttributes.Public | TypeAttributes.Class);
        var field = type.DefineField("_value", typeof(string), FieldAttributes.Private);
        var property = type.DefineProperty("Value", PropertyAttributes.None, typeof(string), Type.EmptyTypes);
        var getter = type.DefineMethod("get_Value", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
            typeof(string), Type.EmptyTypes);
        var il = getter.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Ret);
        var setter = type.DefineMethod("set_Value", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
            typeof(void), new[] { typeof(string) });
        il = setter.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, field);
        il.Emit(OpCodes.Ret);
        property.SetGetMethod(getter);
        property.SetSetMethod(setter);
        var method = type.DefineMethod("Marker", MethodAttributes.Public, typeof(string), Type.EmptyTypes);
        il = method.GetILGenerator();
        il.Emit(OpCodes.Ldstr, marker);
        il.Emit(OpCodes.Ret);
        return type.CreateType()!;
    }

    [Fact]
    public void SameFullNameEvenSameAssemblyDisplayNameCannotShareCachedMembers()
    {
        var firstType = BuildSameNamedType("Passero.Collision", "first");
        var secondType = BuildSameNamedType("Passero.Collision", "second");
        Assert.Equal(firstType.FullName, secondType.FullName);
        Assert.Equal(firstType.Assembly.FullName, secondType.Assembly.FullName);
        Assert.NotSame(firstType, secondType);
        var first = Activator.CreateInstance(firstType)!;
        var second = Activator.CreateInstance(secondType)!;

        // Warm both caches before checking results. A fallback masking a wrong
        // cached member would not satisfy the metadata identity assertion below.
        ReflectionHelper.CallByName(first, "Value", CallType.Set, "one");
        ReflectionHelper.CallByName(second, "Value", CallType.Set, "two");
        Assert.Equal("one", ReflectionHelper.CallByName(first, "Value", CallType.Get));
        Assert.Equal("two", ReflectionHelper.CallByName(second, "Value", CallType.Get));
        Assert.Equal("first", ReflectionHelper.CallByName(first, "Marker", CallType.Method));
        Assert.Equal("second", ReflectionHelper.CallByName(second, "Marker", CallType.Method));

        var cache = typeof(ReflectionHelper).GetField("_typeCache", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var tryGet = cache.GetType().GetMethod("TryGetValue")!;
        object?[] firstArgs = { firstType, null };
        object?[] secondArgs = { secondType, null };
        Assert.True((bool)tryGet.Invoke(cache, firstArgs)!);
        Assert.True((bool)tryGet.Invoke(cache, secondArgs)!);
        Assert.NotSame(firstArgs[1], secondArgs[1]);
    }

    [Fact]
    public void ConcurrentWarmupAndDispatchDoNotMixOverloadsOrTypes()
    {
        Parallel.For(0, 256, i =>
        {
            var target = new Target();
            Assert.Equal("string", ReflectionHelper.CallByName(target, nameof(Target.Pick), CallType.Method, "x"));
            Assert.Equal("int", ReflectionHelper.CallByName(target, nameof(Target.Pick), CallType.Method, i));
            ReflectionHelper.CallByName(target, nameof(Target.Value), CallType.Set, i.ToString());
            Assert.Equal(i.ToString(), ReflectionHelper.CallByName(target, nameof(Target.Value), CallType.Get));
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ExerciseCollectibleType()
    {
        var type = BuildSameNamedType("Passero.Collectible", "collectible");
        var instance = Activator.CreateInstance(type)!;
        ReflectionHelper.CallByName(instance, "Value", CallType.Set, "x");
        Assert.Equal("x", ReflectionHelper.CallByName(instance, "Value", CallType.Get));
        Assert.Equal("collectible", ReflectionHelper.CallByName(instance, "Marker", CallType.Method));
        return new WeakReference(type);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ExerciseCollectibleLoadContext()
    {
        var context = new AssemblyLoadContext("Passero.ReflectionBindingProbe", isCollectible: true);
        try
        {
            var assembly = context.LoadFromAssemblyPath(typeof(Target).Assembly.Location);
            var type = assembly.GetType(typeof(Target).FullName!, throwOnError: true)!;
            Assert.NotSame(typeof(Target), type);
            Assert.Equal(typeof(Target).AssemblyQualifiedName, type.AssemblyQualifiedName);
            var instance = Activator.CreateInstance(type)!;
            var defaultInstance = new Target();
            ReflectionHelper.CallByName(defaultInstance, nameof(Target.Value), CallType.Set, "default");
            ReflectionHelper.CallByName(instance, nameof(Target.Value), CallType.Set, "isolated");
            Assert.Equal("default", ReflectionHelper.CallByName(defaultInstance, nameof(Target.Value), CallType.Get));
            Assert.Equal("isolated", ReflectionHelper.CallByName(instance, nameof(Target.Value), CallType.Get));
            Assert.Equal("string", ReflectionHelper.CallByName(instance, nameof(Target.Pick), CallType.Method, "x"));
            return new WeakReference(context);
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void MetadataCacheDoesNotRootCollectibleAssemblyLoadContext()
    {
        // Separate reflection/JIT frames from the GC observation phase.
        WeakReference? weak = null;
        Exception? error = null;
        var worker = new System.Threading.Thread(() =>
        {
            try { weak = ExerciseCollectibleLoadContext(); }
            catch (Exception ex) { error = ex; }
        }) { IsBackground = true };
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(30)), "Collectible context worker did not finish.");
        if (error != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();

        Assert.NotNull(weak);
        // Allow a bounded real-time window for asynchronous unloading.
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (weak!.IsAlive && timeout.Elapsed < TimeSpan.FromSeconds(5))
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            if (weak.IsAlive)
                System.Threading.Thread.Sleep(25);
        }
        Assert.False(weak!.IsAlive, "Collectible AssemblyLoadContext remains rooted after worker exit and GC.");
    }

    [Fact]
    public void MetadataCacheDoesNotRootCollectibleTypes()
    {
        var weak = ExerciseCollectibleType();
        for (int i = 0; weak.IsAlive && i < 20; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(weak.IsAlive);
    }
}
