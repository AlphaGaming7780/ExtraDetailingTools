
using Colossal.Entities;
using Game;
using Game.Areas;
using Game.Buildings;
using Game.Common;
using Game.UI.InGame;
using HarmonyLib;
using Unity.Entities;

namespace ExtraDetailingTools.Patches
{
	internal class ActionsSectionPatch
	{
		[HarmonyPatch(typeof(ActionsSection), "OnProcess")]
		public class OnProcess
		{
			public static void Postfix(ActionsSection __instance)
			{
				Traverse traverse = Traverse.Create(__instance);

				Entity selectedEntity = traverse.Property("selectedEntity").GetValue<Entity>();

				// Keeps the vanilla cases (districts, service upgrades, lines) and adds the static objects placed on their own
				// (buildings, props, trees, decals). The other entities (citizens, vehicles, nets...) need more than a Deleted tag.
				if (traverse.Property("deletable").GetValue<bool>()) return;

				EntityManager entityManager = __instance.EntityManager;
				bool isStandaloneStaticObject = entityManager.HasComponent<Game.Objects.Object>(selectedEntity)
					&& entityManager.HasComponent<Game.Objects.Static>(selectedEntity)
					&& !entityManager.HasComponent<Owner>(selectedEntity);

				traverse.Property("deletable").SetValue(isStandaloneStaticObject);
            }
		}

        [HarmonyPatch(typeof(ActionsSection), "OnDelete")]
        public class OnDelete
        {
            public static void Postfix(ActionsSection __instance)
            {
                Traverse traverse = Traverse.Create(__instance);

				Entity selectedEntity = traverse.Property("selectedEntity").GetValue<Entity>();

                if (!__instance.EntityManager.Exists(selectedEntity))
					return;
                
                EndFrameBarrier m_EndFrameBarrier = traverse.Field("m_EndFrameBarrier").GetValue<EndFrameBarrier>();

                EntityCommandBuffer entityCommandBuffer = m_EndFrameBarrier.CreateCommandBuffer();

				// The game deletes the upgrades of a deleted building, but not the sub-areas of the upgrades placed apart from it.
				if (__instance.EntityManager.TryGetBuffer<InstalledUpgrade>(selectedEntity, true, out var installedUpgradeBuffer))
				{
                    foreach (var upgrade in installedUpgradeBuffer)
                    {
                        if (!__instance.EntityManager.TryGetBuffer<SubArea>(upgrade.m_Upgrade, true, out var subAreaBuffer))
                            continue;

                        foreach (SubArea subArea in subAreaBuffer)
                        {
                            entityCommandBuffer.AddComponent<Deleted>(subArea.m_Area);
                        }
                    }
                }
            }
        }
    }
}