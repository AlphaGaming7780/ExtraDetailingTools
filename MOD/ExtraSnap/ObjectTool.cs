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
            FollowRoads     = 1 << 3,
            ALL             = uint.MaxValue,
        }

        const float kMaxFollowRoadsOffset = 100f;

        readonly Traverse traverse;
        readonly WaterSystem m_WaterSystem;
        readonly TerrainSystem m_TerrainSystem;
        readonly SearchSystem m_ObjectSearchSystem;
        readonly Game.Net.SearchSystem m_NetSearchSystem;


        ObjectSideSnapMode m_ObjectSideSnapMode = ObjectSideSnapMode.FreeMove;
        // Object Side: the object keeps the height of the object it snaps to, instead of the terrain / surface one.
        bool m_ObjectSideFollowHeight;
        ObjectSurfaceTarget m_ObjectSurfaceTargets = ObjectSurfaceTarget.Default;
        // Follow Roads: distance from the side of the road, negative to go on the road.
        float m_FollowRoadsOffset;
        // Road heading the current rotation is relative to, only used by the snap job.
        NativeReference<float> m_FollowRoadsYaw;
        // Half width of the last road under the cursor, written by the snap job (0 before the first one).
        NativeReference<float> m_FollowRoadsHalfWidth;
        // Same offset as the middle of this road: going lower changes nothing.
        float m_FollowRoadsMinOffset = -kMaxFollowRoadsOffset;
        JobHandle m_SnapJobHandle;


        // Trigger Bindings
        readonly TriggerBinding<ObjectSideSnapMode> m_ObjectSideSnap;
        readonly TriggerBinding<bool> m_ObjectSideFollowHeightBinding;
        readonly TriggerBinding<uint> m_ObjectSurfaceTargetsBinding;
        readonly TriggerBinding<float> m_FollowRoadsOffsetBinding;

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
            m_FollowRoadsYaw = new NativeReference<float>(Allocator.Persistent);
            m_FollowRoadsHalfWidth = new NativeReference<float>(Allocator.Persistent);
            m_SelectedSnap = ObjectToolExtraSnap.ALL;
            m_SelectedSnap &= ~(ObjectToolExtraSnap.ObjectSurface | ObjectToolExtraSnap.ObjectSide | ObjectToolExtraSnap.FollowRoads);

            m_ObjectSideSnap = AddTriggerBinding<ObjectSideSnapMode>("SetObjectSideSnapMode", (v) => SetObjectSideSnapMode(v), new EnumReader<ObjectSideSnapMode>());
            m_ObjectSideFollowHeightBinding = AddTriggerBinding<bool>("SetObjectSideFollowHeight", (v) => SetObjectSideFollowHeight(v));
            m_ObjectSurfaceTargetsBinding = AddTriggerBinding<uint>("SetObjectSurfaceTargets", (v) => SetObjectSurfaceTargets((ObjectSurfaceTarget)v));
            m_FollowRoadsOffsetBinding = AddTriggerBinding<float>("SetFollowRoadsOffset", (v) => SetFollowRoadsOffset(v));
        }

        public override void Dispose()
        {
            base.Dispose();
            m_SnapJobHandle.Complete();
            if (m_FollowRoadsYaw.IsCreated) m_FollowRoadsYaw.Dispose();
            if (m_FollowRoadsHalfWidth.IsCreated) m_FollowRoadsHalfWidth.Dispose();
        }

        public override void SetExtraSnap(uint snapValue)
        {
            bool followRoads = (m_SelectedSnap & ObjectToolExtraSnap.FollowRoads) != ObjectToolExtraSnap.None;
            base.SetExtraSnap(snapValue);
            if (followRoads != ((m_SelectedSnap & ObjectToolExtraSnap.FollowRoads) != ObjectToolExtraSnap.None)) ForceToolUpdate();
        }

        private void SetFollowRoadsOffset(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return;
            m_FollowRoadsOffset = math.clamp(v, m_FollowRoadsMinOffset, kMaxFollowRoadsOffset);
            MarkDirty();
            ForceToolUpdate();
        }

        private void UpdateFollowRoadsMinOffset()
        {
            m_SnapJobHandle.Complete();
            float halfWidth = m_FollowRoadsHalfWidth.Value;
            float minOffset = halfWidth > 0f ? math.max(-halfWidth, -kMaxFollowRoadsOffset) : -kMaxFollowRoadsOffset;
            if (minOffset == m_FollowRoadsMinOffset) return;
            m_FollowRoadsMinOffset = minOffset;
            MarkDirty();
        }

        // The tool only snaps again when the cursor moves.
        private void ForceToolUpdate()
        {
            traverse.Field("m_ForceUpdate").SetValue(true);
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

            const PlacementFlags placedOnNetOrWater = PlacementFlags.OwnerSide | PlacementFlags.RoadSide | PlacementFlags.Shoreline | PlacementFlags.Floating | PlacementFlags.Hovering | PlacementFlags.RoadNode | PlacementFlags.RoadEdge;

            if ((mode == ObjectToolSystem.Mode.Line || mode == ObjectToolSystem.Mode.Curve) && !isBuilding && !m_Tool.underground
                && (prefabPlaceableData.m_Flags & placedOnNetOrWater) == PlacementFlags.None)
            {
                onMask |= ObjectToolExtraSnap.FollowRoads;
                offMask |= ObjectToolExtraSnap.FollowRoads;
            }

            // Same modes as the vanilla snaps: placing a new object, or moving an existing one.
            if (mode != ObjectToolSystem.Mode.Create && mode != ObjectToolSystem.Mode.Move) return;

            if ((prefabPlaceableData.m_Flags & PlacementFlags.OwnerSide) == PlacementFlags.None)
            {
                onMask |= ObjectToolExtraSnap.ObjectSide;
                offMask |= ObjectToolExtraSnap.ObjectSide;
            }

            if (!isBuilding && (prefabPlaceableData.m_Flags & placedOnNetOrWater) == PlacementFlags.None)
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
                    if (m_Tool.underground)
                    {
                        m_ToolRaycastSystem.collisionMask = CollisionMask.Underground;
                        m_ToolRaycastSystem.raycastFlags |= RaycastFlags.PartialSurface;
                        targets &= ObjectSurfaceTarget.Objects | ObjectSurfaceTarget.Decals;
                    }
                    else
                    {
                        m_ToolRaycastSystem.raycastFlags |= RaycastFlags.Outside;
                        m_ToolRaycastSystem.collisionMask = CollisionMask.OnGround | CollisionMask.Overground;
                    }
                    SnapSurfaceTargets.AddToRaycast(m_ToolRaycastSystem, targets, IsEditor);
                }

                if ((snap & ObjectToolExtraSnap.ObjectSide) != ObjectToolExtraSnap.None)
                {
                    m_ToolRaycastSystem.typeMask |= TypeMask.StaticObjects;
                    if (IsEditor)
                    {
                        m_ToolRaycastSystem.raycastFlags |= RaycastFlags.Placeholders;
                    }
                }

                if ((snap & ObjectToolExtraSnap.FollowRoads) != ObjectToolExtraSnap.None)
                {
                    UpdateFollowRoadsMinOffset();
                    if (SnapFollowRoads.kObjectsOnBridges)
                    {
                        // The bridges are only seen by the net raycast. Not available underground (GetAvailableSnapMask).
                        m_ToolRaycastSystem.typeMask |= TypeMask.Net;
                        m_ToolRaycastSystem.netLayerMask |= Game.Net.Layer.Road | Game.Net.Layer.PublicTransportRoad;
                        m_ToolRaycastSystem.raycastFlags |= RaycastFlags.Outside;
                        m_ToolRaycastSystem.collisionMask = CollisionMask.OnGround | CollisionMask.Overground;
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
                m_Mode = m_Tool.actualMode,
                m_Prefab = m_PrefabSystem.GetEntity(traverse.Field("m_Prefab").GetValue<PrefabBase>()),
                m_Selected = selected,
                m_LastRaycastPoint = traverse.Field("m_LastRaycastPoint").GetValue<ControlPoint>(),
                m_ViewOrigin = UnityEngine.Camera.main != null ? (float3)UnityEngine.Camera.main.transform.position : float3.zero,
                m_Rotation = m_RotationPtr,
                m_ControlPoints = controlPoints,
                m_FollowRoadsOffset = m_FollowRoadsOffset,
                m_FollowRoadsYaw = m_FollowRoadsYaw,
                m_FollowRoadsHalfWidth = m_FollowRoadsHalfWidth,

                m_StackData = m_Tool.GetComponentLookup<StackData>(true),
                m_TempData = m_Tool.GetComponentLookup<Temp>(true),
                m_Context = context,
                m_NetSearchTree = m_NetSearchSystem.GetNetSearchTree(readOnly: true, out JobHandle netSearchDeps),
            }, JobHandle.CombineDependencies(inputDeps, contextDeps, netSearchDeps));

            SnapContext.AddReaders(m_WaterSystem, m_ObjectSearchSystem, jobHandle);
            m_NetSearchSystem.AddNetSearchTreeReader(jobHandle);
            m_SnapJobHandle = jobHandle;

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
            writer.PropertyName("FollowRoadsOffset");
            writer.Write(m_FollowRoadsOffset);
            writer.PropertyName("FollowRoadsMinOffset");
            writer.Write(m_FollowRoadsMinOffset);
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

            [ReadOnly] public Mode m_Mode;

            [ReadOnly] public Entity m_Prefab;

            [ReadOnly] public Entity m_Selected;

            [ReadOnly] public ControlPoint m_LastRaycastPoint;

            [ReadOnly] public float3 m_ViewOrigin; // Camera, picks the NetFence side.

            public NativeList<ControlPoint> m_ControlPoints;

            [ReadOnly] public float m_FollowRoadsOffset;

            public NativeReference<float> m_FollowRoadsYaw;

            public NativeReference<float> m_FollowRoadsHalfWidth;

            [ReadOnly] public ComponentLookup<StackData> m_StackData;

            [ReadOnly] public ComponentLookup<Temp> m_TempData;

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
                    SnapSurfaceTargets.Snap(ref m_Context, m_NetSearchTree, m_ObjectSurfaceTargets, m_ViewOrigin, controlPoint, ref bestSnapPosition);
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

                // Follow Roads replaces the other snaps. m_SnapSource tells the definitions which road to follow.
                bestSnapPosition.m_SnapSource = default;
                bool followRoad = false;
                SnapFollowRoads.Result road = default;
                if ((m_Snap & ObjectToolExtraSnap.FollowRoads) != ObjectToolExtraSnap.None)
                {
                    ControlPoint.SnapSource locked = m_ControlPoints.Length >= 2 ? m_ControlPoints[0].m_SnapSource : default;
                    followRoad = SnapFollowRoads.Snap(ref m_Context, ref m_TempData, m_NetSearchTree, m_FollowRoadsOffset, controlPoint.m_HitPosition, locked, out road);
                    if (followRoad)
                    {
                        m_FollowRoadsHalfWidth.Value = road.m_HalfWidth;
                        bestSnapPosition.m_Position = road.m_Position;
                        bestSnapPosition.m_Direction = road.m_Direction;
                        bestSnapPosition.m_HitDirection = math.up();
                        bestSnapPosition.m_OriginalEntity = Entity.Null;
                        bestSnapPosition.m_ElementIndex = new int2(-1, -1);
                        bestSnapPosition.m_Elevation = 0f;
                        bestSnapPosition.m_SnapSource.m_Entity = road.m_Edge;
                        bestSnapPosition.m_SnapSource.m_CurvePosition = road.m_CurvePosition;
                        bestSnapPosition.m_SnapSource.m_Offset = road.m_Offset;
                    }
                }

                //if (!m_EditorMode && (m_Snap & Snap.AutoParent) != Snap.None && controlPoint.m_OriginalEntity != Entity.Null)
                //{
                //    Entity entity2 = controlPoint.m_OriginalEntity;
                //    bestSnapPosition.m_OriginalEntity = entity2;
                //}

                // Vanilla already set the height (placement offset, stack offset, net height for objects attached to an edge,
                // like transport stops on a bridge). Recompute it only when one of our snaps moved the point.
                bool snapMoved = followRoad || !bestSnapPosition.m_Position.Equals(vanillaSnapPosition.m_Position)
                    || bestSnapPosition.m_OriginalEntity != vanillaSnapPosition.m_OriginalEntity;

                if (snapMoved)
                {
                    SnapObjectSurface.CalculateHeight(ref m_Context, m_Prefab, ref bestSnapPosition);
                    SnapObjectSurface.SnapRoadSurfaceHeight(ref m_Context, m_Prefab, controlPoint, ref bestSnapPosition);

                    // On a bridge: back to the height of the road.
                    if (followRoad && road.m_Elevated)
                    {
                        m_Context.m_PlaceableObjectData.TryGetComponent(m_Prefab, out PlaceableObjectData placeableObjectData);
                        float terrainHeight = TerrainUtils.SampleHeight(ref m_Context.m_TerrainHeightData, road.m_Position);
                        bestSnapPosition.m_Position.y = road.m_Position.y + placeableObjectData.m_PlacementOffset.y;
                        bestSnapPosition.m_Elevation = math.max(0f, bestSnapPosition.m_Position.y - terrainHeight);
                    }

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
                if (followRoad) FollowRoadRotation(road, controlPoint, ref bestSnapPosition);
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

            // Keeps the rotation relative to the road under the cursor. Once the line is started it is relative to its first point,
            // the definitions turn the other objects along the road.
            private void FollowRoadRotation(SnapFollowRoads.Result road, ControlPoint raycastPoint, ref ControlPoint snapPosition)
            {
                // Wall objects turn around their normal.
                if (m_Context.m_PlaceableObjectData.TryGetComponent(m_Prefab, out PlaceableObjectData placeableObjectData)
                    && (placeableObjectData.m_Flags & PlacementFlags.Wall) != PlacementFlags.None) return;

                bool aligned = RotationRef.m_IsAligned;
                // An aligned rotation may have been put on the world axes by the slope alignment: take the one before the snaps.
                quaternion rotation = aligned ? raycastPoint.m_Rotation : snapPosition.m_Rotation;
                float fromYaw = m_FollowRoadsYaw.Value;

                if (m_ControlPoints.Length < 2)
                {
                    m_FollowRoadsYaw.Value = road.Yaw;
                    snapPosition.m_Rotation = SnapFollowRoads.TurnRotation(rotation, fromYaw, road.Yaw, aligned);
                    return;
                }

                // The line follows no road when its first point isn't on one.
                ControlPoint first = m_ControlPoints[0];
                if (first.m_SnapSource.m_Entity == Entity.Null) return;

                snapPosition.m_Rotation = SnapFollowRoads.TurnRotation(rotation, fromYaw, fromYaw, aligned);
                if (aligned)
                {
                    // Turning the object while drawing aligns it with the line between the points, not with the road.
                    first.m_Rotation = SnapFollowRoads.TurnRotation(first.m_Rotation, fromYaw, fromYaw, aligned);
                    m_ControlPoints[0] = first;
                }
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
