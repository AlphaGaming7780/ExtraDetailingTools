using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Colossal.Entities;
using Game.SceneFlow;
using System.Collections.Generic;
using System.Linq;
using ExtraLib;
using ExtraLib.Systems.UI;
using ExtraLib.ClassExtension;
using ExtraLib.Helpers;
using ExtraLib.Prefabs;

namespace ExtraDetailingTools
{
	internal static class EditEntities
	{
		private static bool? isAssetIconLibraryEnabled;
		public static bool IsAssetIconLibraryEnabled => isAssetIconLibraryEnabled ??= GameManager.instance.modManager.ListModsEnabled().Any(x => x.StartsWith("AssetIconLibrary,"));

		internal static void SetupEditEntities()
		{
			EntityQueryDesc surfaceEntityQueryDesc = new()
			{
				All = new[] { ComponentType.ReadOnly<SurfaceData>() },
				None = new[] { ComponentType.ReadOnly<PlaceholderObjectElement>() },
			};

			EntityQueryDesc decalsEntityQueryDesc = new()
			{
				All = new[] { ComponentType.ReadOnly<StaticObjectData>(), },
				Any = new[] { ComponentType.ReadOnly<SpawnableObjectData>(), ComponentType.ReadOnly<PlaceableObjectData>(), },
				None = new[] { ComponentType.ReadOnly<PlaceholderObjectElement>() },
			};

			// NetLaneData isn't required here so the query also returns the NetFencePrefab (NetFenceData),
			// the lane-only components below already restrict the rest to NetLanePrefab.
			EntityQueryDesc netLaneEntityQueryDesc = new()
			{
				Any = new[] {
					ComponentType.ReadOnly<LaneDeteriorationData>(),
					//ComponentType.ReadOnly<SpawnableObjectData>(),
					ComponentType.ReadOnly<SecondaryLaneData>(),
					ComponentType.ReadOnly<UtilityLaneData>(),
					//ComponentType.ReadOnly<NetLaneGeometryData>(),
					ComponentType.ReadOnly<NetFenceData>(),
				},
				None = new[] {
					ComponentType.ReadOnly<PlaceholderObjectElement>(),
					ComponentType.ReadOnly<TrackLaneData>(),
				},
			};

		//EntityQueryDesc brandEntityQueryDesc = new()
		//{
		//	All = [
		//		ComponentType.ReadOnly<BrandData>()
		//	]
		//};

		EL.AddOnEditEnities(new (OnEditSurfacesEntities, surfaceEntityQueryDesc));
		EL.AddOnEditEnities(new (OnEditDecalsEntities, decalsEntityQueryDesc));
		EL.AddOnEditEnities(new (OnEditNetLaneEntities, netLaneEntityQueryDesc));

		//ExtraLib.AddOnEditEnities(new(OnEditBrandEntity, brandEntityQueryDesc));
	}

	//private static void OnEditBrandEntity(NativeArray<Entity> entities)
	//{
	//	string list = "Possible values :";
	//	foreach (Entity entity in entities)
	//	{
	//		if (ExtraLib.m_PrefabSystem.TryGetPrefab(entity, out BrandPrefab prefab))
	//		{
	//			list += $" `{prefab.name}`,";
	//		}
	//	}
	//	EDT.Logger.Info(list);
	//}


		private static void OnEditSurfacesEntities(NativeArray<Entity> entities)
		{
			if (entities.Length == 0) return;

			UIAssetParentCategoryPrefab assetCat = PrefabsHelper.GetOrCreateUIAssetParentCategoryPrefab("Surfaces");

			foreach (Entity entity in entities)
			{
				if (EL.m_PrefabSystem.TryGetPrefab(entity, out SurfacePrefab prefab))
				{
					if (!prefab.isBuiltin || prefab.name == "Surface Area") continue;

					var prefabUI = prefab.GetComponent<UIObject>();
					if (prefabUI == null)
					{
						prefabUI = prefab.AddComponent<UIObject>();
						prefabUI.active = true;
						prefabUI.m_IsDebugObject = false;
						prefabUI.m_Icon = Icons.GetIcon(prefab);
						prefabUI.m_Priority = 1;
					}

					string catName = Surfaces.GetCatByRendererPriority(prefab.GetComponent<RenderedArea>() is null ? 0 : prefab.GetComponent<RenderedArea>().m_RendererPriority);
					PlaceInCategory(entity, prefabUI, PrefabsHelper.GetOrCreateUIAssetChildCategoryPrefab(assetCat, $"{catName} {assetCat.name}"), EDT.m_Settings.SurfacesPlacement);
				}
			}
		}

