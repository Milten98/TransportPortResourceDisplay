using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Mafi;
using Mafi.Core.Ports.Io;
using Mafi.Unity.Ports.Io;
using Mafi.Unity.Utils;
using UnityEngine;

namespace TransportPortResourceDisplay {
    /// <summary>
    /// Repositions only icons injected by NativePortHighlightPatch. The
    /// game's native arrow and its own icon offsets are never modified.
    /// </summary>
    internal static class PortResourceIconPositionPatch {
        private const float NativeArrowOffset = 0.9f;
        private const float GapAfterNativeArrow = 0.9f;

        private static readonly BindingFlags InstanceFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly HashSet<GameObject> ModIcons = new HashSet<GameObject>();

        [ThreadStatic]
        private static IoPort CurrentPort;

        internal static void Install(Harmony harmony) {
            Type chunkType = typeof(IoPortsRenderer).GetNestedType(
                "PortsChunkBase",
                BindingFlags.NonPublic);
            if (chunkType == null)
                throw new TypeLoadException("IoPortsRenderer.PortsChunkBase");

            MethodInfo showHighlight = chunkType.GetMethod("ShowHighlight", InstanceFlags);
            MethodInfo updateHighlight = chunkType.GetMethod("UpdateHighlight", InstanceFlags);
            Type standardChunkType = typeof(IoPortsRenderer).GetNestedType(
                "PortsChunkStandard",
                BindingFlags.NonPublic);
            MethodInfo showAndRegister = standardChunkType == null
                ? null
                : standardChunkType.GetMethod("showAndRegisterHighlightForPort", InstanceFlags);

            if (showHighlight == null || updateHighlight == null || showAndRegister == null)
                throw new MissingMethodException(
                    chunkType.FullName,
                    "ShowHighlight/UpdateHighlight/showAndRegisterHighlightForPort");

            MethodInfo beforeRegister = typeof(PortResourceIconPositionPatch).GetMethod(
                nameof(BeforeShowAndRegisterHighlight), BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo afterRegister = typeof(PortResourceIconPositionPatch).GetMethod(
                nameof(AfterShowAndRegisterHighlight), BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo afterShow = typeof(PortResourceIconPositionPatch).GetMethod(
                nameof(AfterShowHighlight), BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo afterUpdate = typeof(PortResourceIconPositionPatch).GetMethod(
                nameof(AfterUpdateHighlight), BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo beforeReturn = typeof(PortResourceIconPositionPatch).GetMethod(
                nameof(BeforeReturnIconToPool), BindingFlags.Static | BindingFlags.NonPublic);

            harmony.Patch(showAndRegister,
                prefix: new HarmonyMethod(beforeRegister),
                postfix: new HarmonyMethod(afterRegister));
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
            CurrentPort = null;
        }

        private static void BeforeShowAndRegisterHighlight(object __0) {
            CurrentPort = __0 as IoPort;
        }

        private static void AfterShowAndRegisterHighlight() {
            CurrentPort = null;
        }

        private static void AfterShowHighlight(
            object __0,
            Vector3 __1,
            object __2,
            object __result) {

            IoPort port = CurrentPort;
            if (port == null || __0 == null || __result == null ||
                !NativePortHighlightPatch.IsInjectedIconPort(port))
                return;

            TransportPortResourceDisplayController controller =
                TransportPortResourceDisplayController.Current;
            if (controller == null)
                return;

            string expectedIconPath;
            bool isConflict;
            if (!controller.TryGetIconPath(port, out expectedIconPath, out isConflict))
                return;

            string actualIconPath = GetSingleIconPath(__0);
            if (!String.Equals(actualIconPath, expectedIconPath, StringComparison.Ordinal))
                return;

            GameObject icon = GetIconGameObject(__result);
            if (icon == null)
                return;

            ModIcons.Add(icon);
            icon.transform.localPosition = GetResourceIconPosition(__1, GetDirectionIndex(__2));
        }

        private static void AfterUpdateHighlight(object __0, Vector3 __1, object __2) {
            if (__0 == null)
                return;

            GameObject icon = GetIconGameObject(__0);
            if (icon == null || !ModIcons.Contains(icon))
                return;

            icon.transform.localPosition = GetResourceIconPosition(__1, GetDirectionIndex(__2));
        }

        private static void BeforeReturnIconToPool(ref GameObject iconGo) {
            if (iconGo != null)
                ModIcons.Remove(iconGo);
        }

        private static int GetDirectionIndex(object direction) {
            return Convert.ToInt32(ReadMember(direction, "DirectionIndex"));
        }

        private static Vector3 GetResourceIconPosition(Vector3 portPosition, int directionIndex) {
            return portPosition + GetOutwardDirection(directionIndex) *
                (NativeArrowOffset + GapAfterNativeArrow);
        }

        private static Vector3 GetOutwardDirection(int directionIndex) {
            switch (directionIndex) {
                case 0: return new Vector3(1f, 0f, 0f);
                case 1: return new Vector3(0f, 1f, 0f);
                case 2: return new Vector3(0f, 0f, 1f);
                case 3: return new Vector3(-1f, 0f, 0f);
                case 4: return new Vector3(0f, -1f, 0f);
                case 5: return new Vector3(0f, 0f, -1f);
                default: return Vector3.zero;
            }
        }

        private static string GetSingleIconPath(object highlightSpec) {
            object iconSpecOption = ReadMember(highlightSpec, "IconSpec");
            if (iconSpecOption == null || !(bool)ReadMember(iconSpecOption, "HasValue"))
                return null;

            object iconSpec = ReadMember(iconSpecOption, "Value");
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
            if (iconOption == null || !(bool)ReadMember(iconOption, "HasValue"))
                return null;
            return ReadMember(iconOption, "Value") as GameObject;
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