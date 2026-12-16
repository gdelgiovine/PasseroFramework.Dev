using System;
using Microsoft.VisualBasic;
using Passero.Framework;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>Phase 16: non-replay of side effects on failed reflection.</summary>
public sealed class ReflectionExecutionSafetyTests
{
    private sealed class SideEffectTarget
    {
        public int MethodCalls { get; private set; }
        public int GetterCalls { get; private set; }
        public int SetterCalls { get; private set; }

        public void SaveThenFail()
        {
            MethodCalls++;
            throw new InvalidOperationException("method failure");
        }

        public string ReadThenFail
        {
            get
            {
                GetterCalls++;
                throw new InvalidOperationException("getter failure");
            }
        }

        public string WriteThenFail
        {
            set
            {
                SetterCalls++;
                throw new InvalidOperationException("setter failure");
            }
        }

        public string Echo(string value) => value;
    }

    [Fact]
    public void FailingMethodIsInvokedOnceAndOriginalExceptionIsPreserved()
    {
        var target = new SideEffectTarget();

        var error = Assert.Throws<InvalidOperationException>(() =>
            ReflectionHelper.CallByName(target, nameof(SideEffectTarget.SaveThenFail), CallType.Method));

        Assert.Equal("method failure", error.Message);
        Assert.Equal(1, target.MethodCalls);
    }

    [Fact]
    public void FailingGetterIsInvokedOnce()
    {
        var target = new SideEffectTarget();

        var error = Assert.Throws<InvalidOperationException>(() =>
            ReflectionHelper.CallByName(target, nameof(SideEffectTarget.ReadThenFail), CallType.Get));

        Assert.Equal("getter failure", error.Message);
        Assert.Equal(1, target.GetterCalls);
    }

    [Fact]
    public void FailingSetterIsInvokedOnce()
    {
        var target = new SideEffectTarget();

        var error = Assert.Throws<InvalidOperationException>(() =>
            ReflectionHelper.CallByName(target, nameof(SideEffectTarget.WriteThenFail), CallType.Set, "updated"));

        Assert.Equal("setter failure", error.Message);
        Assert.Equal(1, target.SetterCalls);
    }

    [Fact]
    public void SuccessfulInvocationStillWorksWithOptimizedReflection()
    {
        var target = new SideEffectTarget();

        Assert.Equal("hello",
            ReflectionHelper.CallByName(target, nameof(SideEffectTarget.Echo), CallType.Method, "hello"));
    }
}
