using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Mafi;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core.Ports.Io;
using Mafi.Unity.Utils;
using Mafi.Unity.Ports.Io;

namespace TransportPortResourceDisplay {
    /// <summary>
    /// Extends the game's own port-highlight computation. Icons remain owned
    /// by IoPortsRenderer, so ClearPortsHighlight and request replacement keep
    /// their native lifetime and the native port arrows are left untouched.
    /// </summary>
    internal static class NativePortHighlightPatch {
        private const string RequestTypeName =
            "Mafi.Unity.Ports.Io.IoPortsRenderer+HighlightComputationRequest";

        private const string ResultsFieldName = "m_highlightResultsOnSim";

        private static readonly BindingFlags InstanceFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // The renderer keeps its highlight request alive between computations.
        // Remember exactly which specs this mod injected so they can be restored
        // when the native request is cleared or changes to another mode.
        private static readonly ConditionalWeakTable<object, RequestIconState> RequestStates =
            new ConditionalWeakTable<object, RequestIconState>();

        private sealed class RequestIconState {
            internal readonly Dictionary<IoPort, IconInjection> Injections =
                new Dictionary<IoPort, IconInjection>();
        }

        private sealed class IconInjection {
            internal readonly object OriginalSpec;
            internal readonly object InjectedSpec;

            internal IconInjection(object originalSpec, object injectedSpec) {
                OriginalSpec = originalSpec;
                InjectedSpec = injectedSpec;
            }
        }

        internal static void Install(Harmony harmony) {
            Type requestType = typeof(IoPortsRenderer).Assembly.GetType(RequestTypeName, true);
            MethodInfo original = requestType.GetMethod(
                "PerformComputationOnSim",
                InstanceFlags);

            if (original == null)
                throw new MissingMethodException(RequestTypeName, "PerformComputationOnSim");

            MethodInfo postfix = typeof(NativePortHighlightPatch).GetMethod(
                nameof(AfterHighlightComputation),
                BindingFlags.Static | BindingFlags.NonPublic);

            if (postfix == null)
                throw new MissingMethodException(typeof(NativePortHighlightPatch).FullName, nameof(AfterHighlightComputation));

            harmony.Patch(original, postfix: new HarmonyMethod(postfix));
            InstallMultiIconSpecCacheKeyPatch(harmony);
            PortResourceIconPositionPatch.Install(harmony);
            Log.Info("TransportPortResourceDisplay: native port-highlight hook installed.");
        }

        private static void AfterHighlightComputation(object __instance) {
            TransportPortResourceDisplayController controller =
                TransportPortResourceDisplayController.Current;

            if (controller == null || __instance == null)
                return;

            try {
                object activeRequest = ReadMember(__instance, "m_requestOnSim");
                bool shouldShowIcons = ReadMember(activeRequest, "Predicate") != null;

                // Always process the current result list. When the native request
                // is inactive, restore any specs previously injected by this mod.
                ReplaceNetworkPortIcons(__instance, controller, shouldShowIcons);
            } catch (Exception ex) {
                Log.Warning("TransportPortResourceDisplay: could not extend native port highlights: " + ex);
            }
        }

