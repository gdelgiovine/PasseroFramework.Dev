using System;
using System.Collections.Generic;
namespace Passero.Framework.HttpHelper
{
    public sealed class PreWisejCommandRouter
    {
        private readonly Dictionary<string, IPreWisejCommandHandler> _handlers;

        public PreWisejCommandRouter(
            IDictionary<string, IPreWisejCommandHandler>? handlers = null)
        {
            _handlers = new Dictionary<string, IPreWisejCommandHandler>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["PING"] = new PingPreWisejCommandHandler()
            };

            if (handlers == null)
                return;

            foreach (var handler in handlers)
                _handlers[handler.Key] = handler.Value;
        }

        public bool TryGetDefinition(string path, out PreWisejCommandDefinition definition)
        {
            definition = null;

            if (IsWisejPath(path))
                return false;

            if (!TryResolveHandler(path, out var handler))
                return false;

            definition = handler.Definition;
            return true;
        }

        public bool TryHandle(
            PreWisejRequestData request,
            out PreWisejCommandResult result)
        {
            result = new PreWisejCommandResult();

            if (request == null || !TryResolveHandler(request.Path, out var handler))
                return false;

            return handler.TryHandle(request, out result);
        }

        private static bool IsWisejPath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return false;

            return path.StartsWith("/app.wx", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/wisej.wx", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/ws.wx", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/resource.wx", StringComparison.OrdinalIgnoreCase);
        }

        // Most-specific slash-delimited registered URL wins. A registered
        // "services/orders" also handles "services/orders/42" but not
        // "services/ordersX"; no fixed "/api" prefix is required.
        private bool TryResolveHandler(string path, out IPreWisejCommandHandler handler)
        {
            handler = null;
            if (string.IsNullOrWhiteSpace(path) || IsWisejPath(path))
                return false;

            string key = path.Trim('/');
            while (key.Length > 0)
            {
                if (_handlers.TryGetValue(key, out handler))
                    return true;

                int lastSlash = key.LastIndexOf('/');
                if (lastSlash < 0)
                    break;
                key = key.Substring(0, lastSlash);
            }
            return false;
        }

    }
}