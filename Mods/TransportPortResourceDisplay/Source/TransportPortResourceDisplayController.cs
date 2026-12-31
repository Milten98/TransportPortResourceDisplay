using System;
using System.Collections.Generic;
using Mafi;
using Mafi.Core.Factory.Lifts;
using Mafi.Core.Factory.Sorters;
using Mafi.Core.Factory.Transports;
using Mafi.Core.Factory.Zippers;
using Mafi.Core.Ports;
using Mafi.Core.Ports.Io;
using Mafi.Core.Products;

namespace TransportPortResourceDisplay {
    /// <summary>
    /// Caches one resource icon path for each displayable port in a connected
    /// transport component. Connector and balancer entities are traversed as
    /// transparent routing nodes, but their native visuals are never replaced.
    /// </summary>
    internal sealed class TransportPortResourceDisplayController : IDisposable {
        internal const string WarningIconPath =
            "Assets/Unity/UserInterface/General/Warning128.png";

        private readonly IoPortsManager _portsManager;
        private readonly PortProductsResolver _productsResolver;
        private readonly Event<IoPort, IoPort> _connectionChangedEvent;

        private Dictionary<IoPort, string> _iconPaths =
            new Dictionary<IoPort, string>();

        private HashSet<IoPort> _conflictingPorts = new HashSet<IoPort>();

        internal static TransportPortResourceDisplayController Current { get; private set; }

        public TransportPortResourceDisplayController(
            IoPortsManager portsManager,
            PortProductsResolver productsResolver) {

            _portsManager = portsManager;
            _productsResolver = productsResolver;

            _connectionChangedEvent = _portsManager.PortConnectionChanged as Event<IoPort, IoPort>;
            if (_connectionChangedEvent == null)
                throw new InvalidOperationException(
                    "COI 0.7.3 IoPortsManager.PortConnectionChanged is not Event<IoPort, IoPort>.");

            Current = this;

            _connectionChangedEvent.AddNonSaveable(this, OnPortConnectionChanged);
            _portsManager.PortAdded += OnPortAdded;
            _portsManager.PortRemoved += OnPortRemoved;

            // The manager already contains ports restored from the loaded save.
            RebuildTopologySnapshot();
        }

        internal bool TryGetIconPath(IoPort port, out string iconPath, out bool isConflict) {
            isConflict = false;
            // Connectors and balancers keep the game's native port visuals.
            if (IsExcludedDisplayEntity(port.OwnerEntity)) {
                iconPath = null;
                return false;
            }

            if (_iconPaths.TryGetValue(port, out iconPath)) {
                isConflict = _conflictingPorts.Contains(port);
                return true;
            }

            if (IsNetworkEntity(port.OwnerEntity)) {
                iconPath = WarningIconPath;
                return true;
            }

            iconPath = null;
            return false;
        }

        private void OnPortConnectionChanged(IoPort ourPort, IoPort otherPort) {
            RebuildTopologySnapshot();
        }

        private void OnPortAdded(IoPort port) {
            RebuildTopologySnapshot();
        }

        private void OnPortRemoved(IoPort port) {
            RebuildTopologySnapshot();
        }

        private void RebuildTopologySnapshot() {
            try {
                Dictionary<IoPort, string> snapshot;
                HashSet<IoPort> conflicts;
                BuildTopologySnapshot(out snapshot, out conflicts);
                _iconPaths = snapshot;
                _conflictingPorts = conflicts;
            } catch (Exception ex) {
                Log.Warning("TransportPortResourceDisplay: topology refresh failed: " + ex);
            }
        }

