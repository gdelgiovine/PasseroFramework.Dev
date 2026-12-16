using System;
using System.Runtime.CompilerServices;

namespace Passero.Framework.Controls
{
    /// <summary>
    /// Per-Wisej-session event hub for barcode data. The event is still static
    /// for existing consumers, but subscriptions and exclusive ownership are
    /// resolved against the current Wisej.NET 4.1 application session.
    /// There is deliberately no process-global or thread-static fallback.
    /// </summary>
    public static class SerialBarcodeReaderHub
    {
        private static readonly BarcodeSessionRouter Router = new BarcodeSessionRouter();

        public static event EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> BarcodeScanned
        {
            add { Router.Subscribe(GetCurrentSession(), value); }
            remove { Router.Unsubscribe(GetCurrentSession(), value); }
        }

        /// <summary>
        /// Acquire exclusive delivery for the current Wisej session only.
        /// Like the previous API, this replaces the current exclusive handler,
        /// but it cannot replace a handler belonging to another session.
        /// </summary>
        public static void AcquireExclusive(EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> handler)
        {
            Router.AcquireExclusive(GetCurrentSession(), handler);
        }

        public static void ReleaseExclusive(EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> handler)
        {
            Router.ReleaseExclusive(GetCurrentSession(), handler);
        }

        /// <summary>Dispatch to listeners belonging to the publishing session.</summary>
        public static void RaiseBarcodeScanned(object sender, SerialBarcodeReader.BarcodeScannedEventArgs e)
        {
            Router.Raise(GetCurrentSession(), sender, e);
        }

        private static Wisej.Core.IWisejComponent GetCurrentSession()
        {
            // Application.Current is bound to a Wisej session, unlike a static
            // field or a thread ID. A background thread must explicitly enter
            // its application context with Application.Update/RunInContext.
            var current = Wisej.Web.Application.Current;
            if (current == null || current.IsDisposed)
                throw new InvalidOperationException(
                    "Barcode events require an active Wisej.NET 4.1 application session.");
            return current;
        }
    }

    /// <summary>
    /// Separate, testable isolation primitive. Keys are application-session
    /// object identities; CWT does not keep ended sessions alive.
    /// </summary>
    internal sealed class BarcodeSessionRouter
    {
        private readonly ConditionalWeakTable<object, BarcodeSessionListeners> _sessions =
            new ConditionalWeakTable<object, BarcodeSessionListeners>();

        private BarcodeSessionListeners Get(object session)
        {
            if (session == null)
                throw new InvalidOperationException("A session identity is required.");
            return _sessions.GetValue(session, _ => new BarcodeSessionListeners());
        }

        internal void Subscribe(object session, EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> handler)
        {
            Get(session).Subscribe(handler);
        }

        internal void Unsubscribe(object session, EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> handler)
        {
            Get(session).Unsubscribe(handler);
        }

        internal void AcquireExclusive(object session, EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> handler)
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));
            Get(session).AcquireExclusive(handler);
        }

        internal void ReleaseExclusive(object session, EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> handler)
        {
            Get(session).ReleaseExclusive(handler);
        }

        internal void Raise(object session, object sender, SerialBarcodeReader.BarcodeScannedEventArgs args)
        {
            Get(session).Raise(sender, args);
        }

        private sealed class BarcodeSessionListeners
        {
            private readonly object _gate = new object();
            private EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> _subscribers;
            private EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> _exclusive;

            internal void Subscribe(EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> handler)
            {
                lock (_gate)
                    _subscribers += handler;
            }

            internal void Unsubscribe(EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> handler)
            {
                lock (_gate)
                    _subscribers -= handler;
            }

            internal void AcquireExclusive(EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> handler)
            {
                lock (_gate)
                    _exclusive = handler;
            }

            internal void ReleaseExclusive(EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> handler)
            {
                lock (_gate)
                {
                    if (_exclusive == handler)
                        _exclusive = null;
                }
            }

            internal void Raise(object sender, SerialBarcodeReader.BarcodeScannedEventArgs args)
            {
                EventHandler<SerialBarcodeReader.BarcodeScannedEventArgs> recipient;
                lock (_gate)
                    recipient = _exclusive ?? _subscribers;
                // Invoke outside the lock so listeners can subscribe/unsubscribe.
                recipient?.Invoke(sender, args);
            }
        }
    }
}