        private static void ReplaceNetworkPortIcons(
            object request,
            TransportPortResourceDisplayController controller,
            bool shouldShowIcons) {

            FieldInfo resultsField = request.GetType().GetField(ResultsFieldName, InstanceFlags);
            if (resultsField == null)
                throw new MissingFieldException(request.GetType().FullName, ResultsFieldName);

            object originalList = resultsField.GetValue(request);
            if (originalList == null)
                return;

            Type listType = originalList.GetType();
            Type pairType = listType.GetGenericArguments()[0];
            Type[] pairArguments = pairType.GetGenericArguments();
            Type portHighlightSpecType = pairArguments[1];

            ConstructorInfo listConstructor = listType.GetConstructor(Type.EmptyTypes);
            if (listConstructor == null)
                throw new MissingMethodException(listType.FullName, ".ctor()");

            object replacementList = listConstructor.Invoke(null);
            MethodInfo addMethod = FindAddMethod(listType, pairType);
            if (addMethod == null)
                throw new MissingMethodException(listType.FullName, "Add");

            RequestIconState state = RequestStates.GetValue(
                request, _ => new RequestIconState());
            var seenPorts = new HashSet<IoPort>();

            foreach (object pair in Enumerate(originalList)) {
                IoPort port = pairType.GetProperty("Key").GetValue(pair, null) as IoPort;
                object spec = pairType.GetProperty("Value").GetValue(pair, null);
                object replacementPair = pair;

                if (port != null) {
                    seenPorts.Add(port);
                    IconInjection previous;
                    bool hasPrevious = state.Injections.TryGetValue(port, out previous);
                    bool currentIsOurInjection = hasPrevious &&
                        IsInjectedSpec(spec, previous);

                    // If the native computation reused our prior spec, recover
                    // the untouched native spec before applying the current mode.
                    object nativeSpec = currentIsOurInjection
                        ? previous.OriginalSpec
                        : spec;

                    string iconPath;
                    bool isConflict;
                    if (shouldShowIcons &&
                        controller.TryGetIconPath(port, out iconPath, out isConflict)) {

                        MultiIconSpec iconSpec = new MultiIconSpec(
                            ImmutableArray.Create(iconPath),
                            isConflict ? ColorRgba.Red : ColorRgba.White);
                        object injectedSpec = CreateHighlightSpec(
                            portHighlightSpecType, nativeSpec, iconSpec, isConflict);
                        replacementPair = Activator.CreateInstance(
                            pairType, port, injectedSpec);
                        state.Injections[port] = new IconInjection(nativeSpec, injectedSpec);
                    } else if (currentIsOurInjection) {
                        // Restore the original native icon/arrow/highlight spec.
                        replacementPair = Activator.CreateInstance(
                            pairType, port, previous.OriginalSpec);
                        state.Injections.Remove(port);
                    } else if (hasPrevious) {
                        // The game supplied a fresh native spec; it supersedes
                        // the old injection and must not be overwritten on cleanup.
                        state.Injections.Remove(port);
                    }
                }

                addMethod.Invoke(replacementList, new[] { replacementPair });
            }

            // Drop stale bookkeeping for ports no longer present in this request.
            var stalePorts = new List<IoPort>();
            foreach (IoPort trackedPort in state.Injections.Keys) {
                if (!seenPorts.Contains(trackedPort))
                    stalePorts.Add(trackedPort);
            }
            foreach (IoPort stalePort in stalePorts)
                state.Injections.Remove(stalePort);

            resultsField.SetValue(request, replacementList);
        }

        private static bool IsInjectedSpec(object currentSpec, IconInjection injection) {
            if (ReferenceEquals(currentSpec, injection.InjectedSpec))
                return true;

            // PortHighlightSpec may be a value type and therefore boxed again
            // when read from the result pair. Compare its injected IconSpec too.
            object currentIcon = ReadMember(currentSpec, "IconSpec");
            object injectedIcon = ReadMember(injection.InjectedSpec, "IconSpec");
            return Equals(currentIcon, injectedIcon);
        }

        private static MethodInfo FindAddMethod(Type listType, Type itemType) {
            foreach (MethodInfo method in listType.GetMethods(InstanceFlags)) {
                if (method.Name != "Add")
                    continue;

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length == 1 && parameters[0].ParameterType == itemType)
                    return method;
            }

            return null;
        }

        private static IEnumerable Enumerate(object collection) {
            IEnumerable enumerable = collection as IEnumerable;
            if (enumerable != null)
                return enumerable;

            return EnumerateByPattern(collection);
        }

        private static IEnumerable EnumerateByPattern(object collection) {
            var values = new ArrayList();
            MethodInfo getEnumerator = collection.GetType().GetMethod("GetEnumerator", InstanceFlags);
            object enumerator = getEnumerator.Invoke(collection, null);
            Type enumeratorType = enumerator.GetType();
            MethodInfo moveNext = enumeratorType.GetMethod("MoveNext", InstanceFlags);
            PropertyInfo current = enumeratorType.GetProperty("Current", InstanceFlags);

            while ((bool)moveNext.Invoke(enumerator, null))
                values.Add(current.GetValue(enumerator, null));

            return values;
        }

