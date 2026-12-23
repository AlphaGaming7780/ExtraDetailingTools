using Colossal.Collections;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Transform = Game.Objects.Transform;

namespace ExtraDetailingTools.Snapping
{
    // Data read by the shared snap functions, as a SnapJob field passed by ref ([ReadOnly] is honored).
    public struct SnapContext
    {
        [ReadOnly] public ComponentLookup<Owner> m_OwnerData;
        [ReadOnly] public ComponentLookup<Hidden> m_HiddenData;
        [ReadOnly] public ComponentLookup<Transform> m_TransformData;
        [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefData;
        [ReadOnly] public ComponentLookup<ObjectGeometryData> m_ObjectGeometryData;
        [ReadOnly] public ComponentLookup<CollisionVolumeData> m_CollisionVolumeData;
        [ReadOnly] public ComponentLookup<PlaceableObjectData> m_PlaceableObjectData;
        [ReadOnly] public ComponentLookup<BuildingData> m_BuildingData;
        [ReadOnly] public ComponentLookup<MovingObjectData> m_MovingObjectData;
        [ReadOnly] public ComponentLookup<LocalTransformCache> m_LocalTransformCacheData;
        [ReadOnly] public ComponentLookup<Game.Buildings.ServiceUpgrade> m_ServiceUpgradeData;
        [ReadOnly] public ComponentLookup<Game.Common.Terrain> m_TerrainEntityData;
        [ReadOnly] public ComponentLookup<Game.Net.EdgeGeometry> m_EdgeGeometryData;
        [ReadOnly] public ComponentLookup<Game.Net.StartNodeGeometry> m_StartNodeGeometryData;
        [ReadOnly] public ComponentLookup<Game.Net.EndNodeGeometry> m_EndNodeGeometryData;
        [ReadOnly] public ComponentLookup<Game.Net.Composition> m_CompositionData;
        [ReadOnly] public ComponentLookup<NetCompositionData> m_PrefabCompositionData;
        [ReadOnly] public BufferLookup<NetCompositionPiece> m_PrefabCompositionPieces;
        [ReadOnly] public ComponentLookup<NetPieceData> m_PrefabNetPieceData;
        [ReadOnly] public ComponentLookup<NetData> m_PrefabNetData;
        [ReadOnly] public ComponentLookup<Game.Net.Curve> m_CurveData;
        [ReadOnly] public ComponentLookup<Game.Net.Edge> m_EdgeData;
        [ReadOnly] public BufferLookup<Game.Net.ConnectedEdge> m_ConnectedEdges;

        [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> m_ObjectSearchTree;
        [ReadOnly] public TerrainHeightData m_TerrainHeightData;
        [ReadOnly] public WaterSurfaceData<SurfaceWater> m_WaterSurfaceData;

        // dependencies: to combine with the job's input deps. Once scheduled, call AddReaders with the job handle.
        public static SnapContext Create(SystemBase system, TerrainSystem terrainSystem, WaterSystem waterSystem, SearchSystem objectSearchSystem, out JobHandle dependencies)
        {
            SnapContext context = new SnapContext
            {
                m_OwnerData = system.GetComponentLookup<Owner>(true),
                m_HiddenData = system.GetComponentLookup<Hidden>(true),
                m_TransformData = system.GetComponentLookup<Transform>(true),
                m_PrefabRefData = system.GetComponentLookup<PrefabRef>(true),
                m_ObjectGeometryData = system.GetComponentLookup<ObjectGeometryData>(true),
                m_CollisionVolumeData = system.GetComponentLookup<CollisionVolumeData>(true),
                m_PlaceableObjectData = system.GetComponentLookup<PlaceableObjectData>(true),
                m_BuildingData = system.GetComponentLookup<BuildingData>(true),
                m_MovingObjectData = system.GetComponentLookup<MovingObjectData>(true),
                m_LocalTransformCacheData = system.GetComponentLookup<LocalTransformCache>(true),
                m_ServiceUpgradeData = system.GetComponentLookup<Game.Buildings.ServiceUpgrade>(true),
                m_TerrainEntityData = system.GetComponentLookup<Game.Common.Terrain>(true),
                m_EdgeGeometryData = system.GetComponentLookup<Game.Net.EdgeGeometry>(true),
                m_StartNodeGeometryData = system.GetComponentLookup<Game.Net.StartNodeGeometry>(true),
                m_EndNodeGeometryData = system.GetComponentLookup<Game.Net.EndNodeGeometry>(true),
                m_CompositionData = system.GetComponentLookup<Game.Net.Composition>(true),
                m_PrefabCompositionData = system.GetComponentLookup<NetCompositionData>(true),
                m_PrefabCompositionPieces = system.GetBufferLookup<NetCompositionPiece>(true),
                m_PrefabNetPieceData = system.GetComponentLookup<NetPieceData>(true),
                m_PrefabNetData = system.GetComponentLookup<NetData>(true),
                m_CurveData = system.GetComponentLookup<Game.Net.Curve>(true),
                m_EdgeData = system.GetComponentLookup<Game.Net.Edge>(true),
                m_ConnectedEdges = system.GetBufferLookup<Game.Net.ConnectedEdge>(true),
                m_ObjectSearchTree = objectSearchSystem.GetStaticSearchTree(readOnly: true, out JobHandle searchTreeDeps),
                m_TerrainHeightData = terrainSystem.GetHeightData(),
                m_WaterSurfaceData = waterSystem.GetSurfaceData(out JobHandle waterDeps),
            };
            dependencies = JobHandle.CombineDependencies(searchTreeDeps, waterDeps);
            return context;
        }

        // Only what the Follow Roads functions read, to call them on the main thread (not usable as a job field).
        public static SnapContext CreateRoads(SystemBase system)
        {
            return new SnapContext
            {
                m_HiddenData = system.GetComponentLookup<Hidden>(true),
                m_PrefabRefData = system.GetComponentLookup<PrefabRef>(true),
                m_EdgeGeometryData = system.GetComponentLookup<Game.Net.EdgeGeometry>(true),
                m_CompositionData = system.GetComponentLookup<Game.Net.Composition>(true),
                m_PrefabCompositionData = system.GetComponentLookup<NetCompositionData>(true),
                m_PrefabCompositionPieces = system.GetBufferLookup<NetCompositionPiece>(true),
                m_PrefabNetPieceData = system.GetComponentLookup<NetPieceData>(true),
                m_PrefabNetData = system.GetComponentLookup<NetData>(true),
                m_CurveData = system.GetComponentLookup<Game.Net.Curve>(true),
                m_EdgeData = system.GetComponentLookup<Game.Net.Edge>(true),
                m_ConnectedEdges = system.GetBufferLookup<Game.Net.ConnectedEdge>(true),
            };
        }

        // Same readers as the vanilla ObjectToolSystem.SnapControlPoint (it doesn't register a terrain height reader).
        public static void AddReaders(WaterSystem waterSystem, SearchSystem objectSearchSystem, JobHandle jobHandle)
        {
            waterSystem.AddSurfaceReader(jobHandle);
            objectSearchSystem.AddStaticSearchTreeReader(jobHandle);
        }
    }
}