        private void BuildTopologySnapshot(
            out Dictionary<IoPort, string> result,
            out HashSet<IoPort> conflictingPorts) {
            var networkEntities = new HashSet<IEntityWithPorts>();
            foreach (IoPort port in _portsManager.Ports) {
                if (IsNetworkEntity(port.OwnerEntity))
                    networkEntities.Add(port.OwnerEntity);
            }

            var visited = new HashSet<IEntityWithPorts>();
            result = new Dictionary<IoPort, string>();
            conflictingPorts = new HashSet<IoPort>();

            foreach (IEntityWithPorts start in networkEntities) {
                if (!visited.Add(start))
                    continue;

                // Only displayable transport entities receive mod icon results.
                // Zipper/MiniZipper are traversed but are deliberately omitted.
                var componentEntities = new List<IEntityWithPorts>();
                var terminalPorts = new HashSet<IoPort>();
                var queue = new Queue<IEntityWithPorts>();
                queue.Enqueue(start);

                while (queue.Count > 0) {
                    IEntityWithPorts current = queue.Dequeue();
                    if (IsNetworkEntity(current))
                        componentEntities.Add(current);

                    foreach (IoPort port in current.Ports) {
                        if (!port.IsConnected)
                            continue;

                        IoPort connectedPort = port.ConnectedPort.Value;
                        IEntityWithPorts connectedOwner = connectedPort.OwnerEntity;

                        // Transport segments, connectors and balancers are all
                        // traversed. Connectors/balancers are transparent routing
                        // nodes, not resource endpoints and not display targets.
                        if (IsNetworkTraversalEntity(connectedOwner)) {
                            if (visited.Add(connectedOwner))
                                queue.Enqueue(connectedOwner);
                        } else {
                            // Buildings, storages, stackers and other
                            // non-network endpoints remain native UI owners.
                            terminalPorts.Add(connectedPort);
                        }
                    }
                }

                bool isConflict;
                string componentIconPath = ResolveComponentIcon(terminalPorts, out isConflict);
                foreach (IEntityWithPorts entity in componentEntities) {
                    foreach (IoPort port in entity.Ports) {
                        result[port] = componentIconPath;
                        if (isConflict)
                            conflictingPorts.Add(port);
                    }
                }
            }
        }

        private string ResolveComponentIcon(HashSet<IoPort> terminalPorts, out bool isConflict) {
            isConflict = false;
            if (terminalPorts.Count == 0)
                return WarningIconPath;

            // Only connected output endpoints are resource suppliers.
            // Input endpoints describe what a receiver can accept; their full
            // recipe/product list must never be merged into the supply set.
            var sourceProducts = new HashSet<ProductProto>();
            var sourcePorts = new List<IoPort>();
            bool hasUnknownSource = false;

            foreach (IoPort terminalPort in terminalPorts) {
                if (!terminalPort.IsConnectedAsOutput)
                    continue;

                sourcePorts.Add(terminalPort);
                var products = _productsResolver.GetPortProducts(
                    terminalPort,
                    considerAllUnlockedRecipes: false,
                    fallbackToUnlockedIfNoRecipesAssigned: true);

                var endpointProducts = new HashSet<ProductProto>();
                foreach (ProductProto product in products) {
                    if (product != null)
                        endpointProducts.Add(product);
                }

                // Multiple possible products on one source are ambiguous,
                // not proof that two different resources are being supplied.
                if (endpointProducts.Count != 1) {
                    hasUnknownSource = true;
                    continue;
                }

                foreach (ProductProto product in endpointProducts)
                    sourceProducts.Add(product);
            }

            // If a network has no connected output endpoint at all, a single
            // unambiguous receiver resource can identify a one-way feed whose
            // upstream source is outside the currently resolvable endpoint set.
            // Never infer from a receiver that accepts multiple products.
            if (sourcePorts.Count == 0) {
                ProductProto receiverProduct;
                if (TryResolveSingleReceiverProduct(terminalPorts, out receiverProduct))
                    return String.IsNullOrEmpty(receiverProduct.Graphics.IconPath)
                        ? WarningIconPath
                        : receiverProduct.Graphics.IconPath;

                return WarningIconPath;
            }

            // A source with zero or multiple candidates remains unknown.
            if (hasUnknownSource || sourceProducts.Count == 0)
                return WarningIconPath;

            // Distinct, individually-resolved source ports carrying different
            // products are a confirmed network conflict.
            if (sourceProducts.Count > 1) {
                isConflict = true;
                return WarningIconPath;
            }

            ProductProto resolvedProduct = null;
            foreach (ProductProto product in sourceProducts)
                resolvedProduct = product;

            // Check receiver compatibility independently. A receiver may
            // accept several products; that is fine as long as it accepts the
            // one actually supplied by the source.
            foreach (IoPort terminalPort in terminalPorts) {
                if (terminalPort.IsConnectedAsOutput)
                    continue;

                var acceptedProducts = _productsResolver.GetPortProducts(
                    terminalPort,
                    considerAllUnlockedRecipes: false,
                    fallbackToUnlockedIfNoRecipesAssigned: true);

                bool hasKnownReceiverProducts = false;
                bool acceptsResolvedProduct = false;
                foreach (ProductProto acceptedProduct in acceptedProducts) {
                    if (acceptedProduct == null)
                        continue;

                    hasKnownReceiverProducts = true;
                    if (acceptedProduct.Equals(resolvedProduct))
                        acceptsResolvedProduct = true;
                }

                if (hasKnownReceiverProducts && !acceptsResolvedProduct) {
                    isConflict = true;
                    return WarningIconPath;
                }
            }

            if (String.IsNullOrEmpty(resolvedProduct.Graphics.IconPath))
                return WarningIconPath;

            return resolvedProduct.Graphics.IconPath;
        }

