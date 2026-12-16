using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Passero.Framework.Controls;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// Offline session-identity tests for the router used by Wisej 4.1.
/// A browser-hosted Wisej test remains a separate certification gate.
/// </summary>
public sealed class BarcodeSessionIsolationTests
{
    private static SerialBarcodeReader.BarcodeScannedEventArgs Scan(string value) =>
        new SerialBarcodeReader.BarcodeScannedEventArgs(value, value, null);

    [Fact]
    public void BroadcastDoesNotCrossSessionIdentity()
    {
        var router = new BarcodeSessionRouter();
        var alice = new object();
        var bob = new object();
        var aliceScans = 0;
        var bobScans = 0;
        router.Subscribe(alice, (_, __) => aliceScans++);
        router.Subscribe(bob, (_, __) => bobScans++);

        router.Raise(alice, null, Scan("A1"));
        Assert.Equal(1, aliceScans);
        Assert.Equal(0, bobScans);

        router.Raise(bob, null, Scan("B1"));
        Assert.Equal(1, aliceScans);
        Assert.Equal(1, bobScans);
    }

    [Fact]
    public void ExclusiveHandlerCannotReplaceAnotherSessionsExclusiveListener()
    {
        var router = new BarcodeSessionRouter();
        var alice = new object();
        var bob = new object();
        int aliceBroadcast = 0, bobBroadcast = 0;
        int aliceExclusive = 0, bobExclusive = 0;
        EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> aliceHandler =
            (_, __) => aliceExclusive++;
        EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> bobHandler =
            (_, __) => bobExclusive++;

        router.Subscribe(alice, (_, __) => aliceBroadcast++);
        router.Subscribe(bob, (_, __) => bobBroadcast++);
        router.AcquireExclusive(alice, aliceHandler);
        router.AcquireExclusive(bob, bobHandler);
        router.Raise(alice, null, Scan("A"));
        router.Raise(bob, null, Scan("B"));
        Assert.Equal(1, aliceExclusive);
        Assert.Equal(1, bobExclusive);
        Assert.Equal(0, aliceBroadcast);
        Assert.Equal(0, bobBroadcast);

        // Releasing another session's handler cannot change this session.
        router.ReleaseExclusive(bob, aliceHandler);
        router.Raise(bob, null, Scan("B2"));
        Assert.Equal(2, bobExclusive);

        router.ReleaseExclusive(alice, aliceHandler);
        router.Raise(alice, null, Scan("A2"));
        Assert.Equal(1, aliceBroadcast);
        Assert.Equal(1, aliceExclusive);
        Assert.Equal(0, bobBroadcast);
    }

    [Fact]
    public void RemovingOneSessionSubscriptionDoesNotRemoveTheOther()
    {
        var router = new BarcodeSessionRouter();
        var alice = new object();
        var bob = new object();
        int calls = 0;
        EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> handler =
            (_, __) => Interlocked.Increment(ref calls);

        router.Subscribe(alice, handler);
        router.Subscribe(bob, handler);
        router.Unsubscribe(alice, handler);
        router.Raise(alice, null, Scan("A"));
        router.Raise(bob, null, Scan("B"));

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ConcurrentDispatchesRemainIsolatedAndDeterministic()
    {
        var router = new BarcodeSessionRouter();
        var sessions = Enumerable.Range(0, 4).Select(_ => new object()).ToArray();
        var counts = new int[sessions.Length];
        for (int index = 0; index < sessions.Length; ++index)
        {
            int i = index;
            router.Subscribe(sessions[index], (_, __) => Interlocked.Increment(ref counts[i]));
        }

        await Task.WhenAll(sessions.Select((session, i) => Task.Run(() =>
        {
            for (int j = 0; j < 400; j++)
                router.Raise(session, null, Scan(i.ToString()));
        })));
        Assert.All(counts, count => Assert.Equal(400, count));
    }

    [Fact]
    public void MissingSessionIdentityFailsClosed()
    {
        var router = new BarcodeSessionRouter();
        Assert.Throws<InvalidOperationException>(() =>
            router.Raise(null, null, Scan("A")));
        Assert.Throws<InvalidOperationException>(() =>
            router.Subscribe(null, (_, __) => { }));
        Assert.Throws<InvalidOperationException>(() =>
            router.ReleaseExclusive(null, (_, __) => { }));
    }

    [Fact]
    public void HandlersCanUnsubscribeWhileReceivingScans()
    {
        var router = new BarcodeSessionRouter();
        var session = new object();
        int calls = 0;
        EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> handler = null;
        handler = (_, __) =>
        {
            calls++;
            router.Unsubscribe(session, handler);
        };
        router.Subscribe(session, handler);
        router.Raise(session, null, Scan("first"));
        router.Raise(session, null, Scan("second"));
        Assert.Equal(1, calls);
    }
}
