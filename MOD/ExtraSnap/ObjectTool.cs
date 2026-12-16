using Colossal.Collections;
using Colossal.Entities;
using ExtraDetailingTools.Snapping;
using ExtraLib;
using Game;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using HarmonyLib;
using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using static ExtraDetailingTools.ExtraSnap.ObjectToolSystemExtraSnap;
using static Game.Tools.ObjectToolSystem;
using Colossal.Mathematics;
using Colossal.UI.Binding;


#if RELEASE
using Unity.Burst;
#endif


namespace ExtraDetailingTools.ExtraSnap
{
    public class ObjectToolSystemExtraSnap : ExtraSnapBase<ObjectToolSystem, ObjectToolExtraSnap>
    {
        [Flags]
        public enum ObjectToolExtraSnap : uint
        {
            None,
            ObjectSurface   = 1 << 0,
            Upright         = 1 << 1,
            ObjectSide      = 1 << 2,
            ALL             = uint.MaxValue,
        }

        // What the Object Surface raycast can hit. Filtered in the raycast, not after the hit.
        [Flags]
        public enum ObjectSurfaceTarget : uint
        {
            None,
            Objects         = 1 << 0,   // Props and buildings meshes.
            Decals          = 1 << 1,
            // 1 << 2: unused (was the building lots).
            Roads           = 1 << 3,   // Top of the roads.
            RoadWalls       = 1 << 4,   // Side walls of the raised roads (custom test, the raycast doesn't hit them).
            Pathways        = 1 << 5,
            Tracks          = 1 << 6,   // Train, tram and subway tracks.
            NetFences       = 1 << 7,   // Fences and hedges.
            Water           = 1 << 8,
            Default         = Objects | Roads | RoadWalls | NetFences,
        }

        // Net layers of the targets that are a net top.
        public static Game.Net.Layer GetTargetNetLayers(ObjectSurfaceTarget targets)
        {
            Game.Net.Layer layers = Game.Net.Layer.None;
            if ((targets & ObjectSurfaceTarget.Roads) != 0) layers |= Game.Net.Layer.Road | Game.Net.Layer.PublicTransportRoad;
            if ((targets & ObjectSurfaceTarget.Pathways) != 0) layers |= Game.Net.Layer.Pathway;
            if ((targets & ObjectSurfaceTarget.Tracks) != 0) layers |= Game.Net.Layer.TrainTrack | Game.Net.Layer.TramTrack | Game.Net.Layer.SubwayTrack;
            return layers;
        }

        readonly Traverse traverse;
        readonly WaterSystem m_WaterSystem;
        readonly TerrainSystem m_TerrainSystem;
        readonly SearchSystem m_ObjectSearchSystem;
        readonly Game.Net.SearchSystem m_NetSearchSystem;


        ObjectSideSnapMode m_ObjectSideSnapMode = ObjectSideSnapMode.FreeMove;
        // Object Side: the object keeps the height of the object it snaps to, instead of the terrain / surface one.
        bool m_ObjectSideFollowHeight;
        ObjectSurfaceTarget m_ObjectSurfaceTargets = ObjectSurfaceTarget.Default;


        // Trigger Bindings
        readonly TriggerBinding<ObjectSideSnapMode> m_ObjectSideSnap;
        readonly TriggerBinding<bool> m_ObjectSideFollowHeightBinding;
        readonly TriggerBinding<uint> m_ObjectSurfaceTargetsBinding;

        // Address of the tool persistent NativeReference<Rotation> data, so the job writes the real rotation.
        readonly IntPtr m_RotationPtr;

        public ObjectToolSystemExtraSnap() : base()
        {
            traverse = Traverse.Create(m_Tool);
            m_WaterSystem = World.DefaultGameObjectInjectionWorld.GetOrCreateSystemManaged<WaterSystem>();
            m_TerrainSystem = World.DefaultGameObjectInjectionWorld.GetOrCreateSystemManaged<TerrainSystem>();
            m_ObjectSearchSystem = World.DefaultGameObjectInjectionWorld.GetOrCreateSystemManaged<SearchSystem>();
            m_NetSearchSystem = World.DefaultGameObjectInjectionWorld.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_RotationPtr = GetRotationPtr();
            m_SelectedSnap = ObjectToolExtraSnap.ALL;
            m_SelectedSnap &= ~(ObjectToolExtraSnap.ObjectSide | ObjectToolExtraSnap.Upright);

            m_ObjectSideSnap = AddTriggerBinding<ObjectSideSnapMode>("SetObjectSideSnapMode", (v) => SetObjectSideSnapMode(v), new EnumReader<ObjectSideSnapMode>());
            m_ObjectSideFollowHeightBinding = AddTriggerBinding<bool>("SetObjectSideFollowHeight", (v) => SetObjectSideFollowHeight(v));
            m_ObjectSurfaceTargetsBinding = AddTriggerBinding<uint>("SetObjectSurfaceTargets", (v) => SetObjectSurfaceTargets((ObjectSurfaceTarget)v));
        }