        private bool TryResolveSingleReceiverProduct(
            HashSet<IoPort> terminalPorts,
            out ProductProto resolvedProduct) {
            resolvedProduct = null;
            var receiverProducts = new HashSet<ProductProto>();
            bool foundReceiver = false;

            foreach (IoPort terminalPort in terminalPorts) {
                if (terminalPort.IsConnectedAsOutput)
                    continue;

                var products = _productsResolver.GetPortProducts(
                    terminalPort,
                    considerAllUnlockedRecipes: false,
                    fallbackToUnlockedIfNoRecipesAssigned: true);
                var endpointProducts = new HashSet<ProductProto>();
                foreach (ProductProto product in products) {
                    if (product != null)
                        endpointProducts.Add(product);
                }

                if (endpointProducts.Count != 1)
                    return false;

                foundReceiver = true;
                foreach (ProductProto product in endpointProducts)
                    receiverProducts.Add(product);

                if (receiverProducts.Count > 1)
                    return false;
            }

            if (!foundReceiver || receiverProducts.Count != 1)
                return false;

            foreach (ProductProto product in receiverProducts)
                resolvedProduct = product;
            return resolvedProduct != null;
        }

        /// <summary>
        /// COI 0.7.3 uses shared runtime entity classes for all four connector
        /// variants (MiniZipper) and all four distributor variants (Zipper).
        /// These entities are transparent during network traversal but retain
        /// their native port visuals and are never resource endpoints.
        /// Stacker remains a native endpoint with its own product resolver.
        /// </summary>
        private static bool IsExcludedDisplayEntity(IEntityWithPorts entity) {
            return entity is Zipper || entity is MiniZipper;
        }

        internal static bool IsNetworkEntity(IEntityWithPorts entity) {
            if (entity == null || IsExcludedDisplayEntity(entity))
                return false;

            return entity is Transport ||
                   entity is Lift ||
                   entity is Sorter;
        }

        private static bool IsNetworkTraversalEntity(IEntityWithPorts entity) {
            return entity != null &&
                   (IsNetworkEntity(entity) || IsExcludedDisplayEntity(entity));
        }

        public void Dispose() {
            _connectionChangedEvent.RemoveNonSaveable(this, OnPortConnectionChanged);
            _portsManager.PortAdded -= OnPortAdded;
            _portsManager.PortRemoved -= OnPortRemoved;

            if (ReferenceEquals(Current, this))
                Current = null;

            _iconPaths.Clear();
            _conflictingPorts.Clear();
        }
    }
}