        private static object CreateHighlightSpec(
            Type specType,
            object originalSpec,
            MultiIconSpec iconSpec,
            bool isConflict) {

            object highlightColor = ReadMember(originalSpec, "HighlightColor");

            object arrowSpec = ReadMember(originalSpec, "ArrowSpec");
            object activateCollider = ReadMember(originalSpec, "ActivatePortCollider");

            foreach (ConstructorInfo constructor in specType.GetConstructors(InstanceFlags)) {
                ParameterInfo[] parameters = constructor.GetParameters();
                if (parameters.Length != 4)
                    continue;

                return constructor.Invoke(new[] {
                    highlightColor,
                    arrowSpec,
                    (object)iconSpec,
                    activateCollider
                });
            }

            throw new MissingMethodException(specType.FullName, ".ctor(HighlightColor, ArrowSpec, IconSpec, ActivatePortCollider)");
        }

        // COI 0.7.3 MultiIconSpec equality/hash only include PrefabPaths,
        // even though IconProvider caches Materials by MultiIconSpec and each
        // Material also captures Color. Include Color in the cache key.
        private static void InstallMultiIconSpecCacheKeyPatch(Harmony harmony) {
            Type specType = typeof(MultiIconSpec);
            MethodInfo hashMethod = specType.GetMethod("GetHashCode", InstanceFlags, null, Type.EmptyTypes, null);
            MethodInfo equalsMethod = specType.GetMethod("Equals", InstanceFlags, null, new[] { specType }, null);
            if (hashMethod == null || equalsMethod == null)
                throw new MissingMethodException(specType.FullName, "GetHashCode/Equals(MultiIconSpec)");

            MethodInfo hashPrefix = typeof(NativePortHighlightPatch).GetMethod(nameof(MultiIconSpecGetHashCodePrefix), BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo equalsPrefix = typeof(NativePortHighlightPatch).GetMethod(nameof(MultiIconSpecEqualsPrefix), BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(hashMethod, prefix: new HarmonyMethod(hashPrefix));
            harmony.Patch(equalsMethod, prefix: new HarmonyMethod(equalsPrefix));
        }

        private static bool MultiIconSpecGetHashCodePrefix(ref MultiIconSpec __instance, ref int __result) {
            unchecked {
                int hash = 17;
                ImmutableArray<string> paths = __instance.PrefabPaths;
                for (int i = 0; i < paths.Length; i++)
                    hash = hash * 31 + (paths[i] == null ? 0 : paths[i].GetHashCode());
                __result = hash * 31 + __instance.Color.GetHashCode();
            }
            return false;
        }

        private static bool MultiIconSpecEqualsPrefix(ref MultiIconSpec __instance, MultiIconSpec other, ref bool __result) {
            if (!__instance.Color.Equals(other.Color)) {
                __result = false;
                return false;
            }
            ImmutableArray<string> left = __instance.PrefabPaths;
            ImmutableArray<string> right = other.PrefabPaths;
            if (left.Length != right.Length) {
                __result = false;
                return false;
            }
            for (int i = 0; i < left.Length; i++) {
                if (!String.Equals(left[i], right[i], StringComparison.Ordinal)) {
                    __result = false;
                    return false;
                }
            }
            __result = true;
            return false;
        }
        private static object ReadMember(object instance, string name) {
            if (instance == null)
                return null;

            Type type = instance.GetType();
            FieldInfo field = type.GetField(name, InstanceFlags);
            if (field != null)
                return field.GetValue(instance);

            PropertyInfo property = type.GetProperty(name, InstanceFlags);
            if (property != null)
                return property.GetValue(instance, null);

            throw new MissingMemberException(type.FullName, name);
        }
    }
}