        private void SetObjectSurfaceTargets(ObjectSurfaceTarget v)
        {
            m_ObjectSurfaceTargets = v;
            MarkDirty();
        }

        private void SetObjectSideSnapMode(ObjectSideSnapMode v)
        {
            m_ObjectSideSnapMode = v;
            MarkDirty();
        }

        private void SetObjectSideFollowHeight(bool v)
        {
            m_ObjectSideFollowHeight = v;
            MarkDirty();
        }

        protected override void GetAvailableSnapMask(out ObjectToolExtraSnap onMask, out ObjectToolExtraSnap offMask)
        {
            ObjectPrefab prefab = GetObjectPrefab();
            if (prefab != null)
            {
                bool isBuilding = m_PrefabSystem.HasComponent<BuildingData>(prefab);
                bool isAssetStamp = !isBuilding && m_PrefabSystem.HasComponent<AssetStampData>(prefab);
                m_PrefabSystem.TryGetComponentData<PlaceableObjectData>(prefab, out var component);
                GetAvailableSnapMask(component, IsEditor, isBuilding, isAssetStamp, m_Tool.actualMode, out onMask, out offMask);
            }
            else
            {
                base.GetAvailableSnapMask(out onMask, out offMask);
            }
        }

        private void GetAvailableSnapMask(PlaceableObjectData prefabPlaceableData, bool editorMode, bool isBuilding, bool isAssetStamp, ObjectToolSystem.Mode mode, out ObjectToolExtraSnap onMask, out ObjectToolExtraSnap offMask)
        {
            onMask = ObjectToolExtraSnap.Upright;
            offMask = ObjectToolExtraSnap.None;

            // Same modes as the vanilla snaps: placing a new object, or moving an existing one.
            if (mode != ObjectToolSystem.Mode.Create && mode != ObjectToolSystem.Mode.Move) return;

            if ((prefabPlaceableData.m_Flags & PlacementFlags.OwnerSide) == PlacementFlags.None)
            {
                onMask |= ObjectToolExtraSnap.ObjectSide;
                offMask |= ObjectToolExtraSnap.ObjectSide;
            }

            if (!isBuilding && (prefabPlaceableData.m_Flags & (PlacementFlags.OwnerSide | PlacementFlags.RoadSide | PlacementFlags.Shoreline | PlacementFlags.Floating | PlacementFlags.Hovering | PlacementFlags.RoadNode | PlacementFlags.RoadEdge)) == PlacementFlags.None)
            {
                onMask |= ObjectToolExtraSnap.ObjectSurface | ObjectToolExtraSnap.Upright;
                offMask |= ObjectToolExtraSnap.ObjectSurface | ObjectToolExtraSnap.Upright;
            }
        }

        protected override void InitializeRaycast()
        {
            ObjectPrefab prefab = GetObjectPrefab();

            if (prefab != null)
            {

                ObjectToolExtraSnap snap = GetActualSnap();
                ObjectSurfaceTarget targets = m_ObjectSurfaceTargets;

                // Object Surface is only available for non buildings (GetAvailableSnapMask).
                if ((snap & ObjectToolExtraSnap.ObjectSurface) != ObjectToolExtraSnap.None && !m_PrefabSystem.HasComponent<BuildingData>(prefab))
                {
                    if ((targets & ObjectSurfaceTarget.Objects) != 0)
                    {
                        m_ToolRaycastSystem.typeMask |= TypeMask.StaticObjects;
                        if (IsEditor)
                        {
                            m_ToolRaycastSystem.raycastFlags |= RaycastFlags.Placeholders;
                        }
                    }
                    // Decals are hits of the static objects raycast.
                    if ((targets & ObjectSurfaceTarget.Decals) != 0)
                    {
                        m_ToolRaycastSystem.typeMask |= TypeMask.StaticObjects;
                        m_ToolRaycastSystem.raycastFlags |= RaycastFlags.Decals;
                    }

                    if (m_Tool.underground)
                    {
                        m_ToolRaycastSystem.collisionMask = CollisionMask.Underground;
                        m_ToolRaycastSystem.raycastFlags |= RaycastFlags.PartialSurface;
                    }
                    else
                    {
                        m_ToolRaycastSystem.raycastFlags |= RaycastFlags.Outside;
                        m_ToolRaycastSystem.collisionMask = CollisionMask.OnGround | CollisionMask.Overground;

                        // NetFence sides / tops (vertical plane hit since 1.6.5): SnapNetFence. Other nets: SnapNetSurface.
                        Game.Net.Layer netLayers = GetTargetNetLayers(targets);
                        if ((targets & ObjectSurfaceTarget.NetFences) != 0) netLayers |= Game.Net.Layer.NetFence;
                        if (netLayers != Game.Net.Layer.None)
                        {
                            m_ToolRaycastSystem.typeMask |= TypeMask.Net;
                            m_ToolRaycastSystem.netLayerMask |= netLayers;
                        }
                        if ((targets & ObjectSurfaceTarget.Water) != 0)
                        {
                            m_ToolRaycastSystem.typeMask |= TypeMask.Water;
                        }
                    }
                }

                if ((snap & ObjectToolExtraSnap.ObjectSide) != ObjectToolExtraSnap.None)
                {
                    m_ToolRaycastSystem.typeMask |= TypeMask.StaticObjects;
                    if (IsEditor)
                    {
                        m_ToolRaycastSystem.raycastFlags |= RaycastFlags.Placeholders;
                    }
                }
            }
        }

