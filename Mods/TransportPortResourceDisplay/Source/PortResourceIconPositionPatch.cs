using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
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
        private static readonly Vector3[] NativeIconOffsets = ReadOffsetArray("PORT_ICON_OFFSETS");
        private static readonly Vector3[] NativeArrowOffsets = ReadOffsetArray("PORT_ARROW_OFFSETS");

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
        }

        // COI 0.7.3 ShowHighlight signature:
        // ShowHighlight(PortHighlightSpec, Vector3, Direction903d, int, Option<IoPort>)
        // The port is the fifth argument; do not infer it from a separate renderer hook.
        private static void AfterShowHighlight(
            object __0,
            Vector3 __1,
            object __2,
            int __3,
            object __4,
            object __result) {

            try {
                if (__0 == null || __result == null)
                    return;

                // The fifth ShowHighlight argument is only an optional collider
                // port and is commonly empty. Identify mod icons by the exact
                // prefab path injected into PortHighlightSpec.IconSpec instead.
                string actualIconPath = GetSingleIconPath(__0);
                if (!NativePortHighlightPatch.IsInjectedIconPath(actualIconPath))
                    return;

                GameObject icon = GetIconGameObject(__result);
                if (icon == null)
                    return;

                ModIcons.Add(icon);
                icon.transform.localPosition = GetResourceIconPosition(__1, GetDirectionIndex(__2));
            } catch (Exception ex) {
                Log.Warning("TransportPortResourceDisplay: could not position resource icon: " + ex);
            }
        }

        private static void AfterUpdateHighlight(object __0, Vector3 __1, object __2) {
            try {
                if (__0 == null)
                    return;

                GameObject icon = GetIconGameObject(__0);
                if (icon == null || !ModIcons.Contains(icon))
                    return;

                icon.transform.localPosition = GetResourceIconPosition(__1, GetDirectionIndex(__2));
            } catch (Exception ex) {
                Log.Warning("TransportPortResourceDisplay: could not update resource icon position: " + ex);
            }
        }

        private static void BeforeReturnIconToPool(ref GameObject iconGo) {
            if (iconGo != null)
                ModIcons.Remove(iconGo);
        }

        private static int GetDirectionIndex(object direction) {
            return Convert.ToInt32(ReadMember(direction, "DirectionIndex"));
        }

        private static Vector3 GetResourceIconPosition(Vector3 portPosition, int directionIndex) {
            if (directionIndex < 0 ||
                directionIndex >= NativeIconOffsets.Length ||
                directionIndex >= NativeArrowOffsets.Length)
                throw new ArgumentOutOfRangeException(nameof(directionIndex));

            // Preserve the game's native icon elevation/lateral offset, then
            // move only the mod icon outward by the exact native arrow offset.
            // The native arrow itself remains rendered at its original position.
            return portPosition + NativeIconOffsets[directionIndex] + NativeArrowOffsets[directionIndex];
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

        private static string GetSingleIconPath(object highlightSpec) {
            // PortHighlightSpec.IconSpec is MultiIconSpec directly, not Option<MultiIconSpec>.
            object iconSpec = ReadMember(highlightSpec, "IconSpec");
            if (iconSpec == null)
                return null;

            // Some COI builds expose IconSpec as Option<MultiIconSpec>;
            // tolerate both that shape and a direct MultiIconSpec.
            object hasValue = TryReadMember(iconSpec, "HasValue");
            if (hasValue is bool) {
                if (!(bool)hasValue)
                    return null;
                iconSpec = ReadMember(iconSpec, "Value");
                if (iconSpec == null)
                    return null;
            }

            object paths = ReadMember(iconSpec, "PrefabPaths");
            IEnumerable enumerable = paths as IEnumerable;
            if (enumerable == null)
                return null;

            string result = null;
            foreach (object path in enumerable) {
                string value = path as string;
                if (String.IsNullOrEmpty(value))
                    continue;
                if (result != null)
                    return null;
                result = value;
            }
            return result;
        }

        private static GameObject GetIconGameObject(object highlightData) {
            object iconOption = ReadMember(highlightData, "IconGo");
            if (iconOption == null)
                return null;

            object hasValue = TryReadMember(iconOption, "HasValue");
            if (hasValue is bool) {
                if (!(bool)hasValue)
                    return null;
                iconOption = ReadMember(iconOption, "Value");
            }

            return iconOption as GameObject;
        }

        private static object TryReadMember(object instance, string name) {
            if (instance == null)
                return null;

            Type type = instance.GetType();
            FieldInfo field = type.GetField(name, InstanceFlags);
            if (field != null)
                return field.GetValue(instance);

            PropertyInfo property = type.GetProperty(name, InstanceFlags);
            return property == null ? null : property.GetValue(instance, null);
        }

        private static object ReadMember(object instance, string name) {
            object value = TryReadMember(instance, name);
            if (value != null)
                return value;

            throw new MissingMemberException(instance == null ? "<null>" : instance.GetType().FullName, name);
        }
    }
}