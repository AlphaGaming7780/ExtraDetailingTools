using Game.Tools;
using HarmonyLib;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;

namespace ExtraDetailingTools.Patches
{
    // Line and Curve modes: the game never places the objects closer than 1x their size (math.max(1f, distance)), lower this limit.
    [HarmonyPatch]
    class ObjectToolDistancePatch
    {
        // Mirrored by kMinDistance in DistanceSection.tsx.
        private const float kMinDistance = 0.5f;

        public static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(ObjectToolSystem), "SnapControlPoint");
            yield return AccessTools.Method(typeof(ObjectToolSystem), "UpdateDefinitions");
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
            MethodInfo getDistance = AccessTools.PropertyGetter(typeof(ObjectToolSystem), nameof(ObjectToolSystem.distance));

            bool found = false;
            for (int i = 0; i + 2 < codes.Count; i++)
            {
                // 1f, this, get_distance
                if (!codes[i].LoadsConstant(1f) || codes[i + 1].opcode != OpCodes.Ldarg_0 || !codes[i + 2].Calls(getDistance)) continue;
                codes[i].operand = kMinDistance;
                found = true;
            }

            if (!found) EDT.Logger.Warn($"Minimum distance not found in ObjectToolSystem.{original.Name}, the game's limit is kept.");
            return codes;
        }
    }
}