        protected override JobHandle SnapControlPoint(JobHandle inputDeps)
        {
            NativeList<ControlPoint> controlPoints = traverse.Field("m_ControlPoints").GetValue<NativeList<ControlPoint>>();
            Entity selected = ((m_Tool.actualMode == Mode.Move) ? traverse.Field("m_MovingObject").GetValue<Entity>() : GetUpgradable(m_ToolSystem.selected));

            m_Tool.GetPrefab();

            SnapContext context = SnapContext.Create(m_Tool, m_TerrainSystem, m_WaterSystem, m_ObjectSearchSystem, out JobHandle contextDeps);

            JobHandle jobHandle = IJobExtensions.Schedule(new SnapJob
            {
                m_EditorMode = IsEditor,
                m_Snap = GetActualSnap(),
                m_ObjectSideSnapMode = m_ObjectSideSnapMode,
                m_ObjectSideFollowHeight = m_ObjectSideFollowHeight,
                m_ObjectSurfaceTargets = m_ObjectSurfaceTargets,
                m_NetLayers = GetTargetNetLayers(m_ObjectSurfaceTargets),
                m_Mode = m_Tool.actualMode,
                m_Prefab = m_PrefabSystem.GetEntity(traverse.Field("m_Prefab").GetValue<PrefabBase>()),
                m_Selected = selected,
                m_LastRaycastPoint = traverse.Field("m_LastRaycastPoint").GetValue<ControlPoint>(),
                m_ViewOrigin = UnityEngine.Camera.main != null ? (float3)UnityEngine.Camera.main.transform.position : float3.zero,
                m_Rotation = m_RotationPtr,
                m_ControlPoints = controlPoints,

                m_StackData = m_Tool.GetComponentLookup<StackData>(true),
                m_Context = context,
                m_NetSearchTree = m_NetSearchSystem.GetNetSearchTree(readOnly: true, out JobHandle netSearchDeps),
            }, JobHandle.CombineDependencies(inputDeps, contextDeps, netSearchDeps));

            SnapContext.AddReaders(m_WaterSystem, m_ObjectSearchSystem, jobHandle);
            m_NetSearchSystem.AddNetSearchTreeReader(jobHandle);

            return jobHandle;
        }

        public override void OnWrite(IJsonWriter writer)
        {
            writer.PropertyName("ObjectSideSnapMode");
            writer.Write((uint)m_ObjectSideSnapMode);
            writer.PropertyName("ObjectSideFollowHeight");
            writer.Write(m_ObjectSideFollowHeight);
            writer.PropertyName("ObjectSurfaceTargets");
            writer.Write((uint)m_ObjectSurfaceTargets);
        }

#if RELEASE
        [BurstCompile]
#endif
        private struct SnapJob : IJob
        {
            [ReadOnly]  public bool m_EditorMode;

            [ReadOnly] public ObjectToolExtraSnap m_Snap;

            [ReadOnly] public ObjectSideSnapMode m_ObjectSideSnapMode;

            [ReadOnly] public bool m_ObjectSideFollowHeight;

            [ReadOnly] public ObjectSurfaceTarget m_ObjectSurfaceTargets;

            [ReadOnly] public Game.Net.Layer m_NetLayers;

            [ReadOnly] public Mode m_Mode;

