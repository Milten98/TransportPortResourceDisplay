using System;
using HarmonyLib;
using Mafi;
using Mafi.Core.Game;
using Mafi.Core.Mods;
using Mafi.Core.Prototypes;
using Mafi.Unity.Ports.Io;

namespace TransportPortResourceDisplay {
    /// <summary>Legacy IMod entry point for Captain of Industry 0.7.3.</summary>
    public sealed class TransportPortResourceDisplayMod : IMod, IDisposable {
        private TransportPortResourceDisplayController _controller;
        private Harmony _harmony;

        public string Name { get { return "TransportPortResourceDisplay"; } }

        // Keep stable for patch releases: IMod.Version participates in the
        // legacy 0.7.3 terrain map-cache key.
        public int Version { get { return 1; } }

        public bool IsUiOnly { get { return false; } }
        public Option<IConfig> ModConfig { get { return Option<IConfig>.None; } }

        public void RegisterPrototypes(ProtoRegistrator registrator) { }

        public void RegisterDependencies(DependencyResolverBuilder depBuilder, ProtosDb protosDb, bool gameWasLoaded) { }

        public void EarlyInit(DependencyResolver resolver) { }

        public void Initialize(DependencyResolver resolver, bool gameWasLoaded) {
            try {
                _controller = new TransportPortResourceDisplayController(
                    resolver.Resolve<Mafi.Core.Ports.Io.IoPortsManager>(),
                    resolver.Resolve<Mafi.Core.Ports.Io.PortProductsResolver>());

                _harmony = new Harmony("Milten98.TransportPortResourceDisplay");
                NativePortHighlightPatch.Install(_harmony);
                try {
                    PortResourceIconPositionPatch.Install(_harmony);
                } catch (Exception positionEx) {
                    Log.Warning("TransportPortResourceDisplay: icon positioning hook unavailable; resource icons will keep native positions: " + positionEx);
                }

                Log.Info("TransportPortResourceDisplay: initialized for Captain of Industry 0.7.3.");
            } catch (Exception ex) {
                Log.Error("TransportPortResourceDisplay: initialization failed: " + ex);
                Dispose();
            }
        }

        public void Dispose() {
            PortResourceIconPositionPatch.Reset();
            NativePortHighlightPatch.ResetInjectedIconPorts();

            if (_harmony != null) {
                _harmony.UnpatchAll("Milten98.TransportPortResourceDisplay");
                _harmony = null;
            }

            if (_controller != null) {
                _controller.Dispose();
                _controller = null;
            }
        }
    }
}
