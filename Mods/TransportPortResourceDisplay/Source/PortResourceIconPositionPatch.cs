using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Mafi;
using Mafi.Unity.Ports.Io;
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

        private static readonly HashSet<GameObject> ModIcons = new HashSet<GameObject>();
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
            ModIcons.Clear();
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
                ShowCalls++;
                string actualIconPath = GetSingleIconPath(__0);
                bool isInjected = NativePortHighlightPatch.IsInjectedIconPath(actualIconPath);
                GameObject icon = GetIconGameObject(__result);
                if (ShowCalls <= 24) {
                    Log.Info("TransportPortResourceDisplay: ShowHighlight diagnostic; call=" + ShowCalls +
                        ", path=" + (actualIconPath ?? "<none>") + ", injected=" + isInjected +
                        ", icon=" + (icon == null ? "<null>" : icon.name) +
                        ", direction=" + __2.DirectionIndex +
                        ", portType=" + ReadPortType(__result) +
                        ", geometry={" + DescribeIconGeometry(icon) + "}.");
                }
                if (!isInjected || icon == null)
                    return;

                ModIcons.Add(icon);
                ApplyPosition(icon, __1, __2.DirectionIndex);
            } catch (Exception ex) {
                Log.Warning("TransportPortResourceDisplay: could not position resource icon: " + ex);
            }
        }

        private static void AfterUpdateHighlight(PortHighlightData __0, Vector3 __1, Direction903d __2) {
            try {
                UpdateCalls++;
                GameObject icon = GetIconGameObject(__0);
                bool tracked = icon != null && ModIcons.Contains(icon);
                if (UpdateCalls <= 24) {
                    Log.Info("TransportPortResourceDisplay: UpdateHighlight diagnostic; call=" + UpdateCalls +
                        ", tracked=" + tracked + ", icon=" + (icon == null ? "<null>" : icon.name) +
                        ", trackedCount=" + ModIcons.Count + ", direction=" + __2.DirectionIndex +
                        ", prePosition=" + (icon == null ? "<null>" : icon.transform.localPosition.ToString()) + ".");
                }
                if (!tracked)
                    return;

                ApplyPosition(icon, __1, __2.DirectionIndex);
            } catch (Exception ex) {
                Log.Warning("TransportPortResourceDisplay: could not update resource icon position: " + ex);
            }
        }

        private static void ApplyPosition(GameObject icon, Vector3 portPosition, int directionIndex) {
            Vector3 position = GetResourceIconPosition(icon, portPosition, directionIndex);
            icon.transform.localPosition = position;

            if (PositionLogs < 12) {
                PositionLogs++;
                Log.Info("TransportPortResourceDisplay: applied resource icon position " +
                    position + " for port direction " + directionIndex +
                    ", localMinZ=" + GetIconLocalMinZ(icon) + ".");
            }
        }

        private static void BeforeReturnIconToPool(ref GameObject iconGo) {
            if (iconGo != null)
                ModIcons.Remove(iconGo);
        }

        private static Vector3 GetResourceIconPosition(GameObject icon, Vector3 portPosition, int directionIndex) {
            if (directionIndex < 0 ||
                directionIndex >= NativeArrowOffsets.Length)
                throw new ArgumentOutOfRangeException(nameof(directionIndex));

            Vector3 arrowOffset = NativeArrowOffsets[directionIndex];

            // Horizontal ports (directions 0, 1, 3, 4): place the icon at 2 x 0.9 = 1.8 units
            // from the port along the native arrow direction. Then align
            // the bottom of the icon's rendered geometry with the arrow's
            // height. This compensates for the prefab's own pivot/height.
            if (directionIndex == 0 || directionIndex == 1 || directionIndex == 3 || directionIndex == 4) {
                Vector3 position = portPosition + arrowOffset * 2f;
                position.z = portPosition.z + arrowOffset.z - GetIconLocalMinZ(icon);
                return position;
            }

            // Vertical-facing ports use the same 1.8-unit outward distance.
            // There is no separate vertical axis on which to lower the icon:
            // the port's outward direction is itself vertical.
            return portPosition + arrowOffset * 2f;
        }

        private static string ReadPortType(PortHighlightData data) {
            try {
                object value = data.GetType().GetProperty("PortType", InstanceFlags)?.GetValue(data, null);
                return value == null ? "<unknown>" : value.ToString();
            } catch {
                return "<unavailable>";
            }
        }

        private static string DescribeIconGeometry(GameObject icon) {
            if (icon == null)
                return "<null>";
            var result = new StringBuilder();
            Component[] components = icon.GetComponentsInChildren<Component>(true);
            int described = 0;
            foreach (Component component in components) {
                if (component == null)
                    continue;
                if (described >= 16) {
                    result.Append("...");
                    break;
                }
                described++;
                result.Append(component.GetType().Name);
                if (component is Renderer renderer) {
                    Bounds b = renderer.localBounds;
                    result.Append("[enabled=").Append(renderer.enabled)
                        .Append(",localBounds=").Append(b)
                        .Append(",parentLocalZ=").Append(GetRendererMinParentLocalZ(renderer, icon.transform.parent))
                        .Append("]");
                } else if (component is MeshFilter meshFilter && meshFilter.sharedMesh != null) {
                    result.Append("[meshBounds=").Append(meshFilter.sharedMesh.bounds).Append("]");
                } else if (component is SpriteRenderer spriteRenderer && spriteRenderer.sprite != null) {
                    result.Append("[spriteBounds=").Append(spriteRenderer.sprite.bounds).Append("]");
                }
                result.Append(";");
            }
            return result.ToString();
        }

        private static float GetRendererMinParentLocalZ(Renderer renderer, Transform parent) {
            Bounds bounds = renderer.localBounds;
            Vector3 min = bounds.min;
            Vector3 max = bounds.max;
            float result = Single.PositiveInfinity;
            for (int x = 0; x < 2; x++) {
                for (int y = 0; y < 2; y++) {
                    for (int z = 0; z < 2; z++) {
                        Vector3 corner = new Vector3(
                            x == 0 ? min.x : max.x,
                            y == 0 ? min.y : max.y,
                            z == 0 ? min.z : max.z);
                        float localZ = parent == null ? renderer.transform.TransformPoint(corner).z : parent.InverseTransformPoint(renderer.transform.TransformPoint(corner)).z;
                        if (localZ < result)
                            result = localZ;
                    }
                }
            }
            return Single.IsInfinity(result) ? 0f : result;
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

                // Measure the rendered corners in the parent port-chunk coordinate system.
                // The icon quad is rotated to face its port; measuring in the
                // icon root local space cancels that rotation and reports zero
                // vertical extent even though the quad has a visible height.
                // Renderer.bounds is a world-space AABB, so transform the eight
                // localBounds corners directly into the parent coordinate frame.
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