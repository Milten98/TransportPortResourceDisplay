using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Mafi;
using Mafi.Unity.Ports.Io;
using Mafi.Core.Ports.Io;
using Mafi.Unity.Utils;
using UnityEngine;

namespace TransportPortResourceDisplay {
    /// <summary>
    /// Repositions only icons injected by NativePortHighlightPatch. The
    /// game's native arrow and its own icon offsets are never modified.
    /// </summary>
    internal static class PortResourceIconPositionPatch {
        private static readonly BindingFlags InstanceFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Dictionary<GameObject, float> ModIconMinLocalZ = new Dictionary<GameObject, float>();
        private static readonly Vector3[] NativeArrowOffsets = ReadOffsetArray("PORT_ARROW_OFFSETS");
        private static int ShowCalls;
        private static int UpdateCalls;
        private static int PositionLogs;

        internal static void Install(Harmony harmony) {
            Type chunkType = typeof(IoPortsRenderer).GetNestedType(
                "PortsChunkBase",
                BindingFlags.NonPublic);
            if (chunkType == null)
                throw new TypeLoadException("IoPortsRenderer.PortsChunkBase");

            MethodInfo showHighlight = chunkType.GetMethod("ShowHighlight", InstanceFlags);
            MethodInfo updateHighlight = chunkType.GetMethod("UpdateHighlight", InstanceFlags);
            if (showHighlight == null || updateHighlight == null)
                throw new MissingMethodException(
                    chunkType.FullName,
                    "ShowHighlight/UpdateHighlight");

            MethodInfo afterShow = typeof(PortResourceIconPositionPatch).GetMethod(
                nameof(AfterShowHighlight), BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo afterUpdate = typeof(PortResourceIconPositionPatch).GetMethod(
                nameof(AfterUpdateHighlight), BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo beforeReturn = typeof(PortResourceIconPositionPatch).GetMethod(
                nameof(BeforeReturnIconToPool), BindingFlags.Static | BindingFlags.NonPublic);

            harmony.Patch(showHighlight, postfix: new HarmonyMethod(afterShow));
            harmony.Patch(updateHighlight, postfix: new HarmonyMethod(afterUpdate));

            MethodInfo returnIcon = typeof(IconProvider).GetMethod("ReturnIconToPool", InstanceFlags);
            if (returnIcon == null)
                throw new MissingMethodException(typeof(IconProvider).FullName, "ReturnIconToPool");
            harmony.Patch(returnIcon, prefix: new HarmonyMethod(beforeReturn));

            Log.Info("TransportPortResourceDisplay: mod resource icon positioning hook installed.");
        }

        internal static void Reset() {
            ModIconMinLocalZ.Clear();
            PositionLogs = 0;
            ShowCalls = 0;
            UpdateCalls = 0;
        }

        private static void AfterShowHighlight(
            PortHighlightSpec __0,
            Vector3 __1,
            Direction903d __2,
            int __3,
            object __4,
            PortHighlightData __result) {

            try {
                IoPort port = GetIoPortArgument(__4);
                bool isInjected = NativePortHighlightPatch.IsInjectedIconPort(port);
                GameObject icon = GetIconGameObject(__result);

                if (!isInjected || icon == null)
                    return;

                // Identify our icon by the exact port whose highlight spec we injected.
                // Prefab paths are shared with native buildings and are not a safe identity.
                float minLocalZ = GetIconLocalMinZ(icon);
                ModIconMinLocalZ[icon] = minLocalZ;
                ApplyPosition(icon, __1, __2.DirectionIndex, minLocalZ);
            } catch (Exception ex) {
                Log.Warning("TransportPortResourceDisplay: could not position resource icon: " + ex);
            }
        }

        private static void AfterUpdateHighlight(PortHighlightData __0, Vector3 __1, Direction903d __2) {
            try {
                GameObject icon = GetIconGameObject(__0);
                float minLocalZ;
                if (icon == null || !ModIconMinLocalZ.TryGetValue(icon, out minLocalZ))
                    return;

                // Keep the initial pivot-to-bottom correction. Re-measuring after the
                // renderer billboards the quad would make its Z extent camera-dependent.
                ApplyPosition(icon, __1, __2.DirectionIndex, minLocalZ);
            } catch (Exception ex) {
                Log.Warning("TransportPortResourceDisplay: could not update resource icon position: " + ex);
            }
        }

        private static void ApplyPosition(GameObject icon, Vector3 portPosition, int directionIndex, float minLocalZ) {
            Vector3 position = GetResourceIconPosition(portPosition, directionIndex, minLocalZ);
            icon.transform.localPosition = position;
        }

        private static void BeforeReturnIconToPool(ref GameObject iconGo) {
            if (iconGo != null)
                ModIconMinLocalZ.Remove(iconGo);
        }

        private static Vector3 GetResourceIconPosition(Vector3 portPosition, int directionIndex, float minLocalZ) {
            if (directionIndex < 0 ||
                directionIndex >= NativeArrowOffsets.Length)
                throw new ArgumentOutOfRangeException(nameof(directionIndex));

            Vector3 arrowOffset = NativeArrowOffsets[directionIndex];

            // The resource icon is placed 1.8 units outward from the port.
            // Cache the initial pivot-to-bottom correction once at creation;
            // do not recalculate it as the camera rotates the billboard.
            if (directionIndex == 0 || directionIndex == 1 || directionIndex == 3 || directionIndex == 4) {
                Vector3 position = portPosition + arrowOffset * 2f;
                position.z = portPosition.z + arrowOffset.z - minLocalZ;
                return position;
            }

            return portPosition + arrowOffset * 2f;
        }

        private static IoPort GetIoPortArgument(object portOption) {
            if (portOption == null)
                return null;

            IoPort directPort = portOption as IoPort;
            if (directPort != null)
                return directPort;

            object hasValue = ReadMember(portOption, "HasValue");
            if (hasValue == null || !Convert.ToBoolean(hasValue))
                return null;

            return ReadMember(portOption, "Value") as IoPort;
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

        private static float GetIconLocalMinZ(GameObject icon) {
            Renderer[] renderers = icon.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0)
                return 0f;

            Transform parent = icon.transform.parent;
            float minZ = Single.PositiveInfinity;
            bool found = false;

            foreach (Renderer renderer in renderers) {
                if (renderer == null || !renderer.enabled)
                    continue;

                Bounds bounds = renderer.localBounds;
                Vector3 min = bounds.min;
                Vector3 max = bounds.max;

                for (int x = 0; x < 2; x++) {
                    for (int y = 0; y < 2; y++) {
                        for (int z = 0; z < 2; z++) {
                            Vector3 corner = new Vector3(
                                x == 0 ? min.x : max.x,
                                y == 0 ? min.y : max.y,
                                z == 0 ? min.z : max.z);
                            Vector3 worldCorner = renderer.transform.TransformPoint(corner);
                            float localZ = parent == null
                                ? worldCorner.z - icon.transform.position.z
                                : parent.InverseTransformPoint(worldCorner).z - icon.transform.localPosition.z;
                            if (localZ < minZ)
                                minZ = localZ;
                            found = true;
                        }
                    }
                }
            }

            return found ? minZ : 0f;
        }

        private static GameObject GetIconGameObject(PortHighlightData highlightData) {
            return highlightData.IconGo.HasValue ? highlightData.IconGo.Value : null;
        }

        private static Vector3[] ReadOffsetArray(string fieldName) {
            FieldInfo field = typeof(IoPortsRenderer).GetField(
                fieldName,
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null)
                throw new MissingFieldException(typeof(IoPortsRenderer).FullName, fieldName);

            Vector3[] offsets = field.GetValue(null) as Vector3[];
            if (offsets == null || offsets.Length != 6)
                throw new InvalidOperationException("Unexpected " + fieldName + " layout.");

            return offsets;
        }

        private static string GetSingleIconPath(PortHighlightSpec highlightSpec) {
            if (!highlightSpec.IconSpec.HasValue)
                return null;

            var paths = highlightSpec.IconSpec.Value.PrefabPaths;
            return paths.Length == 1 ? paths[0] : null;
        }

        private static GameObject GetIconGameObject(PortHighlightData highlightData) {
            return highlightData.IconGo.HasValue ? highlightData.IconGo.Value : null;
        }
    }
}