		private static void OnEditDecalsEntities(NativeArray<Entity> entities)
		{
			if (entities.Length == 0) return;
			UIAssetParentCategoryPrefab assetCat = PrefabsHelper.GetOrCreateUIAssetParentCategoryPrefab("Decals");

			foreach (Entity entity in entities)
			{
				if (EL.m_PrefabSystem.TryGetPrefab(entity, out StaticObjectPrefab prefab))
				{
					if (!prefab.isBuiltin) continue;

					if (!EL.m_EntityManager.HasBuffer<SubMesh>(entity)) continue;

					DynamicBuffer<SubMesh> subMeshes = EL.m_EntityManager.GetBuffer<SubMesh>(entity);

					if (subMeshes.Length < 1) continue;

					if (!EL.m_EntityManager.TryGetComponent(subMeshes.ElementAt(0).m_SubMesh, out MeshData component)) continue;
					else if (component.m_State != MeshFlags.Decal) continue;

					var prefabUI = prefab.GetComponent<UIObject>();
					if (prefabUI == null)
					{
						prefabUI = prefab.AddComponent<UIObject>();
						prefabUI.active = true;
						prefabUI.m_IsDebugObject = false;
						prefabUI.m_Icon = IsAssetIconLibraryEnabled ? "" : Icons.GetIcon(prefab);
						prefabUI.m_Priority = 1;
					}

					string catName = Decals.GetCatByDecalName(prefab.name);
					PlaceInCategory(entity, prefabUI, PrefabsHelper.GetOrCreateUIAssetChildCategoryPrefab(assetCat, $"{catName} {assetCat.name}"), EDT.m_Settings.DecalsPlacement);

                    // Patch 1.3.3 f1 rotation fix
                    if (!prefab.Has<PlaceableObject>())
                    {
                        PlaceableObject placeableObject = prefab.AddComponent<PlaceableObject>();
                        placeableObject.m_XPReward = 0;
                        placeableObject.m_ConstructionCost = 0;

						EL.m_EntityManager.AddOrSetComponentData(entity, default(PlaceableObjectData));
						placeableObject.Initialize(EL.m_EntityManager, entity);
                    }
				}
			}
		}

		private static void OnEditNetLaneEntities(NativeArray<Entity> entities)
		{
			if (entities.Length == 0) return;
			UIAssetParentCategoryPrefab assetCat = PrefabsHelper.GetOrCreateUIAssetParentCategoryPrefab("NetLanes");
			UIAssetChildCategoryPrefab fenceCat = PrefabsHelper.GetOrCreateUIAssetChildCategoryPrefab(assetCat, $"Fence {assetCat.name}");

			// First pass: the new NetFencePrefab.
			// - convertedFenceLanes: the lanes used by their pieces (NetPieceLanes), internal to the fence.
			// - netFenceNames: a converted fence keeps the name of its old NetLanePrefab (same Assets.NAME / DESCRIPTION),
			//   and nothing else links them (the pieces point to a new "<name>LaneXX" lane), so the old lane is found by name.
			HashSet<NetLanePrefab> convertedFenceLanes = new();
			HashSet<string> netFenceNames = new();

			foreach (Entity entity in entities)
			{
				if (!EL.m_EntityManager.HasComponent<NetFenceData>(entity)) continue;
				if (!EL.m_PrefabSystem.TryGetPrefab(entity, out NetFencePrefab prefab)) continue;

				CollectFenceLanes(prefab, convertedFenceLanes);
				netFenceNames.Add(prefab.name);

				var prefabUI = prefab.GetComponent<UIObject>();
				if (prefabUI == null)
				{
					prefabUI = prefab.AddComponent<UIObject>();
					prefabUI.active = true;
					prefabUI.m_IsDebugObject = false;
					prefabUI.m_Priority = 1;
				}

				// Keep the game's own icon when the fence already has one.
				if (string.IsNullOrEmpty(prefabUI.m_Icon) && !IsAssetIconLibraryEnabled) prefabUI.m_Icon = $"{Icons.COUIBaseLocation}/Icons/UIAssetCategoryPrefab/{fenceCat.name}.svg";

				PlaceInCategory(entity, prefabUI, fenceCat, EDT.m_Settings.NetLanesPlacement);
			}

			// Second pass: the old NetLanePrefab, minus the fence lanes that now have a NetFencePrefab.
			int hiddenByPiece = 0, hiddenByName = 0;
			foreach (Entity entity in entities)
			{
				if (!EL.m_EntityManager.HasComponent<NetLaneData>(entity)) continue;
				if (EL.m_EntityManager.HasComponent<UtilityLaneData>(entity) && EL.m_EntityManager.GetComponentData<UtilityLaneData>(entity).m_UtilityTypes != Game.Net.UtilityTypes.Fence) continue;
				if (!EL.m_EntityManager.HasComponent<NetLaneGeometryData>(entity)) continue;

				if (EL.m_PrefabSystem.TryGetPrefab(entity, out NetLanePrefab prefab))
				{
					if (convertedFenceLanes.Contains(prefab)) { hiddenByPiece++; continue; }
					if (netFenceNames.Contains(prefab.name) && prefab.GetComponent<UtilityLane>()?.m_UtilityType == Game.Net.UtilityTypes.Fence) { hiddenByName++; continue; }

					var prefabUI = prefab.GetComponent<UIObject>();
					if (prefabUI == null)
					{
						prefabUI = prefab.AddComponent<UIObject>();
						prefabUI.active = true;
						prefabUI.m_IsDebugObject = false;
						prefabUI.m_Icon = IsAssetIconLibraryEnabled ? "" : Icons.GetIcon(prefab);
						prefabUI.m_Priority = 1;
					}

					UIAssetChildCategoryPrefab laneCat;
					if (prefab.GetComponent<UtilityLane>()?.m_UtilityType == Game.Net.UtilityTypes.Fence) laneCat = fenceCat;
					else if (prefab.GetComponent<SecondaryLane>() != null && prefab.GetComponent<ThemeObject>() != null) laneCat = PrefabsHelper.GetOrCreateUIAssetChildCategoryPrefab(assetCat, $"RoadMarking {assetCat.name}");
					else laneCat = PrefabsHelper.GetOrCreateUIAssetChildCategoryPrefab(assetCat, $"Misc {assetCat.name}");
					if (!IsAssetIconLibraryEnabled) prefabUI.m_Icon = $"{Icons.COUIBaseLocation}/Icons/UIAssetCategoryPrefab/{laneCat.name}.svg";
					PlaceInCategory(entity, prefabUI, laneCat, EDT.m_Settings.NetLanesPlacement);
				}
			}

			EDT.Logger.Info($"NetFence: {netFenceNames.Count} NetFencePrefab, {convertedFenceLanes.Count} piece lanes, NetLanePrefab hidden: {hiddenByPiece} piece lanes, {hiddenByName} old fence lanes.");
		}