            [ReadOnly] public Entity m_Prefab;

            [ReadOnly] public Entity m_Selected;

            [ReadOnly] public ControlPoint m_LastRaycastPoint;

            [ReadOnly] public float3 m_ViewOrigin; // Camera, picks the NetFence side.

            public NativeList<ControlPoint> m_ControlPoints;

            [ReadOnly] public ComponentLookup<StackData> m_StackData;

            public SnapContext m_Context;

            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> m_NetSearchTree;

            public IntPtr m_Rotation;

            private unsafe ref Rotation RotationRef => ref UnsafeUtility.AsRef<Rotation>((void*)m_Rotation);

            public void Execute()
            {
                ControlPoint controlPoint = m_LastRaycastPoint;
                ControlPoint bestSnapPosition = m_ControlPoints[m_ControlPoints.Length - 1];
                ControlPoint vanillaSnapPosition = bestSnapPosition;
                bool objectSurface = (m_Snap & ObjectToolExtraSnap.ObjectSurface) != ObjectToolExtraSnap.None;
                bool upright = (m_Snap & ObjectToolExtraSnap.Upright) != ObjectToolExtraSnap.None;

                bool onWater = false;
                float waterHeight = 0f;
                if (objectSurface)
                {
                    // The Object Side raycast also hits the objects: keep them only when they are a target.
                    if ((m_ObjectSurfaceTargets & (ObjectSurfaceTarget.Objects | ObjectSurfaceTarget.Decals)) != 0)
                    {
                        SnapObjectSurface.SnapSurface(ref m_Context, controlPoint, ref bestSnapPosition);
                    }
                    // Objects owned by a net (pillars...): the raycast gives the net as hit entity.
                    if ((m_ObjectSurfaceTargets & ObjectSurfaceTarget.Objects) != 0)
                    {
                        SnapNetSurface.SnapObject(ref m_Context, controlPoint, ref bestSnapPosition);
                    }
                    if ((m_ObjectSurfaceTargets & ObjectSurfaceTarget.NetFences) != 0)
                    {
                        SnapNetFence.Snap(ref m_Context, controlPoint, m_ViewOrigin, ref bestSnapPosition);
                    }
                    if (m_NetLayers != Game.Net.Layer.None)
                    {
                        SnapNetSurface.SnapTop(ref m_Context, controlPoint, m_NetLayers, ref bestSnapPosition);
                    }
                    // Walls, and the roads of trenches hidden under the terrain height map.
                    bool walls = (m_ObjectSurfaceTargets & ObjectSurfaceTarget.RoadWalls) != 0;
                    if (walls || m_NetLayers != Game.Net.Layer.None)
                    {
                        SnapNetSurface.SnapWall(ref m_Context, m_NetSearchTree, m_ViewOrigin, controlPoint, walls, m_NetLayers, ref bestSnapPosition);
                    }
                }

                // The side snap is the last one: if it won, bestSnapPosition is at the target height until CalculateHeight.
                bool keepSideSnapHeight = false;
                float sideSnapHeight = 0f;
                if ((m_Snap & ObjectToolExtraSnap.ObjectSide) != ObjectToolExtraSnap.None && m_Context.m_ObjectGeometryData.TryGetComponent(m_Prefab, out var placedGeometryData))
                {
                    bool sideSnapped = SnapObjectSide.Apply(ref m_Context, m_ObjectSideSnapMode, m_ObjectSideFollowHeight, controlPoint, ref bestSnapPosition, RotationRef.m_Rotation, m_Prefab, placedGeometryData);
                    keepSideSnapHeight = sideSnapped && m_ObjectSideFollowHeight;
                    sideSnapHeight = bestSnapPosition.m_Position.y;
                }

                // Water hit: terrain entity, no hit direction (see TransformToolSnapJob.FixWaterHit), same depth threshold.
                // Only when no snap took an entity (an object, a net) and the side snap doesn't keep its height.
                if (objectSurface && (m_ObjectSurfaceTargets & ObjectSurfaceTarget.Water) != 0
                    && bestSnapPosition.m_OriginalEntity == Entity.Null && !keepSideSnapHeight)
                {
                    waterHeight = WaterUtils.SampleHeight(ref m_Context.m_WaterSurfaceData, ref m_Context.m_TerrainHeightData, bestSnapPosition.m_Position, out float waterDepth);
                    onWater = waterDepth >= 0.2f;
                }

                //if (!m_EditorMode && (m_Snap & Snap.AutoParent) != Snap.None && controlPoint.m_OriginalEntity != Entity.Null)
                //{
                //    Entity entity2 = controlPoint.m_OriginalEntity;
                //    bestSnapPosition.m_OriginalEntity = entity2;
                //}

                // Vanilla already set the height (placement offset, stack offset, net height for objects attached to an edge,
                // like transport stops on a bridge). Recompute it only when one of our snaps moved the point.
                bool snapMoved = !bestSnapPosition.m_Position.Equals(vanillaSnapPosition.m_Position)
                    || bestSnapPosition.m_OriginalEntity != vanillaSnapPosition.m_OriginalEntity;

                if (snapMoved)
                {
                    SnapObjectSurface.CalculateHeight(ref m_Context, m_Prefab, ref bestSnapPosition);
                    SnapObjectSurface.SnapRoadSurfaceHeight(ref m_Context, m_Prefab, controlPoint, ref bestSnapPosition);

                    // CalculateHeight put it on the terrain (the side snap has no original entity): back to the target height,
                    // with the placement offset like on an object.
                    if (keepSideSnapHeight)
                    {
                        m_Context.m_PlaceableObjectData.TryGetComponent(m_Prefab, out PlaceableObjectData placeableObjectData);
                        bestSnapPosition.m_Position.y = sideSnapHeight + placeableObjectData.m_PlacementOffset.y;
                    }
                }

                // On the water surface, upright (no usable normal).
                if (onWater)
                {
                    m_Context.m_PlaceableObjectData.TryGetComponent(m_Prefab, out PlaceableObjectData placeableObjectData);
                    bestSnapPosition.m_Position.y = waterHeight + placeableObjectData.m_PlacementOffset.y;
                    upright = true;
                }

                // The surface tilt changes every frame, flagging it as snapped would lock manual rotation.
                RotationRef.m_IsSnapped = false;
                RotationRef.m_IsAligned &= RotationRef.m_Rotation.Equals(bestSnapPosition.m_Rotation);

                SnapObjectSurface.AlignToSurface(ref m_Context, m_Prefab, objectSurface, upright, m_EditorMode, controlPoint, ref bestSnapPosition, ref RotationRef.m_ParentRotation, RotationRef.m_IsAligned);
                RotationRef.m_Rotation = bestSnapPosition.m_Rotation;
                // The net was only kept for the height, the object must not be attached to it
                // (vanilla attachments, like a transport stop on its edge, are kept).
                if (bestSnapPosition.m_OriginalEntity != vanillaSnapPosition.m_OriginalEntity)
                {
                    SnapNetSurface.ClearOriginal(ref m_Context, ref bestSnapPosition);
                }

                // Vanilla already added it when we didn't move the point.
                if ((snapMoved || onWater) && m_StackData.TryGetComponent(m_Prefab, out var stackData) && stackData.m_Direction == StackDirection.Up)
                {
                    float stackOffset = stackData.m_FirstBounds.max + MathUtils.Size(stackData.m_MiddleBounds) * 2f - stackData.m_LastBounds.min;
                    bestSnapPosition.m_Elevation += stackOffset;
                    bestSnapPosition.m_Position.y += stackOffset;
                }

                m_ControlPoints[m_ControlPoints.Length - 1] = bestSnapPosition;
            }
        }

