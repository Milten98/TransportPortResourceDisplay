using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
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

        // Publish a completed snapshot so the renderer can safely identify
        // only ports whose IconSpec was actually injected by this mod.
        private static volatile HashSet<IoPort> InjectedIconPorts = new HashSet<IoPort>();
        private static volatile HashSet<string> InjectedIconPaths = new HashSet<string>(StringComparer.Ordinal);

        internal static bool IsInjectedIconPort(IoPort port) {
            HashSet<IoPort> snapshot = InjectedIconPorts;
            return port != null && snapshot.Contains(port);
        }

        internal static bool IsInjectedIconPath(string path) {
            HashSet<string> snapshot = InjectedIconPaths;
            return !String.IsNullOrEmpty(path) && snapshot.Contains(path);
        }

        internal static void ResetInjectedIconPorts() {
            InjectedIconPorts = new HashSet<IoPort>();
            InjectedIconPaths = new HashSet<string>(StringComparer.Ordinal);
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
            Log.Info("TransportPortResourceDisplay: native port-highlight hook installed.");
        }

        private static void AfterHighlightComputation(object __instance) {
            TransportPortResourceDisplayController controller =
                TransportPortResourceDisplayController.Current;

            if (controller == null || __instance == null) {
                ResetInjectedIconPorts();
                return;
            }

            try {
                object activeRequest = ReadMember(__instance, "m_requestOnSim");
                if (ReadMember(activeRequest, "Predicate") == null) {
                    ResetInjectedIconPorts();
                    return;
                }

                ReplaceNetworkPortIcons(__instance, controller);
            } catch (Exception ex) {
                Log.Warning("TransportPortResourceDisplay: could not extend native port highlights: " + ex);
            }
        }

        private static void ReplaceNetworkPortIcons(
            object request,
            TransportPortResourceDisplayController controller) {

            FieldInfo resultsField = request.GetType().GetField(ResultsFieldName, InstanceFlags);
            if (resultsField == null)
                throw new MissingFieldException(request.GetType().FullName, ResultsFieldName);

            object originalList = resultsField.GetValue(request);
            if (originalList == null) {
                ResetInjectedIconPorts();
                return;
            }

            var injectedPorts = new HashSet<IoPort>();
            var injectedPaths = new HashSet<string>(StringComparer.Ordinal);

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

            foreach (object pair in Enumerate(originalList)) {
                IoPort port = pairType.GetProperty("Key").GetValue(pair, null) as IoPort;
                object spec = pairType.GetProperty("Value").GetValue(pair, null);
                object replacementPair = pair;

                string iconPath;
                bool isConflict;
                if (port != null &&
                    controller.TryGetIconPath(port, out iconPath, out isConflict) &&
                    !HasIconSpec(spec)) {

                    MultiIconSpec iconSpec = new MultiIconSpec(
                        ImmutableArray.Create(iconPath),
                        isConflict ? ColorRgba.Red : ColorRgba.White);
                    object replacementSpec = CreateHighlightSpec(
                        portHighlightSpecType, spec, iconSpec, isConflict);
                    replacementPair = Activator.CreateInstance(pairType, port, replacementSpec);
                    injectedPorts.Add(port);
                    injectedPaths.Add(iconPath);
                }

                addMethod.Invoke(replacementList, new[] { replacementPair });
            }

            resultsField.SetValue(request, replacementList);
            InjectedIconPorts = injectedPorts;
            InjectedIconPaths = injectedPaths;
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
        private static bool HasIconSpec(object highlightSpec) {
            object iconSpecOption = ReadMember(highlightSpec, "IconSpec");
            if (iconSpecOption == null)
                return false;

            // IconSpec is Option<MultiIconSpec>, a boxed value type.
            // The Option instance itself is not null when it represents None.
            object hasValue = ReadMember(iconSpecOption, "HasValue");
            return hasValue != null && Convert.ToBoolean(hasValue);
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