		/// <summary>
		/// Puts the asset in its Extra Assets Menu (EAM) category, following the setting of its type. An asset with no category in the game's
		/// menus (only shown by EDT) always goes to the EAM, whatever the setting.
		/// </summary>
		private static void PlaceInCategory(Entity entity, UIObject prefabUI, UIGroupPrefab category, VanillaAssetPlacement placement)
		{
			bool hasGameCategory = prefabUI.m_Group != null
				|| (EL.m_EntityManager.TryGetComponent(entity, out UIObjectData uiObjectData) && uiObjectData.m_Group != Entity.Null);

			if (hasGameCategory && placement == VanillaAssetPlacement.Keep) return;

			UIAssetPlacementMode mode = hasGameCategory && placement == VanillaAssetPlacement.Add ? UIAssetPlacementMode.Add : UIAssetPlacementMode.Replace;
			if (!UIAssetPlacement.PlaceAssetInCategory(entity, category, prefabUI.m_Priority, mode))
			{
				EDT.Logger.Warn($"Failed to put {EL.m_PrefabSystem.GetPrefabName(entity)} ({entity}) in the category {category?.name}.");
			}
		}

		// NetFencePrefab -> sections (+ sub-sections) -> pieces -> NetPieceLanes -> NetLanePrefab
		// These are the fence's own lanes (e.g. EU_FenceResidentialHigh01 -> EU_FenceResidentialHighLane01, no UtilityLane):
		// they only make sense inside the NetFence, so they are never added to the menu on their own.
		private static void CollectFenceLanes(NetGeometryPrefab prefab, HashSet<NetLanePrefab> lanes)
		{
			if (prefab.m_Sections == null) return;

			HashSet<NetSectionPrefab> visitedSections = new();
			foreach (NetSectionInfo sectionInfo in prefab.m_Sections) CollectFenceLanes(sectionInfo?.m_Section, lanes, visitedSections);
		}

		private static void CollectFenceLanes(NetSectionPrefab section, HashSet<NetLanePrefab> lanes, HashSet<NetSectionPrefab> visitedSections)
		{
			if (section == null || !visitedSections.Add(section)) return;

			if (section.m_SubSections != null)
			{
				foreach (NetSubSectionInfo subSectionInfo in section.m_SubSections) CollectFenceLanes(subSectionInfo?.m_Section, lanes, visitedSections);
			}

			if (section.m_Pieces == null) return;

			foreach (NetPieceInfo pieceInfo in section.m_Pieces)
			{
				NetPieceLanes pieceLanes = pieceInfo?.m_Piece?.GetComponent<NetPieceLanes>();
				if (pieceLanes?.m_Lanes == null) continue;

				foreach (NetLaneInfo laneInfo in pieceLanes.m_Lanes)
				{
					if (laneInfo?.m_Lane != null) lanes.Add(laneInfo.m_Lane);
				}
			}
		}
	}
}