        private static Entity GetUpgradable(Entity entity)
        {
            if (EL.m_EntityManager.TryGetComponent<Attached>(entity, out var component))
            {
                return component.m_Parent;
            }
            return entity;
        }

        // Same layout as the private ObjectToolSystem.Rotation struct.
        [StructLayout(LayoutKind.Sequential)]
        private struct Rotation
        {
            public quaternion m_Rotation;
            public quaternion m_ParentRotation;
            public bool m_IsAligned;
            public bool m_IsSnapped;
        }

        // NativeReference layout doesn't depend on T: read its m_Data pointer via Marshal (persistent, never moves).
        private IntPtr GetRotationPtr()
        {
            object boxedNativeRef = traverse.Field("m_Rotation").GetValue();
            Type nativeRefType = boxedNativeRef.GetType();

            GCHandle handle = GCHandle.Alloc(boxedNativeRef, GCHandleType.Pinned);
            try
            {
                IntPtr boxedDataAddr = handle.AddrOfPinnedObject();
                int dataOffset = (int)Marshal.OffsetOf(nativeRefType, "m_Data");
                return Marshal.ReadIntPtr(boxedDataAddr + dataOffset);
            }
            finally
            {
                handle.Free();
            }
        }

        private ObjectPrefab GetObjectPrefab()
        {
            return traverse.Method("GetObjectPrefab").GetValue<ObjectPrefab>();
        }

    }
}
